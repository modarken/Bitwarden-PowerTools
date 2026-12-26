using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

public enum HotkeyStep
{
    Nothing,

    /// <summary>A list or a question is open already and comes to the front.</summary>
    ShowWhatIsOpen,
    SayAdministrator,
    SayNoLogins,
    SayNoMatch,
    Type,
    Choose,
}

/// <summary>What the search after the hotkey covers.</summary>
public enum SearchCover
{
    AllLogins,
    Favourites,

    /// <summary>No search, no guesses and nothing remembered.</summary>
    RulesOnly,
}

/// <summary>A login that Bitwarden's own app was told to fill into a window.</summary>
/// <param name="IsForPath">It names the path of the program. Otherwise only a part of the title.</param>
public sealed record BitwardenMark(LoginInfo Login, bool IsForPath);

/// <summary>Everything that decides what a press of the hotkey does.</summary>
public sealed record HotkeySituation
{
    public bool IsOn { get; init; } = true;

    public bool IsBusy { get; init; }

    public bool IsOwnWindow { get; init; }

    public ElevationNeed Elevation { get; init; } = ElevationNeed.No;

    /// <summary>Null when no logins are loaded.</summary>
    public LoginIndex? Index { get; init; }

    public string Title { get; init; } = "";

    /// <summary>The name of the program without folder and ".exe".</summary>
    public string Program { get; init; } = "";

    public SearchCover Cover { get; init; }

    /// <summary>The rules that fit the window.</summary>
    public IReadOnlyList<PickerRow> Rules { get; init; } = [];

    /// <summary>The marks that fit the window.</summary>
    public IReadOnlyList<BitwardenMark> Marks { get; init; } = [];

    /// <summary>What was picked at this place before.</summary>
    public IReadOnlyList<RememberedLogin> Remembered { get; init; } = [];

    /// <summary>What was typed in this program within the last two minutes.</summary>
    public RecentRun? Recent { get; init; }

    /// <summary>When a login was used at this place, for the order.</summary>
    public Func<string, DateTimeOffset?> GetLastUse { get; init; } = _ => null;
}

