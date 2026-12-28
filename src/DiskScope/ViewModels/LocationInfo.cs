using DiskScope.Core.Platform;

namespace DiskScope.ViewModels;

/// <summary>Something that can be scanned: a drive, or a folder the user added.</summary>
/// <param name="Drive">The drive; null for a folder.</param>
public sealed record LocationInfo(string Path, DriveSummary? Drive = null);
