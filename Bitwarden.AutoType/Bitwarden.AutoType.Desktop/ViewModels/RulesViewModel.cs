using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>A row on the page Rules.</summary>
/// <param name="IsWarning">The text says what is wrong with the rule.</param>
/// <param name="CorrectCommand">Null when there is nothing to correct here.</param>
public sealed record RuleRow(KnownLogin Login, string Where, string Text, bool IsWarning, IRelayCommand? CorrectCommand);

/// <summary>The rules of the vault, those of the user and the marks of Bitwarden, and the place to make one.</summary>
public sealed partial class RulesViewModel : PageViewModel
{
    private readonly Func<HotkeyVault?> _getVault;
    private readonly PlaceMemory _memory;
    private readonly AutoTypeSettings _settings;
    private IReadOnlyList<KnownLogin> _logins = [];

    [ObservableProperty]
    private bool _isMaking;

    public RulesViewModel(AppState state, Action<AppAction> run, Func<HotkeyVault?> getVault, PlaceMemory memory, AutoTypeSettings settings, RuleMakerViewModel maker)
        : base(state, run)
    {
        (_getVault, _memory, _settings, Maker) = (getVault, memory, settings, maker);
        Rebuild();
    }

    public RuleMakerViewModel Maker { get; }

    public IReadOnlyList<RuleRow> Rows { get; private set; } = [];

    public bool IsList => !IsMaking;

    public bool HasRows => IsList && Rows.Count > 0;

    public bool IsEmpty => IsList && Rows.Count == 0;

    public bool HasVault => _getVault() is not null;

    public string EmptyTitle => HasVault ? "There are no rules" : "Your rules are not here yet";

    public string EmptyText => HasVault ? $"{AppName.Visible} remembers what you pick after the hotkey. You see it on the page Logins." : "They come with your logins, after the server has answered.";

    private int TitleOnly => Rows.Count(row => row.CorrectCommand is not null);

    /// <summary>How many rules look only at the title, or null.</summary>
    public string? Warning => TitleOnly switch
    {
        0 => null,
        1 => "1 rule looks only at the window title.",
        var count => $"{count} rules look only at the window title.",
    };

    public string WarningText => "Any web page can choose its title. If one takes the title of your sign-in window, it gets the login when you press the hotkey. "
        + (TitleOnly == 1 ? "Add the program to this rule." : "Add the program to these rules.");

    /// <summary>Opens the place to make a rule, filled in with this one.</summary>
    public void Open(AutoTypeCustomField? rule, string? login = null)
    {
        Maker.Open(rule, login);
        IsMaking = true;
        base.Refresh();
    }

    public override void Refresh()
    {
        Rebuild();
        base.Refresh();
    }

    [RelayCommand]
    private void Make() => Open(null);

    [RelayCommand]
    private void Back()
    {
        IsMaking = false;
        base.Refresh();
    }

    private void Rebuild()
    {
        IReadOnlyList<KnownLogin> logins = _getVault() is { } vault
            ? [.. KnownLogin.Read(vault, _memory, _settings.SearchCover ?? SearchCover.AllLogins).Where(login => login.From != KnownFrom.Remembered)] : [];
        if (!logins.SequenceEqual(_logins))
        {
            _logins = logins;
            Rows = [.. logins.OrderBy(login => login.From).Select(CreateRow)];
        }
    }

    private RuleRow CreateRow(KnownLogin login)
    {
        if (login.Problem is { } problem)
        {
            return new RuleRow(login, "Not used", problem, IsWarning: true, null);
        }

        if (login.Rule is { } rule)
        {
            return RuleText.LooksOnlyAtTitle(rule)
                ? new RuleRow(login, login.Where, "Looks only at the title", IsWarning: true, new RelayCommand(() => Open(rule, login.Name)))
                : new RuleRow(login, login.Where, "Your rule", IsWarning: false, null);
        }

        var reason = login.IsTitleMark ? " The list comes first, because the title alone is not enough."
            : login.TypesAtOnce ? "" : " The list comes first, because this program shows sign-ins of many places.";
        return new RuleRow(login, login.Where, reason.Length == 0 ? "From Bitwarden" : $"From Bitwarden.{reason}", IsWarning: false, null);
    }
}
