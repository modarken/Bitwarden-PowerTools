using System;
using System.Linq;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>The one state that the window and the icon at the clock show. Belongs to the thread of the windows.</summary>
public sealed class AppState
{
    private readonly TimeProvider _clock;

    public AppState(TimeProvider clock, AppSituation? situation = null)
    {
        _clock = clock;
        Situation = situation ?? new AppSituation { Sync = new SyncStatus(SyncState.Connecting) };
        Status = AppStatus.Create(Situation, Now);
    }

    public AppSituation Situation { get; private set; }

    public AppStatus Status { get; private set; }

    public DateTimeOffset Now => _clock.GetUtcNow();

    public event EventHandler? Changed;

    public void Set(AppSituation situation)
    {
        Situation = situation;
        Refresh();
    }

    /// <summary>"Today" becomes "yesterday" without anything else happening.</summary>
    public void Refresh()
    {
        // The same buttons stay the same objects, or the keyboard would lose its place in the window.
        var status = AppStatus.Create(Situation, Now);
        Status = status.Buttons.SequenceEqual(Status.Buttons) ? status with { Buttons = Status.Buttons } : status;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}