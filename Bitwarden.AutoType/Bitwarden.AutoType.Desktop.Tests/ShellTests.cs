using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Core.API;
using Bitwarden.Core.Models;
using Microsoft.Extensions.Time.Testing;
using CommunityToolkit.Mvvm.Input;
using Xunit;
using Window = Bitwarden.AutoType.Desktop.Windows.TargetWindow;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The window, its pages Home and Logins, and the icon at the clock. Every entry is made up.</summary>
public sealed class ShellTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 3, 9, 50, 0, DateTimeKind.Local));
    private static readonly DateTimeOffset Today = new(new DateTime(2026, 12, 3, 9, 42, 0, DateTimeKind.Local));
    private static readonly AppSituation Good = AppStatusTests.Good with { LastSuccess = Today };
    private static readonly string LongName = "Regional planning committee document archive, access for external reviewers";
    private static readonly string LongTitle = "Regional planning committee document archive - External reviewers - Sign in to continue - Archive Browser";

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly AutoTypeSettings _settings = new();
    private readonly List<AppAction> _run = [];
    private readonly List<AutoTypeCustomField> _rules = [];
    private readonly PlaceMemory _places;
    private readonly AppState _state;
    private HotkeyVault? _vault;
    private UpdateStatus _update = new(UpdateState.Unknown);
    private int _saves;

    public ShellTests()
    {
        _clock.SetUtcNow(Now);
        _places = new PlaceMemory(_clock);
        _state = new AppState(_clock, Good);
        _vault = CreateVault();
    }

    internal static Cipher Login(string id, string name, string user, string? address = null, bool isFavourite = false) => new()
    {
        Id = id,
        Name = name,
        Type = 1,
        Favorite = isFavourite,
        Login = new() { Username = user, Password = "made up", Uris = address is null ? [] : [new() { Uri = address }] },
    };

    internal static HotkeyVault CreateVault(params (string Id, AutoTypeCustomField Field)[] rules)
    {
        Cipher[] ciphers =
        [
            Login("vpn", "Harbour VPN", "k.lindqvist"),
            Login("auditor", "Ledger Desk, auditor", "auditor@example.com"),
            Login("books", "Ledger Desk, main books", "k.lindqvist@example.com"),
            Login("portal", "Accounts portal", "k.lindqvist@example.com", "apptitle://Accounts portal"),
            Login("till", "Harbour Street Books, till", "till-02"),
            Login("long", LongName, "external.reviewer.planning-committee@subdomain.example.com"),
        ];
        return new HotkeyVault([.. rules.Select(rule =>
        {
            Assert.True(AutoTypeRuleMatcher.TryCreateMatcher(rule.Field, out var matcher, out _));
            var cipher = ciphers.First(cipher => cipher.Id == rule.Id);
            (rule.Field.Name, rule.Field.UserName) = (cipher.Name, cipher.Login!.Username);
            return new CachedAutoTypeEntry(rule.Field, matcher!, cipher);
        })], LoginIndex.Create(ciphers, _ => text => text), []);
    }

    private void KnowSomeLogins()
    {
        _vault = CreateVault(("books", new AutoTypeCustomField { Title = @"^Ledger\ Desk\ 8\ -\ Sign\ in$", Process = "^ledgerdesk$" }));
        _places.Remember(new Place(@"C:\Program Files\Harbour VPN\harbourvpn.exe", "Harbour"), "vpn", "Harbour VPN", wasAll: true);
        _places.Remember(new Place(@"C:\Program Files\Ledger\ledgerdesk.exe", "Ledger"), "auditor", "Ledger Desk 8 - Sign in", wasAll: true);
        _places.Remember(new Place(@"C:\Program Files\Browser\chrome.exe", "Chrome_WidgetWin_1"), "till", "Till - Sign in", wasAll: true);
    }

    private HomeViewModel CreateHome() => new(_state, _run.Add, () => _update, () => _places.Places.Count > 0, isOn => _state.Set(_state.Situation with { IsOn = isOn }));

    private LoginsViewModel CreateLogins(string? notice = null) => new(_state, _run.Add, () => _vault, _places, _settings, _ => _saves++, _rules.Add, notice);

    private ShellViewModel CreateShell(HomeViewModel? home = null, LoginsViewModel? logins = null) =>
        CreateShell(_state, home ?? CreateHome(), (PageKind.Logins, logins ?? CreateLogins()));

    /// <summary>The window with the whole menu. The pages that are not given show Home.</summary>
    internal static ShellViewModel CreateShell(AppState state, HomeViewModel? home, params (PageKind Kind, PageViewModel Content)[] pages)
    {
        home ??= new HomeViewModel(state, _ => { }, () => new UpdateStatus(UpdateState.UpToDate), () => true, _ => { });
        PageViewModel Get(PageKind kind) => pages.FirstOrDefault(page => page.Kind == kind).Content ?? home;
        return new ShellViewModel(state,
        [
            new(PageKind.Home, "Home", IconKind.Home, null, home),
            new(PageKind.Logins, "Logins", IconKind.List, "Logins", Get(PageKind.Logins)),
            new(PageKind.Account, "Account", IconKind.User, null, Get(PageKind.Account)),
            new(PageKind.Hotkey, "Hotkey", IconKind.Key, "Hotkey", Get(PageKind.Hotkey)),
            new(PageKind.Rules, "Rules", IconKind.Target, null, Get(PageKind.Rules)),
            new(PageKind.About, "About and updates", IconKind.Info, "About and updates", Get(PageKind.About)),
        ]);
    }

    private static LastPress Press(HotkeyOutcome outcome, string title = "Ledger Desk 8 - Sign in", string? login = "Ledger Desk, main books", TypingResult? typing = null)
    {
        return LastPress.Create(new HotkeyResult(outcome, new Window(1, 2, 3), title) { Login = login, Typing = typing }, Now - TimeSpan.FromMinutes(19))!;
    }

    public static TheoryData<string> HomeStates =>
    [
        "ready", "first", "signed-in", "refused", "refused-empty", "busy", "off", "again", "offline", "offline-empty", "answer-unknown", "too-old", "address", "too-little",
        "points-elsewhere", "certificate", "question", "hotkey-taken", "two", "no-logins", "notices", "backups", "backups-lost", "long",
    ];

    [Theory]
    [MemberData(nameof(HomeStates))]
    public void HomeShowsEachState(string name)
    {
        KnowSomeLogins();
        var press = Press(HotkeyOutcome.Typed);
        var old = Good with { LastSuccess = Now - TimeSpan.FromDays(2) };
        AppSituation situation = name switch
        {
            "first" => Good with { Sync = new SyncStatus(SyncState.NotConfigured), Logins = null, LastSuccess = null },
            "refused" => AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected),
            "refused-empty" => AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected, logins: null),
            "busy" => Good with { Sync = new SyncStatus(SyncState.Connecting), Logins = null },
            "off" => Good with { IsOn = false },
            "again" => old with { Sync = new SyncStatus(SyncState.NotConfigured), WasSignInCleared = true, Logins = null },
            "offline" => AppStatusTests.Retrying(BitwardenFailureKind.NetworkUnavailable) with { LastSuccess = Today },
            "offline-empty" => AppStatusTests.Retrying(BitwardenFailureKind.NetworkUnavailable, logins: null) with { LastSuccess = null },
            "answer-unknown" => AppStatusTests.Retrying(BitwardenFailureKind.CertificateExpired),
            "too-old" => AppStatusTests.Stopped(BitwardenFailureKind.UnsupportedEncryption),
            "address" => AppStatusTests.Stopped(BitwardenFailureKind.AddressNeedsHttps),
            "too-little" => AppStatusTests.Stopped(BitwardenFailureKind.KeyDerivationTooWeak),
            "points-elsewhere" => AppStatusTests.Retrying(BitwardenFailureKind.RedirectedToAnotherAddress),
            "certificate" => AppStatusTests.Retrying(BitwardenFailureKind.CertificateNoLongerTrusted),
            "question" => Good with { Sync = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.HttpNotConfirmed, SyncFailureText.Describe(BitwardenFailureKind.HttpNotConfirmed), Question: new PlainHttpQuestion("vault.example.com")), Logins = null, LastSuccess = null },
            "hotkey-taken" => Good with { IsHotkeyTaken = true },
            "two" => AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected) with { IsHotkeyTaken = true },
            "no-logins" => Good with { Logins = 0, OrganizationLogins = 12 },
            "notices" => Good with { VaultNotice = "1 rule is not valid and is not used." },
            "long" => Good with { Hotkey = "Ctrl + Alt + Shift + F12" },
            _ => Good,
        };

        Ui.Draw($"home-{name}", () =>
        {
            _state.Set(situation);
            if (name is "signed-in" or "first")
            {
                foreach (var (place, logins) in _places.Places)
                {
                    logins.ToList().ForEach(login => _places.Forget(place, login.Id));
                }
            }

            _update = name == "notices" ? new UpdateStatus(UpdateState.Available, "1.6.0") : new UpdateStatus(UpdateState.UpToDate);
            var home = CreateHome();
            home.LastPress = name switch
            {
                "signed-in" or "first" or "busy" or "two" => null,
                "notices" => Press(HotkeyOutcome.Stopped, typing: new TypingResult(TypingEnd.OtherWindow, HasTyped: true)),
                "refused-empty" => Press(HotkeyOutcome.NoLogins),
                "off" => Press(HotkeyOutcome.NoMatch, "Payroll 4 - Sign in"),
                "long" => Press(HotkeyOutcome.Typed, LongTitle, LongName),
                _ => press,
            };
            if (name is "backups" or "backups-lost")
            {
                var nothing = new RelayCommand(() => { });
                var copies = new BackupCopyResult(["backup-1.bwbackup"], HasFailed: false, HasCopies: true) { AreAllThere = true, Originals = 3 };
                home.Backups = new BackupNews(OldBackups.Describe(name == "backups" ? copies : copies with { Lost = [@"Backups\backup-2026-11-02.bwbackup"] }, BackupCopies.UsualFolder, @"C:\Users\k.lindqvist\Documents\VaultHand old backups"), nothing, nothing, nothing);
            }

            Assert.Equal(name is "first" or "signed-in", home.IsFirstTime);
            return new ShellView(CreateShell(home));
        }, 960, 612);
    }

    [Fact]
    public void HomeFitsASmallScreen()
    {
        KnowSomeLogins();
        Ui.Draw("home-small", () =>
        {
            _state.Set(AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected));
            var home = CreateHome();
            home.LastPress = Press(HotkeyOutcome.Typed);
            return new ShellView(CreateShell(home));
        }, 760, 448);
    }

    public static TheoryData<string> LoginsStates => ["known", "place", "forgot", "search", "none-found", "bad-rule", "old", "empty", "signed-out", "busy", "missing", "long", "damaged", "rules-only", "small"];

    [Theory]
    [MemberData(nameof(LoginsStates))]
    public void LoginsShowsEachState(string name)
    {
        if (name != "empty")
        {
            KnowSomeLogins();
        }

        Ui.Draw($"logins-{name}", () =>
        {
            switch (name)
            {
                case "bad-rule":
                    _vault = _vault! with { BrokenRules = [new BrokenRule("Print server", "PRINT\\admin", "The title pattern has an open bracket. Close it with ) or remove it. Correct it in your vault.")] };
                    break;
                case "long":
                    _places.Remember(new Place(@"C:\Program Files\Archive\archivebrowser.exe", "x"), "long", LongTitle, wasAll: true);
                    break;
                case "old":
                    _state.Set(AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected));
                    break;
                case "empty":
                    var vault = CreateVault();
                    _vault = vault with { Index = LoginIndex.Create([Login("a", "Alone", "nobody")], _ => text => text) };
                    break;
                case "signed-out":
                    _vault = null;
                    _state.Set(Good with { Sync = new SyncStatus(SyncState.NotConfigured), Logins = null, LastSuccess = null });
                    break;
                case "busy":
                    _vault = null;
                    _state.Set(Good with { Sync = new SyncStatus(SyncState.Connecting), Logins = null });
                    break;
                case "missing":
                    _vault = null;
                    _state.Set(AppStatusTests.Retrying(BitwardenFailureKind.NetworkUnavailable, logins: null));
                    break;
                case "rules-only":
                    _settings.SearchCover = SearchCover.RulesOnly;
                    break;
            }

            var logins = CreateLogins(name == "damaged" ? PlaceFile.Describe(PlaceFileState.NotReadable) : null);
            var shell = CreateShell(logins: logins);
            shell.Go(PageKind.Logins);
            switch (name)
            {
                case "place" or "long":
                    logins.Rows.First(row => row.IsRemembered && (name == "place" ? row.Login.Name == "Harbour VPN" : row.Login.Name == LongName)).IsOpen = true;
                    break;
                case "forgot" when logins.Rows.FirstOrDefault(row => row.Login.Name == "Harbour VPN") is { } row:
                    row.ForgetCommand.Execute(null);
                    break;
                case "forgot":
                    _places.Remember(new Place(@"C:\Program Files\Harbour VPN\harbourvpn.exe", "Harbour"), "vpn", "Harbour VPN", wasAll: true);
                    logins.Refresh();
                    logins.Rows.First(row => row.Login.Name == "Harbour VPN").ForgetCommand.Execute(null);
                    break;
                case "search":
                    logins.Filter = "LEDGER ";
                    break;
                case "none-found":
                    logins.Filter = "payroll";
                    break;
            }

            return new ShellView(shell);
        }, name == "small" ? 760 : 960, name == "small" ? 448 : 612);
    }

    [Fact]
    public void LoginsSaysWhereEachOneIsTypedAndFromWhereItIsKnown()
    {
        KnowSomeLogins();
        var rows = CreateLogins().Rows;
        Assert.Equal(
        [
            ("Accounts portal", "Title contains “Accounts portal”", "Shows the list first", "From Bitwarden"),
            ("Harbour Street Books, till", "chrome", "Shows the list first", "Remembered"),
            ("Harbour VPN", "harbourvpn", "Types at once", "Remembered"),
            ("Ledger Desk, auditor", "ledgerdesk", "Shows the list first", "Remembered"),
            ("Ledger Desk, main books", "ledgerdesk, “Ledger Desk 8 - Sign in”", "Shows the list first", "Your rule"),
        ], rows.Select(row => (row.Login.Name, row.Where, row.Login.How, row.From)));
        Assert.Equal(@"C:\Program Files\Harbour VPN\harbourvpn.exe, window “Harbour VPN”. Last typed today, 09:50.".Replace("09:50", Now.LocalDateTime.ToString("t")), rows[2].Details);
        Assert.False(rows[1].CanTypeAtOnce);
        Assert.Equal([null, null, null, null, "More than one login fits this window."], rows.Select(row => row.Login.Reason));
    }

    [Fact]
    public void ForgetTakesItAwayAndUndoBringsItBack()
    {
        KnowSomeLogins();
        var logins = CreateLogins();
        var place = _places.Places.First(place => place.Place.Program == "harbourvpn").Place;
        logins.Rows.First(row => row.Login.Name == "Harbour VPN").ForgetCommand.Execute(null);
        Assert.Empty(_places.Find(place));
        Assert.DoesNotContain(logins.Rows, row => row.Login.Name == "Harbour VPN");
        Assert.Equal("VaultHand has forgotten “Harbour VPN” for harbourvpn. The next press there asks again.", logins.ForgottenText);

        logins.UndoCommand.Execute(null);
        Assert.Equal("Harbour VPN", Assert.Single(_places.Find(place)).Titles[0]);
        Assert.Contains(logins.Rows, row => row.Login.Name == "Harbour VPN");
        Assert.Null(logins.ForgottenText);

        // Leaving the page makes it final.
        logins.Rows.First(row => row.Login.Name == "Harbour VPN").ForgetCommand.Execute(null);
        logins.Leave();
        logins.UndoCommand.Execute(null);
        Assert.Empty(_places.Find(place));
    }

    [Fact]
    public void TheTwoSwitchesAreRemembered()
    {
        KnowSomeLogins();
        var logins = CreateLogins();
        var before = logins.Rows;
        var row = before.First(row => row.Login.Name == "Harbour VPN");
        row.IsOpen = true;
        row.TypesAtOnce = false;
        row.PressesEnter = false;

        var saved = Assert.Single(_places.Find(row.Login.Memory!.Value.Place));
        Assert.Equal((false, false), (saved.TypesAtOnce, saved.PressesEnter));
        Assert.Equal(("Shows the list first", true), (row.Login.How, row.IsOpen));

        // Nobody loses the keyboard in the list because of a switch or because a minute has passed.
        _state.Refresh();
        Assert.Same(before, logins.Rows);

        row.ShowAsRuleCommand.Execute(null);
        var rule = Assert.Single(_rules);
        Assert.Equal((@"^Harbour\ VPN$", "^harbourvpn$", "{USERNAME}{TAB}{PASSWORD}"), (rule.Title, rule.Process, rule.Sequence));
    }

    [Fact]
    public void WhatTheSearchCoversIsSaved()
    {
        KnowSomeLogins();
        var logins = CreateLogins();
        Assert.Equal(SearchCover.AllLogins, logins.Cover.Cover);
        logins.Cover = LoginsViewModel.Covers[2];
        Assert.Equal((SearchCover.RulesOnly, 1), (_settings.SearchCover, _saves));
        Assert.StartsWith("Not used", logins.Rows.First(row => row.Login.Name == "Harbour VPN").Login.How);
    }

    [Theory]
    [InlineData(@"^Ledger\ Desk\ 8$", null, "“Ledger Desk 8”")]
    [InlineData("Ledger Desk", null, "Title contains “Ledger Desk”")]
    [InlineData("Ledger (Desk|Till)", null, "Title fits Ledger (Desk|Till)")]
    [InlineData(@"^\d+$", "^ledger$", @"ledger, title fits ^\d+$")]
    [InlineData("Desk", "ledger", "Programs with “ledger”, title contains “Desk”")]
    [InlineData(null, @"^a\.b$", "a.b")]
    [InlineData(@"^a\$", "x", @"Programs with “x”, title fits ^a\$")]
    public void RulesAreSaidInWords(string? title, string? process, string text)
    {
        Assert.Equal(text, RuleText.Describe(new AutoTypeCustomField { Title = title, Process = process }));
    }

    [Fact]
    public void OldRulesAreSaidInWordsToo()
    {
        Assert.Equal("ledger", RuleText.Describe(new AutoTypeCustomField { Target = "^ledger$", Type = TargetTypes.Process }));
        Assert.Equal("Class Main", RuleText.Describe(new AutoTypeCustomField { Target = "^Main$", Type = TargetTypes.Class }));
        Assert.Equal("“Ledger”", RuleText.Describe(new AutoTypeCustomField { Target = "^Ledger$" }));
        Assert.Equal("Class Main", RuleText.Describe(new AutoTypeCustomField { Class = "Main" }));
        Assert.Equal("No window", RuleText.Describe(new AutoTypeCustomField()));
        Assert.True(RuleText.LooksOnlyAtTitle(new AutoTypeCustomField { Target = "^Ledger$" }));
        Assert.True(RuleText.LooksOnlyAtTitle(new AutoTypeCustomField { Title = "Ledger", ExcludeProcess = "chrome" }));
        Assert.False(RuleText.LooksOnlyAtTitle(new AutoTypeCustomField { Title = "Ledger", Class = "Main" }));
        Assert.False(RuleText.LooksOnlyAtTitle(new AutoTypeCustomField { Target = "x", Type = TargetTypes.Process }));
        Assert.False(RuleText.LooksOnlyAtTitle(new AutoTypeCustomField()));
    }

    [Fact]
    public void LastPressTellsEachResultAndWaitingIsNone()
    {
        Assert.Null(LastPress.Create(new HotkeyResult(HotkeyOutcome.WaitingForCode, new Window(1, 2, 3), "x"), Now));
        foreach (var outcome in Enum.GetValues<HotkeyOutcome>().Where(outcome => outcome != HotkeyOutcome.WaitingForCode))
        {
            var press = Press(outcome, title: "", typing: outcome == HotkeyOutcome.Stopped ? new TypingResult(TypingEnd.UserInput, HasTyped: false) : null);
            Assert.NotEmpty(press.Headline);
            Assert.Contains("without a title", press.GetDetail(Now));
        }

        foreach (var end in Enum.GetValues<TypingEnd>())
        {
            Assert.StartsWith("Only a part was typed, because ", Press(HotkeyOutcome.Stopped, typing: new TypingResult(end, HasTyped: true)).Headline);
        }
    }

    [Fact]
    public void ButtonsAndSwitchesOfHomeWork()
    {
        Ui.Run(() =>
        {
            KnowSomeLogins();
            _state.Set(AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected));
            var home = CreateHome();
            using var shown = new Shown(new ShellView(CreateShell(home)), 960, 612);
            shown.Click("Sign in again");
            shown.Click("Try once more");
            Assert.Equal([AppAction.SignIn, AppAction.GetLogins], _run);

            // The keyboard stays on a button when only the time has passed.
            var button = shown.Button("Try once more");
            _clock.Advance(TimeSpan.FromMinutes(1));
            _state.Refresh();
            Ui.Settle();
            Assert.Same(button, shown.Button("Try once more"));

            Ui.Find<CheckBox>(shown.View).Single(box => box.IsVisible).IsChecked = false;
            Assert.False(_state.Situation.IsOn);
        });
    }

    [Fact]
    public void MenuGoesFromPageToPageAndGetsNarrow()
    {
        Ui.Run(() =>
        {
            KnowSomeLogins();
            var shell = CreateShell();
            using var shown = new Shown(new ShellView(shell), 960, 612);
            var menu = Ui.Find<ListBox>(shown.View).First();
            Assert.Equal(6, menu.Items.Count);
            menu.SelectedIndex = 1;
            Ui.Settle();
            Assert.Equal(PageKind.Logins, shell.Page.Kind);
            Assert.Contains("Harbour VPN", Ui.Texts(shown.View));
            Assert.Contains("Ready", Ui.Texts(shown.View));
            Assert.False(shell.IsNarrow);

            shown.Resize(760, 448);
            Assert.True(shell.IsNarrow);
            Assert.DoesNotContain("About and updates", Ui.Texts(shown.View));
        });
    }

    /// <summary>Where the keyboard is has to be seen on everything that it can reach.</summary>
    [Theory]
    [InlineData("main")]
    [InlineData("button")]
    [InlineData("switch")]
    [InlineData("menu")]
    [InlineData("field")]
    [InlineData("choice")]
    public void TheFocusIsDrawn(string name)
    {
        KnowSomeLogins();
        _state.Set(AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected));
        Ui.Draw($"focus-{name}", () =>
        {
            var shell = CreateShell();
            shell.Go(name is "field" or "choice" ? PageKind.Logins : PageKind.Home);
            return new ShellView(shell);
        }, 960, 612, then: view =>
        {
            Control control = name switch
            {
                "main" => Ui.Find<Button>(view).First(button => button.IsVisible && button.Content as string == "Sign in again"),
                "button" => Ui.Find<Button>(view).First(button => button.IsVisible && button.Content as string == "Try once more"),
                "switch" => Ui.Find<CheckBox>(view).First(box => box.IsVisible),
                "menu" => Ui.Find<ListBoxItem>(view).First(item => item.IsVisible),
                "field" => Ui.Find<TextBox>(view).First(box => box.IsVisible),
                _ => Ui.Find<ComboBox>(view).Single(),
            };
            Assert.True(control.Focus() && control.IsKeyboardFocused);
            return null;
        });
    }

    [Fact]
    public void TheOpenChoiceIsDrawn()
    {
        KnowSomeLogins();
        Ui.Draw("logins-choice", () =>
        {
            var shell = CreateShell();
            shell.Go(PageKind.Logins);
            return new ShellView(shell);
        }, 960, 612, then: view =>
        {
            var box = Ui.Find<ComboBox>(view).Single();
            box.IsDropDownOpen = true;
            Ui.Settle();
            var list = (FrameworkElement)((Popup)box.Template.FindName("PART_Popup", box)).Child;

            // It is wider than the box, which stands at the right edge of the window.
            Assert.InRange(list.PointToScreen(new Point(list.ActualWidth, 0)).X - box.PointToScreen(new Point(box.ActualWidth, 0)).X, -1, 1);
            return list;
        });
    }

    [Fact]
    public void CoverListHasAWordForEachChoice()
    {
        Ui.Run(() =>
        {
            KnowSomeLogins();
            var shell = CreateShell();
            shell.Go(PageKind.Logins);
            using var shown = new Shown(new ShellView(shell), 960, 612);
            var box = Ui.Find<ComboBox>(shown.View).Single();
            box.IsDropDownOpen = true;
            Ui.Settle();
            var popup = (Popup)box.Template.FindName("PART_Popup", box);
            Assert.Contains("New programs work at once. Suggested.", Ui.Texts(popup.Child));
            box.SelectedIndex = 1;
            box.IsDropDownOpen = false;
            Assert.Equal(SearchCover.Favourites, _settings.SearchCover);
        });
    }

    public static TheoryData<string> TrayStates => ["ready", "off", "refused", "offline", "first", "question"];

    [Theory]
    [MemberData(nameof(TrayStates))]
    public void TrayMenuShowsEachState(string name)
    {
        AppSituation situation = name switch
        {
            "off" => Good with { IsOn = false },
            "refused" => AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected),
            "offline" => AppStatusTests.Retrying(BitwardenFailureKind.NetworkUnavailable) with { LastSuccess = Today },
            "first" => Good with { Sync = new SyncStatus(SyncState.NotConfigured), Logins = null, LastSuccess = null },
            "question" => Good with { Sync = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.HttpNotConfirmed, "x", Question: new PlainHttpQuestion("vault.example.com")) },
            _ => Good,
        };
        Ui.Draw($"tray-{name}", () => new TrayMenuView(new TrayMenuViewModel(AppStatus.Create(situation, Now), situation.IsOn, () => { }, _ => { }, _ => { }, () => { })));
    }

    [Fact]
    public void TrayMenuClosesBeforeItActs()
    {
        var order = new List<string>();
        var model = new TrayMenuViewModel(AppStatus.Create(AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected), Now), isOn: true,
            () => order.Add("open"), isOn => order.Add($"turn {isOn}"), action => order.Add(action.ToString()), () => order.Add("exit"));
        model.Chosen += (_, _) => order.Add("close");
        model.ProblemCommand.Execute(null);
        model.Items.ToList().ForEach(item => item.Command.Execute(null));
        Assert.Equal(["close", "SignIn", "close", "open", "close", "turn False", "close", "GetLogins", "close", "exit"], order);
    }

    [Fact]
    public void EachMarkAtTheClockLooksDifferentOnBothTaskbars()
    {
        Ui.Run(() =>
        {
            foreach (var isDark in new[] { false, true })
            {
                foreach (var size in new[] { 16, 20, 24, 32 })
                {
                    var pictures = Enum.GetValues<TrayMark>().Select(mark =>
                    {
                        using var icon = TrayDrawing.CreateIcon(mark, size, isDark);
                        Assert.Equal(size, icon.Width);
                        var pixels = new byte[size * size * 4];
                        TrayDrawing.Render(size, context => TrayDrawing.Draw(context, mark, size, isDark)).CopyPixels(pixels, size * 4, 0);
                        return Convert.ToHexString(pixels);
                    });
                    Assert.Equal(4, pictures.Distinct().Count());
                }
            }
        });
        Ui.Draw("tray-icons", () =>
        {
            var all = new StackPanel();
            foreach (var isDark in new[] { true, false })
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(isDark ? Color.FromRgb(0x1C, 0x1F, 0x1E) : Color.FromRgb(0xED, 0xF0, 0xEE)) };
                foreach (var mark in Enum.GetValues<TrayMark>())
                {
                    foreach (var size in new[] { 48, 24, 16 })
                    {
                        row.Children.Add(new Image { Source = TrayDrawing.Render(size, context => TrayDrawing.Draw(context, mark, size, isDark)), Width = size, Height = size, Margin = new Thickness(10) });
                    }
                }

                all.Children.Add(row);
            }

            all.Children.Add(new AppMark { Size = 128, HorizontalAlignment = HorizontalAlignment.Left });
            return all;
        }, scale: 1);
    }

    [Fact]
    public void WindowComesBackWhereItWasAsFarAsThereIsRoom()
    {
        var area = new Int32Rect(0, 0, 1920, 1032);
        var screen = new Screen(area, area, 1.5);
        Assert.Equal(new Int32Rect(240, 57, 1440, 918), Screens.PlaceWindow(screen, null, 960, 612));
        Assert.Equal(new Int32Rect(100, 50, 1000, 700), Screens.PlaceWindow(screen, new WindowPlace(100, 50, 1000, 700, false), 960, 612));

        // The screen on the right is gone, and this one is smaller.
        Assert.Equal(new Int32Rect(920, 332, 1000, 700), Screens.PlaceWindow(screen, new WindowPlace(3000, 900, 1000, 700, false), 960, 612));
        Assert.Equal(new Int32Rect(0, 0, 1920, 1032), Screens.PlaceWindow(screen, new WindowPlace(-50, -50, 2500, 1400, false), 960, 612));

        var small = new Int32Rect(0, 0, 1366, 720);
        Assert.Equal(new Int32Rect(0, 0, 1366, 720), Screens.PlaceWindow(new Screen(small, small, 1.5), null, 960, 612));
    }

    [Fact]
    public void ClosingTheWindowOnlyHidesIt()
    {
        Ui.Run(() =>
        {
            KnowSomeLogins();
            var window = new ShellWindow(CreateShell(), _settings, _ => _saves++);
            var hidden = 0;
            window.Hidden += (_, _) => hidden++;
            window.Open(PageKind.Logins);
            Ui.Settle();
            Assert.True(window.IsVisible);
            window.Close();
            Assert.Equal((false, 1), (window.IsVisible, hidden));
            Assert.NotNull(_settings.WindowPlace);

            window.Open();
            Assert.True(window.IsVisible);

            // The end of the program is no closing by the user.
            window.End();
            Assert.Equal((false, 1), (window.IsVisible, hidden));
            Assert.Throws<InvalidOperationException>(window.Show);
        });
    }

    [Fact]
    public void ASecondStartOpensTheFirst()
    {
        var folder = $"autotype-test-{Guid.NewGuid():N}";
        using var asked = new SemaphoreSlim(0);
        var first = SingleCopy.TryStart(folder, TimeSpan.Zero)!;
        first.OpenAsked += (_, _) => asked.Release();
        Assert.Null(StartElsewhere(folder.ToUpperInvariant(), TimeSpan.Zero));
        Assert.True(asked.Wait(TimeSpan.FromSeconds(10)));

        // Another folder is another copy.
        Assert.Equal("started", StartElsewhere($"{folder}-2", TimeSpan.Zero));
        Assert.False(asked.Wait(TimeSpan.FromMilliseconds(100)));

        // After a restart the new one waits until the old one is gone.
        string? result = null;
        var next = new Thread(() => result = StartElsewhere(folder, TimeSpan.FromSeconds(20)));
        next.Start();
        Assert.False(next.Join(TimeSpan.FromMilliseconds(200)));
        first.Dispose();
        Assert.True(next.Join(TimeSpan.FromSeconds(10)));
        Assert.Equal("started", result);

        static string? StartElsewhere(string folder, TimeSpan wait)
        {
            string? result = null;
            var thread = new Thread(() =>
            {
                using var copy = SingleCopy.TryStart(folder, wait);
                result = copy is null ? null : "started";
            });
            thread.Start();
            thread.Join();
            return result;
        }
    }

    /// <summary>A view in a window of the hidden desktop, for clicks.</summary>
    internal sealed class Shown : IDisposable
    {
        private readonly System.Windows.Window _window;

        public Shown(FrameworkElement view, double width, double height)
        {
            View = view;
            _window = new System.Windows.Window { Content = view, Width = width, Height = height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            _window.Show();
            Ui.Settle();
        }

        public FrameworkElement View { get; }

        public void Resize(double width, double height)
        {
            (_window.Width, _window.Height) = (width, height);
            Ui.Settle();
        }

        public Button Button(string text) => Ui.Find<Button>(View).First(button => button.IsVisible && button.Content as string == text);

        public void Click(string text)
        {
            ((IInvokeProvider)new ButtonAutomationPeer(Button(text)).GetPattern(PatternInterface.Invoke)!).Invoke();
            Ui.Settle();
        }

        public void Dispose() => _window.Close();
    }
}
