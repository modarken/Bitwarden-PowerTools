using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Utilities;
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
        using var server = new LoopbackServer(r => new Reply(200, r.Path switch
        {
            "/identity/connect/token" => """{"access_token":"a.b.c","expires_in":3600}""",
            "/api/accounts/revision-date" => "1767268800000",
            _ => """{"ciphers":[]}""",
        }));
        var configuration = new BitwardenClientConfiguration
        {
            base_address = server.Address, email = "user@example.com", encryption_key = Convert.ToBase64String(new byte[64]), refresh_token = "REFRESH",
            device_name = "name", device_identifier = "device",
        };
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, _ => { }, state);
        var desktop = new OneWindow();
        var windows = new OneProgram();
        var typer = new AutoTyper(desktop);
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, typer, windows);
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
        var desktop = new OneWindow { Typed = [] };
        var picker = new OneAnswer();
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state,
            new AutoTyper(desktop), new OneProgram(), picker);
        var results = new List<HotkeyResult>();
        viewModel.HotkeyHandled += (_, result) => results.Add(result);

        for (var i = 0; i < 100 && picker.Requests.Count == 0; i++)
        {
            await Task.Delay(50); // until the vault is there
            hotkeys.Press();
        }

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
        hotkeys.Press();
        Assert.Equal((HotkeyOutcome.Typed, "Second"), (Assert.Single(results).Outcome, results[0].Login));
        Assert.Equal("d"u8.ToArray(), desktop.Typed); // and no Enter after it

        desktop.Typed.Clear();
        picker.Answer = r => new PickerChoice(r.Known[0], Piece.All);
        hotkeys.Press();
        Assert.Equal("a\tb\r"u8.ToArray(), desktop.Typed);
    }

    /// <summary>With the key of zeros that these tests sign in with.</summary>
    private static string Encrypt(string text)
    {
        var iv = new byte[16];
        using var aes = Aes.Create();
        aes.Key = new byte[32];
        var data = aes.EncryptCbc(Encoding.UTF8.GetBytes(text), iv);
        var mac = HMACSHA256.HashData(new byte[32], (byte[])[.. iv, .. data]);
        return $"2.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(data)}|{Convert.ToBase64String(mac)}";
    }

    private sealed class OneAnswer : IPicker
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

    private sealed class Hotkeys : HotkeyService
    {
        public override void Enable()
        {
        }

        public override void Disable()
        {
        }

        public void Press() => ExecuteOnHotKey(new WindowsHotKey(VirtualKeys.A, RegisterHotKeyModifiers.Ctrl));
    }

    private sealed class OneProgram : IWindowInspector
    {
        public ElevationNeed Need { get; set; }

        public WindowFacts? Describe(TargetWindow window) => new("program", "class");

        public ElevationNeed GetElevationNeed(TargetWindow window) => Need;
    }

    private sealed class OneWindow : ITypingDesktop
    {
        public TargetWindow Window { get; set; } = new(1, 0, 1);

        /// <summary>The keys and characters that were typed. While this is null, a key is an error.</summary>
        public List<byte>? Typed { get; init; }

        public TargetWindow GetForeground() => Window;

        public string GetTitle(TargetWindow window) => "title";

        public bool Exists(TargetWindow window) => Typed is not null ? true : throw new NotSupportedException();

        public bool BringToFront(TargetWindow window) => throw new NotSupportedException();

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey) => Typed is not null ? (false, false) : throw new NotSupportedException();

        public void KeyDown(byte virtualKey) => (Typed ?? throw new NotSupportedException()).Add(virtualKey);

        public void KeyUp(byte virtualKey) => _ = Typed ?? throw new NotSupportedException();

        public void TypeCharacter(string character) => (Typed ?? throw new NotSupportedException()).Add((byte)character[0]);

        public bool IsCapsLockOn() => Typed is null ? throw new NotSupportedException() : false;

        public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn) => Typed is not null ? null : throw new NotSupportedException();

        public Task Delay(TimeSpan time) => Typed is not null ? Task.CompletedTask : throw new NotSupportedException();
    }
}
