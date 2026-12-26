using System.Collections.Concurrent;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using static Bitwarden.AutoType.Desktop.Tests.HotkeyTests;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The real parts with a made-up server, a recorder for the window and the clock, and nothing on the screen.</summary>
public sealed class AppControllerTests : IDisposable
{
    private static readonly string Vault =
        $$$"""{"ciphers":[{"Id":"1","Type":1,"Name":"{{{Encrypt("Harbour")}}}","Login":{"Username":"{{{Encrypt("a")}}}","Password":"{{{Encrypt("b")}}}"}}]}""";

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly AutoTypeSettings _settings = new() { AutoTypeOnOff = true };
    private readonly StateController<AutoTypeConfigurationStates> _state = new();
    private readonly AppStatusTests.Releases _releases = new();
    private readonly RecordingView _view = new();
    private readonly NoteTests.RecordingScreen _notes = new();
    private readonly Hotkeys _hotkeys = new();
    private readonly ConcurrentQueue<Action> _later = new();
    private readonly List<IDisposable> _cleanup = [];
    private string? _settingsProblem;
    private int _saves;
    private int _exits;

    public void Dispose()
    {
        foreach (var part in Enumerable.Reverse(_cleanup))
        {
            part.Dispose();
        }

        _hotkeys.Dispose();
    }

    private T Keep<T>(T part)
        where T : IDisposable
    {
        _cleanup.Add(part);
        return part;
    }

