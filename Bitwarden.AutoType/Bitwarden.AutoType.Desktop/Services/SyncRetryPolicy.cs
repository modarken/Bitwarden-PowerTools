using System;

namespace Bitwarden.AutoType.Desktop.Services;

public static class SyncRetryPolicy
{
    /// <summary>The pause between two successful syncs.</summary>
    public static readonly TimeSpan SyncInterval = TimeSpan.FromMinutes(15);

    private static readonly TimeSpan FirstDelay = TimeSpan.FromSeconds(5);

    /// <summary>Longer than any server should ask for, so that a wrong Retry-After cannot stop the app for days.</summary>
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromHours(6);

    /// <summary>
    /// The pause after a passing fault: 5 seconds, doubled each time, up to the normal sync interval.
    /// A longer wait that the server asked for wins.
    /// </summary>
    public static TimeSpan GetDelay(int consecutiveFailures, TimeSpan? retryAfter = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(consecutiveFailures, 1);

        var doublings = Math.Min(consecutiveFailures - 1, 20);
        var delay = Min(FirstDelay * Math.Pow(2, doublings), SyncInterval);
        var requested = Min(retryAfter ?? TimeSpan.Zero, MaxRetryAfter);
        return requested > delay ? requested : delay;
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}