using System.Globalization;
using System.Runtime.Intrinsics.X86;
using System.Text;

namespace DiskScope.Core.Platform;

/// <summary>Asks Windows or Linux what kind of drive a path is on.</summary>
public sealed class SystemDriveTraits : IDriveTraits
{
    public bool HasSeekPenalty(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return HasSeekPenaltyOnWindows(path);
            if (OperatingSystem.IsLinux()) return HasSeekPenaltyOnLinux(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Not known: treated like a drive without
        }
        return false;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool HasSeekPenaltyOnWindows(string path)
    {
        // Only drives with a letter can be asked; a network share has no head to move anyway
        return Path.GetPathRoot(Path.GetFullPath(path)) is [var letter, ':', ..] && char.IsAsciiLetter(letter)
               && Kernel32.HasSeekPenalty($@"\\.\{letter}:") == true;
    }

    /// <summary>
    /// Linux says so for the disk that a file system lies on. File systems in a container or on the network have no
    /// such disk and count as not known. So does every disk of a virtual machine: those say that they turn, whatever
    /// they are made of.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    private static bool HasSeekPenaltyOnLinux(string path)
    {
        if (IsVirtualMachine.Value) return false;
        if (!LibC.HasStatus || !LibC.TryGetStatus(Encoding.UTF8.GetBytes(Path.GetFullPath(path) + '\0'), out var status)) return false;
        var number = string.Create(CultureInfo.InvariantCulture, $"{status.Device >> 32}:{status.Device & uint.MaxValue}");
        if (Directory.ResolveLinkTarget($"/sys/dev/block/{number}", returnFinalTarget: true) is not { } device) return false;

        // A partition has no settings of its own: they belong to the disk it is on, one folder up
        foreach (var folder in new[] { device.FullName, Path.GetDirectoryName(device.FullName) })
        {
            if (folder is not null && File.Exists(Path.Combine(folder, "queue", "rotational")))
            {
                return File.ReadAllText(Path.Combine(folder, "queue", "rotational")).Trim() == "1";
            }
        }
        return false;
    }

    private static readonly string[] VirtualMachineVendors = ["QEMU", "KVM", "VMware", "Microsoft", "Xen", "innotek", "Parallels", "Amazon EC2", "Google"];

    private static readonly Lazy<bool> IsVirtualMachine = new(() =>
    {
        // Bit 31 of the features is reserved for this: a processor never sets it, a hypervisor does for its guests
        if (X86Base.IsSupported && (X86Base.CpuId(1, 0).Ecx & (1 << 31)) != 0) return true;
        try
        {
            const string vendorFile = "/sys/class/dmi/id/sys_vendor";
            return File.Exists(vendorFile) && File.ReadAllText(vendorFile) is var vendor && VirtualMachineVendors.Any(v => vendor.Contains(v, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    });
}
