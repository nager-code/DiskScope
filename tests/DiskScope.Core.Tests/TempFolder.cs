namespace DiskScope.Core.Tests;

/// <summary>A folder for one test that is deleted afterwards.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder(string? parent = null)
    {
        Root = System.IO.Path.Combine(parent ?? System.IO.Path.GetTempPath(), "diskscope-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Path(string relative) => System.IO.Path.Combine(Root, relative.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public string AddFile(string relative, int size) => AddFile(relative, new byte[size]);

    public string AddFile(string relative, byte[] contents)
    {
        var path = Path(relative);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, contents);
        return path;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
