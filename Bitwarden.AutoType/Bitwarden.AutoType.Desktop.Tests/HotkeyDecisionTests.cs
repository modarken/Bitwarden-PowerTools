using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.Models;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The table of the plan: what a press of the hotkey does, and in which order that is decided.</summary>
public class HotkeyDecisionTests
{
    private const string Standard = "{USERNAME}{TAB}{PASSWORD}{ENTER}";
    private const string First = "{USERNAME}{TAB}{PASSWORD}";

    private static readonly LoginIndex Index = LoginIndex.Create(
        [Cipher("1", "Ledger Desk"), Cipher("2", "Harbour VPN", isFavourite: true), Cipher("3", "Payroll")], _ => text => text);

    private static readonly HotkeySituation Plain = new() { Index = Index, Title = "Welcome", Program = "someprogram" };

    [Fact]
    public void TheFirstLineThatAppliesEndsIt()
    {
        var all = Plain with { IsBusy = true, IsOn = false, IsOwnWindow = true, Elevation = ElevationNeed.Yes, Index = null, Cover = SearchCover.RulesOnly };
        Assert.Equal(HotkeyStep.ShowWhatIsOpen, HotkeyDecision.Decide(all).Step);
        Assert.Equal(HotkeyStep.Nothing, HotkeyDecision.Decide(all = all with { IsBusy = false }).Step);
        Assert.Equal(HotkeyStep.Nothing, HotkeyDecision.Decide(all with { IsOn = true }).Step);
        Assert.Equal(HotkeyStep.Nothing, HotkeyDecision.Decide(all with { IsOwnWindow = false }).Step);
        Assert.Equal(HotkeyStep.SayAdministrator, HotkeyDecision.Decide(all = all with { IsOn = true, IsOwnWindow = false }).Step);
        Assert.Equal(HotkeyStep.SayAdministrator, HotkeyDecision.Decide(all with { Elevation = ElevationNeed.Unknown }).Step);
        Assert.Equal(HotkeyStep.SayNoLogins, HotkeyDecision.Decide(all = all with { Elevation = ElevationNeed.No }).Step);
        Assert.Equal(HotkeyStep.SayNoMatch, HotkeyDecision.Decide(all = all with { Index = Index }).Step);
        Assert.Equal(HotkeyStep.Choose, HotkeyDecision.Decide(all with { Cover = SearchCover.AllLogins }).Step);
    }

    [Theory]
    [InlineData("rule", "someprogram", HotkeyStep.Type)]
    [InlineData("rule", "chrome", HotkeyStep.Type)]
    [InlineData("path mark", "someprogram", HotkeyStep.Type)]
    [InlineData("path mark", "chrome", HotkeyStep.Choose)]
    [InlineData("title mark", "someprogram", HotkeyStep.Choose)]
    [InlineData("title mark, picked here", "someprogram", HotkeyStep.Type)]
    [InlineData("title mark, picked here", "msedge", HotkeyStep.Choose)]
    [InlineData("remembered", "someprogram", HotkeyStep.Type)]
    [InlineData("remembered, other title", "someprogram", HotkeyStep.Choose)]
    [InlineData("remembered, only a piece", "someprogram", HotkeyStep.Choose)]
    [InlineData("remembered, not at once", "someprogram", HotkeyStep.Choose)]
    [InlineData("remembered", "Chrome", HotkeyStep.Choose)]
    [InlineData("remembered", "WindowsTerminal", HotkeyStep.Choose)]
    [InlineData("remembered", "putty", HotkeyStep.Choose)]
    [InlineData("remembered", "ApplicationFrameHost", HotkeyStep.Choose)]
    [InlineData("guess", "ledgerdesk", HotkeyStep.Choose)]
    public void OneKnownLoginTypesAtOnceOnlyIfItIsSure(string source, string program, HotkeyStep expected)
    {
        var picked = new RememberedLogin("1") { Titles = ["Welcome"] };
        var situation = Plain with { Program = program };
        situation = source switch
        {
            "rule" => situation with { Rules = [Rule("1")] },
            "path mark" => situation with { Marks = [new(Index.Find("1")!, IsForPath: true)] },
            "title mark" => situation with { Marks = [new(Index.Find("1")!, IsForPath: false)] },
            "title mark, picked here" => situation with { Marks = [new(Index.Find("1")!, IsForPath: false)], Remembered = [picked] },
            "remembered" => situation with { Remembered = [picked] },
            "remembered, other title" => situation with { Remembered = [picked with { Titles = ["Another"] }] },
            "remembered, only a piece" => situation with { Remembered = [picked with { Titles = [] }] },
            "remembered, not at once" => situation with { Remembered = [picked with { TypesAtOnce = false }] },
            _ => situation,
        };

        var decision = HotkeyDecision.Decide(situation);

        Assert.Equal(expected, decision.Step);
        if (expected == HotkeyStep.Type)
        {
            Assert.Equal(("1", Standard, false), (decision.Row!.Login.Id, decision.Row.Sequence, decision.Row.IsFirstTime));
        }
        else
        {
            // Whatever is known or guessed stands on top.
            Assert.Equal("1", decision.Request!.Known.Concat(decision.Request.Guesses).First().Login.Id);
        }
    }

