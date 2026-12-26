using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

public sealed record CoverChoice(SearchCover Cover, string Name, string Text);

/// <summary>A row on the page Logins.</summary>
public sealed partial class KnownLoginRow : ObservableObject
{
    private readonly Action<KnownLoginRow, RememberedLogin> _change;
    private readonly DateTimeOffset _now;

    [ObservableProperty]
    private bool _isOpen;

    private KnownLogin _login;

    /// <param name="change">Saves other choices of the user for this login.</param>
    public KnownLoginRow(KnownLogin login, DateTimeOffset now, Action<KnownLogin> forget, Action<KnownLoginRow, RememberedLogin> change, Action<AutoTypeCustomField> openRule)
    {
        (_login, _now, _change) = (login, now, change);
        ForgetCommand = new RelayCommand(() => forget(Login));
        ShowAsRuleCommand = new RelayCommand(() => openRule(CreateRule()));
    }

    public KnownLogin Login
    {
        get => _login;
        set
        {
            _login = value;
            OnPropertyChanged(string.Empty);
        }
    }

    public bool IsRemembered => Login.Memory is not null;

    public string Where => Login.Problem is null ? Login.Where : "This rule cannot be read. See the page Rules.";

    public string From => Login.From switch
    {
        KnownFrom.Rule => "Your rule",
        KnownFrom.Bitwarden => "From Bitwarden",
        _ => "Remembered",
    };

    /// <summary>The path, the last window and when it was used.</summary>
    public string Details
    {
        get
        {
            if (Login.Memory is not var (place, login))
            {
                return "";
            }

            var window = login.Titles.Count > 0 ? $", window {HotkeyNotes.Quote(login.Titles[0])}" : "";
            return $"{place.Path}{window}. Last typed {TimeText.SayWithOn(login.LastUsed, _now)}.";
        }
    }

    /// <summary>Programs that show many targets always bring the list, so there is nothing to choose.</summary>
    public bool CanTypeAtOnce => Login.Memory is var (place, _) && !HotkeyDecision.IsShared(place.Program);

    public bool TypesAtOnce
    {
        get => Login.Memory?.Login.TypesAtOnce == true;
        set => _change(this, Login.Memory!.Value.Login with { TypesAtOnce = value });
    }

    public bool PressesEnter
    {
        get => Login.Memory?.Login.PressesEnter == true;
        set => _change(this, Login.Memory!.Value.Login with { PressesEnter = value });
    }

    public IRelayCommand ForgetCommand { get; }

    public IRelayCommand ShowAsRuleCommand { get; }

    private AutoTypeCustomField CreateRule()
    {
        var (place, login) = Login.Memory!.Value;
        return new AutoTypeCustomField
        {
            Title = login.Titles.Count > 0 ? $"^{Regex.Escape(login.Titles[0])}$" : null,
            Process = $"^{Regex.Escape(place.Program)}$",
            Sequence = login.PressesEnter ? Login.Sequence : SequenceParser.WithoutEnter(Login.Sequence),
        };
    }
}

/// <summary>Which logins AutoType knows a program for, and what the search after the hotkey covers.</summary>
public sealed partial class LoginsViewModel : PageViewModel
{
    private readonly Func<HotkeyVault?> _getVault;
    private readonly PlaceMemory _memory;
    private readonly AutoTypeSettings _settings;
    private readonly Action<AutoTypeSettings> _save;
    private readonly Action<AutoTypeCustomField> _openRule;
    private IReadOnlyList<KnownLoginRow> _all = [];
    private IReadOnlyList<KnownLoginRow> _rows = [];
    private (Place Place, RememberedLogin Login, string Name)? _forgotten;

    [ObservableProperty]
    private string _filter = "";

    /// <param name="notice">What went wrong with the file of the places, or null.</param>
    public LoginsViewModel(AppState state, Action<AppAction> run, Func<HotkeyVault?> getVault, PlaceMemory memory, AutoTypeSettings settings, Action<AutoTypeSettings> save,
        Action<AutoTypeCustomField> openRule, string? notice = null)
        : base(state, run)
    {
        (_getVault, _memory, _settings, _save, _openRule, Notice) = (getVault, memory, settings, save, openRule, notice);
        Rebuild();
    }

    public static IReadOnlyList<CoverChoice> Covers { get; } =
    [
        new(SearchCover.AllLogins, "All logins", "New programs work at once. Suggested."),
        new(SearchCover.Favourites, "Favourites only", "Only logins you marked as a favourite in Bitwarden."),
        new(SearchCover.RulesOnly, "Rules only", $"No search. {AppName.Visible} types only where a rule fits, as before."),
    ];

