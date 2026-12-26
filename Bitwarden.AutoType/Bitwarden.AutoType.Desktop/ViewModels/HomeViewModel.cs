using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>One of the three things to do after the first start.</summary>
public sealed record FirstStep(int Number, string Title, string Text, IReadOnlyList<string> Keys, string TextAfterKeys, bool IsDone);

/// <summary>What people who had backups have to know, once.</summary>
/// <param name="Lines">Where their files are, and how to open them.</param>
public sealed record BackupNews(IReadOnlyList<BackupLine> Lines, IRelayCommand OpenFolder, IRelayCommand ReadMore, IRelayCommand Done);

/// <summary>The state with its reason, what auto-type needs, and what the last press of the hotkey did.</summary>
public sealed class HomeViewModel(AppState state, Action<AppAction> run, Func<UpdateStatus> getUpdate, Func<bool> isAnythingKnown, Action<bool> turn) : PageViewModel(state, run)
{
    private LastPress? _lastPress;
    private BackupNews? _backups;

    public AppStatus Status => State.Status;

    public LastPress? LastPress
    {
        get => _lastPress;
        set
        {
            _lastPress = value;
            Refresh();
        }
    }

    public string LastPressHeadline => LastPress?.Headline ?? $"Not pressed since {AppName.Visible} started.";

    public string? LastPressDetail => LastPress?.GetDetail(State.Now);

    public StatusButton? LastPressButton => LastPress?.Button;

    /// <summary>Until somebody signed in and used the hotkey for the first time.</summary>
    public bool IsFirstTime => Status.Condition == AppCondition.NotSignedIn || (Status.Condition == AppCondition.Ready && LastPress is null && !isAnythingKnown());

    public string Text => IsFirstTime && Status.Condition == AppCondition.Ready ? $"{Status.Text} You do not have to set up anything first." : Status.Text;

    public IReadOnlyList<FirstStep> Steps
    {
        get
        {
            var isSignedIn = Status.Condition != AppCondition.NotSignedIn;
            return
            [
                new(1, "Sign in", isSignedIn ? $"Done. {Status.SignIn.Text}" : "To your Bitwarden or Vaultwarden server.", [], "", isSignedIn),
                new(2, "Press the hotkey", "Put the cursor in the user name field of any program and press", HotkeyKeys, ".", false),
                new(3, "Pick the login", $"{AppName.Visible} types it. The next time it knows which login belongs to that program.", [], "", false),
            ];
        }
    }

    public IReadOnlyList<string> HotkeyKeys => State.Situation.Hotkey.Split(" + ");

    public bool IsHotkeyTaken => State.Situation is { IsOn: true, IsHotkeyTaken: true };

    public bool IsOn
    {
        get => State.Situation.IsOn;
        set => turn(value);
    }

    /// <summary>A newer version is there. Null when not.</summary>
    public string? NewVersion => getUpdate() is { State: UpdateState.Available or UpdateState.Loaded, Version: { } version } ? $"Version {version} is there." : null;

    public BackupNews? Backups
    {
        get => _backups;
        set
        {
            _backups = value;
            Refresh();
        }
    }
}