using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

public enum EmulatedKeystrokeTypes
{
    Press,
    Down,
    Up
}

/// <summary>One key, or a pause.</summary>
public sealed record EmulatedKeystroke
{
    public EmulatedKeystrokeTypes DirectionType { get; init; }

    public byte? VirtualKey { get; init; }

    public bool WithShift { get; init; }

    /// <summary>How long the key stays down. Null for the usual time.</summary>
    public TimeSpan? PressTime { get; init; }

    /// <summary>A pause in place of a key.</summary>
    public TimeSpan? Delay { get; init; }
}

public interface IKeystrokeProvider
{
    IKeystrokeConfiguration Configuration { get; }

    /// <summary>Everything that is to be typed, worked out before the first key.</summary>
    /// <exception cref="SequenceException">Something is missing or not known, so nothing may be typed.</exception>
    IEnumerable<EmulatedKeystroke> Provide();
}

/// <summary>A rule cannot be typed. The message is a part of a sentence: "Nothing was typed, because ...".</summary>
public sealed class SequenceException(string reason) : Exception(reason);

/// <summary>Plain text, without placeholders.</summary>
public sealed class KeystrokeSequence(string text, IKeystrokeConfiguration? configuration = null) : IKeystrokeProvider
{
    public IKeystrokeConfiguration Configuration { get; } = configuration ?? new DefaultKeystrokeConfiguration();

    public IEnumerable<EmulatedKeystroke> Provide() => FromText(text);

    public static IEnumerable<EmulatedKeystroke> FromText(string text)
    {
        return text.Select(character => WindowsDLLs.VkKeyScan(character))
            .Select(key => new EmulatedKeystroke { VirtualKey = (byte)key, WithShift = (key & 0x100) != 0 });
    }
}
