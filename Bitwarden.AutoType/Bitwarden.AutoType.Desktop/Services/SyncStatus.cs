using System;
using Bitwarden.Core.API;

namespace Bitwarden.AutoType.Desktop.Services;

public enum SyncState
{
    /// <summary>Settings or authorization are missing, so there is nothing to try.</summary>
    NotConfigured,

    /// <summary>No attempt has finished yet.</summary>
    Connecting,

    Connected,

    /// <summary>The last attempt failed for a reason that may pass. The next one is at <see cref="SyncStatus.NextAttempt"/>.</summary>
    Retrying,

    /// <summary>The last attempt failed for a lasting reason. Nothing is tried until the user acts or the settings change.</summary>
    Stopped,
}

/// <summary>Where the connection to the server stands, and why, for any view that wants to show it.</summary>
/// <param name="State">The state.</param>
/// <param name="Reason">Why the last attempt failed. Null when it did not, or when the fault was not about a request.</param>
/// <param name="Message">The reason as one plain sentence. Null when nothing is wrong.</param>
/// <param name="NextAttempt">When the app tries again by itself. Null when it does not.</param>
/// <param name="LastSuccess">When the server last answered as it should.</param>
/// <param name="ConsecutiveFailures">Failed attempts since then.</param>
/// <param name="Question">What the user has to decide before anything is sent.</param>
public sealed record SyncStatus(
    SyncState State,
    BitwardenFailureKind? Reason = null,
    string? Message = null,
    DateTimeOffset? NextAttempt = null,
    DateTimeOffset? LastSuccess = null,
    int ConsecutiveFailures = 0,
    ServerQuestion? Question = null)
{
    /// <summary>
    /// True when the user should see <see cref="Message"/>. The first two passing faults stay quiet, because a PC that
    /// just woke up often has no network for some seconds. A question does not wait.
    /// </summary>
    public bool NeedsAttention => State == SyncState.Stopped || Question is not null
        || (State == SyncState.Retrying && ConsecutiveFailures >= 3);
}