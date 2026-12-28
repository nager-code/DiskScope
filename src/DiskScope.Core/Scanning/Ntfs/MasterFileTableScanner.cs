using System.Buffers.Binary;
using DiskScope.Core.Model;
using DiskScope.Core.Platform;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>
/// Reads the Master File Table of an NTFS drive instead of asking Windows for one folder after the other. The table
/// holds the names, sizes and folders of all files in one place, about 1 KB each, so a drive with a million files is
/// read in about the time it takes to read 1 GB.
/// </summary>
public sealed class MasterFileTableScanner(INtfsVolumes volumes) : IFileSystemScanner
{
    private const int RootRecord = 5;

    // The first records are the files of NTFS itself, such as the table, the journal and the map of free clusters
    private const int FirstUserRecord = 16;

    private const int ChunkLength = 4 * 1024 * 1024;

    private static readonly long FileTimeStart = new DateTime(1601, 1, 1, 0, 0, 0, DateTimeKind.Utc).Ticks;

    public ScanMethod Method => ScanMethod.MasterFileTable;

    public bool CanScan(string path) => volumes.CanOpen(path);

    public ScanOutcome Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
    {
        try
        {
            using var volume = volumes.Open(path);
            var table = MasterFileTable.Open(volume);
            if (table.RecordCount > Array.MaxLength) throw new NtfsFormatException("The Master File Table is too large.");
            return new Run(table, path, progress, cancellationToken).Execute();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NtfsFormatException)
        {
            throw new ScanFailedException($"The file table of {path} cannot be read.", ex);
        }
    }

    [Flags]
    private enum RecordState : byte
    {
        None = 0,
        InUse = 1,
        Directory = 2,
        OnlineOnly = 4,
        Link = 8,
    }

    /// <summary>A name in a folder. Its file is looked up later: the size may be in a record that is read after this one.</summary>
    private readonly record struct Link(int Record, int Parent, NameRef Name);

    private sealed class Run(MasterFileTable table, string root, ScanProgress progress, CancellationToken cancellationToken)
    {
        private readonly FileSystemTreeBuilder _builder = new(root, RootRecord);

        // By record number. Each value is written by one thread only: the one that reads the record which holds it.
        private readonly RecordState[] _states = new RecordState[table.RecordCount];
        private readonly long[] _sizes = new long[table.RecordCount];
        private readonly long[] _lastWriteTicks = new long[table.RecordCount];

        private readonly int _recordsPerChunk = ChunkLength / table.RecordSize;
        private long _nextChunk;
        private long _recordsRead;
        private int _unreadable;

        public ScanOutcome Execute()
        {
            var workers = new Worker[Math.Clamp(Environment.ProcessorCount, 1, 16)];
            var options = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = workers.Length };
            for (var i = 0; i < workers.Length; i++) workers[i] = new Worker(_builder.CreateBuffer());
            try
            {
                Parallel.ForEach(workers, options, ReadChunks);
            }
            catch (AggregateException ex) when (ex.InnerExceptions.FirstOrDefault(e => e is IOException or NtfsFormatException) is { } cause)
            {
                throw new IOException(cause.Message, ex);
            }

            Parallel.ForEach(workers, options, AddLinks);
            return new ScanOutcome(_builder.Build(cancellationToken), _unreadable);
        }

