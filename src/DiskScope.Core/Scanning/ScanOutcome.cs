using DiskScope.Core.Model;

namespace DiskScope.Core.Scanning;

/// <summary>What a scanner found, and how many folders or file records it could not read.</summary>
public sealed record ScanOutcome(FileSystemTree Tree, int Unreadable);
