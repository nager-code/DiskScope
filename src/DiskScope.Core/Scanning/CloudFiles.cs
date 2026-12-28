namespace DiskScope.Core.Scanning;

/// <summary>
/// Files that are only in the cloud (OneDrive and others). They take no space on the drive, and reading one would
/// download it.
/// </summary>
public static class CloudFiles
{
    private const FileAttributes RecallOnOpen = (FileAttributes)0x0004_0000;
    private const FileAttributes RecallOnDataAccess = (FileAttributes)0x0040_0000;

    public static bool IsOnlineOnly(FileAttributes attributes) =>
        (attributes & (FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
}
