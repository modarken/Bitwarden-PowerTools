using System.Windows;
using System.Windows.Input;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The list after the hotkey. All logins are made up.</summary>
public class PickerTests
{
    private const string Standard = "{USERNAME}{TAB}{PASSWORD}{ENTER}";

    private static readonly PickerRow Main = Row("Ledger Desk, main books", "k.lindqvist@example.com", LoginOrigin.Rule);
    private static readonly PickerRow Company = Row("Ledger Desk, test company", "test.books@example.com", LoginOrigin.Rule, login => login with { HasCode = true, FieldNames = ["Customer number", "Licence key"], HasPreviousPassword = true });
    private static readonly PickerRow Auditor = Row("Ledger Desk, auditor", "auditor@example.com", LoginOrigin.Remembered);
    private static readonly PickerRow Guess = Row("Harbour VPN", "k.lindqvist", LoginOrigin.Guess);
    private static readonly PickerRow Scanner = Row("Warehouse scanner", "scan-14", LoginOrigin.Search, login => login with { Hosts = ["stock.example.com"] });
    private static readonly PickerRow Manager = Row("Warehouse stock, manager", "m.okafor@example.com", LoginOrigin.Search, login => login with { AsksForMasterPassword = true });
    private static readonly PickerRow Software = Row("Software licences 7", "licences@example.com", LoginOrigin.Search);

    private readonly FakeTimeProvider _clock = new();
    private readonly List<PickerChoice?> _choices = [];

    private static PickerRow Row(string name, string user, LoginOrigin origin, Func<LoginInfo, LoginInfo>? change = null, string sequence = Standard)
    {
        var login = new LoginInfo(name, name, user);
        return new PickerRow(change?.Invoke(login) ?? login, origin, sequence);
    }

    private static PickerRequest Request(PickerRow[]? known = null, PickerRow[]? guesses = null) =>
        new("Ledger Desk 8 - Sign in", "ledgerdesk", known ?? [Main, Company, Auditor], guesses ?? [Guess], [Main, Company, Auditor, Guess, Scanner, Manager, Software]) { SearchedWords = "all 7 logins" };

    private PickerViewModel Open(PickerRequest? request = null, bool isDeaf = false)
    {
        var model = new PickerViewModel(request ?? Request(), _clock);
        model.Finished += (_, choice) => _choices.Add(choice);
        if (!isDeaf)
        {
            _clock.Advance(PickerViewModel.DeafFor);
        }

        return model;
    }

    private static string Say(PickerViewModel model) => string.Concat(model.Say.Select(part => part.Text));

    private static string[] Names(PickerViewModel model) => [.. model.Lines.OfType<PickerItem>().Select(item => item.Name)];

    [Fact]
    public void NumbersRunOverBothGroups()
    {
        var model = Open();

        Assert.Equal(["Fit this window", "Guesses from the name of the window"], model.Lines.OfType<PickerHeading>().Select(heading => heading.Text));
        Assert.Equal([1, 2, 3, 4], model.Lines.OfType<PickerItem>().Select(item => item.Number));
        Assert.Equal(["your rule", "your rule", "remembered", "guess"], model.Lines.OfType<PickerItem>().Select(item => item.Origin));

        Assert.True(model.Press(Key.D4, ModifierKeys.None));
        Assert.Equal(new PickerChoice(Guess, Piece.All), Assert.Single(_choices));

        // It is over. No later key counts.
        model.Press(Key.D1, ModifierKeys.None);
        model.Leave();
        Assert.Single(_choices);
    }

    [Fact]
    public void WhatWasJustTypedHasAGroupOfItsOwn()
    {
        var model = Open(Request([Main with { IsJustTyped = true }, Company]));
        Assert.Equal(["Just typed here", "Fit this window", "Guesses from the name of the window"], model.Lines.OfType<PickerHeading>().Select(heading => heading.Text));
        Assert.Equal([1, 2, 3], model.Lines.OfType<PickerItem>().Select(item => item.Number));
        Assert.Equal([Main.Login.Name, Company.Login.Name, Guess.Login.Name], Names(model));
    }

