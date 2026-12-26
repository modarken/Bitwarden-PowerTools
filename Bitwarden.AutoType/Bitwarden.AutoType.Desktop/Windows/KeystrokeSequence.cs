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

/// <summary>One key, one character or a pause.</summary>
public sealed record EmulatedKeystroke
{
    public EmulatedKeystrokeTypes DirectionType { get; init; }

    public byte? VirtualKey { get; init; }

    public bool WithShift { get; init; }

    /// <summary>One character as a person counts them, so up to two UTF-16 units.</summary>
    public string? Character { get; init; }

    /// <summary>
    /// The rule holds Ctrl, Alt, Shift or Windows, as in {CONTROL:DOWN}a{CONTROL:UP}. The program then waits for the
    /// key of the character, so the character itself is no way out.
    /// </summary>
    public bool AsKey { get; init; }

    /// <summary>Text that is worked out only when it is its turn, because it gets old: a one-time code.</summary>
    public Func<string>? CreateText { get; init; }

    /// <summary>
    /// How long to wait before <see cref="CreateText"/>, because the present text would be too old in a moment. Zero when it
    /// is good.
    /// </summary>
    public Func<TimeSpan>? GetWait { get; init; }

    /// <summary>How long the key stays down. Null for the usual time.</summary>
    public TimeSpan? PressTime { get; init; }

    /// <summary>A pause in place of a key.</summary>
    public TimeSpan? Delay { get; init; }
}

public interface IKeystrokeProvider
{
    IKeystrokeConfiguration Configuration { get; }

    /// <summary>Everything that is to be typed, worked out before the first key, except for <see cref="EmulatedKeystroke.CreateText"/>.</summary>
    /// <exception cref="SequenceException">Something is missing or not known, so nothing may be typed.</exception>
    IEnumerable<EmulatedKeystroke> Provide();
}

/// <summary>A rule cannot be typed. The message is a part of a sentence: "Nothing was typed, because ...".</summary>
public sealed class SequenceException(string reason) : Exception(reason);

/// <summary>Plain text, without placeholders.</summary>
public static class KeystrokeSequence
{
    /// <summary>A line break and a tab have a key of their own, which programs expect.</summary>
    public static IEnumerable<EmulatedKeystroke> FromText(string text, bool asKeys = false)
    {
        return text.Replace("\r\n", "\n").EnumerateRunes().Select(character => character.Value switch
        {
            '\n' or '\r' => new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.Return },
            '\t' => new EmulatedKeystroke { VirtualKey = (byte)VirtualKeys.Tab },
            _ => new EmulatedKeystroke { Character = character.ToString(), AsKey = asKeys },
        });
    }
}