    /// <summary>One pick there must never make the next press type at once: the same window asks for many servers.</summary>
    [Theory]
    [InlineData("mstsc")]
    [InlineData("msrdc")]
    [InlineData("vmconnect")]
    [InlineData("vncviewer")]
    [InlineData("TeamViewer")]
    [InlineData("AnyDesk")]
    [InlineData("wfica32")]
    [InlineData("ssh")]
    [InlineData("javaw")]
    [InlineData("librewolf")]
    [InlineData("iexplore")]
    [InlineData("CredentialUIBroker")]
    [InlineData("credentialuibroker")]
    public void ProgramsForManyTargetsAlwaysShowTheList(string program)
    {
        var picked = new RememberedLogin("1") { Titles = ["Welcome"] };
        var situation = Plain with { Program = program, Remembered = [picked] };
        Assert.Equal("1", Choose(situation).Known[0].Login.Id);
        Assert.Equal("1", Choose(situation with { Remembered = [], Marks = [new(Index.Find("1")!, IsForPath: true)] }).Known[0].Login.Id);

        // Also not for the next part of a sequence with {NEXT}.
        var index = CreateIndex("{USERNAME}{NEXT}{PASSWORD}");
        var next = new RecentRun("1", Piece.All, "{USERNAME}{NEXT}{PASSWORD}", NextPress: 1, "Welcome");
        Assert.Equal(Piece.Password, Choose(situation with { Index = index, Recent = next }).Piece);
        Assert.Equal(HotkeyStep.Type, HotkeyDecision.Decide(situation with { Index = index, Recent = next, Program = "someprogram" }).Step);
    }

    /// <summary>A rule can type at once there too, so the sentence would be wrong with one.</summary>
    [Fact]
    public void TheListSaysWhereItAlwaysComesFirst()
    {
        const string Always = "Fit this window. In this program the list always comes first.";
        var situation = Plain with { Remembered = [new("1") { Titles = ["Welcome"] }] };
        Assert.Equal(Always, Choose(situation with { Program = "chrome" }).KnownHeading);
        Assert.Equal("Fit this window", Choose(situation with { Program = "chrome", Rules = [Rule("2")] }).KnownHeading);
        Assert.Equal("Fit this window", Choose(situation with { Remembered = [new("1") { Titles = ["Another"] }] }).KnownHeading);
    }

    /// <summary>The user switched it off, and "Rules only" is no reason to forget that.</summary>
    [Theory]
    [InlineData(SearchCover.AllLogins)]
    [InlineData(SearchCover.RulesOnly)]
    public void ALoginThatShallNotTypeAtOnceNeverDoes(SearchCover cover)
    {
        var situation = Plain with { Cover = cover, Marks = [new(Index.Find("1")!, IsForPath: true)] };
        Assert.Equal(HotkeyStep.Type, HotkeyDecision.Decide(situation).Step);
        Assert.Equal(HotkeyStep.Choose, HotkeyDecision.Decide(situation with { Remembered = [new("1") { TypesAtOnce = false }] }).Step);
    }

    [Fact]
    public void AnEmptyTitleNeverCountsAsTheSame()
    {
        Assert.Equal(HotkeyStep.Choose, HotkeyDecision.Decide(Plain with { Title = "", Remembered = [new("1") { Titles = [""] }] }).Step);
    }