/// <param name="Row">What to type, for <see cref="HotkeyStep.Type"/>.</param>
/// <param name="Request">What to offer, for <see cref="HotkeyStep.Choose"/>.</param>
/// <param name="Press">Which part of a sequence with {NEXT} to type.</param>
public sealed record HotkeyDecision(HotkeyStep Step, PickerRow? Row = null, PickerRequest? Request = null, int Press = 0)
{
    /// <summary>
    /// Programs that show many targets. Web pages and remote hosts choose the title, so the title proves nothing. Of the last
    /// ones, CredentialUIBroker is the box "Windows Security" that asks for the passwords of many servers,
    /// ApplicationFrameHost is the frame around apps from the store, and Java runs many programs from one path.
    /// </summary>
    private static readonly HashSet<string> SharedPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "chromium", "iexplore", "librewolf", "waterfox", "floorp", "zen", "thorium", "arc", "palemoon", "seamonkey",
        "WindowsTerminal", "conhost", "cmd", "powershell", "pwsh", "putty", "kitty", "mintty", "wezterm-gui", "alacritty",
        "OpenConsole", "ssh", "plink", "ConEmu", "ConEmu64", "MobaXterm", "SecureCRT", "Xshell", "Termius", "Tabby", "Hyper", "Warp",
        "mstsc", "msrdc", "msrdcw", "Windows365", "vmconnect", "RDCMan", "mRemoteNG", "RemoteDesktopManager", "wfica32", "CDViewer", "vmware-view", "vmware", "vmplayer", "VirtualBoxVM",
        "vncviewer", "tvnviewer", "remote-viewer", "TeamViewer", "AnyDesk", "RustDesk", "parsecd", "nxplayer", "Radmin", "ScreenConnect.WindowsClient",
        "CredentialUIBroker", "ApplicationFrameHost", "java", "javaw",
    };

    public static bool IsShared(string program) => SharedPrograms.Contains(program);

    /// <summary>The first line that applies ends it.</summary>
    public static HotkeyDecision Decide(HotkeySituation situation)
    {
        if (situation.IsBusy)
        {
            return new(HotkeyStep.ShowWhatIsOpen);
        }

        if (!situation.IsOn || situation.IsOwnWindow)
        {
            return new(HotkeyStep.Nothing);
        }

        if (situation.Elevation != ElevationNeed.No)
        {
            return new(HotkeyStep.SayAdministrator);
        }

        if (situation.Index is not { } index)
        {
            return new(HotkeyStep.SayNoLogins);
        }

        var known = FindKnown(situation, index);
        var mayTypeAtOnce = true;
        if (situation.Recent is { } recent)
        {
            // The first run in a program had no Enter.
            var last = known.Select(login => login.Row).Where(row => row.Login.Id == recent.LoginId)
                .OrderByDescending(row => IsSameSequence(row.Sequence, recent.Sequence)).FirstOrDefault();

            // The one who wrote {NEXT} into a rule asked for one part at each press. Without a rule nobody said that another
            // window belongs to the same sign-in.
            if (recent.NextPress is { } press && last is not null && IsSameSequence(last.Sequence, recent.Sequence)
                && (last.Origin == LoginOrigin.Rule || IsSameWindow(situation, recent)))
            {
                return new(HotkeyStep.Type, last, Press: press);
            }

            // What was typed a moment ago is not known for this window. Only a rule says for sure that another login is right.
            if (last is null && known is not [{ Row.Origin: LoginOrigin.Rule }])
            {
                mayTypeAtOnce = false;
                last = situation.Cover != SearchCover.RulesOnly && index.Find(recent.LoginId) is { } login ? CreateRow(index, login, LoginOrigin.Search, null, isFirstTime: true) : null;
            }

            if (last is not null)
            {
                PickerRow[] rows = [last with { IsJustTyped = true }, .. known.Select(login => login.Row).Where(row => row.Login.Id != recent.LoginId)];
                return new(HotkeyStep.Choose, Request: CreateRequest(situation, index, rows) with { Piece = recent.GetNextPiece(last.Login) });
            }
        }

        if (mayTypeAtOnce && known is [{ MayTypeAtOnce: true } only])
        {
            return new(HotkeyStep.Type, only.Row);
        }

        if (situation.Cover == SearchCover.RulesOnly && known.Count == 0)
        {
            return new(HotkeyStep.SayNoMatch);
        }

        return new(HotkeyStep.Choose, Request: CreateRequest(situation, index, [.. known.Select(login => login.Row)]));
    }

    /// <summary>The same but for the Enter. A part with nothing but Enter is missing in the first run, and then the parts cannot be counted.</summary>
    private static bool IsSameSequence(string first, string second)
    {
        return SequenceParser.WithoutEnter(first) == SequenceParser.WithoutEnter(second) && SequenceParser.ParsePresses(first).Count == SequenceParser.ParsePresses(second).Count;
    }

    /// <summary>The same title as at the press before, in a program where the title says something.</summary>
    private static bool IsSameWindow(HotkeySituation situation, RecentRun recent)
    {
        return !IsShared(situation.Program) && situation.Title.Length > 0 && situation.Title == recent.Title
            && situation.Remembered.FirstOrDefault(login => login.Id == recent.LoginId)?.TypesAtOnce != false;
    }

    private static List<(PickerRow Row, bool MayTypeAtOnce)> FindKnown(HotkeySituation situation, LoginIndex index)
    {
        var isShared = IsShared(situation.Program);
        var rests = situation.Cover == SearchCover.RulesOnly;
        var known = situation.Rules.Select(rule => (Row: rule, MayTypeAtOnce: true)).ToList();

        // A mark with the path says more than one with the title.
        foreach (var mark in situation.Marks.OrderByDescending(mark => mark.IsForPath).Where(mark => !IsKnown(mark.Login.Id)))
        {
            // "Type at once" that is switched off counts also where the rest of the memory does not.
            var memory = situation.Remembered.FirstOrDefault(login => login.Id == mark.Login.Id);
            var remembered = rests ? null : memory;
            known.Add((CreateRow(index, mark.Login, LoginOrigin.Bitwarden, remembered, isFirstTime: !mark.IsForPath && !WasRun(remembered)),
                !isShared && (mark.IsForPath ? memory?.TypesAtOnce != false : MayTypeAtOnce(remembered))));
        }

        foreach (var remembered in rests ? [] : situation.Remembered)
        {
            if (!IsKnown(remembered.Id) && index.Find(remembered.Id) is { } login)
            {
                known.Add((CreateRow(index, login, LoginOrigin.Remembered, remembered, isFirstTime: !WasRun(remembered)), !isShared && MayTypeAtOnce(remembered)));
            }
        }

        // Sorting keeps the order of those that were never used.
        return [.. known.OrderByDescending(login => situation.GetLastUse(login.Row.Login.Id) ?? DateTimeOffset.MinValue)];

        bool IsKnown(string id) => known.Exists(login => login.Row.Login.Id == id);

        // An empty title says nothing about which window of the program it is.
        bool MayTypeAtOnce(RememberedLogin? login) => login is { TypesAtOnce: true } && situation.Title.Length > 0 && login.Titles.Contains(situation.Title);
    }

    private static PickerRequest CreateRequest(HotkeySituation situation, LoginIndex index, IReadOnlyList<PickerRow> known)
    {
        // Otherwise people think that their pick was forgotten. Where a rule fits, it can be typed at once here too.
        const string Heading = "Fit this window";
        var knownHeading = IsShared(situation.Program) && !known.Any(row => row.Origin == LoginOrigin.Rule) ? $"{Heading}. In this program the list always comes first." : Heading;
        if (situation.Cover == SearchCover.RulesOnly)
        {
            return new PickerRequest(situation.Title, situation.Program, known, [], known)
            {
                SearchedWords = known.Count == 1 ? "this login" : $"these {known.Count} logins",
                KnownHeading = knownHeading,
                SearchedHeading = Heading,
            };
        }

        var isAll = situation.Cover == SearchCover.AllLogins;
        LoginInfo[] covered = [.. index.Logins.Where(login => isAll || login.IsFavourite)];
        var guesses = LoginGuess.Find(covered.Where(login => !known.Any(row => row.Login.Id == login.Id)), situation.Title, situation.Program)
            .Select(login => CreateRow(index, login, LoginOrigin.Guess, null, isFirstTime: true)).ToList();
        return new PickerRequest(situation.Title, situation.Program, known, guesses, [.. covered.Select(FindRow)])
        {
            SearchedWords = (isAll, covered.Length) switch
            {
                (true, 1) => "your 1 login",
                (true, var count) => $"all {count} logins",
                (false, 1) => "your 1 favourite",
                (false, var count) => $"your {count} favourites",
            },
            KnownHeading = knownHeading,
            SearchedHeading = isAll ? "All logins" : "Favourites",
            HasUnreadableLogins = index.OrganizationLogins > 0,
        };

        // Found by the search, a login types the same as in the list above.
        PickerRow FindRow(LoginInfo login)
        {
            return known.FirstOrDefault(row => row.Login.Id == login.Id) ?? CreateRow(index, login, LoginOrigin.Search, null, isFirstTime: true);
        }
    }

    private static bool WasRun(RememberedLogin? login) => login is { Titles.Count: > 0 };

    /// <summary>In the first run in a program no press ends with Enter, so that the user can look at the fields before.</summary>
    private static PickerRow CreateRow(LoginIndex index, LoginInfo login, LoginOrigin origin, RememberedLogin? remembered, bool isFirstTime)
    {
        var sequence = index.GetSequence(login);
        return new PickerRow(login, origin, isFirstTime || remembered is { PressesEnter: false } ? SequenceParser.WithoutEnter(sequence) : sequence, isFirstTime)
        {
            // Without a first time and without a memory it is a mark with the path.
            IsNewHere = isFirstTime && remembered is null,
        };
    }
}
