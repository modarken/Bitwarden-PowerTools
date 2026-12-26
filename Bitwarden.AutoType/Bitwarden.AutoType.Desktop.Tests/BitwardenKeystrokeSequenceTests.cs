using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Models;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>From the sequence of a rule and a made-up login to what is typed.</summary>
public class BitwardenKeystrokeSequenceTests
{
    [Theory]
    [InlineData("{LEFTSHIFT}", VirtualKeys.LeftShift)]
    [InlineData("{RIGHTSHIFT}", VirtualKeys.RightShift)]
    [InlineData("{PRINTSCREEN}", VirtualKeys.Snapshot)]
    [InlineData("{pgdown}", VirtualKeys.Next)]
    [InlineData("{VK54}", VirtualKeys.N6)]
    public void NamesStandForTheirKey(string sequence, VirtualKeys key)
    {
        Assert.Equal((byte)key, Assert.Single(Provide(sequence)).VirtualKey);
    }

    private static EmulatedKeystroke[] Provide(string sequence, Cipher? cipher = null)
    {
        return [.. new BitwardenKeystrokeSequence(sequence, null, cipher ?? new Cipher(), value => value).Provide()];
    }
}
