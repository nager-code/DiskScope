using DiskScope.Core.Model;

namespace DiskScope.Core.Scanning;

/// <summary>A finished scan.</summary>
/// <param name="Unreadable">The number of folders (or file records) that could not be read.</param>
/// <param name="FasterWayFailed">
/// Why a faster way to scan was tried without success, in words for the user; null when the first way worked.
/// </param>
public sealed record ScanResult(FileSystemTree Tree, ScanMethod Method, int Unreadable, TimeSpan Duration, string? FasterWayFailed = null);
