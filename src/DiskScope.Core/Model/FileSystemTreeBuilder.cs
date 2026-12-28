using System.Runtime.InteropServices;

namespace DiskScope.Core.Model;

/// <summary>
/// Collects what a scanner finds and puts it in order as a <see cref="FileSystemTree"/>.
/// A scanner identifies folders by numbers of its own choice and reports them in any order, from any number of
/// threads (one <see cref="Buffer"/> each). What is not connected to the root is left out.
/// The order of the tree only depends on the order within each buffer, and on the order of the buffers.
/// </summary>
public sealed class FileSystemTreeBuilder(string rootPath, int rootId)
{
    private readonly NameStore _names = new();
    private readonly Lock _lock = new();
    private readonly List<Buffer> _buffers = [];

    /// <summary>Whether the scanner gives the space that files take on the drive, see <see cref="FileSystemTree.KnowsSizeOnDrive"/>.</summary>
    public bool KnowsSizeOnDrive { get; set; }

    /// <summary>The space the root folder itself takes on the drive, for its list of entries; 0 when it is not known.</summary>
    public long RootSizeOnDrive { get; set; }

    /// <summary>A buffer for one thread.</summary>
    public Buffer CreateBuffer()
    {
        var buffer = new Buffer(_names.CreateWriter());
        lock (_lock) _buffers.Add(buffer);
        return buffer;
    }