    public CoverChoice Cover
    {
        get => Covers.First(choice => choice.Cover == (_settings.SearchCover ?? SearchCover.AllLogins));
        set
        {
            if (value is not null && value != Cover)
            {
                _settings.SearchCover = value.Cover;
                _save(_settings);
                Refresh();
            }
        }
    }

    public string? Notice { get; }

    public IReadOnlyList<KnownLoginRow> Rows
    {
        get
        {
            // The same rows stay the same list, or the keyboard would lose its place in it.
            var rows = _all.Where(row => Contains(row.Login.Name) || Contains(row.Login.User) || Contains(row.Where)).ToList();
            return _rows = rows.SequenceEqual(_rows) ? _rows : rows;
        }
    }

    public bool IsSignedOut => State.Situation.Sync.State == SyncState.NotConfigured;

    public bool HasLogins => _getVault() is not null;

    public bool IsLoading => !HasLogins && State.Situation.Sync is { State: SyncState.Connecting or SyncState.Connected } or { State: SyncState.Retrying, NeedsAttention: false };

    /// <summary>Without logins and nothing on the way: the state says what to do.</summary>
    public bool IsMissing => !IsSignedOut && !HasLogins && !IsLoading;

    public bool IsEmpty => HasLogins && _all.Count == 0;

    public bool HasRows => HasLogins && Rows.Count > 0;

    public bool IsNothingFound => HasLogins && _all.Count > 0 && Rows.Count == 0;

    public string NothingFoundTitle => $"No login with “{Filter.Trim()}” here";

    /// <summary>The logins are here, but the server does not give newer ones.</summary>
    public string? OldText => HasLogins && State.Situation.Sync.State == SyncState.Stopped && State.Situation.LastSuccess is { } last
        ? $"These are the logins from {TimeText.Say(last, State.Now)}. {State.Status.Headline}." : null;

    public StatusButton? OldButton => OldText is null ? null : State.Status.Buttons.FirstOrDefault();

    public string Foot => State.Situation.LastSuccess is { } last
        ? $"{(State.Situation.Sync.State == SyncState.Connected ? "Up to date with your vault, " : "From ")}{TimeText.Say(last, State.Now)}. To change a login, open it in your vault."
        : "To change a login, open it in your vault.";

    public string? ForgottenText => _forgotten is var (place, _, name)
        ? $"{AppName.Visible} has forgotten “{name}” for {place.Program}. The next press there asks again." : null;

    [RelayCommand]
    private void Undo()
    {
        if (_forgotten is var (place, login, _))
        {
            _forgotten = null;
            _memory.PutBack(place, login);
            Refresh();
        }
    }

    [RelayCommand]
    private void ClearFilter() => Filter = "";

    partial void OnFilterChanged(string value) => base.Refresh();

    public override void Refresh()
    {
        Rebuild();
        base.Refresh();
    }

    public override void Leave()
    {
        _forgotten = null;
        Filter = "";
    }

    private void Rebuild()
    {
        var logins = _getVault() is { } vault ? KnownLogin.Read(vault, _memory, Cover.Cover) : [];
        if (!logins.SequenceEqual(_all.Select(row => row.Login)))
        {
            _all = [.. logins.Select(login => new KnownLoginRow(login, State.Now, Forget, Change, _openRule)
                { IsOpen = login.Memory is not null && Find(login) is { IsOpen: true } })];
        }
    }

    private KnownLoginRow? Find(KnownLogin login)
    {
        return _all.FirstOrDefault(row => row.Login.Memory?.Place == login.Memory?.Place && row.Login.Memory?.Login.Id == login.Memory?.Login.Id);
    }

    /// <summary>The row stays where it is, so that the switch keeps the keyboard. Other rows can change with it.</summary>
    private void Change(KnownLoginRow row, RememberedLogin login)
    {
        _memory.PutBack(row.Login.Memory!.Value.Place, login);
        if (_getVault() is not { } vault)
        {
            return;
        }

        foreach (var fresh in KnownLogin.Read(vault, _memory, Cover.Cover).Where(fresh => fresh.Memory is not null))
        {
            if (Find(fresh) is { } same && same.Login != fresh)
            {
                same.Login = fresh;
            }
        }
    }

    private void Forget(KnownLogin login)
    {
        if (login.Memory is var (place, memory) && _memory.Forget(place, memory.Id) is { } forgotten)
        {
            _forgotten = (place, forgotten, login.Name);
            Refresh();
        }
    }

    private bool Contains(string text) => text.Contains(Filter.Trim(), StringComparison.CurrentCultureIgnoreCase);
}