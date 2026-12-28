using System.Globalization;

namespace DiskScope.Core;

public static class SizeText
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB", "EB"];

    /// <summary>A size such as "245.3 MB" (1 MB = 1024 × 1024 bytes).</summary>
    public static string Format(long bytes)
    {
        if (bytes < 1024) return bytes == 1 ? "1 byte" : string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes");
        var value = bytes / 1024.0;
        var unit = 0;
        // 1,023.95 MB would be shown as "1,024.0 MB"
        while (value >= 1023.95 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return string.Create(CultureInfo.InvariantCulture, $"{value:0.0} {Units[unit]}");
    }
}
