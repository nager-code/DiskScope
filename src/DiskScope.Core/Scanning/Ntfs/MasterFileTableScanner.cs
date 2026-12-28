using System.Buffers.Binary;
using System.Runtime.InteropServices;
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
            throw new ScanFailedException($"The file table of {path} cannot be read: {ex.Message}", ex);
        }
    }

    [Flags]
    private enum RecordState : byte
    {
        None = 0,
        InUse = 1,
        Directory = 2,
        OnlineOnly = 4,
        SeveralNames = 8,
    }

    [Flags]
    private enum ReparseKind : byte
    {
        None = 0,
        Link = 1,
        Cloud = 2,
    }

    /// <summary>A name in a folder. Its file is looked up later: the size may be in a record that is read after this one.</summary>
    private readonly record struct Link(int Record, int Parent, NameRef Name);

    /// <summary>The names found in one chunk of the table: a part of the list of the worker that read it.</summary>
    private readonly record struct Segment(Worker? Worker, int Start, int Count);

    private sealed class Run(MasterFileTable table, string root, ScanProgress progress, CancellationToken cancellationToken)
    {
        private readonly FileSystemTreeBuilder _builder = new(root, RootRecord) { KnowsSizeOnDrive = true };

        // By record number. Each value is written by one thread only: the one that reads the record which holds it.
        // The exceptions are the space, which several records of a file add to, and the mark for names in further
        // records, which all of them set to the same value.
        private readonly RecordState[] _states = new RecordState[table.RecordCount];
        private readonly ReparseKind[] _reparse = new ReparseKind[table.RecordCount];
        // Files so small that their contents lie in the record: they take no further space, and still are all there
        private readonly bool[] _contentsInRecord = new bool[table.RecordCount];
        private readonly bool[] _namesElsewhere = new bool[table.RecordCount];
        private readonly long[] _sizes = new long[table.RecordCount];
        private readonly long[] _allocated = new long[table.RecordCount];
        private readonly long[] _lastWriteTicks = new long[table.RecordCount];

        private readonly int _recordsPerChunk = ChunkLength / table.RecordSize;
        private Segment[] _segments = [];
        private long _nextChunk;
        private long _recordsRead;
        private int _unreadable;

        public ScanOutcome Execute()
        {
            _segments = new Segment[(table.RecordCount + _recordsPerChunk - 1) / _recordsPerChunk];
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

            // Each buffer gets the names of a row of chunks. Which thread read which chunk differs from scan to scan,
            // but this way the tree comes out in the order of the table every time.
            Parallel.For(0, workers.Length, options, i =>
            {
                var chunks = _segments.AsSpan((int)((long)_segments.Length * i / workers.Length)..(int)((long)_segments.Length * (i + 1) / workers.Length));
                foreach (var segment in chunks) AddLinks(segment, workers[i].Buffer);
            });
            return new ScanOutcome(_builder.Build(cancellationToken), _unreadable);
        }

        private void ReadChunks(Worker worker)
        {
            var data = GC.AllocateUninitializedArray<byte>(_recordsPerChunk * table.RecordSize);
            while (Interlocked.Increment(ref _nextChunk) - 1 is var chunk && chunk < _segments.Length)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ReadChunk((int)chunk, data, worker);
            }
        }

        private void ReadChunk(int chunk, byte[] buffer, Worker worker)
        {
            var first = (long)chunk * _recordsPerChunk;
            var count = (int)Math.Min(_recordsPerChunk, table.RecordCount - first);
            var data = buffer.AsSpan(0, count * table.RecordSize);
            table.ReadRecords(first, data);

            worker.ResetCounts();
            var firstLink = worker.Links.Count;
            for (var i = 0; i < count; i++)
            {
                ReadRecord((int)(first + i), data.Slice(i * table.RecordSize, table.RecordSize), worker);
            }
            _segments[chunk] = new Segment(worker, firstLink, worker.Links.Count - firstLink);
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

            var names = 0;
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
                            names++;
                        }
                        break;

                    // Of contents in several parts, only the part with cluster 0 knows the sizes
                    case AttributeType.Data when !attribute.IsNonResident || attribute.FirstCluster == 0:
                        if (!attribute.IsNamed)
                        {
                            _sizes[file] = Math.Max(0, attribute.Size);
                            if (!attribute.IsNonResident && attribute.Size > 0) _contentsInRecord[file] = true;
                        }
                        // Named streams take space too, such as the one that holds a file compressed by Windows itself
                        if (attribute.AllocatedSize is > 0 and var allocated)
                        {
                            Interlocked.Add(ref _allocated[file], allocated);
                            worker.Bytes += allocated;
                        }
                        break;

                    // The list of the entries of a folder, when it is too long for the record
                    case AttributeType.IndexAllocation when attribute.FirstCluster == 0 && attribute.AllocatedSize is > 0 and var index:
                        Interlocked.Add(ref _allocated[file], index);
                        worker.Bytes += index;
                        break;

                    case AttributeType.ReparsePoint when attribute.Value is { Length: >= sizeof(uint) } value:
                        var tag = BinaryPrimitives.ReadUInt32LittleEndian(value);
                        _reparse[file] = (Kernel32.IsNameSurrogate(tag) ? ReparseKind.Link : ReparseKind.None)
                                         | (Kernel32.IsCloudTag(tag) ? ReparseKind.Cloud : ReparseKind.None);
                        break;
                }
            }

            if (record.IsExtension)
            {
                if (names > 0) _namesElsewhere[file] = true;
                return;
            }
            if (names > 1) state |= RecordState.SeveralNames;
            _states[number] = state;
            if (record.IsDirectory) worker.Folders++;
            else worker.Files++;
        }

        private void AddLinks(Segment segment, FileSystemTreeBuilder.Buffer buffer)
        {
            if (segment.Worker is null) return;
            foreach (var link in CollectionsMarshal.AsSpan(segment.Worker.Links).Slice(segment.Start, segment.Count))
            {
                var state = _states[link.Record];
                if ((state & RecordState.InUse) == 0) continue;
                if ((state & RecordState.Directory) != 0)
                {
                    buffer.AddFolder(link.Record, link.Parent, link.Name, _lastWriteTicks[link.Record], _allocated[link.Record]);
                    if ((_reparse[link.Record] & ReparseKind.Link) != 0) buffer.SetContent(link.Record, FolderContent.Link);
                    continue;
                }

                var allocated = _allocated[link.Record];
                // Usually the attributes say so. A file of a cloud provider that takes no space at all is only in
                // the cloud as well, whatever its attributes say.
                var isOnlineOnly = (state & RecordState.OnlineOnly) != 0
                                   || ((_reparse[link.Record] & ReparseKind.Cloud) != 0 && allocated == 0 && !_contentsInRecord[link.Record]);
                var hasSeveralNames = (state & RecordState.SeveralNames) != 0 || _namesElsewhere[link.Record];
                buffer.AddFile(link.Parent, link.Name, isOnlineOnly ? 0 : _sizes[link.Record], allocated, _lastWriteTicks[link.Record],
                    hasSeveralNames ? (UInt128)(uint)link.Record : default);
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
