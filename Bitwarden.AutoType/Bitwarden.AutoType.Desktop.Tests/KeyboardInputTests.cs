using System.Runtime.InteropServices;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>What Windows would get. Nothing is sent.</summary>
public class KeyboardInputTests
{
    private const uint Extended = 1;
    private const uint Up = 2;
    private const uint Unicode = 4;

    [Theory]
    [InlineData("€")]
    [InlineData("\\")]
    [InlineData("😀")]
    public void CharacterIsSentAsItsUnits(string character)
    {
        var inputs = KeyboardInput.ForCharacter(character);

        Assert.Equal(
            character.SelectMany(unit => new[] { ((ushort)0, (ushort)unit, Unicode), ((ushort)0, (ushort)unit, Unicode | Up) }),
            inputs.Select(input => (input.Data.Keyboard.VirtualKey, input.Data.Keyboard.ScanCode, input.Data.Keyboard.Flags)));
        Assert.All(inputs, input => Assert.Equal(1u, input.Type));
    }

    [Theory]
    [InlineData(VirtualKeys.Tab, 0x0F, 0)]
    [InlineData(VirtualKeys.Return, 0x1C, 0)]
    [InlineData(VirtualKeys.LeftShift, 0x2A, 0)]
    [InlineData(VirtualKeys.RightShift, 0x36, 0)]
    [InlineData(VirtualKeys.RightControl, 0x1D, Extended)]
    [InlineData(VirtualKeys.RightMenu, 0x38, Extended)]
    [InlineData(VirtualKeys.LeftWindows, 0x5B, Extended)]
    [InlineData(VirtualKeys.Left, 0x4B, Extended)]
    [InlineData(VirtualKeys.Prior, 0x49, Extended)]
    [InlineData(VirtualKeys.Home, 0x47, Extended)]
    [InlineData(VirtualKeys.Delete, 0x53, Extended)]
    [InlineData(VirtualKeys.Insert, 0x52, Extended)]
    [InlineData(VirtualKeys.Snapshot, 0x37, Extended)]
    [InlineData(VirtualKeys.NumLock, 0x45, Extended)]
    [InlineData(VirtualKeys.Numpad4, 0x4B, 0)]
    public void KeyIsSentAsARealKeyboardDoes(VirtualKeys key, int scanCode, uint flags)
    {
        var (down, up) = (KeyboardInput.ForKey((byte)key, false).Data.Keyboard, KeyboardInput.ForKey((byte)key, true).Data.Keyboard);

        Assert.Equal(((ushort)key, scanCode, flags), (down.VirtualKey, down.ScanCode, down.Flags));
        Assert.Equal(((ushort)key, scanCode, flags | Up), (up.VirtualKey, up.ScanCode, up.Flags));
    }

    [Fact]
    public void SizeIsTheOneThatWindowsExpects()
    {
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<INPUT>());
    }
}