    [Fact]
    public void EnterComesFromTheSecondRunOn()
    {
        var first = Choose(Plain).Searched[0];
        Assert.Equal((First, true), (first.Sequence, first.IsFirstTime));

        var piece = Choose(Plain with { Remembered = [new("1")] }).Known[0];
        Assert.Equal((First, true), (piece.Sequence, piece.IsFirstTime));

        var second = Choose(Plain with { Remembered = [new("1") { Titles = ["Another"] }] }).Known[0];
        Assert.Equal((Standard, false), (second.Sequence, second.IsFirstTime));

        var never = HotkeyDecision.Decide(Plain with { Remembered = [new("1") { Titles = ["Welcome"], PressesEnter = false }] }).Row!;
        Assert.Equal((First, false), (never.Sequence, never.IsFirstTime));

        var titleMark = Choose(Plain with { Marks = [new(Index.Find("1")!, IsForPath: false)] }).Known[0];
        Assert.Equal((First, true), (titleMark.Sequence, titleMark.IsFirstTime));
    }

    [Fact]
    public void ALoginFromTwoSourcesCountsOnceAndTheRuleDecides()
    {
        var decision = HotkeyDecision.Decide(Plain with
        {
            Rules = [Rule("1") with { Sequence = "rule" }],
            Marks = [new(Index.Find("1")!, IsForPath: false), new(Index.Find("1")!, IsForPath: true)],
            Remembered = [new("1") { Titles = ["Welcome"], PressesEnter = false }],
        });

        Assert.Equal((HotkeyStep.Type, LoginOrigin.Rule, "rule"), (decision.Step, decision.Row!.Origin, decision.Row.Sequence));
        Assert.Equal(LoginOrigin.Bitwarden, HotkeyDecision.Decide(Plain with { Marks = [new(Index.Find("1")!, true)], Remembered = [new("1") { Titles = ["Welcome"] }] }).Row!.Origin);
    }

    [Fact]
    public void ASecondKnownLoginAsks()
    {
        var used = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var request = Choose(Plain with
        {
            Rules = [Rule("1")],
            Remembered = [new("3") { Titles = ["Welcome"] }, new("2") { Titles = ["Welcome"] }, new("gone") { Titles = ["Welcome"] }],
            GetLastUse = id => id switch { "2" => used.AddDays(1), "3" => used, _ => null },
        });

        // The last one used is first, and a login that is no longer in the vault is not offered.
        Assert.Equal(["2", "3", "1"], request.Known.Select(row => row.Login.Id));
        Assert.Empty(request.Guesses);
        Assert.Same(request.Known[0], request.Searched.Single(row => row.Login.Id == "2"));
        Assert.Equal(["1", "2", "3"], request.Searched.Select(row => row.Login.Id).Order());
    }

    [Fact]
    public void TheSettingOfTheSearch()
    {
        var remembered = Plain with { Title = "Ledger Desk", Remembered = [new("3") { Titles = ["Ledger Desk"] }] };

        var favourites = Choose(remembered with { Cover = SearchCover.Favourites, Title = "Ledger Desk and Harbour VPN" });
        Assert.Equal("3", Assert.Single(favourites.Known).Login.Id); // known ones are always offered
        Assert.Equal("2", Assert.Single(favourites.Guesses).Login.Id);
        Assert.Equal("2", Assert.Single(favourites.Searched).Login.Id);
        Assert.Equal(("your 1 favourite", "Favourites"), (favourites.SearchedWords, favourites.SearchedHeading));
        Assert.Equal("all 3 logins", Choose(Plain).SearchedWords);

        Assert.Equal(HotkeyStep.SayNoMatch, HotkeyDecision.Decide(remembered with { Cover = SearchCover.RulesOnly }).Step);
        var rules = Choose(remembered with { Cover = SearchCover.RulesOnly, Rules = [Rule("1"), Rule("2")] });
        Assert.Equal(["1", "2"], rules.Known.Select(row => row.Login.Id));
        Assert.Equal(rules.Known, rules.Searched);
        Assert.Empty(rules.Guesses);
    }

