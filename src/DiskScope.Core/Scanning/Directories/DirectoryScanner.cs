using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Enumeration;
using System.Text;
using DiskScope.Core.Model;
using DiskScope.Core.Platform;

namespace DiskScope.Core.Scanning.Directories;

/// <summary>
/// Reads folder by folder, many at the same time. Works for every path and needs no special rights.
/// On Linux it also learns the space a file takes on the drive and which names are hard links to the same file;
/// Windows only tells that for one file at a time, which would make the scan several times slower.
/// </summary>
public sealed class DirectoryScanner(IScanBoundary boundary) : IFileSystemScanner
{
    private const int RootId = 0;

    // Mostly waiting for the drive, so more threads than cores
    private static readonly int ThreadCount = Math.Clamp(Environment.ProcessorCount * 2, 4, 32);

    public ScanMethod Method => ScanMethod.Folders;

    public bool CanScan(string path) => true;

    public ScanOutcome Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(path)) throw new ScanFailedException($"The folder {path} does not exist or cannot be opened.");

        var scan = new Run(path, boundary, progress, cancellationToken);
        return scan.Execute();
    }

    private readonly record struct PendingFolder(int Id, string Path);

    /// <summary>The state of one scan that its threads share.</summary>
    private sealed class Run(string root, IScanBoundary boundary, ScanProgress progress, CancellationToken cancellationToken)
    {
        private readonly FileSystemTreeBuilder _builder = new(root, RootId) { KnowsSizeOnDrive = LibC.HasStatus };
        private readonly IReadOnlySet<string> _foreignFolders = boundary.GetForeignFolders(root);

        // Each thread takes the folders it found last first, and steals from the others when it has none left
        private readonly ConcurrentBag<PendingFolder> _pending = [];

        // Folders found but not read to the end yet: at 0 the scan is done
        private int _unfinished;
        private int _lastId = RootId;
        private int _unreadable;

        public ScanOutcome Execute()
        {
            if (LibC.HasStatus && OperatingSystem.IsLinux() && LibC.TryGetStatus(Encoding.UTF8.GetBytes(root + '\0'), out var status))
            {
                _builder.RootSizeOnDrive = status.SizeOnDrive;
            }
            Enqueue(new PendingFolder(RootId, root));

            var threads = new Task[ThreadCount];
            for (var i = 0; i < threads.Length; i++)
            {
                threads[i] = Task.Factory.StartNew(Work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }
            try
            {
                Task.WaitAll(threads, CancellationToken.None);
            }
            catch (AggregateException ex) when (cancellationToken.IsCancellationRequested)
            {
                throw new OperationCanceledException(ex.Message, ex, cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            var tree = _builder.Build(cancellationToken);
            if (_unreadable > 0 && tree.Folders.Length == 1 && tree.Files.Length == 0)
            {
                throw new ScanFailedException($"The folder {root} cannot be read. You may not have access to it.");
            }
            return new ScanOutcome(tree, _unreadable);
        }

        private void Enqueue(PendingFolder folder)
        {
            Interlocked.Increment(ref _unfinished);
            _pending.Add(folder);
        }

        private void Work()
        {
            FileSystemTreeBuilder.Buffer? buffer = null;
            var wait = new SpinWait();
            while (Volatile.Read(ref _unfinished) > 0 && !cancellationToken.IsCancellationRequested)
            {
                if (!_pending.TryTake(out var folder))
                {
                    wait.SpinOnce();
                    continue;
                }
                wait.Reset();
                try
                {
                    Read(folder, buffer ??= _builder.CreateBuffer());
                }
                finally
                {
                    Interlocked.Decrement(ref _unfinished);
                }
            }
        }

        private void Read(PendingFolder folder, FileSystemTreeBuilder.Buffer buffer)
        {
            try
            {
                using var reader = new FolderReader(this, folder, buffer);
                reader.ReadAll();
                progress.Add(reader.Files, reader.Folders, reader.Bytes);
                if (reader.Error is { } error) SetUnread(folder, IsAccessDenied(error), buffer);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SetUnread(folder, ex is UnauthorizedAccessException, buffer);
            }
        }

        private void SetUnread(PendingFolder folder, bool accessDenied, FileSystemTreeBuilder.Buffer buffer)
        {
            Interlocked.Increment(ref _unreadable);
            buffer.SetContent(folder.Id, accessDenied ? FolderContent.NoAccess : FolderContent.Unreadable);
        }

        /// <summary>Whether an error of the operating system means that the user lacks the rights.</summary>
        private static bool IsAccessDenied(int error)
        {
            const int windowsAccessDenied = 5, unixNotPermitted = 1, unixAccessDenied = 13;
            return OperatingSystem.IsWindows() ? error == windowsAccessDenied : error is unixNotPermitted or unixAccessDenied;
        }

        private void AddFolder(ReadOnlySpan<char> name, long lastWriteTicks, long sizeOnDrive, bool isReparsePoint, PendingFolder parent,
            FileSystemTreeBuilder.Buffer buffer)
        {
            var id = Interlocked.Increment(ref _lastId);
            buffer.AddFolder(id, parent.Id, buffer.StoreName(name), lastWriteTicks, sizeOnDrive);

            var path = Path.Join(parent.Path, name);
            if (isReparsePoint && boundary.IsLink(path)) buffer.SetContent(id, FolderContent.Link);
            else if (_foreignFolders.Contains(path)) buffer.SetContent(id, FolderContent.OtherDrive);
            else Enqueue(new PendingFolder(id, path));
        }

        /// <summary>
        /// Goes through the entries of one folder. They are handled as they come, in the buffer of the operating
        /// system, without an object or string for each.
        /// </summary>
        private sealed class FolderReader(Run run, PendingFolder folder, FileSystemTreeBuilder.Buffer buffer)
            : FileSystemEnumerator<bool>(folder.Path, Options)
        {
            private static readonly EnumerationOptions Options = new()
            {
                AttributesToSkip = 0, // Hidden and system files count as well
                BufferSize = 64 * 1024,
                IgnoreInaccessible = false,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
            };

            // 255 characters of up to 3 bytes each, and some to spare
            private const int MaxNameBytes = 1024;

            // The path of the folder as UTF-8 with a separator at its end, and room for a name after it
            private byte[]? _path;
            private int _pathLength;

            public int Files { get; private set; }
            public int Folders { get; private set; }
            public long Bytes { get; private set; }

            /// <summary>The error of the operating system, if there was one.</summary>
            public int? Error { get; private set; }

            public void ReadAll()
            {
                while (MoveNext())
                {
                    // Nothing is returned: ShouldIncludeEntry does the work
                }
            }

            protected override bool ShouldIncludeEntry(ref FileSystemEntry entry)
            {
                if (LibC.HasStatus && OperatingSystem.IsLinux() && TryGetStatus(entry.FileName, out var status)) Add(entry.FileName, status);
                else Add(ref entry);
                return false;
            }

            /// <summary>Adds an entry with what Linux says about it in one call.</summary>
            private void Add(ReadOnlySpan<char> name, in LinuxFileStatus status)
            {
                if (status.Kind == LinuxFileKind.Folder)
                {
                    Folders++;
                    Bytes += status.SizeOnDrive;
                    run.AddFolder(name, status.LastWriteTicks, status.SizeOnDrive, isReparsePoint: false, folder, buffer);
                    return;
                }

                // A link is only a small file, wherever it leads; devices and pipes have no contents on the drive
                var isFile = status.Kind == LinuxFileKind.File;
                var sizeOnDrive = isFile ? status.SizeOnDrive : 0;
                var identity = isFile && status.Links > 1 ? new UInt128(status.Device, status.Inode) : default;
                Files++;
                Bytes += sizeOnDrive;
                buffer.AddFile(folder.Id, buffer.StoreName(name), isFile ? status.Size : 0, sizeOnDrive, status.LastWriteTicks, identity);
            }

            /// <summary>Adds an entry with what .NET says about it: all that Windows tells without opening the file.</summary>
            private void Add(ref FileSystemEntry entry)
            {
                var attributes = entry.Attributes;
                var isLink = (attributes & FileAttributes.ReparsePoint) != 0;

                // Outside Windows a link to a folder is reported as a folder too, but it is only a small file
                if (entry.IsDirectory && (OperatingSystem.IsWindows() || !isLink))
                {
                    Folders++;
                    run.AddFolder(entry.FileName, entry.LastWriteTimeUtc.UtcTicks, sizeOnDrive: 0, isLink, folder, buffer);
                    return;
                }

                var takesNoSpace = CloudFiles.IsOnlineOnly(attributes) || (isLink && !OperatingSystem.IsWindows());
                var size = takesNoSpace ? 0 : Math.Max(0, entry.Length);
                Files++;
                Bytes += size;
                buffer.AddFile(folder.Id, buffer.StoreName(entry.FileName), size, entry.LastWriteTimeUtc.UtcTicks);
            }

            [System.Runtime.Versioning.SupportedOSPlatform("linux")]
            private bool TryGetStatus(ReadOnlySpan<char> name, out LinuxFileStatus status)
            {
                if (_path is null)
                {
                    var parent = folder.Path.AsSpan();
                    _path = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(parent.Length) + 1 + MaxNameBytes + 1);
                    _pathLength = Encoding.UTF8.GetBytes(parent, _path);
                    if (!Path.EndsInDirectorySeparator(parent)) _path[_pathLength++] = (byte)'/';
                }
                if (name.Length > MaxNameBytes / 3)
                {
                    status = default;
                    return false; // Longer than any file system allows
                }
                var length = _pathLength + Encoding.UTF8.GetBytes(name, _path.AsSpan(_pathLength));
                _path[length] = 0;
                return LibC.TryGetStatus(_path.AsSpan(0, length + 1), out status);
            }

            protected override void Dispose(bool disposing)
            {
                if (Interlocked.Exchange(ref _path, null) is { } path) ArrayPool<byte>.Shared.Return(path);
                base.Dispose(disposing);
            }

            protected override bool TransformEntry(ref FileSystemEntry entry) => false;

            protected override bool ContinueOnError(int error)
            {
                Error ??= error;
                return true;
            }
        }
    }
}
