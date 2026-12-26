using System.Security.Cryptography;
using System.Text;
using System.Collections.Concurrent;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Models;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>What a press of the hotkey starts. No hotkey is registered, and no window of this PC is looked at.</summary>
public class HotkeyTests
{
    [Fact]
    public void HeldHotkeyCountsOnce()
    {
        var hotKey = new WindowsHotKey(VirtualKeys.A, RegisterHotKeyModifiers.Ctrl | RegisterHotKeyModifiers.Alt);

        Assert.Equal(RegisterHotKeyModifiers.Ctrl | RegisterHotKeyModifiers.Alt | RegisterHotKeyModifiers.NoRepeat, hotKey.RegisteredModifiers);
        Assert.DoesNotContain("NoRepeat", JsonSerializer.Serialize(hotKey));
    }

    [Fact]
    public async Task PressWhileARunIsUnderWayDoesNothing()
    {
        using var server = CreateServer("""{"ciphers":[]}""");
        var configuration = CreateConfiguration(server, new byte[64]);
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, _ => { }, state);
        var desktop = new OneWindow();
        var windows = new OneProgram();
        var typer = new AutoTyper(desktop);
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true, SearchCover = SearchCover.RulesOnly }, _ => { }, state, typer, windows);
        var results = new List<HotkeyResult>();
        viewModel.HotkeyHandled += (_, result) => results.Add(result);
        var runs = 0;
        viewModel.HotkeyHandled += (_, result) => runs += result.Outcome == HotkeyOutcome.NoMatch ? 1 : 0;
        for (var i = 0; i < 100 && runs == 0; i++)
        {
            await Task.Delay(50); // until the empty vault is there
            hotkeys.Press();
        }

        Assert.Equal(1, runs);

        using (typer.TryStartRun())
        {
            hotkeys.Press();
            Assert.Equal(1, runs);
        }

        hotkeys.Press();
        Assert.Equal(2, runs);

        // The desktop of this test allows no key, so typing anything would fail loudly.
        results.Clear();
        windows.Need = ElevationNeed.Yes;
        hotkeys.Press();
        windows.Need = ElevationNeed.Unknown;
        hotkeys.Press();
        Assert.Equal([HotkeyOutcome.NeedsAdministrator, HotkeyOutcome.NeedsAdministrator], results.Select(result => result.Outcome));

        // In a window of AutoType itself nothing happens.
        desktop.Window = new TargetWindow(1, (uint)Environment.ProcessId, 1);
        hotkeys.Press();
        Assert.Equal(2, results.Count);
    }

    /// <summary>From the vault to the keys: two rules fit the window, the user picks one, and only the chosen piece is typed.</summary>
    [Fact]
    public async Task SeveralRulesAskWhichLogin()
    {
        var rule = Encrypt("""{"Title":"^title$","Sequence":"{USERNAME}{TAB}{PASSWORD}{ENTER}"}""");
        var field = $$"""{"Name":"{{Encrypt("AutoType:Custom")}}","Value":"{{rule}}","Type":0}""";
        var first = $$"""{"Id":"1","Type":1,"Name":"{{Encrypt("First")}}","Login":{"Username":"{{Encrypt("a")}}","Password":"{{Encrypt("b")}}"},"Fields":[{{field}}]}""";
        var second = $$"""{"Id":"2","Type":1,"Name":"{{Encrypt("Second")}}","Reprompt":1,"Login":{"Username":"{{Encrypt("c")}}","Password":"{{Encrypt("d")}}","Totp":"{{Encrypt("JBSWY3DPEHPK3PXP")}}"},"Fields":[{{field}}]}""";
        using var server = new LoopbackServer(r => new Reply(200, r.Path switch
        {
            "/identity/connect/token" => """{"access_token":"a.b.c","expires_in":3600}""",
            "/api/accounts/revision-date" => "1767268800000",
            _ => $$"""{"ciphers":[{{first}},{{second}}]}""",
        }));
        var configuration = new BitwardenClientConfiguration
        {
            base_address = server.Address, email = "user@example.com", encryption_key = Convert.ToBase64String(new byte[64]), refresh_token = "REFRESH",
            device_name = "name", device_identifier = "device",
        };
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, _ => { }, state);
        var desktop = new OneWindow { Allows = true };
        var picker = new OneAnswer();
        var proof = new OneProof();
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state,
            new AutoTyper(desktop), new OneProgram(), picker, proof: proof);
        var results = new List<HotkeyResult>();
        viewModel.HotkeyHandled += (_, result) => results.Add(result);

        for (var i = 0; i < 100 && picker.Requests.Count == 0; i++)
        {
            await Task.Delay(50); // until the vault is there
            hotkeys.Press();
        }

        Assert.Empty(proof.Requests);

        // The user closed the list: nothing is typed, and there is no note about it.
        var request = Assert.Single(picker.Requests);
        Assert.DoesNotContain(results, result => result.Outcome != HotkeyOutcome.NoLogins);
        Assert.Empty(desktop.Typed);
        Assert.Equal(["First", "Second"], request.Known.Select(row => row.Login.Name));
        Assert.Equal(["a", "c"], request.Known.Select(row => row.Login.User));
        Assert.Equal([false, true], request.Known.Select(row => row.Login.HasCode));
        Assert.Equal([false, true], request.Known.Select(row => row.Login.AsksForMasterPassword));
        Assert.All(request.Known, row => Assert.Equal(LoginOrigin.Rule, row.Origin));

        results.Clear();
        picker.Answer = r => new PickerChoice(r.Known[1], Piece.Password);

        // The second login is marked in Bitwarden, so it asks, although a rule names it.
        proof.Answer = Proof.Refused;
        hotkeys.Press();
        Assert.Empty(results);
        proof.Answer = Proof.CannotCheck;
        hotkeys.Press();
        Assert.Equal(HotkeyOutcome.CannotCheckMasterPassword, Assert.Single(results).Outcome);
        Assert.Empty(desktop.Typed);
        Assert.Equal(new ProofRequest("Second", "program", "title", IsMarked: true), proof.Requests[^1]);

        results.Clear();
        proof.Answer = Proof.Given;
        hotkeys.Press();
        Assert.Equal((HotkeyOutcome.Typed, "Second"), (Assert.Single(results).Outcome, results[0].Login));
        Assert.Equal("d", desktop.Typed); // and no Enter after it

        desktop.Typed = "";
        picker.Answer = r => new PickerChoice(r.Known[0], Piece.All);
        var asked = proof.Requests.Count;
        hotkeys.Press();
        Assert.Equal(asked, proof.Requests.Count);
        Assert.Equal("a\tb\r", desktop.Typed);
    }

    /// <summary>A program that nobody prepared: the first press offers, the next ones know.</summary>
    [Fact]
    public async Task PickOnceThenItKnows()
    {
        var entry = $$$"""{"Id":"1","Type":1,"Name":"{{{Encrypt("Harbour")}}}","Login":{"Username":"{{{Encrypt("a")}}}","Password":"{{{Encrypt("b")}}}"}}""";
        using var server = CreateServer($$"""{"ciphers":[{{entry}}]}""");
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, CreateConfiguration(server, new byte[64]), _ => { }, state);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var desktop = new OneWindow { Allows = true };
        var picker = new OneAnswer();
        var proof = new OneProof();
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state,
            new AutoTyper(desktop), new OneProgram { Path = @"C:\Apps\ledger.exe" }, picker, clock: clock, proof: proof);
        for (var i = 0; i < 100 && picker.Requests.Count == 0; i++)
        {
            await Task.Delay(50); // until the vault is there
            hotkeys.Press();
        }

        var results = new List<HotkeyResult>();
        viewModel.HotkeyHandled += (_, result) => results.Add(result);

        // Nobody but the owner of the logins may bring one into a new program.
        proof.Answer = Proof.Refused;
        picker.Answer = r => new PickerChoice(r.Searched[0], Piece.All);
        hotkeys.Press();
        Assert.Equal(("", 0), (desktop.Typed, viewModel.Places.Places.Count));
        Assert.Empty(results);
        proof.Requests.Clear();
        proof.Answer = Proof.Given;

        // A run that stops is not remembered.
        picker.Answer = r => new PickerChoice(r.Searched[0], Piece.All);
        desktop.IsClosed = true;
        hotkeys.Press();
        Assert.Equal(new ProofRequest("Harbour", "program", "title", IsMarked: false), Assert.Single(proof.Requests));
        Assert.Equal(HotkeyOutcome.Stopped, Assert.Single(results).Outcome);
        Assert.Empty(viewModel.Places.Places);

        desktop.IsClosed = false;
        hotkeys.Press();
        Assert.Equal("a\tb", desktop.Typed);
        Assert.Equal((HotkeyOutcome.Typed, "ledger", "1"), (results[1].Outcome, results[1].NewPlace?.Program, results[1].LoginId));
        Assert.Equal("1", Assert.Single(Assert.Single(viewModel.Places.Places).Logins).Id);

        // Right after it, the list comes with the next piece.
        picker.Answer = _ => null;
        hotkeys.Press();
        Assert.Equal((Piece.Password, true), (picker.Requests[^1].Piece, picker.Requests[^1].Known[0].IsJustTyped));

        // Later it is typed at once, with Enter and without a note.
        clock.Advance(TimeSpan.FromMinutes(3));
        desktop.Typed = "";
        var asked = picker.Requests.Count;
        hotkeys.Press();
        Assert.Equal((asked, "a\tb\r"), (picker.Requests.Count, desktop.Typed));
        Assert.Null(results[^1].NewPlace);
        Assert.Equal(2, proof.Requests.Count); // the run that stopped, and the first one that did not
    }

    /// <summary>From the field "AutoType" in the vault to the keys. The user picks the login from the list.</summary>
    [Theory]
    [InlineData("{USERNAME}{ENTER}{NEXT}{PASSWORD}{ENTER}", "a")]
    [InlineData("{USERNAME}{TAB}{PASSWORD}{ENTER}{DELAY=500}", "a\tb")]
    [InlineData("{USERNAME}{TAB}{PASSWORD}{ ENTER }", "a\tb")]
    [InlineData("{USERNAME}{TAB}{PASSWORD}{VK13}", "a\tb")]
    [InlineData("{USERNAME}{TAB}{PASSWORD}{ENTER} ", "a\tb")]
    [InlineData("{USERNAME}{ENTER}{DELAY=900}{PASSWORD}{ENTER}", "a\rb")]
    public async Task TheFirstRunEndsWithoutEnter(string sequence, string typed)
    {
        using var stage = new Stage(CreateEntry("1", "Harbour", $$"""{"Name":"{{Encrypt("AutoType")}}","Value":"{{Encrypt(sequence)}}","Type":0}"""));
        await stage.LoadAsync();
        stage.Picker.Answer = r => new PickerChoice(r.Searched[0], Piece.All);
        stage.Hotkeys.Press();
        Assert.Equal(typed, stage.Desktop.Typed);

        if (sequence.Contains("{NEXT}", StringComparison.Ordinal))
        {
            // The same window gets the next part at once, and that is the first run too.
            stage.Hotkeys.Press();
            Assert.Equal((1, "ab"), (stage.Picker.Requests.Count, stage.Desktop.Typed));

            // The second run has every Enter.
            stage.Clock.Advance(TimeSpan.FromMinutes(3));
            stage.Desktop.Typed = "";
            stage.Hotkeys.Press();
            stage.Hotkeys.Press();
            Assert.Equal((1, "a\rb\r"), (stage.Picker.Requests.Count, stage.Desktop.Typed));
        }
    }

    [Fact]
    public async Task ThePasswordDoesNotFollowIntoAnotherWindow()
    {
        using var stage = new Stage(CreateEntry("1", "Harbour", $$"""{"Name":"{{Encrypt("AutoType")}}","Value":"{{Encrypt("{USERNAME}{ENTER}{NEXT}{PASSWORD}{ENTER}")}}","Type":0}"""));
        await stage.LoadAsync();
        stage.Picker.Answer = r => new PickerChoice(r.Searched[0], Piece.All);
        stage.Hotkeys.Press();
        stage.Picker.Answer = _ => null;
        stage.Desktop.Title = () => "a quite other window";
        stage.Hotkeys.Press();
        Assert.Equal((2, "a"), (stage.Picker.Requests.Count, stage.Desktop.Typed));
        Assert.Equal(Piece.Password, stage.Picker.Requests[^1].Piece);
    }

    [Fact]
    public async Task SigningOutWhileTheQuestionIsOpenTypesNothing()
    {
        using var stage = new Stage(CreateEntry("1", "Harbour"));
        await stage.LoadAsync();
        stage.Picker.Answer = r => new PickerChoice(r.Searched[0], Piece.All);
        stage.Proof.WhileOpen = () =>
        {
            stage.State.SetState(AutoTypeConfigurationStates.NotConfigured);
            Assert.True(SpinWait.SpinUntil(() => stage.ViewModel.Vault is null, TimeSpan.FromSeconds(10)));
        };
        stage.Hotkeys.Press();
        Assert.Single(stage.Proof.Requests);
        Assert.Equal(("", HotkeyOutcome.NoLogins), (stage.Desktop.Typed, Assert.Single(stage.Results).Outcome));
        Assert.Empty(stage.ViewModel.Places.Places);
    }

    /// <summary>The two minutes count from the answer. A run in between does not make them longer.</summary>
    [Fact]
    public async Task TheMasterPasswordCountsForTwoMinutesFromTheAnswer()
    {
        using var stage = new Stage(CreateEntry("1", "Harbour", isMarked: true), CreateEntry("2", "Other"));
        await stage.LoadAsync();
        stage.Picker.Answer = r => new PickerChoice(r.Searched.Single(row => row.Login.Id == "1"), Piece.Password);
        stage.Hotkeys.Press();
        Assert.Single(stage.Proof.Requests);

        stage.Clock.Advance(TimeSpan.FromSeconds(100));
        stage.Hotkeys.Press();
        Assert.Equal((1, "bb"), (stage.Proof.Requests.Count, stage.Desktop.Typed));

        // Only 100 seconds after the last run, but 200 after the answer.
        stage.Clock.Advance(TimeSpan.FromSeconds(100));
        stage.Proof.Answer = Proof.Refused;
        stage.Hotkeys.Press();
        Assert.Equal((2, "bb"), (stage.Proof.Requests.Count, stage.Desktop.Typed));

        // A new answer starts them again, and another login in between ends them.
        stage.Proof.Answer = Proof.Given;
        stage.Hotkeys.Press();
        stage.Hotkeys.Press();
        Assert.Equal((3, "bbbb"), (stage.Proof.Requests.Count, stage.Desktop.Typed));
        var same = stage.Picker.Answer;
        stage.Picker.Answer = r => new PickerChoice(r.Searched.Single(row => row.Login.Id == "2"), Piece.Password);
        stage.Hotkeys.Press();
        stage.Picker.Answer = same;
        stage.Hotkeys.Press();
        Assert.Equal(["Harbour", "Harbour", "Harbour", "Other", "Harbour"], stage.Proof.Requests.Select(request => request.Login));
    }

    private static string CreateEntry(string id, string name, string? field = null, bool isMarked = false)
    {
        return $$"""{"Id":"{{id}}","Type":1,"Name":"{{Encrypt(name)}}","Reprompt":{{(isMarked ? 1 : 0)}},"Login":{"Username":"{{Encrypt("a")}}","Password":"{{Encrypt("b")}}"},"Fields":[{{field}}]}""";
    }

    /// <summary>Everything from the vault to the keys, with a program that nobody prepared.</summary>
    private sealed class Stage : IDisposable
    {
        private readonly LoopbackServer _server;
        private readonly BitwardenService _service;

        public Stage(params string[] entries)
        {
            _server = CreateServer($$"""{"ciphers":[{{string.Join(",", entries)}}]}""");
            State.SetState(AutoTypeConfigurationStates.Configured);
            _service = new BitwardenService(NullLogger<BitwardenService>.Instance, CreateConfiguration(_server, new byte[64]), _ => { }, State);
            ViewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, Hotkeys, _service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, State,
                new AutoTyper(Desktop), new OneProgram { Path = @"C:\Apps\ledger.exe" }, Picker, clock: Clock, proof: Proof);
            ViewModel.HotkeyHandled += (_, result) => Results.Add(result);
        }

        public StateController<AutoTypeConfigurationStates> State { get; } = new();

        public Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));

        public OneWindow Desktop { get; } = new() { Allows = true };

        public OneAnswer Picker { get; } = new();

        public OneProof Proof { get; } = new();

        public Hotkeys Hotkeys { get; } = new();

        public AutoTypeViewModel ViewModel { get; }

        public List<HotkeyResult> Results { get; } = [];

        public async Task LoadAsync()
        {
            for (var i = 0; i < 200 && ViewModel.Vault is null; i++)
            {
                await Task.Delay(50);
            }

            Assert.NotNull(ViewModel.Vault);
        }

        public void Dispose()
        {
            ViewModel.Dispose();
            Hotkeys.Dispose();
            _service.Dispose();
            _server.Dispose();
        }
    }

    /// <summary>With the key of zeros that these tests sign in with.</summary>
    internal static string Encrypt(string text)
    {
        var iv = new byte[16];
        using var aes = Aes.Create();
        aes.Key = new byte[32];
        var data = aes.EncryptCbc(Encoding.UTF8.GetBytes(text), iv);
        var mac = HMACSHA256.HashData(new byte[32], (byte[])[.. iv, .. data]);
        return $"2.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(data)}|{Convert.ToBase64String(mac)}";
    }

    internal sealed class OneAnswer : IPicker
    {
        public List<PickerRequest> Requests { get; } = [];

        public Func<PickerRequest, PickerChoice?> Answer { get; set; } = _ => null;

        public Task<PickerChoice?> ChooseAsync(PickerRequest request, TargetWindow target)
        {
            Requests.Add(request);
            return Task.FromResult(Answer(request));
        }

        public void BringToFront()
        {
        }
    }

    [Fact]
    public async Task LoginWithAKeyOfItsOwnIsTyped()
    {
        byte[] accountKey = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];
        byte[] ownKey = [.. accountKey.Reverse()];
        var entry = VaultRulesTests.CreateEntry("a", ownKey, """{"Title":"title","Sequence":"{PASSWORD}"}""");
        entry.Key = VaultRulesTests.Encrypt(ownKey, accountKey);
        var vault = JsonSerializer.Serialize(new SyncResponse { Ciphers = [entry] }, JsonSerializerOptions.Web);
        using var server = CreateServer(vault);
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, CreateConfiguration(server, accountKey), _ => { }, state);
        var window = new OneWindow { Allows = true };
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, new AutoTyper(window), new OneProgram());

        for (var i = 0; i < 100 && window.Typed.Length == 0; i++)
        {
            await Task.Delay(50); // until the vault is there
            hotkeys.Press();
        }

        Assert.StartsWith("password of a", window.Typed);
    }

    [Fact]
    public async Task NoTitleOfAWindowIsLogged()
    {
        const string title = "title of a private window";
        byte[] key = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];
        var entry = VaultRulesTests.CreateEntry("a", key, """{"Title":"title","Sequence":"{PASSWORD}"}""");
        using var server = CreateServer(JsonSerializer.Serialize(new SyncResponse { Ciphers = [entry] }, JsonSerializerOptions.Web));
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, CreateConfiguration(server, key), _ => { }, state);
        var window = new OneWindow { Title = () => title, Allows = true };
        var program = new OneProgram { Need = ElevationNeed.Yes };
        using var hotkeys = new Hotkeys();
        var log = new Lines();
        using var viewModel = new AutoTypeViewModel(log, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, new AutoTyper(window), program);
        var results = new ConcurrentQueue<HotkeyResult>();
        viewModel.HotkeyHandled += (_, result) => results.Enqueue(result);
        for (var i = 0; i < 100 && viewModel.Vault is null; i++)
        {
            await Task.Delay(50); // the note about the administrator comes without the vault, what follows needs it
        }

        hotkeys.Press();

        Assert.Equal((HotkeyOutcome.NeedsAdministrator, title), (results.Last().Outcome, results.Last().Title));
        Assert.Contains("needs administrator rights", Assert.Single(log));

        // The title changes before the first key.
        var asked = 0;
        program.Need = ElevationNeed.No;
        window.Title = () => $"{title} {asked++}";
        hotkeys.Press();
        Assert.True(SpinWait.SpinUntil(() => log.Count == 2, TimeSpan.FromSeconds(10)));

        // Something breaks, and the error names the window.
        asked = 0;
        window.Title = () => asked++ == 0 ? title : throw new InvalidOperationException(title);
        Assert.True(SpinWait.SpinUntil(() =>
        {
            asked = 0;
            hotkeys.Press(); // the run before may still be ending
            return log.Count > 2;
        }, TimeSpan.FromSeconds(10)));

        Assert.Contains("Auto-type stopped", log.ElementAt(1));
        Assert.Contains("InvalidOperationException", log.ElementAt(2));
        Assert.All(log, line => Assert.DoesNotContain("private", line));
    }

    private sealed class Lines : ConcurrentQueue<string>, ILogger<AutoTypeViewModel>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Enqueue($"{formatter(state, exception)} {exception}");
        }
    }

    [Fact]
    public void SwitchingOffWhileTheHotkeyIsCheckedStays()
    {
        var hotkeys = new WaitingHotkeys();
        hotkeys.Enable();
        Assert.True(hotkeys is { IsEnabled: true, IsActive: false });
        hotkeys.StartCheckingHotkey();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => hotkeys.Waiting is not null, TimeSpan.FromSeconds(10)));

            // The check has begun, and now the user switches off.
            hotkeys.Disable();
            hotkeys.Waiting!();
            Assert.False(hotkeys.IsEnabled);

            hotkeys.IsFree = true;
            hotkeys.Enable();
            hotkeys.Disable();
            hotkeys.IsFree = false;
            hotkeys.Enable();
            hotkeys.IsFree = true;
            hotkeys.Waiting!();
            Assert.True(hotkeys is { IsEnabled: true, IsActive: true });
        }
        finally
        {
            hotkeys.StopCheckingHotkey();
        }
    }

    /// <summary>Holds back what would run on the thread of the windows. Another program has the hotkey until it is free.</summary>
    private sealed class WaitingHotkeys : HotkeyService
    {
        public bool IsFree { get; set; }

        public volatile Action? Waiting;

        protected override void RunOnUiThread(Action action) => Waiting = action;

        protected override bool Register(WindowsHotKey hotKey) => IsFree;

        protected override void Unregister(WindowsHotKey hotKey)
        {
        }
    }

    internal static LoopbackServer CreateServer(string vault) => new(r => new Reply(200, r.Path switch
    {
        "/identity/connect/token" => """{"access_token":"a.b.c","expires_in":3600}""",
        "/api/accounts/revision-date" => "1767268800000",
        _ => vault,
    }));

    internal static BitwardenClientConfiguration CreateConfiguration(LoopbackServer server, byte[] key) => new()
    {
        base_address = server.Address, email = "user@example.com", encryption_key = Convert.ToBase64String(key), refresh_token = "REFRESH",
        device_name = "name", device_identifier = "device",
    };

    internal sealed class OneProof : IUserProof
    {
        public List<ProofRequest> Requests { get; } = [];

        public Proof Answer { get; set; } = Proof.Given;

        public TimeSpan Wait => TimeSpan.FromSeconds(20);

        /// <summary>What happens before the user answers.</summary>
        public Action WhileOpen { get; set; } = () => { };

        public Task<Proof> AskAsync(ProofRequest request, TargetWindow target)
        {
            Requests.Add(request);
            WhileOpen();
            return Task.FromResult(Answer);
        }

        public void BringToFront()
        {
        }
    }

    internal sealed class Hotkeys : HotkeyService
    {
        public override void Enable()
        {
        }

        public override void Disable()
        {
        }

        public void Press() => ExecuteOnHotKey(new WindowsHotKey(VirtualKeys.A, RegisterHotKeyModifiers.Ctrl));
    }

    internal sealed class OneProgram : IWindowInspector
    {
        public ElevationNeed Need { get; set; }

        public WindowFacts? Describe(TargetWindow window) => new("program", "class", Path);

        public string? Path { get; init; }

        public ElevationNeed GetElevationNeed(TargetWindow window) => Need;
    }

    internal sealed class OneWindow : ITypingDesktop
    {
        public TargetWindow Window { get; set; } = new(1, 0, 1);

        public bool IsClosed { get; set; }

        /// <summary>False when a key would be an error.</summary>
        public bool Allows { get; init; }

        /// <summary>The characters that were typed, and the keys as the character of their number.</summary>
        public string Typed { get; set; } = "";

        public TargetWindow GetForeground() => Window;

        public Func<string> Title { get; set; } = () => "title";

        public string GetTitle(TargetWindow window) => Title();

        public bool Exists(TargetWindow window) => Allows ? !IsClosed : throw new NotSupportedException();

        public bool BringToFront(TargetWindow window) => throw new NotSupportedException();

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey) => Allows ? (false, false) : throw new NotSupportedException();

        public void KeyDown(byte virtualKey) => Add((char)virtualKey);

        public void KeyUp(byte virtualKey) => Add(null);

        public void TypeCharacter(string character) => Add(character[0]);

        public bool IsCapsLockOn() => Allows ? false : throw new NotSupportedException();

        public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn) => Allows ? null : throw new NotSupportedException();

        public Task Delay(TimeSpan time) => Allows ? Task.CompletedTask : throw new NotSupportedException();

        private void Add(char? character) => Typed += Allows ? character : throw new NotSupportedException();
    }
}