    [Theory]
    [InlineData(PieceKind.UserName, "1", PieceKind.Password)]
    [InlineData(PieceKind.Password, "1", PieceKind.Password)]
    [InlineData(PieceKind.Password, "code", PieceKind.Code)]
    [InlineData(PieceKind.All, "code", PieceKind.Code)]
    [InlineData(PieceKind.All, "1", PieceKind.Password)]
    [InlineData(PieceKind.Code, "code", PieceKind.All)]
    [InlineData(PieceKind.Field, "code", PieceKind.Password)]
    [InlineData(PieceKind.PreviousPassword, "1", PieceKind.Password)]
    [InlineData(PieceKind.UserName, "only name", PieceKind.All)]
    public void SecondPressOffersTheNextPiece(PieceKind typed, string id, PieceKind expected)
    {
        var index = LoginIndex.Create(
            [Cipher("1", "Ledger"), Cipher("code", "With code", change: c => c.Login!.Totp = "SECRET"), Cipher("only name", "Name", change: c => c.Login!.Password = null)], _ => text => text);
        var other = new RememberedLogin("1") { Titles = ["Welcome"] };
        var decision = HotkeyDecision.Decide(new HotkeySituation
        {
            Index = index, Title = "Second page", Program = "someprogram", Remembered = [other, new(id)], Recent = new RecentRun(id, new Piece(typed), Standard),
        });

        Assert.Equal(HotkeyStep.Choose, decision.Step);
        Assert.Equal((id, true), (decision.Request!.Known[0].Login.Id, decision.Request.Known[0].IsJustTyped));
        Assert.Equal(expected, decision.Request.Piece.Kind);
    }

    [Fact]
    public void SecondPressOpensTheListAlsoForARule()
    {
        var rule = Rule("1");
        var situation = Plain with { Rules = [rule], Recent = new RecentRun("1", Piece.All, Standard) };
        Assert.Equal(Piece.Password, Choose(situation).Piece);
        Assert.Equal(HotkeyStep.Type, HotkeyDecision.Decide(situation with { Recent = new RecentRun("gone", Piece.All, Standard) }).Step);

        // {NEXT}: each press types a part, as long as the same rule fits.
        rule = rule with { Sequence = "{USERNAME}{NEXT}{PASSWORD}" };
        situation = situation with { Rules = [rule, Rule("2")], Recent = new RecentRun("1", Piece.All, rule.Sequence, NextPress: 1) };
        var next = HotkeyDecision.Decide(situation);
        Assert.Equal((HotkeyStep.Type, rule, 1), (next.Step, next.Row, next.Press));
        Assert.Equal(HotkeyStep.Choose, HotkeyDecision.Decide(situation with { Rules = [Rule("1"), Rule("2")] }).Step);
    }

    /// <summary>Without a rule, only the same window gets the next part at once.</summary>
    [Theory]
    [InlineData("Welcome", true, HotkeyStep.Type)]
    [InlineData("A quite other window", true, HotkeyStep.Choose)]
    [InlineData("", true, HotkeyStep.Choose)]
    [InlineData("Welcome", false, HotkeyStep.Choose)]
    public void TheNextPartOfALoginWithoutARule(string title, bool typesAtOnce, HotkeyStep expected)
    {
        const string Own = "{USERNAME}{ENTER}{NEXT}{PASSWORD}{ENTER}";
        var decision = HotkeyDecision.Decide(new HotkeySituation
        {
            // A login with a code: the sequence says that the password is next, and not the code.
            Index = CreateIndex(Own, "SECRET"), Title = title, Program = "someprogram",
            Remembered = [new("1") { TypesAtOnce = typesAtOnce }], Recent = new RecentRun("1", Piece.All, "{USERNAME}{NEXT}{PASSWORD}", NextPress: 1, title.Length > 0 ? "Welcome" : ""),
        });

        Assert.Equal(expected, decision.Step);
        if (expected == HotkeyStep.Type)
        {
            Assert.Equal(("{USERNAME}{NEXT}{PASSWORD}", 1), (decision.Row!.Sequence, decision.Press));
        }
        else
        {
            Assert.Equal((Piece.Password, true), (decision.Request!.Piece, decision.Request.Known[0].IsJustTyped));
        }
    }

    [Theory]
    [InlineData("{FIELD:pin}{ENTER}", PieceKind.Field)]
    [InlineData("{TAB}{TOTP}", PieceKind.Code)]
    [InlineData("{ENTER}", PieceKind.Code)] // nothing of the login, so as after any other run
    public void TheListProposesWhatTheSequenceHasNext(string next, PieceKind expected)
    {
        var login = CreateIndex(null, "SECRET").Find("1")!;
        Assert.Equal(expected, new RecentRun("1", Piece.All, "{USERNAME}{NEXT}" + next, NextPress: 1).GetNextPiece(login).Kind);
    }