        private void ReadChunks(Worker worker)
        {
            var data = GC.AllocateUninitializedArray<byte>(_recordsPerChunk * table.RecordSize);
            var chunks = (table.RecordCount + _recordsPerChunk - 1) / _recordsPerChunk;
            while (Interlocked.Increment(ref _nextChunk) - 1 is var chunk && chunk < chunks)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadChunk(chunk, data, worker);
            }
        }

        private void ReadChunk(long chunk, byte[] buffer, Worker worker)
        {
            var first = chunk * _recordsPerChunk;
            var count = (int)Math.Min(_recordsPerChunk, table.RecordCount - first);
            var data = buffer.AsSpan(0, count * table.RecordSize);
            table.ReadRecords(first, data);

            worker.ResetCounts();
            for (var i = 0; i < count; i++)
            {
                ReadRecord((int)(first + i), data.Slice(i * table.RecordSize, table.RecordSize), worker);
            }
            progress.Add(worker.Files, worker.Folders, worker.Bytes);
            progress.SetFraction((double)Interlocked.Add(ref _recordsRead, count) / table.RecordCount);
        }

        private void ReadRecord(int number, Span<byte> data, Worker worker)
        {
            if (number < FirstUserRecord || !FileRecord.HasRecord(data)) return;
            if (!FileRecord.TryOpen(data, out var record))
            {
                Interlocked.Increment(ref _unreadable);
                return;
            }
            if (!record.IsInUse) return;

            var file = number;
            if (record.IsExtension)
            {
                if (record.BaseRecord < FirstUserRecord || record.BaseRecord >= table.RecordCount) return;
                file = (int)record.BaseRecord;
            }

            var state = RecordState.InUse;
            if (record.IsDirectory) state |= RecordState.Directory;

            foreach (var attribute in record)
            {
                switch (attribute.Type)
                {
                    case AttributeType.StandardInformation when attribute.Value is { Length: >= 0x24 } value:
                        _lastWriteTicks[file] = ToTicks(BinaryPrimitives.ReadInt64LittleEndian(value[0x08..]));
                        if (CloudFiles.IsOnlineOnly((FileAttributes)BinaryPrimitives.ReadInt32LittleEndian(value[0x20..])))
                        {
                            state |= RecordState.OnlineOnly;
                        }
                        break;

                    case AttributeType.FileName when FileNameValue.TryParse(attribute.Value, out var name) && !name.IsShortForm:
                        if (name.ParentRecord < table.RecordCount)
                        {
                            worker.Links.Add(new Link(file, (int)name.ParentRecord, worker.Buffer.StoreName(name.Name)));
                        }
                        break;

                    case AttributeType.Data when !attribute.IsNamed && (!attribute.IsNonResident || attribute.FirstCluster == 0):
                        _sizes[file] = Math.Max(0, attribute.Size);
                        worker.Bytes += _sizes[file];
                        break;

                    case AttributeType.ReparsePoint when attribute.Value is { Length: >= sizeof(uint) } value:
                        if (Kernel32.IsNameSurrogate(BinaryPrimitives.ReadUInt32LittleEndian(value))) state |= RecordState.Link;
                        break;
                }
            }

            if (record.IsExtension) return;
            _states[number] = state;
            if (record.IsDirectory) worker.Folders++;
            else worker.Files++;
        }

        private void AddLinks(Worker worker)
        {
            foreach (var link in worker.Links)
            {
                var state = _states[link.Record];
                if ((state & RecordState.InUse) == 0) continue;
                if ((state & RecordState.Directory) != 0)
                {
                    worker.Buffer.AddFolder(link.Record, link.Parent, link.Name, _lastWriteTicks[link.Record]);
                    if ((state & RecordState.Link) != 0) worker.Buffer.SetContent(link.Record, FolderContent.Link);
                }
                else
                {
                    var size = (state & RecordState.OnlineOnly) != 0 ? 0 : _sizes[link.Record];
                    worker.Buffer.AddFile(link.Parent, link.Name, size, _lastWriteTicks[link.Record]);
                }
            }
        }

        /// <summary>From the 100 ns since 1601 that Windows counts to the ticks of .NET; 0 when it is no valid time.</summary>
        private static long ToTicks(long fileTime)
        {
            var ticks = unchecked(fileTime + FileTimeStart);
            return fileTime > 0 && ticks > 0 && ticks <= DateTime.MaxValue.Ticks ? ticks : 0;
        }
    }

    /// <summary>What one thread works with.</summary>
    private sealed class Worker(FileSystemTreeBuilder.Buffer buffer)
    {
        public FileSystemTreeBuilder.Buffer Buffer { get; } = buffer;
        public List<Link> Links { get; } = [];

        public int Files { get; set; }
        public int Folders { get; set; }
        public long Bytes { get; set; }

        public void ResetCounts()
        {
            Files = Folders = 0;
            Bytes = 0;
        }
    }
}
