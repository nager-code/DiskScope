namespace DiskScope.Core.Model;

/// <summary>
/// The result of a scan: all folders and files below a root, read-only.
/// Folders are ordered level by level, so a folder always comes after the one it is in (the root is folder 0), and the
/// folders and files directly in a folder each lie next to each other.
/// </summary>
public sealed class FileSystemTree
{
    public const int Root = 0;

    private readonly NameStore _names;
    private readonly FolderEntry[] _folders;
    private readonly FileEntry[] _files;

    internal FileSystemTree(string rootPath, NameStore names, FolderEntry[] folders, FileEntry[] files, bool knowsSizeOnDrive)
    {
        RootPath = rootPath;
        KnowsSizeOnDrive = knowsSizeOnDrive;
        _names = names;
        _folders = folders;
        _files = files;
    }

    public string RootPath { get; }

    /// <summary>
    /// Whether the scan could tell the space that files take on the drive, and which names belong to the same file.
    /// If not, the sizes of the folders are the sizes of the contents, and a file counts once for each of its names.
    /// </summary>
    public bool KnowsSizeOnDrive { get; }

    public ReadOnlySpan<FolderEntry> Folders => _folders;

    public ReadOnlySpan<FileEntry> Files => _files;

    /// <summary>The name of a file without its path, without creating a string.</summary>
    public ReadOnlySpan<char> GetFileNameSpan(int file) => _names.Get(_files[file].Name);

    public string GetFileName(int file) => GetFileNameSpan(file).ToString();

    /// <summary>The name of a folder without its path, without creating a string; for the root, its path.</summary>
    public ReadOnlySpan<char> GetFolderNameSpan(int folder) =>
        folder == Root ? RootPath : _names.Get(_folders[folder].Name);

    public string GetFolderName(int folder) => GetFolderNameSpan(folder).ToString();

    public string GetFilePath(int file) => Join(_files[file].Folder, GetFileNameSpan(file));

    public string GetFolderPath(int folder) =>
        folder == Root ? RootPath : Join(_folders[folder].Parent, GetFolderNameSpan(folder));

    /// <summary>The full path of something called <paramref name="name"/> in a folder.</summary>
    private string Join(int folder, ReadOnlySpan<char> name)
    {
        var separator = Path.DirectorySeparatorChar;
        // The root of a drive already ends with a separator (C:\ or /)
        var rootLength = Path.EndsInDirectorySeparator(RootPath) ? RootPath.Length - 1 : RootPath.Length;

        var length = rootLength + 1 + name.Length;
        for (var f = folder; f != Root; f = _folders[f].Parent) length += _folders[f].Name.Length + 1;

        return string.Create(length, new PathParts(this, folder, name, rootLength), (target, parts) =>
        {
            // Written from the end: a folder only knows the one above it
            var end = target.Length - parts.Name.Length;
            parts.Name.CopyTo(target[end..]);
            for (var f = parts.Folder; f != Root; f = parts.Tree._folders[f].Parent)
            {
                target[--end] = separator;
                var part = parts.Tree._names.Get(parts.Tree._folders[f].Name);
                end -= part.Length;
                part.CopyTo(target[end..]);
            }
            target[--end] = separator;
            parts.Tree.RootPath.AsSpan(0, parts.RootLength).CopyTo(target);
        });
    }

    private readonly ref struct PathParts(FileSystemTree tree, int folder, ReadOnlySpan<char> name, int rootLength)
    {
        public FileSystemTree Tree { get; } = tree;
        public int Folder { get; } = folder;
        public ReadOnlySpan<char> Name { get; } = name;
        public int RootLength { get; } = rootLength;
    }
}