    /// <summary>A rule typed page 1, and its title does not fit page 2. Another login was picked there earlier.</summary>
    [Fact]
    public void AnotherLoginIsNotTypedAtOnceRightAfterARun()
    {
        var other = new RememberedLogin("2") { Titles = ["Welcome"] };
        var situation = Plain with { Remembered = [other], Recent = new RecentRun("1", Piece.UserName, Standard) };
        var request = Choose(situation);
        Assert.Equal(["1", "2"], request.Known.Select(row => row.Login.Id));
        Assert.Equal((Piece.Password, true, First), (request.Piece, request.Known[0].IsJustTyped, request.Known[0].Sequence));
        Assert.Equal(["2"], Choose(situation with { Recent = new RecentRun("gone", Piece.All, Standard) }).Known.Select(row => row.Login.Id));

        // A mark of Bitwarden with the path neither, also when only rules are searched. A rule for page 2 does.
        var marked = situation with { Remembered = [], Marks = [new(Index.Find("2")!, IsForPath: true)] };
        Assert.Equal(["1", "2"], Choose(marked).Known.Select(row => row.Login.Id));
        Assert.Equal(["2"], Choose(marked with { Cover = SearchCover.RulesOnly }).Known.Select(row => row.Login.Id));
        Assert.Equal("2", HotkeyDecision.Decide(situation with { Remembered = [], Rules = [Rule("2")] }).Row!.Login.Id);

        // After the two minutes it is typed at once again.
        Assert.Equal("2", HotkeyDecision.Decide(situation with { Recent = null }).Row!.Login.Id);
    }

    [Fact]
    public void TheLastRunCountsForTwoMinutesInTheSameProgram()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var recent = new RecentRuns(clock);
        var run = new RecentRun("1", Piece.UserName, Standard);
        var place = Place.Create(@"C:\Apps\ledger.exe", "Main");
        recent.Note(place, run);
        Assert.Same(run, recent.Find(Place.Create(@"c:\apps\LEDGER.exe", "Dialog")));
        Assert.Null(recent.Find(Place.Create(@"C:\Other\ledger.exe", "Main")));
        Assert.Null(recent.Find(null));

        clock.Advance(RecentRuns.Lifetime - TimeSpan.FromSeconds(1));
        Assert.Same(run, recent.Find(place));
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Null(recent.Find(place));

