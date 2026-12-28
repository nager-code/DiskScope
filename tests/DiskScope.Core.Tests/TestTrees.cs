using DiskScope.Core.Model;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Directories;

namespace DiskScope.Core.Tests;

internal static class TestTrees
{
    /// <summary>Scans a folder of the test folder by folder.</summary>
    public static FileSystemTree Scan(string path) =>
        new DirectoryScanner(new ScanBoundary()).Scan(path, new ScanProgress(), TestContext.Current.CancellationToken).Tree;

    /// <summary>A tree from paths such as "Documents/note.txt" and their sizes.</summary>
    public static FileSystemTree Create(params (string Path, long Size)[] files)
    {
        var builder = new FileSystemTreeBuilder(Path.DirectorySeparatorChar.ToString(), 0);
        var buffer = builder.CreateBuffer();
        var ids = new Dictionary<string, int> { [""] = 0 };
        foreach (var (path, size) in files)
        {
            var parts = path.Split('/');
            var folder = "";
            foreach (var part in parts[..^1])
            {
                var parent = ids[folder];
                folder += "/" + part;
                if (ids.TryAdd(folder, ids.Count)) buffer.AddFolder(ids[folder], parent, buffer.StoreName(part), 0);
            }
            buffer.AddFile(ids[folder], buffer.StoreName(parts[^1]), size, 0);
        }
        return builder.Build(CancellationToken.None);
    }

    /// <summary>The index of the folder with a path such as "Documents/Projects"; "" is the root.</summary>
    public static int Folder(this FileSystemTree tree, string relativePath)
    {
        var folder = FileSystemTree.Root;
        foreach (var name in relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var entry = tree.Folders[folder];
            folder = Enumerable.Range(entry.FirstFolder, entry.FolderCount).Single(f => tree.GetFolderName(f) == name);
        }
        return folder;
    }

    /// <summary>The file with a path such as "Documents/note.txt".</summary>
    public static FileEntry File(this FileSystemTree tree, string relativePath)
    {
        var slash = relativePath.LastIndexOf('/');
        var entry = tree.Folders[tree.Folder(slash < 0 ? "" : relativePath[..slash])];
        return tree.Files[Enumerable.Range(entry.FirstFile, entry.FileCount).Single(f => tree.GetFileName(f) == relativePath[(slash + 1)..])];
    }

    /// <summary>The size of the contents of all files in a folder and below it, whatever they take on the drive.</summary>
    public static long ContentSize(this FileSystemTree tree, int folder = FileSystemTree.Root)
    {
        var entry = tree.Folders[folder];
        long size = 0;
        for (var i = entry.FirstFile; i < entry.FirstFile + entry.FileCount; i++) size += tree.Files[i].Size;
        for (var i = entry.FirstFolder; i < entry.FirstFolder + entry.FolderCount; i++) size += tree.ContentSize(i);
        return size;
    }

    /// <summary>
    /// Everything that every way to scan knows about the folders and files below a folder, one line each, to compare
    /// two scans. The space on the drive is not part of it: only some scans know it.
    /// </summary>
    public static List<string> Describe(this FileSystemTree tree, int root = FileSystemTree.Root)
    {
        var lines = new List<string>();
        var prefix = tree.GetFolderPath(root).Length;
        Add(root);
        lines.Sort(StringComparer.Ordinal);
        return lines;

        void Add(int index)
        {
            var folder = tree.Folders[index];
            lines.Add($"{tree.GetFolderPath(index)[prefix..]}: {folder.TotalFiles} files, {folder.TotalFolders} folders, {tree.ContentSize(index)} bytes, {folder.Content}");
            for (var i = folder.FirstFile; i < folder.FirstFile + folder.FileCount; i++)
            {
                lines.Add($"{tree.GetFilePath(i)[prefix..]} {tree.Files[i].Size} {tree.Files[i].LastWriteTicks}");
            }
            for (var i = folder.FirstFolder; i < folder.FirstFolder + folder.FolderCount; i++) Add(i);
        }
    }
}
