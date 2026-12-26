using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Core.API;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The notes near the window, above all the one about administrator rights.</summary>
public class NoteTests
{
    private static readonly TargetWindow Window = new(7, 8, 9);

    private readonly FakeTimeProvider _clock = new();
    private readonly RecordingScreen _screen = new();
    private readonly RecordingNotifier _notifier = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly NoteService _notes;
    private readonly PlaceMemory _places = new();
    private readonly HotkeyNotes _hotkeyNotes;
    private readonly List<string> _opened = [];
    private SyncStatus _status = new(SyncState.Connected);
    private Func<bool> _start = () => true;
    private int _exits;

    public NoteTests()
    {
        _notes = new NoteService(_screen, _notifier, _clock, action => action());
        var restart = new AdminRestart(program =>
        {
            _started.Add(program);
            return _start();
        }, () => _exits++);
        _hotkeyNotes = new HotkeyNotes(_notes, _places, restart, () => _status, action => _opened.Add(action.ToString()), _clock);
    }

    private void Press(HotkeyOutcome outcome = HotkeyOutcome.NeedsAdministrator, string title = "Server Console", TypingResult? typing = null)
    {
        _hotkeyNotes.Show(new HotkeyResult(outcome, Window, title) { Typing = typing });
    }

    [Fact]
    public void AdministratorNoteComesOnEveryPressAndStays()
    {
        Press();
        Assert.Equal("“Server Console” needs administrator rights, and VaultHand has none. Restart it, then press the hotkey again.", _screen.Open!.Text);
        Assert.Equal(Window.Handle, _screen.Place.Window);
        Assert.Equal(["Restart as administrator", "Close"], _screen.Open.Buttons.Select(button => button.Text));

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.NotNull(_screen.Open);

        Press();
        Assert.Equal((1, 1), (_screen.Shown, _screen.KeyboardTaken));

        _screen.Answer(null);
        Press();
        Assert.Equal((2, 1), (_screen.Shown, _screen.KeyboardTaken));
        Assert.Empty(_started);
        Assert.Empty(_notifier.Messages);
    }

    [Fact]
    public void TypingFromAnOldCopyIsSaidOnceADay()
    {
        Press(HotkeyOutcome.Typed);
        Assert.Null(_screen.Open);

        _status = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.ApiKeyRejected, "Reason.", LastSuccess: _clock.GetUtcNow());
        Press(HotkeyOutcome.Typed);
        Assert.Equal("Typed, but from an old copy", _screen.Open!.Title);
        _screen.Answer(_screen.Open.Buttons[0]);
        Assert.Equal(["SignIn"], _opened);

