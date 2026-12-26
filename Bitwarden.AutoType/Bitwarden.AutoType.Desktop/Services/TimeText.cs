using System;
using System.Globalization;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Points in time as people say them. The time of day follows the settings of Windows.</summary>
public static class TimeText
{
    /// <summary>"today, 9:42", "yesterday, 9:42", "Tuesday, 9:14" or "3 December, 9:14".</summary>
    public static string Say(DateTimeOffset time, DateTimeOffset now) => Join(time, now, "");

    /// <summary>The same with "on" before the name of a day.</summary>
    public static string SayWithOn(DateTimeOffset time, DateTimeOffset now) => Join(time, now, "on ");

    private static string Join(DateTimeOffset time, DateTimeOffset now, string on)
    {
        var (local, today) = (time.LocalDateTime, now.LocalDateTime.Date);
        var day = (today - local.Date).Days switch
        {
            0 => "today",
            1 => "yesterday",
            > 1 and < 7 => on + local.ToString("dddd", CultureInfo.InvariantCulture),
            _ => on + local.ToString(local.Year == today.Year ? "d MMMM" : "d MMMM yyyy", CultureInfo.InvariantCulture),
        };
        return $"{day}, {local.ToString("t", CultureInfo.CurrentCulture)}";
    }
}