    [Theory]
    [InlineData(Key.Enter, ModifierKeys.None, PieceKind.All)]
    [InlineData(Key.Enter, ModifierKeys.Control, PieceKind.All)]
    [InlineData(Key.U, ModifierKeys.Control, PieceKind.UserName)]
    [InlineData(Key.P, ModifierKeys.Control, PieceKind.Password)]
    [InlineData(Key.T, ModifierKeys.Control, PieceKind.Code)]
    [InlineData(Key.NumPad2, ModifierKeys.None, PieceKind.All)]
    public void KeysTypeTheMarkedLogin(Key key, ModifierKeys modifiers, PieceKind piece)
    {
        var model = Open();
        model.Press(Key.Down, ModifierKeys.None);
        Assert.Same(Company, model.Marked!.Row);

        Assert.True(model.Press(key, modifiers));
        Assert.Equal(new PickerChoice(Company, new Piece(piece)), Assert.Single(_choices));
    }

    [Fact]
    public void MarkStopsAtBothEnds()
    {
        var model = Open();
        model.Press(Key.Up, ModifierKeys.None);
        Assert.Same(Main, model.Marked!.Row);
        for (var i = 0; i < 9; i++)
        {
            model.Press(Key.Down, ModifierKeys.None);
        }

        Assert.Same(Guess, model.Marked!.Row);
        Assert.Single(model.Lines.OfType<PickerItem>(), item => item.IsMarked);
    }

    [Fact]
    public void ArrowsChooseThePieceAndCtrlEnterStillTypesAll()
    {
        var model = Open();
        Assert.Equal(["All", "User name", "Password"], model.Pieces.Select(piece => piece.Text));

        model.Press(Key.Down, ModifierKeys.None);
        Assert.Equal(["All", "User name", "Password", "Code", "More"], model.Pieces.Select(piece => piece.Text));
        model.Press(Key.Right, ModifierKeys.None);
        model.Press(Key.Right, ModifierKeys.None);
        Assert.Equal(("Types password. No Enter.", Piece.Password), (Say(model), model.Piece));
        Assert.Equal(["Ctrl Enter", "Ctrl U", "Enter", "Ctrl T", ""], model.Pieces.Select(piece => piece.Keys));

        model.Press(Key.Enter, ModifierKeys.Control);
        Assert.Equal(new PickerChoice(Company, Piece.All), Assert.Single(_choices));
    }

    [Fact]
    public void ANumberTypesTheChosenPiece()
    {
        var model = Open(Request() with { Piece = Piece.Password });
        model.Press(Key.D3, ModifierKeys.None);
        Assert.Equal(new PickerChoice(Auditor, Piece.Password), Assert.Single(_choices));
    }

    [Fact]
    public void MissingPieceIsNeverReplacedSilently()
    {
        var model = Open(Request([Company, Main]) with { Piece = Piece.Code });
        Assert.Equal(Piece.Code, model.Piece);

        // The second login has no code. It gets the mark, and the line below says what the next key would do.
        model.Press(Key.D2, ModifierKeys.None);
        Assert.Empty(_choices);
        Assert.Equal((Main, Piece.All), (model.Marked!.Row, model.Piece));

        model.Press(Key.T, ModifierKeys.Control);
        Assert.Empty(_choices);
    }

    [Fact]
    public void MoreShowsNamesOnly()
    {
        var model = Open(Request([Company]));
        for (var i = 0; i < 6; i++)
        {
            model.Press(Key.Right, ModifierKeys.None);
        }

        Assert.True(model.IsMoreChosen);
        Assert.False(model.IsMoreOpen);
        model.Press(Key.Enter, ModifierKeys.None);
        Assert.True(model.IsMoreOpen);
        Assert.Equal([new Piece(PieceKind.Field, "Customer number"), new Piece(PieceKind.Field, "Licence key"), Piece.PreviousPassword], model.More);

        model.Press(Key.Escape, ModifierKeys.None);
        Assert.False(model.IsMoreOpen);
        Assert.Empty(_choices);

        model.Press(Key.Enter, ModifierKeys.None);
        model.Press(Key.Down, ModifierKeys.None);
        model.Press(Key.Enter, ModifierKeys.None);
        Assert.Equal(new PickerChoice(Company, new Piece(PieceKind.Field, "Licence key")), Assert.Single(_choices));
    }

