using System;
using System.Threading;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// Says it with a message of Windows when AutoType cannot do its work: when it begins, after each start, and once a day
/// while it lasts. A server that does not answer often comes back by itself, so that waits a quarter of an hour.
/// Call it on one thread.
/// </summary>
public sealed class StatusNotifier : IDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Reminder = TimeSpan.FromDays(1);
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(1);

    private readonly INotifier _notifier;
    private readonly TimeProvider _clock;
    private readonly Action<AppAction> _run;
    private readonly ITimer _timer;
    private AppStatus? _status;
    private AppSituation? _situation;

    /// <summary>What was said last and is not over yet.</summary>
    private (AppCondition Condition, DateTimeOffset At)? _said;

    /// <summary>Since when the server does not give the answers it should.</summary>
    private DateTimeOffset? _waitingSince;

    /// <param name="run">Does what the state asks for, after a click on the message.</param>
    /// <param name="runLater">Runs something on the thread of the windows. The timer needs it.</param>
    public StatusNotifier(INotifier notifier, TimeProvider clock, Action<AppAction> run, Action<Action> runLater)
    {
        _notifier = notifier;
        _clock = clock;
        _run = run;
        _timer = clock.CreateTimer(_ => runLater(Look), null, LookEvery, LookEvery);
    }

    public void Update(AppStatus status, AppSituation situation)
    {
        (_status, _situation) = (status, situation);
        Look();
    }

    public void Dispose() => _timer.Dispose();

    private void Look()
    {
        if (_status is not { } status || _situation is not { } situation)
        {
            return;
        }

        var now = _clock.GetUtcNow();
        if (status.Mark == TrayMark.Waiting && status.Condition != AppCondition.QuestionWaits)
        {
            _waitingSince ??= now;
            var isTime = now - _waitingSince >= Patience || situation.Logins is not > 0;
            if (isTime && (_said is not { } said || !IsPassing(said.Condition)))
            {
                Say(status, situation, now, isReminder: false);
            }

            return;
        }

        if (status.Mark is TrayMark.Attention or TrayMark.Waiting)
        {
            if (status.Condition == AppCondition.NotSignedIn)
            {
                // Before the first sign-in and after signing out the user knows it.
                _said = null;
                return;
            }

            var isSame = _said is { } said && said.Condition == status.Condition;
            if (!isSame || now - _said!.Value.At >= Reminder)
            {
                Say(status, situation, now, isReminder: isSame);
            }

            return;
        }

        if (situation.Sync.State != SyncState.Connected)
        {
            return; // The user has done something, and nobody knows yet whether it helped.
        }

        _waitingSince = null;
        if (_said is { } over)
        {
            _said = null;
            if (!IsPassing(over.Condition))
            {
                var text = over.Condition == AppCondition.HotkeyTaken ? $"The hotkey {situation.Hotkey} is free again." : "Your logins are up to date.";
                _notifier.Notify($"{AppName.Visible} works again", text, () => { });
            }
        }
    }

    private static bool IsPassing(AppCondition condition) => condition is AppCondition.NotReached or AppCondition.OtherCertificate or AppCondition.PointsElsewhere;

    private void Say(AppStatus status, AppSituation situation, DateTimeOffset now, bool isReminder)
    {
        _said = (status.Condition, now);
        var (title, text) = StatusText.DescribeNotification(status, situation, isReminder, now);
        _notifier.Notify(title, text, () =>
        {
            if (status.Buttons.Count > 0)
            {
                _run(status.Buttons[0].Action);
            }
        });
    }
}