    /// <param name="token">What the server says to the sign-in. Null when nobody signed in on this PC.</param>
    private AppController Create(Reply? token, out LoopbackServer? server)
    {
        BitwardenClientConfiguration configuration = new();
        server = null;
        if (token is not null)
        {
            var good = CreateServer(Vault);
            var answer = good.Answer;
            good.Answer = request => request.Path == "/identity/connect/token" && token.Status != 200 ? token : answer(request);
            configuration = CreateConfiguration(server = Keep(good), new byte[64]);
        }

        _state.SetState(configuration.Validate() ? AutoTypeConfigurationStates.Configured : AutoTypeConfigurationStates.NotConfigured);
        var service = Keep(new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, _ => { }, _state));
        void Save(AutoTypeSettings settings) => _saves++;
        var autoType = Keep(new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, _hotkeys, service, _settings, Save, _state,
            new AutoTyper(new OneWindow { Allows = true }), new OneProgram(), new OneAnswer(), clock: _clock, proof: new OneProof()));
        var updates = Keep(new UpdateService(_settings, Save, NullLogger<UpdateService>.Instance, _releases, _clock));
        var account = new SettingsControlViewModel(NullLogger<SettingsControlViewModel>.Instance, configuration, _ => { }, service, _state);
        var controller = Keep(new AppController(new AppParts(autoType, _hotkeys, service, account, updates, _settings, Save) { BackupFolder = @"D:\Backups", SettingsProblem = _settingsProblem }, _view, _notes,
            new AdminRestart(_ => throw new NotSupportedException(), () => _exits++), _later.Enqueue, () => _exits++, _clock));
        return controller;
    }

    private void Work()
    {
        while (_later.TryDequeue(out var action))
        {
            action();
        }
    }

    private async Task WaitUntil(Func<bool> isSo)
    {
        for (var i = 0; i < 200 && !isSo(); i++)
        {
            await Task.Delay(25);
            Work();
        }

        Assert.True(isSo());
    }

    [Fact]
    public void OnlyTheVeryFirstStartOpensTheWindow()
    {
        var controller = Create(token: null, out _);
        controller.Start();
        Assert.Equal([PageKind.Home], _view.Opened);
        Assert.Equal((TrayMark.Attention, AppCondition.NotSignedIn), (_view.Mark, controller.State.Status.Condition));
        Assert.Empty(_view.Messages);

        controller.Start();
        Assert.Single(_view.Opened);
    }

    [Fact]
    public async Task WithASignInItStaysAtTheClock()
    {
        var controller = Create(new Reply(200, ""), out _);
        controller.Start();
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Ready);

        Assert.Empty(_view.Opened);
        Assert.Empty(_view.Messages);
        Assert.Equal((TrayMark.None, 1), (_view.Mark, controller.State.Situation.Logins));
        Assert.StartsWith($"{AppName.Visible}: ", _view.Text);
        Assert.NotNull(_settings.LastSuccess);

        // Nothing is wrong, so the click shows what was open last.
        _view.ClickIcon(wasInFront: false);
        Assert.Equal([null], _view.Opened);
        _view.ClickIcon(wasInFront: true);
        Assert.Equal(1, _view.Closed);
    }

    [Fact]
    public async Task ARefusalIsSaidOnceAndTheIconLeadsToIt()
    {
        var controller = Create(new Reply(400, """{"error":"invalid_grant"}"""), out _);
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Refused);

        Assert.Equal(TrayMark.Attention, _view.Mark);
        var message = Assert.Single(_view.Messages);
        _view.ClickIcon(wasInFront: false);
        Assert.Equal([PageKind.Home], _view.Opened);

        message.OnClick();
        Assert.Equal(PageKind.Account, _view.Opened[^1]);
    }

    [Fact]
    public async Task SigningOutForgetsTheTimeOfTheLastAnswer()
    {
        var controller = Create(new Reply(200, ""), out _);
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Ready);

        controller.Shell.Go(PageKind.Account);
        var account = (AccountViewModel)controller.Shell.Page.Content;
        account.Account.ClearStoredAuthorization();
        Work();
        Assert.Equal((AppCondition.NotSignedIn, null, null), (controller.State.Status.Condition, controller.State.Situation.Logins, _settings.LastSuccess));
        Assert.Empty(_view.Messages);
    }

    [Theory]
    [InlineData(AppAction.SignIn, PageKind.Account)]
    [InlineData(AppAction.ShowQuestion, PageKind.Account)]
    [InlineData(AppAction.OpenAccount, PageKind.Account)]
    [InlineData(AppAction.LookForUpdate, PageKind.About)]
    [InlineData(AppAction.ShowUpdate, PageKind.About)]
    [InlineData(AppAction.ChooseHotkey, PageKind.Hotkey)]
    [InlineData(AppAction.ShowRules, PageKind.Rules)]
    [InlineData(AppAction.MakeRule, PageKind.Rules)]
    [InlineData(AppAction.ChangeSearch, PageKind.Logins)]
    [InlineData(AppAction.TurnOn, null)]
    [InlineData(AppAction.GetLogins, null)]
    public void EachButtonLeadsSomewhere(AppAction action, PageKind? page)
    {
        var controller = Create(token: null, out _);
        _settings.AutoTypeOnOff = false;
        controller.Run(action);
        Assert.Equal(page is { } kind ? [kind] : Array.Empty<PageKind?>(), _view.Opened);
        Assert.Equal(action == AppAction.LookForUpdate ? 1 : 0, _releases.Looks);
        Assert.Equal(action == AppAction.MakeRule, ((RulesViewModel)controller.Shell.Pages.First(p => p.Kind == PageKind.Rules).Content).IsMaking);
    }

    [Fact]
    public async Task TheMenuTurnsItOffAndOn()
    {
        var controller = Create(new Reply(200, ""), out var server);
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Ready);

        _view.AskMenu();
        Assert.Equal($"Open {AppName.Visible}|Turn auto-type off|Get logins now|Exit", string.Join('|', _view.Menu!.Items.Select(item => item.Text)));
        _view.Menu.Items[1].Command.Execute(null);
        await WaitUntil(() => _view.Mark == TrayMark.Off);
        Assert.False(_settings.AutoTypeOnOff);

        _view.AskMenu();
        Assert.Equal("Turn auto-type on", _view.Menu.Items[1].Text);
        _view.Menu.Items[1].Command.Execute(null);
        await WaitUntil(() => _view.Mark == TrayMark.None);

        var syncs = server!.Requests.Count;
        _view.Menu.Items[2].Command.Execute(null);
        await WaitUntil(() => server.Requests.Count > syncs);

        _view.Menu.Items[3].Command.Execute(null);
        Assert.Equal(1, _exits);
    }

    [Fact]
    public void TheFirstCloseSaysThatItGoesOn()
    {
        Create(token: null, out _);
        _view.CloseByUser();
        Assert.Equal(($"{AppName.Visible} keeps running", true), (_notes.Open!.Title, _notes.Place.IsAtClock));
        Assert.True(_settings.WasClosedOnce);

        _notes.Answer(_notes.Open.Buttons[1]);
        Assert.Equal(1, _exits);
        _view.CloseByUser();
        Assert.Equal(1, _notes.Shown);
    }

    [Fact]
    public void AProblemWithTheSettingsIsSaidAtTheStart()
    {
        _settingsProblem = "The file with your hotkey was missing.";
        Create(token: null, out _).Start();
        Assert.Equal(_settingsProblem, Assert.Single(_view.Messages).Text);
    }

    [Fact]
    public void PeopleWithBackupsReadOnceWhatToDo()
    {
        _settings.HadBackups = _settings.WasStartedOnce = true;
        var controller = Create(token: null, out _);
        controller.Start();
        var message = Assert.Single(_view.Messages);
        Assert.Equal($"{AppName.Visible} makes no backups any more", message.Title);
        Assert.Empty(_view.Opened);
        message.OnClick();
        Assert.Equal([PageKind.Home], _view.Opened);

        // The next start: the card is still there, the message is not repeated.
        controller.Dispose();
        controller = Create(token: null, out _);
        controller.Start();
        Assert.Single(_view.Messages);
        controller.Home.Backups!.OpenFolder.Execute(null);
        controller.Home.Backups.GetOldVersion.Execute(null);
        Assert.Equal([@"D:\Backups", "https://github.com/modarken/Bitwarden-PowerTools/releases/tag/v1.4.1"], _view.Addresses);
        controller.Home.Backups.Done.Execute(null);
        Assert.Null(controller.Home.Backups);

        controller.Dispose();
        controller = Create(token: null, out _);
        controller.Start();
        Assert.Null(controller.Home.Backups);
        Assert.Single(_view.Messages);
    }

    [Fact]
    public void ANewVersionIsSaidOnce()
    {
        Create(token: null, out _);
        _releases.Newest = "9.9.0";
        _clock.Advance(UpdateService.FirstLook);
        Work();
        var message = Assert.Single(_view.Messages);
        Assert.Equal("Version 9.9.0 is there", message.Title);
        message.OnClick();
        Assert.Equal([PageKind.About], _view.Opened);
        _clock.Advance(UpdateService.LookEvery + UpdateService.FirstLook);
        Work();
        Assert.Equal(2, _releases.Looks);
        Assert.Single(_view.Messages);
    }

    [Fact]
    public async Task ThePressOfTheHotkeyStandsOnHome()
    {
        _settings.SearchCover = SearchCover.RulesOnly;
        var controller = Create(new Reply(200, ""), out _);
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Ready);

        _hotkeys.Press();
        await WaitUntil(() => controller.Home.LastPress is not null);
        Assert.Equal(HotkeyOutcome.NoMatch, controller.Home.LastPress!.Result.Outcome);
        _notes.Answer(_notes.Open!.Buttons[1]);
        Assert.Equal([PageKind.Logins], _view.Opened);
    }

    [Fact]
    public async Task AfterTheRestartAsAdministratorItSaysSoOnce()
    {
        var controller = Create(new Reply(200, ""), out _);
        controller.SayAfterAdminRestart(isAnotherUser: false, () => new ScreenPlace(7));
        await WaitUntil(() => controller.State.Status.Condition == AppCondition.Ready);
        Assert.Equal((1, 7), (_notes.Shown, (int)_notes.Place.Window));
        Assert.Empty(_view.Opened);
    }

    [Fact]
    public void NothingHappensAfterTheEnd()
    {
        var controller = Create(token: null, out _);
        controller.Dispose();
        _view.ClickIcon(wasInFront: false);
        _view.AskMenu();
        _view.CloseByUser();
        _clock.Advance(TimeSpan.FromDays(2));
        Work();
        Assert.Empty(_view.Opened);
        Assert.Null(_view.Menu);
        Assert.Equal(0, _notes.Shown);
    }

    private sealed class RecordingView : IAppView
    {
        public event EventHandler? WindowClosed;

        public event EventHandler<bool>? IconClicked;

        public event EventHandler? MenuAsked;

        public ShellViewModel? Shell { get; private set; }

        public List<PageKind?> Opened { get; } = [];

        public int Closed { get; private set; }

        public TrayMark Mark { get; private set; }

        public string Text { get; private set; } = "";

        public TrayMenuViewModel? Menu { get; private set; }

        public List<(string Title, string Text, Action OnClick)> Messages { get; } = [];

        public void Use(ShellViewModel shell) => Shell = shell;

        public void OpenWindow(PageKind? page)
        {
            Opened.Add(page);
            if (page is { } kind)
            {
                Shell!.Go(kind);
            }
        }

        public void CloseWindow() => Closed++;

        public void ShowMark(TrayMark mark, string text) => (Mark, Text) = (mark, text);

        public void ShowMenu(TrayMenuViewModel menu) => Menu = menu;

        public void Notify(string title, string text, Action onClick) => Messages.Add((title, text, onClick));

        public List<string> Addresses { get; } = [];

        public void OpenAddress(string address) => Addresses.Add(address);

        public bool Copy(string text) => throw new NotSupportedException();

        public PickedWindow? FindWindow() => null;

        public void ClickIcon(bool wasInFront) => IconClicked?.Invoke(this, wasInFront);

        public void AskMenu() => MenuAsked?.Invoke(this, EventArgs.Empty);

        public void CloseByUser() => WindowClosed?.Invoke(this, EventArgs.Empty);
    }
}
