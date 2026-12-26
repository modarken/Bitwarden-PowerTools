using System.Windows.Controls;
using System.Windows.Input;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static Bitwarden.AutoType.Desktop.Windows.Native.RegisterHotKeyModifiers;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The pages Hotkey and About, and the question over the window.</summary>
public sealed class HotkeyAndAboutTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(new DateTime(2026, 12, 3, 9, 50, 0, DateTimeKind.Local)));
    private readonly AppState _state;
    private readonly Choice _choice = new();
    private readonly AppStatusTests.Releases _releases = new() { Newest = "9.9.0" };
    private readonly List<string> _opened = [];
    private int _restarts;

    public HotkeyAndAboutTests() => _state = new AppState(_clock, AppStatusTests.Good);

    private sealed class Choice : IHotkeyChoice
    {
        public WindowsHotKey? Current { get; private set; } = new(VirtualKeys.A, Ctrl | Alt);
        public List<string> Calls { get; } = [];
        public bool IsFree { get; set; } = true;

        public void Pause() => Calls.Add("pause");

        public void Resume() => Calls.Add("resume");

        public bool TryUse(WindowsHotKey hotkey)
        {
            Calls.Add(HotkeyText.Say(hotkey));
            Current = IsFree ? hotkey : Current;
            return IsFree;
        }
    }

    private HotkeyViewModel CreateHotkey() => new(_state, _ => { }, _choice);

    private (AboutViewModel About, UpdateService Updates) CreateAbout()
    {
        var updates = new UpdateService(new AutoTypeSettings(), _ => { }, NullLogger<UpdateService>.Instance, _releases, _clock);
        return (new AboutViewModel(_state, _ => { }, updates, _opened.Add, () => _restarts++), updates);
    }

    private ShellViewModel CreateShell(PageKind kind, PageViewModel page)
    {
        var shell = ShellTests.CreateShell(_state, null, (kind, page));
        shell.Go(kind);
        return shell;
    }

    [Theory]
    [InlineData("ready")]
    [InlineData("recording")]
    [InlineData("alone")]
    [InlineData("taken")]
    [InlineData("off")]
    [InlineData("small")]
    public void HotkeyShowsEachState(string name)
    {
        var isSmall = name == "small";
        Ui.Draw($"hotkey-{name}", () =>
        {
            _state.Set(AppStatusTests.Good with { IsHotkeyTaken = name == "taken", IsOn = name != "off" });
            var hotkey = CreateHotkey();
            if (name is "recording" or "alone")
            {
                hotkey.ChangeCommand.Execute(null);
                hotkey.Hold(Ctrl);
                if (name == "alone")
                {
                    hotkey.Press(VirtualKeys.F9, Shift);
                }
            }

            return new ShellView(CreateShell(PageKind.Hotkey, hotkey));
        }, isSmall ? 760 : 960, isSmall ? 448 : 612);
    }

    [Fact]
    public void AHotkeyWithoutCtrlAltOrWindowsIsRefused()
    {
        var hotkey = CreateHotkey();
        Assert.Equal(["Ctrl", "Alt", "A"], hotkey.Keys);
        hotkey.Press(VirtualKeys.B, Ctrl);
        Assert.Empty(_choice.Calls);

        hotkey.ChangeCommand.Execute(null);
        hotkey.Hold(Ctrl | Shift);
        Assert.Equal(["Ctrl", "Shift"], hotkey.Keys);
        foreach (var (key, held, name) in new[] { (VirtualKeys.B, None, "B"), (VirtualKeys.B, Shift, "Shift + B"), (VirtualKeys.F9, None, "F9") })
        {
            hotkey.Press(key, held);
            Assert.StartsWith($"{name} needs Ctrl, Alt or the Windows key too.", hotkey.Advice.Text);
            Assert.True(hotkey.IsRecording);
        }

        Assert.Equal(["pause"], _choice.Calls);
        hotkey.Press(VirtualKeys.B, Ctrl | Shift);
        Assert.Equal(["pause", "Ctrl + Shift + B", "resume"], _choice.Calls);
        Assert.Equal(["Ctrl", "Shift", "B"], hotkey.Keys);
        Assert.False(hotkey.IsRecording);
    }

    [Fact]
    public void ATakenHotkeyLeavesTheOldOneAndGoingAwayEndsTheWait()
    {
        _choice.IsFree = false;
        var hotkey = CreateHotkey();
        hotkey.ChangeCommand.Execute(null);
        hotkey.Press(VirtualKeys.B, Ctrl);
        Assert.Equal("Another program uses Ctrl + B. Choose a different one.", hotkey.Advice.Text);
        hotkey.Leave();
        Assert.Equal(["Ctrl", "Alt", "A"], hotkey.Keys);
        Assert.Equal("resume", _choice.Calls[^1]);

        hotkey.ChangeCommand.Execute(null);
        hotkey.Press(VirtualKeys.Escape, None);
        Assert.False(hotkey.IsRecording);
    }

    [Fact]
    public void AltGrIsNamedOnlyWhereItMatters()
    {
        var hotkey = CreateHotkey();
        Assert.Contains("Ctrl + Alt + A is the same as AltGr + A", hotkey.AltGrText);
        hotkey.ChangeCommand.Execute(null);
        Assert.Null(hotkey.AltGrText);
        hotkey.Press(VirtualKeys.A, Ctrl | Alt | Shift);
        Assert.Null(hotkey.AltGrText);
    }

    [Theory]
    [InlineData(VirtualKeys.N5, "5")]
    [InlineData(VirtualKeys.Numpad5, "Num 5")]
    [InlineData(VirtualKeys.F13, "F13")]
    [InlineData(VirtualKeys.Space, "Space")]
    [InlineData(VirtualKeys.Left, "Arrow left")]
    [InlineData(VirtualKeys.Pause, "Pause")]
    [InlineData(VirtualKeys.BrowserBack, "Key 166")]
    public void KeysHaveTheNamesOfTheKeyboard(VirtualKeys key, string name)
    {
        Assert.Equal(["Win", name], HotkeyText.GetKeys(key, Win));
    }

    /// <summary>With Alt held, Windows calls the key a system key, and the old window overlooked it.</summary>
    [Fact]
    public void KeysInTheFieldArriveAndTabDoesNotMoveOn()
    {
        Ui.Run(() =>
        {
            var hotkey = CreateHotkey();
            using var shown = new ShellTests.Shown(new HotkeyPage { DataContext = hotkey }, 700, 400);
            shown.Click("Change");
            var field = Ui.Find<Border>(shown.View).Single(border => border.Name == "Recorder");
            Send(Key.Tab);
            Assert.StartsWith("Tab needs Ctrl", hotkey.Advice.Text);
            shown.Click("Cancel");
            Assert.False(hotkey.IsRecording);

            void Send(Key key)
            {
                var pressed = new KeyEventArgs(Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(field)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                field.RaiseEvent(pressed);
                Assert.True(pressed.Handled);
            }
        });
    }

    [Theory]
    [InlineData("newest")]
    [InlineData("update")]
    [InlineData("loading")]
    [InlineData("ready")]
    [InlineData("failed")]
    [InlineData("not-installed")]
    public void AboutShowsEachState(string name)
    {
        Ui.Draw($"about-{name}", () =>
        {
            _releases.Newest = name == "newest" ? null : "9.9.0";
            _releases.IsInstalled = name != "not-installed";
            _releases.Wait = name == "loading" ? new TaskCompletionSource().Task : Task.CompletedTask;
            _releases.Fault = null;
            var (about, updates) = CreateAbout();
            Assert.Equal(name != "not-installed", about.IsInstalled);
            about.LookCommand.Execute(null);
            _releases.Fault = name == "failed" ? new HttpRequestException() : null;
            if (name is "loading" or "ready" or "failed")
            {
                about.InstallCommand.Execute(null);
            }

            return new ShellView(CreateShell(PageKind.About, about));
        }, 960, 612);
    }

    /// <summary>The switch says nothing for a copy that never looks. For any other it has to be there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyACopyThatCanUpdateItselfHasTheSwitch(bool isInstalled)
    {
        Ui.Run(() =>
        {
            _releases.IsInstalled = isInstalled;
            using var shown = new ShellTests.Shown(new ShellView(CreateShell(PageKind.About, CreateAbout().About)), 960, 612);
            Assert.Equal(isInstalled, Ui.Texts(shown.View).Contains("Look for a new version once a day"));
        });
    }

    [Fact]
    public void NothingIsLoadedOrInstalledBeforeAClick()
    {
        var (about, updates) = CreateAbout();
        Assert.Equal((true, "Nobody has looked yet."), (about.CanLook, about.Text));
        about.LookCommand.Execute(null);
        Assert.Equal(("Version 9.9.0 is there", "Install", 0, 0), (about.Headline, about.MainButton, _releases.Loads, _releases.Installs));
        about.ShowNewsCommand.Execute(null);

        about.InstallCommand.Execute(null);
        Assert.Equal(("Restart now", 1, 0, 0), (about.MainButton, _releases.Loads, _releases.Installs, _restarts));
        about.InstallCommand.Execute(null);
        Assert.Equal((1, 1), (_releases.Installs, _restarts));

        about.LooksDaily = false;
        Assert.False(updates.LooksDaily);
        about.OpenStartupCommand.Execute(null);
        about.OpenSourceCommand.Execute(null);
        Assert.Equal(["https://github.com/modarken/Bitwarden-PowerTools/releases/tag/v9.9.0", "ms-settings:startupapps", "https://github.com/modarken/Bitwarden-PowerTools"], _opened);
    }

    [Fact]
    public void TheQuestionOverTheWindowGivesTheKeyboardToTheCarefulAnswer()
    {
        Ui.Run(() =>
        {
            var shell = CreateShell(PageKind.Hotkey, CreateHotkey());
            var done = 0;
            using var shown = new ShellTests.Shown(new ShellView(shell), 960, 612);
            shell.Question = new ConfirmQuestion("Sign out?", "Text", "Sign out", () => done++);
            Ui.Settle();
            Assert.False(shown.Button("Change").IsEnabled);
            Assert.False(shown.Button("Sign out").IsFocused);
            shown.Click("Cancel");
            Assert.Equal((true, 0), (shell.IsFree, done));

            shell.Question = new ConfirmQuestion("Sign out?", "Text", "Sign out", () => done++);
            Ui.Settle();
            shown.Click("Sign out");
            Assert.Equal((true, 1), (shell.IsFree, done));
        });
    }
}