        recent.Note(place, run);
        recent.Clear();
        Assert.Null(recent.Find(place));
        recent.Note(place, run);
        recent.Note(null, run);
        Assert.Null(recent.Find(place));
    }

    [Fact]
    public void OnlyALoginThatNobodyNamedIsNewHere()
    {
        var mark = new BitwardenMark(Index.Find("2")!, IsForPath: true);
        var request = Choose(Plain with { Rules = [Rule("1")], Marks = [mark] });
        Assert.All(request.Known, row => Assert.False(row.IsNewHere));
        Assert.True(request.Searched.Single(row => row.Login.Id == "3").IsNewHere);
        Assert.True(Choose(Plain with { Marks = [mark with { IsForPath = false }] }).Known[0].IsNewHere);
        Assert.False(Choose(Plain with { Remembered = [new("3")] }).Known[0].IsNewHere);
        Assert.True(Choose(Plain with { Title = "Payroll" }).Guesses[0].IsNewHere);
    }

    [Theory]
    [InlineData("Harbour VPN", "Harbour VPN - Sign in", "anything", true)]
    [InlineData("Harbour VPN", "Connect", "harbourvpn", true)]
    [InlineData("Harbour VPN", "Connect", "vpn", true)]
    [InlineData("Harbour VPN", "Harbourside", "anything", false)]
    [InlineData("HP", "HP tools", "anything", false)]
    [InlineData("Sign in", "Sign in", "anything", false)]
    [InlineData("2024", "Report 2024", "anything", false)]
    [InlineData("Bücherei", "BÜCHEREI: Anmeldung", "anything", true)]
    [InlineData("Work", "Ledger Desk 8", "anything", true, "https://login.ledger-desk.co.uk/start")]
    [InlineData("Work", "Desk", "anything", false, "https://ledger-desk.example")]
    [InlineData("Work", "Connect", "ledgerdesk", true, "ledger-desk.example")]
    [InlineData("Work", "192 168", "anything", false, "http://192.168.0.1/")]
    [InlineData("Work", "Ledger", "anything", false, "apptitle://Ledger")]
    public void GuessesComeFromWholeWords(string name, string title, string program, bool expected, string? address = null)
    {
        var index = LoginIndex.Create([Cipher("1", name, address: address)], _ => text => text);
        Assert.Equal(expected, LoginGuess.Find(index.Logins, title, program).Count == 1);
    }

    [Fact]
    public void AtMostFiveGuessesAndTheLongestFirst()
    {
        var index = LoginIndex.Create([.. Enumerable.Range(1, 9).Select(i => Cipher($"{i}", $"Harbour {i}")), Cipher("best", "Harbour Street")], _ => text => text);
        Assert.Equal(["best", "1", "2", "3", "4"], LoginGuess.Find(index.Logins, "Harbour Street", "x").Select(login => login.Id));
    }

    [Fact]
    public void IndexHasWhatTheListNeedsAndNoSecret()
    {
        var asked = new List<string>();
        var full = Cipher("full", "Name", address: "https://Shop.Example:8443/x");
        full.Reprompt = 1;
        full.Login!.Totp = "SECRET CODE";
        full.Fields = [new() { Name = "Pin", Value = "SECRET FIELD" }, new() { Name = "AutoType:Custom", Value = "SECRET RULE" }, new() { Name = "Empty" }];
        full.PasswordHistory = [new() { Password = "SECRET OLD" }];
        var index = LoginIndex.Create(
            [
                full, null, Cipher("trash", "Trash", change: c => c.DeletedDate = DateTime.UnixEpoch), Cipher("card", "Card", change: c => c.Type = 3),
                Cipher("team", "Team", change: c => c.OrganizationId = "team"), Cipher("broken", "Broken"), Cipher("name", "THROW"),
                Cipher("nothing", "Nothing", change: c => c.Login = new Login()),
            ],
            cipher => cipher.Id == "broken" ? throw new InvalidDataException() : text =>
            {
                asked.Add(text);
                return text == "THROW" ? throw new FormatException() : text;
            });

        var login = Assert.Single(index.Logins);
        Assert.Equal(("full", "Name", "user"), (login.Id, login.Name, login.User));
        Assert.Equal((true, true, true, true), (login.AsksForMasterPassword, login.HasPassword, login.HasCode, login.HasPreviousPassword));
        Assert.Equal(["shop.example"], login.Hosts);
        Assert.Equal(["Pin"], login.FieldNames);
        Assert.Equal(1, index.OrganizationLogins);
        Assert.Same(full, index.FindCipher("full"));
        Assert.DoesNotContain(asked, text => text.StartsWith("SECRET", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("user", true, "{USERNAME}{TAB}{PASSWORD}{ENTER}")]
    [InlineData("user", false, "{USERNAME}{ENTER}")]
    [InlineData("", true, "{PASSWORD}{ENTER}")]
    [InlineData("", false, "{TOTP}{ENTER}")]
    public void TypesAsMuchAsTheLoginHas(string user, bool hasPassword, string expected)
    {
        Assert.Equal(expected, LoginIndex.GetStandardSequence(new LoginInfo("1", "Name", user) { HasPassword = hasPassword, HasCode = true }));
    }

    private static PickerRequest Choose(HotkeySituation situation)
    {
        var decision = HotkeyDecision.Decide(situation);
        Assert.Equal(HotkeyStep.Choose, decision.Step);
        return decision.Request!;
    }

    /// <param name="sequence">For the field "AutoType" of the login 1.</param>
    private static LoginIndex CreateIndex(string? sequence, string? code = null)
    {
        return LoginIndex.Create([Cipher("1", "Ledger", change: c =>
        {
            c.Login!.Totp = code;
            c.Fields = [new() { Name = "AutoType", Value = sequence }, new() { Name = "pin", Value = "SECRET" }];
        })], _ => text => text);
    }

    private static PickerRow Rule(string id) => new(Index.Find(id)!, LoginOrigin.Rule, Standard);

    private static Cipher Cipher(string id, string name, bool isFavourite = false, string? address = null, Action<Cipher>? change = null)
    {
        var cipher = new Cipher
        {
            Id = id, Name = name, Type = 1, Favorite = isFavourite,
            Login = new Login { Username = "user", Password = "SECRET", Uris = address is null ? null : [new() { Uri = address }] },
        };
        change?.Invoke(cipher);
        return cipher;
    }
}
