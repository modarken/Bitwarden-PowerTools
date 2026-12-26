using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>A line of the menu at the clock.</summary>
public sealed record TrayMenuItem(string Text, IconKind Icon, IRelayCommand Command, bool IsMain = false, bool StartsGroup = false);

/// <summary>The menu at the clock. It is made anew each time it opens.</summary>
public sealed class TrayMenuViewModel
{
    public TrayMenuViewModel(AppStatus status, bool isOn, Action open, Action<bool> turn, Action<AppAction> run, Action exit)
    {
        Status = status;

        // What to do about a problem. Turning on has a line of its own.
        Problem = status.Condition == AppCondition.Off ? null : status.Buttons.FirstOrDefault(button => button.IsMain);
        ProblemCommand = Then(() => run(Problem!.Action));
        Items =
        [
            new($"Open {AppName.Visible}", IconKind.Window, Then(open), IsMain: true),
            new(isOn ? "Turn auto-type off" : "Turn auto-type on", IconKind.Key, Then(() => turn(!isOn))),
            new("Get logins now", IconKind.Sync, Then(() => run(AppAction.GetLogins), status.Condition is not (AppCondition.NotSignedIn or AppCondition.SignInCleared))),
            new("Exit", IconKind.Exit, Then(exit), StartsGroup: true),
        ];
    }

    /// <summary>Something was chosen, and the menu goes away before it happens.</summary>
    public event EventHandler? Chosen;

    public AppStatus Status { get; }

    public StatusButton? Problem { get; }

    public IRelayCommand ProblemCommand { get; }

    public IReadOnlyList<TrayMenuItem> Items { get; }

    private RelayCommand Then(Action action, bool canRun = true) => new(() =>
    {
        Chosen?.Invoke(this, EventArgs.Empty);
        action();
    }, () => canRun);
}