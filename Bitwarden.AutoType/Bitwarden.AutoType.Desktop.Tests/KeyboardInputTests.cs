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
    public void KeysAreCheckedAgainstTheRealLayout()
    {
        // The layout of this thread, whichever it is. Nothing is pressed.
        var (desktop, window) = (new WindowsTypingDesktop(), new TargetWindow(0, 0, 0));

        for (var c = 'a'; c <= 'z'; c++)
        {
            Assert.Equal((c.ToString(), true, false), (c.ToString(), desktop.FindKey(c.ToString(), window, false)?.GivesCharacter, desktop.FindKey(c.ToString(), window, true)?.GivesCharacter));
            Assert.True(desktop.FindKey(char.ToUpperInvariant(c).ToString(), window, false) is { WithShift: true, GivesCharacter: true });
        }

        Assert.True(desktop.FindKey(" ", window, true) is { VirtualKey: (byte)VirtualKeys.Space, WithShift: false, GivesCharacter: true });
        Assert.Null(desktop.FindKey("😀", window, false));
        Assert.Null(desktop.FindKey("Ⅷ", window, false));
    }

    [Fact]
    public void KeyOfAnUnknownLayoutIsOnlyAGuess()
    {
        // Windows names no layout for old console windows. Plain text then goes as Unicode, a shortcut takes the guess.
        Assert.Equal(new CharacterKey(0x41, false, GivesCharacter: false), new WindowsKeyboardLayout(0).FindCharacterKey("a", false));
    }

    [Theory]
    [InlineData("a", false, 0x41, false, true)]
    [InlineData("A", false, 0x41, true, true)]
    [InlineData("a", true, 0x41, false, false)]
    [InlineData("ü", false, 0xBA, false, true)]
    [InlineData("^", false, 0xDC, false, false)]
    [InlineData("`", false, 0xDD, true, false)]
    public void KeyOfALayoutWithDeadKeys(string character, bool isCapsLockOn, byte key, bool withShift, bool givesCharacter)
    {
        Assert.Equal(new CharacterKey(key, withShift, givesCharacter), new MadeUpLayout().FindCharacterKey(character, isCapsLockOn));
    }

    [Theory]
    [InlineData("€")] // Ctrl and Alt, which is AltGr
    [InlineData("Я")]
    [InlineData("😀")]
    public void CharactersWithoutASingleKeyHaveNone(string character)
    {
        Assert.Null(new MadeUpLayout().FindCharacterKey(character, isCapsLockOn: false));
    }

    /// <summary>A few keys as on a German keyboard.</summary>
    private sealed class MadeUpLayout : IKeyboardLayout
    {
        public short FindKey(char character) => character switch
        {
            'a' => 0x041,
            'A' => 0x141,
            'ü' => 0x0BA,
            '^' => 0x0DC,
            '`' => 0x1DD,
            '€' => 0x645,
            _ => -1,
        };

        public (int Length, string Text) Press(byte virtualKey, bool withShift, bool isCapsLockOn) => virtualKey switch
        {
            0x41 => (1, withShift != isCapsLockOn ? "A" : "a"),
            0xBA => (1, withShift != isCapsLockOn ? "Ü" : "ü"),
            0xDC or 0xDD => (-1, ""),
            _ => throw new NotSupportedException(),
        };
    }

    [Fact]
    public void SizeIsTheOneThatWindowsExpects()
    {
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<INPUT>());
    }
}
