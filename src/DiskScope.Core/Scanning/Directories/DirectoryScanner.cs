using System.Collections.Concurrent;
using System.IO.Enumeration;
using DiskScope.Core.Model;

namespace DiskScope.Core.Scanning.Directories;

/// <summary>
/// Reads folder by folder, many at the same time. Works for every path and needs no special rights.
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
        private readonly FileSystemTreeBuilder _builder = new(root, RootId);
        private readonly IReadOnlySet<string> _foreignFolders = boundary.GetForeignFolders(root);

        // Each thread takes the folders it found last first, and steals from the others when it has none left
        private readonly ConcurrentBag<PendingFolder> _pending = [];

        // Folders found but not read to the end yet: at 0 the scan is done
        private int _unfinished;
        private int _lastId = RootId;
        private int _unreadable;

        public ScanOutcome Execute()
        {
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

        private void AddFolder(ref FileSystemEntry entry, PendingFolder parent, FileSystemTreeBuilder.Buffer buffer)
        {
            var id = Interlocked.Increment(ref _lastId);
            buffer.AddFolder(id, parent.Id, buffer.StoreName(entry.FileName), entry.LastWriteTimeUtc.UtcTicks);

            var path = Path.Join(parent.Path, entry.FileName);
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && boundary.IsLink(path)) buffer.SetContent(id, FolderContent.Link);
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
                var attributes = entry.Attributes;
                var isLink = (attributes & FileAttributes.ReparsePoint) != 0;

                // On Linux a link to a folder is reported as a folder too, but it is only a small file
                if (entry.IsDirectory && (OperatingSystem.IsWindows() || !isLink))
                {
                    Folders++;
                    run.AddFolder(ref entry, folder, buffer);
                    return false;
                }

                var takesNoSpace = CloudFiles.IsOnlineOnly(attributes) || (isLink && !OperatingSystem.IsWindows());
                var size = takesNoSpace ? 0 : Math.Max(0, entry.Length);
                Files++;
                Bytes += size;
                buffer.AddFile(folder.Id, buffer.StoreName(entry.FileName), size, entry.LastWriteTimeUtc.UtcTicks);
                return false;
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
