using System.Globalization;

namespace DiskScope.ViewModels;

/// <summary>How numbers and times are written in the window.</summary>
internal static class Texts
{
    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Such as "1 file" or "1,204 files".</summary>
    public static string Count(long value, string singular, string plural) => $"{Number(value)} {(value == 1 ? singular : plural)}";

    public static string Files(long value) => Count(value, "file", "files");

    public static string Folders(long value) => Count(value, "folder", "folders");

    /// <summary>A time of the file system (UTC ticks) as local time; empty when it is not known.</summary>
    public static string Time(long utcTicks) => utcTicks <= 0
        ? string.Empty
        : new DateTime(utcTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public static string Duration(TimeSpan duration) => duration switch
    {
        { TotalSeconds: < 1 } => $"{Math.Max(1, (int)duration.TotalMilliseconds)} ms",
        { TotalSeconds: < 10 } => duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s",
        { TotalMinutes: < 1 } => duration.TotalSeconds.ToString("0", CultureInfo.InvariantCulture) + " s",
        _ => string.Create(CultureInfo.InvariantCulture, $"{(int)duration.TotalMinutes} min {duration.Seconds} s"),
    };
}
