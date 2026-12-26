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

        public TargetWindow GetForeground() => Window;

        public string GetTitle(TargetWindow window) => "title";

        public bool Exists(TargetWindow window) => throw new NotSupportedException();

        public bool BringToFront(TargetWindow window) => throw new NotSupportedException();

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey) => throw new NotSupportedException();

        public void KeyDown(byte virtualKey) => throw new NotSupportedException();

        public void KeyUp(byte virtualKey) => throw new NotSupportedException();

        public Task Delay(TimeSpan time) => throw new NotSupportedException();
    }
}
