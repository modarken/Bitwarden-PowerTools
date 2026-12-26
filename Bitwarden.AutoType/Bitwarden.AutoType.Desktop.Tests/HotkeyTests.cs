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
        var typer = new AutoTyper(new OneWindow());
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, typer);
        var runs = 0;
        viewModel.NoMatchDetected += (_, _) => runs++;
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
        var window = new OneWindow();
        using var hotkeys = new Hotkeys();
        using var viewModel = new AutoTypeViewModel(NullLogger<AutoTypeViewModel>.Instance, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, new AutoTyper(window));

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
        var window = new OneWindow { Title = () => title, IsProtected = true };
        using var hotkeys = new Hotkeys();
        var log = new Lines();
        using var viewModel = new AutoTypeViewModel(log, hotkeys, service, new AutoTypeSettings { AutoTypeOnOff = true }, _ => { }, state, new AutoTyper(window)) { IsRunningAsAdmin = false };
        for (var i = 0; i < 100 && !viewModel.ShowElevationWarning; i++)
        {
            await Task.Delay(50); // until the vault is there
            hotkeys.Press();
        }

        Assert.Contains(title, viewModel.ElevationWarningMessage);
        Assert.Contains("Elevation required", Assert.Single(log));

        // The title changes before the first key.
        var asked = 0;
        window.IsProtected = false;
        window.Title = () => $"{title} {asked++}";
        hotkeys.Press();
        Assert.True(SpinWait.SpinUntil(() => log.Count == 2, TimeSpan.FromSeconds(10)));

        // Something breaks, and the error names the window.
        window.Title = () => throw new InvalidOperationException(title);
        Assert.True(SpinWait.SpinUntil(() =>
        {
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

    private static LoopbackServer CreateServer(string vault) => new(r => new Reply(200, r.Path switch
    {
        "/identity/connect/token" => """{"access_token":"a.b.c","expires_in":3600}""",
        "/api/accounts/revision-date" => "1767268800000",
        _ => vault,
    }));

    private static BitwardenClientConfiguration CreateConfiguration(LoopbackServer server, byte[] key) => new()
    {
        base_address = server.Address, email = "user@example.com", encryption_key = Convert.ToBase64String(key), refresh_token = "REFRESH",
        device_name = "name", device_identifier = "device",
    };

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

    /// <summary>One window that is always in front and takes characters, no keys.</summary>
    private sealed class OneWindow : ITypingDesktop
    {
        public string Typed { get; private set; } = "";

        public TargetWindow GetForeground() => new(0, (uint)Environment.ProcessId, 1);

        public Func<string> Title { get; set; } = () => "title";

        public bool IsProtected { get; set; }

        public string GetTitle(TargetWindow window) => Title();

        public bool NeedsElevation(TargetWindow window) => IsProtected;

        public bool Exists(TargetWindow window) => true;

        public bool BringToFront(TargetWindow window) => throw new NotSupportedException();

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey) => (false, false);

        public void KeyDown(byte virtualKey) => throw new NotSupportedException();

        public void KeyUp(byte virtualKey) => throw new NotSupportedException();

        public void TypeCharacter(string character) => Typed += character;

        public bool IsCapsLockOn() => false;

        public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn) => null;

        public Task Delay(TimeSpan time) => Task.CompletedTask;
    }
}