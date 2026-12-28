using DiskScope.Core.Model;

namespace DiskScope.Core.Scanning;

/// <summary>A finished scan.</summary>
/// <param name="Unreadable">The number of folders (or file records) that could not be read.</param>
public sealed record ScanResult(FileSystemTree Tree, ScanMethod Method, int Unreadable, TimeSpan Duration);
