using System.ComponentModel;
using System.Diagnostics;
using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Services;

/// <param name="shutdown">Closes this app once the new one runs.</param>
public sealed class ElevationService(Action shutdown) : IElevationService
{
    public bool WouldSpeedUp(string path) => !Environment.IsPrivilegedProcess && WindowsNtfsVolumes.IsNtfsDrive(path);

    public bool RestartAsAdministrator(string path)
    {
        if (Environment.ProcessPath is not { } program) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(program) { UseShellExecute = true, Verb = "runas", ArgumentList = { path } });
        }
        catch (Win32Exception)
        {
            return false; // Declined
        }
        shutdown();
        return true;
    }
}
