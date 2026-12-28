namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>The volume is not NTFS as it should be.</summary>
public sealed class NtfsFormatException(string message) : Exception(message);
