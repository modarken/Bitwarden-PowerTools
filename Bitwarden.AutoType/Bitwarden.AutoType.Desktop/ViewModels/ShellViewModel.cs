using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

public enum PageKind
{
    Home,
    Logins,
    Account,
    Hotkey,
    Rules,
    About,
}

/// <param name="Title">Null when the page has a headline of its own.</param>
public sealed record Page(PageKind Kind, string Name, IconKind Icon, string? Title, PageViewModel Content);

/// <summary>The window: a menu on the left, a page on the right, and the state below the menu.</summary>
public sealed partial class ShellViewModel : ObservableObject
{
    [ObservableProperty]
    private Page _page;

    /// <summary>There is room for the icons of the menu only.</summary>
    [ObservableProperty]
    private bool _isNarrow;

    /// <summary>Covers the page until it is answered. Null when there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFree))]
    private ConfirmQuestion? _question;

    public ShellViewModel(AppState state, IReadOnlyList<Page> pages)
    {
        State = state;
        Pages = pages;
        _page = pages[0];
        state.Changed += (_, _) => OnPropertyChanged(string.Empty);
    }

    public AppState State { get; }

    public IReadOnlyList<Page> Pages { get; }

    public bool IsFree => Question is null;

    public AppStatus Status => State.Status;

    /// <summary>The state in a word or two, for below the menu.</summary>
    public string ShortState => Status.Condition switch
    {
        AppCondition.Ready => "Ready",
        AppCondition.Busy => "Getting logins",
        AppCondition.Off => "Turned off",
        AppCondition.NotSignedIn => "Not signed in",
        AppCondition.QuestionWaits => "Needs your answer",
        AppCondition.Refused => "Sign-in refused",
        AppCondition.SignInCleared => "Please sign in",
        AppCondition.TooOld => "Needs an update",
        AppCondition.AddressNeedsChange => "Address is wrong",
        AppCondition.AsksForTooLittle => "Stopped for safety",
        AppCondition.PointsElsewhere => "Other address",
        AppCondition.OtherCertificate => "Wrong certificate",
        AppCondition.NotReached => "Server not reached",
        AppCondition.HotkeyTaken => "Hotkey is taken",
        AppCondition.NoLogins => "No logins",
        _ => throw new InvalidOperationException(),
    };

    public bool NeedsLook => Status.Mark is TrayMark.Waiting or TrayMark.Attention && Status.Condition != AppCondition.NotSignedIn;

    /// <summary>On Home the state is large already.</summary>
    public bool ShowsState => Page.Kind != PageKind.Home;

    public void Go(PageKind kind)
    {
        Question = null;
        Page = Pages.First(page => page.Kind == kind);
    }

    [RelayCommand]
    private void Confirm()
    {
        var question = Question;
        Question = null;
        question?.Run();
    }

    [RelayCommand]
    private void CancelQuestion() => Question = null;

    partial void OnPageChanged(Page? oldValue, Page newValue)
    {
        oldValue?.Content.Leave();
        newValue.Content.Refresh();
        OnPropertyChanged(nameof(ShowsState));
    }
}