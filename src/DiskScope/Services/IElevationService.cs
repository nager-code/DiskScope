namespace DiskScope.Services;

public interface IElevationService
{
    /// <summary>Whether a scan of the path would be faster with administrator rights, which the app does not have.</summary>
    bool WouldSpeedUp(string path);

    /// <summary>Starts the app again as administrator, to scan the path. Windows asks the user first.</summary>
    /// <returns>False when the user said no.</returns>
    bool RestartAsAdministrator(string path);
}