        Press(HotkeyOutcome.Typed);
        Assert.Null(_screen.Open);
        _clock.Advance(TimeSpan.FromDays(1));
        Press(HotkeyOutcome.Typed);
        Assert.NotNull(_screen.Open);
    }

    /// <summary>A new sign-in is offered only where it helps.</summary>
    [Theory]
    [InlineData(BitwardenFailureKind.ApiKeyRejected, SyncState.Stopped, "Sign in again")]
    [InlineData(BitwardenFailureKind.SignInForAnotherServer, SyncState.Stopped, "Sign in again")]
    [InlineData(BitwardenFailureKind.KeyDerivationTooWeak, SyncState.Stopped, "Open Account")]
    [InlineData(BitwardenFailureKind.NetworkUnavailable, SyncState.Retrying, "Open Account")]
    public void WithoutLoginsTheButtonIsTheWayOut(BitwardenFailureKind reason, SyncState state, string button)
    {
        _status = new SyncStatus(state, reason, "Reason.", ConsecutiveFailures: 3);
        Press(HotkeyOutcome.NoLogins);
        Assert.Equal(button, _screen.Open!.Buttons[0].Text);
    }

    [Fact]
    public async Task NoKeepsAutoTypeRunningAndSaysSo()
    {
        _start = () => throw new Win32Exception(1223);
        Press();
        _screen.Answer(_screen.Open!.Buttons[0]);
        await _screen.WaitForAsync(2);

        Assert.Equal("VaultHand keeps running as before", _screen.Open!.Title);
        Assert.Contains("you did not allow them", _screen.Open.Text);
        Assert.Equal(0, _exits);

        // The same way is still open.
        _start = () => true;
        _screen.Answer(_screen.Open.Buttons[0]);
        for (var i = 0; i < 200 && _exits == 0; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal((2, 1), (_started.Count, _exits));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherFaultIsNotCalledANo(bool throws)
    {
        _start = () => throws ? throw new Win32Exception(2) : false;
        Press();
        _screen.Answer(_screen.Open!.Buttons[0]);
        await _screen.WaitForAsync(2);

        Assert.Contains("Windows did not give them to VaultHand", _screen.Open!.Text);
        Assert.Equal(0, _exits);
    }

    [Fact]
    public async Task RestartedAutoTypeLearnsNothing()
    {
        var order = new List<string>();
        var restart = new AdminRestart(program =>
        {
            _started.Add(program);
            order.Add("start");
            return true;
        }, () => order.Add("exit"));

        Assert.Equal(AdminRestartResult.Started, await restart.RunAsync());

        var program = Assert.Single(_started);
        Assert.Equal([AdminRestart.Switch], program.ArgumentList);
        Assert.Empty(program.Arguments);
        Assert.Equal(("runas", true), (program.Verb, program.UseShellExecute));
        Assert.Equal(["start", "exit"], order);
    }

    [Fact]
    public void AfterTheRestartItOnlySaysThatTheHotkeyWorks()
    {
        var after = new AfterAdminRestart(_notes, isAnotherUser: false, () => new ScreenPlace(5), () => _exits++);
        after.OnStatus(new SyncStatus(SyncState.Connecting));
        Assert.Null(_screen.Open);

        after.OnStatus(new SyncStatus(SyncState.Connected));
        Assert.Equal("VaultHand runs as administrator", _screen.Open!.Title);
        Assert.Contains("types nothing by itself", _screen.Open.Text);

        after.OnStatus(new SyncStatus(SyncState.Connected));
        Assert.Equal(1, _screen.Shown);
    }

    [Fact]
    public void AnotherWindowsUserHasNoLogins()
    {
        new AfterAdminRestart(_notes, isAnotherUser: true, () => default, () => _exits++).OnStatus(new SyncStatus(SyncState.NotConfigured));

        Assert.Contains("runs as another Windows user here and has no logins", _screen.Open!.Text);
        _screen.Answer(_screen.Open.Buttons[0]);
        Assert.Equal(1, _exits);
    }

    [Fact]
    public void AfterTheRestartALastingProblemIsNotSilent()
    {
        var after = new AfterAdminRestart(_notes, isAnotherUser: false, () => default, () => _exits++);
        after.OnStatus(new SyncStatus(SyncState.Retrying, Message: "The server cannot be reached.", ConsecutiveFailures: 1));
        Assert.Null(_screen.Open);

        after.OnStatus(new SyncStatus(SyncState.Retrying, Message: "The server cannot be reached.", ConsecutiveFailures: 3));
        Assert.Contains("The server cannot be reached.", _screen.Open!.Text);
    }

    [Fact]
    public void CoveredNoteIsSaidByWindows()
    {
        _screen.IsOnTop = false;
        Press();
        Assert.Empty(_notifier.Messages);
        _clock.Advance(NoteService.LookAfter);

        var (title, text, click) = Assert.Single(_notifier.Messages);
        Assert.Equal(("Nothing was typed", "“Server Console” needs administrator rights. Click here to restart VaultHand as administrator."), (title, text));

        click();
        Assert.True(_screen.Place.IsAtClock);
        Assert.Equal("Restart as administrator", _screen.Open!.Buttons[0].Text);
        Assert.Empty(_started);

        // Each press is answered, also when the note is still open somewhere below.
        Press();
        _clock.Advance(NoteService.LookAfter);
        Assert.Equal(2, _notifier.Messages.Count);
    }

    [Fact]
    public void WhatWasJustRememberedCanBeTakenBack()
    {
        var place = Place.Create(@"C:\Apps\harbourvpn.exe", "Main")!;
        _places.Remember(place, "1", "Harbour VPN", wasAll: true);
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "Harbour VPN") { NewPlace = place, LoginId = "1" });
        Assert.Contains("knows the login for harbourvpn", _screen.Open!.Text);
        _screen.Answer(_screen.Open.Buttons[0]);
        Assert.Empty(_places.Places);

        // Later runs say nothing.
        var shown = _screen.Shown;
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "Harbour VPN") { LoginId = "1" });
        Assert.Equal(shown, _screen.Shown);
    }

    [Fact]
    public void NoteAboutTheCodeGoesWhenItIsTyped()
    {
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.WaitingForCode, Window, "title") { Wait = TimeSpan.FromSeconds(1.7) });
        Assert.StartsWith("The old one ends in 2 seconds.", _screen.Open!.Text);
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "title"));
        Assert.Null(_screen.Open);

        // A note about something else stays.
        Press(HotkeyOutcome.NoMatch);
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "title"));
        Assert.NotNull(_screen.Open);
    }

    [Fact]
    public void NormalNoteGoesAfterEightSeconds()
    {
        Press(HotkeyOutcome.NoMatch);
        _clock.Advance(NoteService.ShownFor - TimeSpan.FromMilliseconds(1));
        Assert.NotNull(_screen.Open);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Null(_screen.Open);
    }

    [Fact]
    public void NoteStaysWhileItIsUsed()
    {
        Press(HotkeyOutcome.NoMatch);
        Press(HotkeyOutcome.NoMatch);
        Assert.Equal((1, 1), (_screen.Shown, _screen.KeyboardTaken));

        _screen.IsInUse = true;
        _clock.Advance(NoteService.ShownFor * 3);
        Assert.NotNull(_screen.Open);

        _screen.IsInUse = false;
        _clock.Advance(NoteService.ShownFor);
        Assert.Null(_screen.Open);
    }

    [Fact]
    public void AnotherNoteTakesThePlaceAndTheTime()
    {
        Press(HotkeyOutcome.NoMatch);
        _clock.Advance(TimeSpan.FromSeconds(6));
        Press(HotkeyOutcome.NoMatch, "Another window");
        _clock.Advance(TimeSpan.FromSeconds(6));

        Assert.Equal("The search is set to “Rules only”. Nothing was typed into “Another window”.", _screen.Open!.Text);
        _screen.Answer(_screen.Open.Buttons[0]);
        Assert.Equal(["MakeRule"], _opened);
    }

    [Fact]
    public void StoppedTypingSaysWhatToLookAt()
    {
        Press(HotkeyOutcome.Stopped, "Ledger Desk 8 - Sign in", new TypingResult(TypingEnd.OtherWindow, HasTyped: true));
        Assert.Equal(("Typing stopped", "Another window came to the front. Empty the field in “Ledger Desk 8 - Sign in” before you try again."), (_screen.Open!.Title, _screen.Open.Text));

        Press(HotkeyOutcome.Stopped, "Ledger Desk 8 - Sign in", new TypingResult(TypingEnd.KeyStillHeld, HasTyped: false));
        Assert.Equal(("Nothing was typed", "A key or mouse button was still held down."), (_screen.Open!.Title, _screen.Open.Text));

        Press(HotkeyOutcome.Typed, typing: new TypingResult(TypingEnd.Typed, HasTyped: true));
        Assert.Equal(2, _screen.Shown);
    }

    [Theory]
    [InlineData(SyncState.Connecting, "One moment")]
    [InlineData(SyncState.NotConfigured, "Nothing was typed")]
    [InlineData(SyncState.Stopped, "Nothing was typed")]
    [InlineData(SyncState.Retrying, "Nothing was typed")]
    public void MissingLoginsHaveAReason(SyncState state, string title)
    {
        _status = new SyncStatus(state, Message: state is SyncState.Stopped or SyncState.Retrying ? SyncFailureText.Describe(BitwardenFailureKind.ApiKeyRejected) : null);
        Press(HotkeyOutcome.NoLogins);

        Assert.Equal(title, _screen.Open!.Title);
        Assert.True(state is SyncState.Connecting or SyncState.NotConfigured || _screen.Open.Text.Contains("did not accept the API key"));
    }

    [Fact]
    public void LongAndEmptyTitlesStayReadable()
    {
        Press(title: new string('x', 300));
        Assert.True(_screen.Open!.Text.Length < 220);
        Press(title: " ");
        Assert.StartsWith("This window needs", _screen.Open!.Text);
    }

    [Fact]
    public async Task Pictures()
    {
        var drawn = new List<(string Name, Note Note)>();
        void Keep(string name) => drawn.Add((name, _screen.Open!));

        Press();
        Keep("admin");
        Press(title: new string('W', 200));
        Keep("admin-long");
        Press(HotkeyOutcome.NoMatch, "Ledger Desk 8 - Sign in");
        Keep("no-match");
        var newPlace = Place.Create(@"C:\Apps\harbourvpn.exe", "Main");
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "Harbour VPN") { NewPlace = newPlace, LoginId = "1" });
        Keep("remembered");
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.WaitingForCode, Window, "Harbour VPN") { Wait = TimeSpan.FromSeconds(1.7) });
        Keep("code");
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.CannotCheckMasterPassword, Window, "Stock Control 12") { Login = "Warehouse stock, manager" });
        Keep("cannot");
        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.TooManyWrongAnswers, Window, "Stock Control 12") { Wait = TimeSpan.FromSeconds(30) });
        Keep("wait");
        Press(HotkeyOutcome.Stopped, "Ledger Desk 8 - Sign in", new TypingResult(TypingEnd.OtherWindow, HasTyped: true));
        Keep("stopped");
        _status = new SyncStatus(SyncState.NotConfigured);
        Press(HotkeyOutcome.NoLogins);
        Keep("no-logins");
        _status = new SyncStatus(SyncState.Connecting);
        Press(HotkeyOutcome.NoLogins);
        Keep("loading");
        _status = AppStatusTests.Stopped(BitwardenFailureKind.ApiKeyRejected).Sync;
        Press(HotkeyOutcome.NoLogins);
        Keep("refused");
        _status = _status with { LastSuccess = _clock.GetUtcNow() - TimeSpan.FromDays(2) };
        Press(HotkeyOutcome.Typed);
        Keep("old-copy");
        Press(HotkeyOutcome.Failed);
        Keep("failed");
        new AfterAdminRestart(_notes, isAnotherUser: false, () => default, () => { }).OnStatus(new SyncStatus(SyncState.Connected));
        Keep("admin-back");
        new AfterAdminRestart(_notes, isAnotherUser: true, () => default, () => { }).OnStatus(new SyncStatus(SyncState.NotConfigured));
        Keep("admin-other-user");
        _start = () => throw new Win32Exception(1223);
        Press();
        var asked = _screen.Shown;
        _screen.Answer(_screen.Open!.Buttons[0]);
        await _screen.WaitForAsync(asked + 1);
        Keep("admin-no");

        foreach (var (name, note) in drawn)
        {
            Ui.Draw($"note-{name}", () => new NoteView(note));
        }
    }

    /// <summary>A program with administrator rights, and the first two times in a new program.</summary>
    [Fact]
    public void PicturesOfTheReadme()
    {
        Press();
        var admin = _screen.Open!;
        Ui.Draw("scene-admin", () => Scene.Create("Server Console (Administrator)", "Connect as another user", cover: new NoteView(admin)));

        _hotkeyNotes.Show(new HotkeyResult(HotkeyOutcome.Typed, Window, "Harbour VPN") { NewPlace = Place.Create(@"C:\Apps\harbourvpn.exe", "Main"), LoginId = "1" });
        var remembered = _screen.Open!;
        const string Headline = "Sign in to Harbour VPN";
        const string User = "k.lindqvist";
        var password = new string('•', 14);
        PickerRow Row(string name, string user) => new(new LoginInfo(name, name, user), LoginOrigin.Guess, "{USERNAME}{TAB}{PASSWORD}", IsFirstTime: true);
        var request = new PickerRequest("Harbour VPN", "harbourvpn", [], [Row("Harbour VPN", User), Row("Harbour Street Books, till", "till-02")], []) { SearchedWords = "all 214 logins" };
        string[] hotkey = ["Ctrl", "Alt", "A"];

        Func<FrameworkElement>[] frames =
        [
            () => Scene.Create("Harbour VPN", Headline, caption: "Click into the user name field"),
            () => Scene.Create("Harbour VPN", Headline, keys: hotkey, caption: "Press the hotkey"),
            () => Scene.Create("Harbour VPN", Headline, cover: new PickerView(new PickerViewModel(request, _clock)), caption: "Pick the login"),
            () => Scene.Create("Harbour VPN", Headline, cover: new PickerView(new PickerViewModel(request, _clock)), keys: ["Enter"]),
            () => Scene.Create("Harbour VPN", Headline, caption: "Windows asks for your PIN or fingerprint, because this program is new"),
            () => Scene.Create("Harbour VPN", Headline, User, password, note: new NoteView(remembered), caption: "Typed. The first time you press Enter yourself"),
            () => Scene.Create("Harbour VPN", Headline, caption: "The next time"),
            () => Scene.Create("Harbour VPN", Headline, keys: hotkey, caption: "Press the hotkey"),
            () => Scene.Create("Harbour VPN", Headline, User, password, keys: ["Enter"], caption: "Typed at once, with Enter"),
        ];
        for (var i = 0; i < frames.Length; i++)
        {
            Ui.Draw($"scene-demo-{i + 1}", frames[i], scale: 1);
        }
    }

    /// <summary>A real window, on a desktop that nobody sees.</summary>
    [Fact]
    public void WindowTakesNothingByItself()
    {
        Press();
        var note = _screen.Open!;
        Ui.Run(() =>
        {
            var window = new NoteWindow(note);
            NoteButton? answer = null;
            window.Answered += (_, button) => answer = button;
            window.ShowAt(default);
            Ui.Settle();
            try
            {
                Assert.False(window.IsActive);
                Assert.False(window.ShowActivated);
                Assert.True(window.Topmost);
                Assert.Equal(540, window.ActualWidth);
                Assert.True(window.IsOnTop);

                var buttons = Ui.Find<Button>(window).ToArray();
                Assert.All(buttons, button => Assert.False(button.IsKeyboardFocused || button.IsDefault));
                // What the first Tab does.
                window.Focus();
                window.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                Assert.Same(buttons[0], FocusManager.GetFocusedElement(window));
                Assert.Same(note.Buttons[0], buttons[0].DataContext);

                buttons[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Same(note.Buttons[0], answer);
            }
            finally
            {
                window.Close();
            }
        });
    }

    internal sealed class RecordingScreen : INoteScreen
    {
        public event EventHandler<NoteButton?>? Answered;

        public Note? Open { get; private set; }

        public ScreenPlace Place { get; private set; }

        public int Shown { get; private set; }

        public int KeyboardTaken { get; private set; }

        public bool IsOnTop { get; set; } = true;

        public bool IsInUse { get; set; }

        public void Show(Note note, ScreenPlace place)
        {
            (Open, Place) = (note, place);
            Shown++;
        }

        public void TakeKeyboard() => KeyboardTaken++;

        public void Close() => Open = null;

        public void Answer(NoteButton? button)
        {
            Open = null;
            Answered?.Invoke(this, button);
        }

        public async Task WaitForAsync(int shown)
        {
            for (var i = 0; i < 200 && Shown < shown; i++)
            {
                await Task.Delay(10);
            }

            Assert.Equal(shown, Shown);
        }
    }

}

internal sealed class RecordingNotifier : INotifier
{
    public List<(string Title, string Text, Action OnClick)> Messages { get; } = [];

    public void Notify(string title, string text, Action onClick) => Messages.Add((title, text, onClick));
}