    [Fact]
    public void DigitsBelongToTheSearchWhileItHasText()
    {
        var model = Open();
        model.Filter = "licences";
        Assert.Equal(["Software licences 7"], Names(model));
        Assert.Null(model.Marked!.Number);
        Assert.False(model.Press(Key.D7, ModifierKeys.None));
        Assert.False(model.Press(Key.Left, ModifierKeys.None));
        Assert.Empty(_choices);

        // Esc clears first and closes then.
        Assert.Equal("clear search", model.EscapeText);
        model.Press(Key.Escape, ModifierKeys.None);
        Assert.Equal(("", 4), (model.Filter, Names(model).Length));
        model.Press(Key.Escape, ModifierKeys.None);
        Assert.Null(Assert.Single(_choices));
    }

    [Theory]
    [InlineData("ware", new[] { "Warehouse scanner", "Warehouse stock, manager", "Software licences 7" })]
    [InlineData("OKAFOR", new[] { "Warehouse stock, manager" })]
    [InlineData("stock.example", new[] { "Warehouse scanner" })]
    [InlineData("desk audit", new[] { "Ledger Desk, auditor" })]
    [InlineData("payroll", new string[0])]
    public void SearchLooksAtNameUserAndHost(string text, string[] expected)
    {
        var model = Open();
        model.Filter = text;
        Assert.Equal(expected, Names(model));
    }

    [Fact]
    public void NothingFoundSaysWhatWasSearched()
    {
        var model = Open(Request() with { HasUnreadableLogins = true });
        model.Filter = "payroll";
        Assert.Equal("None of your 7 logins has “payroll” in its name, user name or address. Logins of an organization are not in this list yet.", model.EmptyText);
        Assert.Empty(model.Pieces);
        model.Press(Key.Enter, ModifierKeys.None);
        Assert.Empty(_choices);
    }

    [Fact]
    public void KeysOfTheFirstQuarterOfASecondDoNothing()
    {
        var model = Open(isDeaf: true);
        foreach (var key in new[] { Key.D1, Key.Enter, Key.Escape, Key.A })
        {
            Assert.True(model.Press(key, ModifierKeys.None));
        }

        model.Click(model.Marked!);
        _clock.Advance(PickerViewModel.DeafFor - TimeSpan.FromMilliseconds(1));
        model.Press(Key.D1, ModifierKeys.None);
        Assert.Empty(_choices);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        model.Press(Key.D1, ModifierKeys.None);
        Assert.Single(_choices);
    }

    [Theory]
    [InlineData(Standard, "user name, Tab, password, Enter")]
    [InlineData("secret{TAB}more secret{ENTER}", "fixed text, Tab, fixed text, Enter")]
    [InlineData("a{my-secret}b{field:}", "fixed text, something unknown, fixed text, something unknown")]
    [InlineData("{totp}{1500}{FIELD:pin}{VK54}{f12}", "one-time code, a pause, field “pin”, a key, F12")]
    [InlineData("{SHIFT:Down}{TAB}{SHIFT:Up}{ENTER:100}", "hold Shift, Tab, let go of Shift, Enter")]
    [InlineData("", "")]
    public void SequenceInWordsNeverShowsFixedText(string sequence, string expected)
    {
        Assert.Equal(expected, string.Join(", ", SequenceSummary.Describe(sequence)));
    }

    [Fact]
    public void FirstTimeSaysWhyThereIsNoEnter()
    {
        var model = Open(Request([], [Guess with { Sequence = "{USERNAME}{TAB}{PASSWORD}", IsFirstTime = true }]));
        Assert.Equal("Types user name then Tab then password. No Enter, because it is the first time here.", Say(model));
    }

    [Fact]
    public void AnEnterInTheMiddleIsNotDenied()
    {
        var model = Open(Request([], [Guess with { Sequence = "{USERNAME}{ENTER}{900}{PASSWORD}", IsFirstTime = true }]));
        Assert.Equal("Types user name then Enter then a pause then password.", Say(model));
    }