    /// <summary>Call this when all threads are done.</summary>
    public FileSystemTree Build(CancellationToken cancellationToken = default)
    {
        var (folders, indexOfId) = OrderFolders(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var files = OrderFiles(folders, indexOfId);
        SetContents(folders, indexOfId);
        cancellationToken.ThrowIfCancellationRequested();
        AddTotals(folders, files);
        return new FileSystemTree(rootPath, _names, folders, files, KnowsSizeOnDrive);
    }

    /// <summary>Orders the folders level by level from the root. Folders that cannot be reached are dropped.</summary>
    private (FolderEntry[] Folders, int[] IndexOfId) OrderFolders(CancellationToken cancellationToken)
    {
        var found = Concat(_buffers.Select(b => b.Folders));
        var maxId = rootId;
        foreach (ref readonly var folder in found.AsSpan()) maxId = Math.Max(maxId, folder.Id);

        // The folders by the folder they are in: those of folder p are byParent[start[p]..start[p + 1]].
        // An ID counts only once, so that a damaged source cannot lead in circles.
        var seen = new bool[maxId + 1];
        seen[rootId] = true;
        var start = new int[maxId + 2];
        foreach (ref var folder in found.AsSpan())
        {
            if (seen[folder.Id] || (uint)folder.ParentId > (uint)maxId)
            {
                folder.ParentId = -1;
                continue;
            }
            seen[folder.Id] = true;
            start[folder.ParentId + 1]++;
        }
        for (var i = 1; i < start.Length; i++) start[i] += start[i - 1];
        var byParent = new int[start[^1]];
        var next = start.AsSpan(0, maxId + 1).ToArray();
        for (var i = 0; i < found.Length; i++)
        {
            if (found[i].ParentId >= 0) byParent[next[found[i].ParentId]++] = i;
        }
        cancellationToken.ThrowIfCancellationRequested();

        var indexOfId = new int[maxId + 1];
        Array.Fill(indexOfId, -1);
        indexOfId[rootId] = FileSystemTree.Root;

        var ids = new int[byParent.Length + 1];
        var folders = new FolderEntry[byParent.Length + 1];
        ids[0] = rootId;
        folders[0] = new FolderEntry { Parent = -1, TotalSize = RootSizeOnDrive };
        var count = 1;
        for (var i = 0; i < count; i++)
        {
            var id = ids[i];
            folders[i].FirstFolder = count;
            folders[i].FolderCount = start[id + 1] - start[id];
            for (var c = start[id]; c < start[id + 1]; c++)
            {
                ref readonly var folder = ref found[byParent[c]];
                ids[count] = folder.Id;
                indexOfId[folder.Id] = count;
                folders[count++] = new FolderEntry { Name = folder.Name, Parent = i, LastWriteTicks = folder.LastWriteTicks, TotalSize = folder.SizeOnDrive };
            }
        }
        if (count < folders.Length) Array.Resize(ref folders, count);
        return (folders, indexOfId);
    }

    /// <summary>Puts the files of a folder next to each other, in the order of the folders.</summary>
    private FileEntry[] OrderFiles(FolderEntry[] folders, int[] indexOfId)
    {
        var total = 0;
        foreach (var buffer in _buffers)
        {
            foreach (ref readonly var file in CollectionsMarshal.AsSpan(buffer.Files))
            {
                var folder = IndexOf(indexOfId, file.Folder);
                if (folder < 0) continue;
                folders[folder].FileCount++;
                total++;
            }
        }

        var next = new int[folders.Length];
        var position = 0;
        for (var i = 0; i < folders.Length; i++)
        {
            next[i] = folders[i].FirstFile = position;
            position += folders[i].FileCount;
        }

        var files = GC.AllocateUninitializedArray<FileEntry>(total);
        var identities = new List<UInt128>();
        var named = new List<int>();
        foreach (var buffer in _buffers)
        {
            var found = CollectionsMarshal.AsSpan(buffer.Files);
            var names = CollectionsMarshal.AsSpan(buffer.Names);
            var name = 0;
            for (var i = 0; i < found.Length; i++)
            {
                ref readonly var file = ref found[i];
                var isName = name < names.Length && names[name].File == i;
                var folder = IndexOf(indexOfId, file.Folder);
                if (folder >= 0)
                {
                    var index = next[folder]++;
                    files[index] = new FileEntry(file.Name, folder, file.Size, file.SizeOnDrive, file.LastWriteTicks);
                    if (isName)
                    {
                        identities.Add(names[name].Identity);
                        named.Add(index);
                    }
                }
                if (isName) name++;
            }
        }
        CountSpaceOnce([.. identities], [.. named], files);
        return files;
    }

    /// <summary>
    /// Leaves the space of a file with several names to the name that comes first in the tree: the one closest to the
    /// root. The same name gets it in every scan, as long as nothing has changed.
    /// </summary>
    private static void CountSpaceOnce(UInt128[] identities, int[] indexes, FileEntry[] files)
    {
        Array.Sort(identities, indexes);
        for (int start = 0, end; start < identities.Length; start = end)
        {
            var first = indexes[start];
            for (end = start + 1; end < identities.Length && identities[end] == identities[start]; end++) first = Math.Min(first, indexes[end]);
            for (var i = start; i < end; i++)
            {
                if (indexes[i] != first) files[indexes[i]] = files[indexes[i]].WithoutSpace();
            }
        }
    }

    private void SetContents(FolderEntry[] folders, int[] indexOfId)
    {
        foreach (var (id, content) in _buffers.SelectMany(b => b.Contents))
        {
            var folder = IndexOf(indexOfId, id);
            if (folder < 0) continue;
            folders[folder].Content = content;
            folders[folder].TotalUnread = content is FolderContent.NoAccess or FolderContent.Unreadable ? 1 : 0;
        }
    }

    private static int IndexOf(int[] indexOfId, int id) => (uint)id < (uint)indexOfId.Length ? indexOfId[id] : -1;

    private static void AddTotals(FolderEntry[] folders, FileEntry[] files)
    {
        foreach (ref readonly var file in files.AsSpan()) folders[file.Folder].TotalSize += file.SizeOnDrive;

        // From the last folder to the first: a folder is complete before it is added to the one it is in
        for (var i = folders.Length - 1; i >= 0; i--)
        {
            ref var folder = ref folders[i];
            folder.TotalFiles += folder.FileCount;
            folder.TotalFolders += folder.FolderCount;
            if (folder.Parent < 0) continue;
            ref var parent = ref folders[folder.Parent];
            parent.TotalFiles += folder.TotalFiles;
            parent.TotalFolders += folder.TotalFolders;
            parent.TotalSize += folder.TotalSize;
            parent.TotalUnread += folder.TotalUnread;
        }
    }

    private static T[] Concat<T>(IEnumerable<List<T>> lists)
    {
        var all = lists.ToList();
        var result = new T[all.Sum(l => l.Count)];
        var position = 0;
        foreach (var list in all)
        {
            list.CopyTo(result, position);
            position += list.Count;
        }
        return result;
    }

    /// <summary>What one thread has found.</summary>
    public sealed class Buffer
    {
        private readonly NameStore.Writer _names;

        internal Buffer(NameStore.Writer names) => _names = names;

        internal List<FoundFolder> Folders { get; } = [];

        /// <summary>Here <see cref="FileEntry.Folder"/> is still the ID the scanner gave.</summary>
        internal List<FileEntry> Files { get; } = [];

        /// <summary>The files of <see cref="Files"/> that are one of several names of a file, in the order of their indexes.</summary>
        internal List<(int File, UInt128 Identity)> Names { get; } = [];

        internal List<(int Folder, FolderContent Content)> Contents { get; } = [];

        public NameRef StoreName(ReadOnlySpan<char> name) => _names.Write(name);

        /// <param name="sizeOnDrive">The space the folder itself takes on the drive, for its list of entries; 0 when it is not known.</param>
        public void AddFolder(int id, int parentId, NameRef name, long lastWriteTicks, long sizeOnDrive = 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(id);
            Folders.Add(new FoundFolder { Id = id, ParentId = parentId, Name = name, LastWriteTicks = lastWriteTicks, SizeOnDrive = sizeOnDrive });
        }

        /// <summary>Adds a file of which only the size of its contents is known.</summary>
        public void AddFile(int folderId, NameRef name, long size, long lastWriteTicks) =>
            Files.Add(new FileEntry(name, folderId, size, size, lastWriteTicks));

        /// <param name="sizeOnDrive">The space the file takes on the drive.</param>
        /// <param name="identity">
        /// For a file with several names (hard links): a number that all of its names share and no other file has.
        /// Its space then counts for one of the names only. 0 for a file with one name.
        /// </param>
        public void AddFile(int folderId, NameRef name, long size, long sizeOnDrive, long lastWriteTicks, UInt128 identity = default)
        {
            if (identity != default) Names.Add((Files.Count, identity));
            Files.Add(new FileEntry(name, folderId, size, sizeOnDrive, lastWriteTicks));
        }

        /// <summary>Says why a folder was not read. Without this, its contents count as known.</summary>
        public void SetContent(int folderId, FolderContent content) => Contents.Add((folderId, content));
    }

    internal struct FoundFolder
    {
        public int Id;
        public int ParentId;
        public NameRef Name;
        public long LastWriteTicks;
        public long SizeOnDrive;
    }
}
