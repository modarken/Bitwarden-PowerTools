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

    private sealed class OneWindow : ITypingDesktop
    {
        public TargetWindow GetForeground() => new(0, (uint)Environment.ProcessId, 1);

        public string GetTitle(TargetWindow window) => "title";

        public bool Exists(TargetWindow window) => throw new NotSupportedException();

        public bool BringToFront(TargetWindow window) => throw new NotSupportedException();

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey) => throw new NotSupportedException();

        public void KeyDown(byte virtualKey) => throw new NotSupportedException();

        public void KeyUp(byte virtualKey) => throw new NotSupportedException();

        public void TypeCharacter(string character) => throw new NotSupportedException();

        public bool IsCapsLockOn() => throw new NotSupportedException();

        public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn) => throw new NotSupportedException();

        public Task Delay(TimeSpan time) => throw new NotSupportedException();
    }
}