    /// <summary>A real window, on a desktop that nobody sees.</summary>
    [Fact]
    public async Task WindowThatLosesTheKeyboardTypesNothing()
    {
        var choice = Ui.Run(() =>
        {
            var window = new PickerWindow(new PickerViewModel(Request(), _clock));
            window.ShowAt(default);
            Ui.Settle();
            Assert.True(window.Topmost);
            Assert.False(window.ShowInTaskbar);
            Assert.Equal(620, window.ActualWidth);
            Assert.True(window.ActualHeight > 300);
            Assert.False(window.Choice.IsCompleted);

            // Windows tells a window this way that another one is in front now.
            SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0006, 0, 0);
            Ui.Settle();
            Assert.False(window.IsVisible);
            return window.Choice;
        });

        Assert.Null(await choice.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    /// <summary>Alt + F4 closes the list, and while it closes it also loses the keyboard.</summary>
    [Fact]
    public async Task ClosingTheListOrTheMenuFromOutsideIsNoFault()
    {
        var choice = Ui.Run(() =>
        {
            var list = new PickerWindow(new PickerViewModel(Request(), _clock));
            var menu = new TrayMenuWindow(new TrayMenuViewModel(AppStatus.Create(AppStatusTests.Good, DateTimeOffset.Now), isOn: true, () => { }, _ => { }, _ => { }, () => { }));
            foreach (var (window, show) in new (System.Windows.Window, Action)[] { (list, () => list.ShowAt(default)), (menu, menu.ShowAtClock) })
            {
                show();
                var isAsked = false;
                window.Closing += (_, _) =>
                {
                    isAsked = true;
                    SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0006, 0, 0);
                };
                SendMessage(new System.Windows.Interop.WindowInteropHelper(window).Handle, 0x0010, 0, 0);
                Ui.Settle();
                Assert.True(isAsked);
                Assert.False(window.IsVisible);
            }

            return list.Choice;
        });

        Assert.Null(await choice.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Pictures()
    {
        var first = "{USERNAME}{TAB}{PASSWORD}";
        void Draw(string name, PickerRequest request, Action<PickerViewModel>? change = null) => Ui.Draw($"picker-{name}", () =>
        {
            var model = Open(request);
            change?.Invoke(model);
            return new PickerView(model);
        });

        var vpn = Request([], [Guess with { Sequence = first, IsFirstTime = true }, Row("Harbour Street Books, till", "till-02", LoginOrigin.Guess)]) with { Title = "Harbour VPN", Program = "harbourvpn", SearchedWords = "all 214 logins" };
        var known = Request(guesses: []) with { SearchedWords = "all 214 logins" };
        Draw("new", vpn);
        Draw("nothing", vpn with { Title = "Stock Control 12", Program = "stockctl", Guesses = [] });
        Draw("three", known);
        Draw("search", known, model => model.Filter = "ware");
        Draw("none", known with { HasUnreadableLogins = true }, model => model.Filter = "payroll");
        Draw("piece", known with { Piece = Piece.Password });
        Draw("next", known with { Known = [Main with { IsJustTyped = true }, Company, Auditor], Piece = Piece.Password });
        Draw("more", known, model =>
        {
            model.Press(Key.Down, ModifierKeys.None);
            model.Click(model.Pieces[^1]);
        });
        Draw("long", Request([
            Row("Regional planning committee document archive, read-only access for external reviewers of the committee and its guests", "external.reviewer.planning-committee@subdomain.example.com", LoginOrigin.Remembered, sequence: "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{1000}{SHIFT:Down}{TAB}{SHIFT:Up}{FIELD:Customer number}{ENTER}"),
            Row("Donaudampfschifffahrtsgesellschaft booking terminal", "", LoginOrigin.Bitwarden),
            .. Enumerable.Range(1, 9).Select(i => Row($"Office server {i}", $"OFFICE\\user{i}", LoginOrigin.Rule, login => login with { AsksForMasterPassword = i == 1 }))], []) with
        {
            Title = "Regional planning committee document archive - External reviewers - Sign in to continue - Archive Browser",
            Program = "archivebrowser-with-a-long-name",
        });
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
