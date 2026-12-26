using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>A value of the login itself. The names of the placeholders are in <see cref="SequenceParser"/>.</summary>
public enum LoginValue
{
    Name,
    UserName,
    Password,
    Url,
    Notes,
    OneTimeCode,

    /// <summary>The one before the present password. Only the list offers it, no rule can name it.</summary>
    PreviousPassword,
}

/// <summary>One part of the sequence of a rule.</summary>
public abstract record SequencePart
{
    public sealed record Text(string Value) : SequencePart;

    public sealed record Key(EmulatedKeystroke Keystroke) : SequencePart;

    public sealed record Pause(TimeSpan Time) : SequencePart;

    public sealed record Login(LoginValue Value) : SequencePart;

    public sealed record Field(string Name) : SequencePart;

    /// <summary>Marks everything in the field and deletes it.</summary>
    public sealed record ClearField : SequencePart;

    /// <summary>What follows is typed at the next press of the hotkey.</summary>
    public sealed record NextPress : SequencePart;

    /// <summary>Has the form of a placeholder, but is none.</summary>
    public sealed record Unknown(string Token) : SequencePart;

    /// <summary>{0} to {5} stood for a value of the login up to version 1.4.1. As a pause it would type less without a word.</summary>
    public sealed record OldNumber(string Token, int Number) : SequencePart;

    /// <summary>What is wrong with this part, as a part of a sentence. Null when it can be typed.</summary>
    public string? Problem => this switch
    {
        Unknown unknown => $"the rule has {unknown.Token}, which {AppName.Visible} does not know",
        OldNumber old => $"the rule has {old.Token}, which stood for {{{SequenceParser.GetNameOfOldNumber(old.Number)}}} in older versions; write that, or {{DELAY={old.Number}}} for a pause",
        _ => null,
    };
}

/// <summary>Reads the sequence of a rule. Typing and the check in the composer both use it, so they know the same names.</summary>
/// <remarks>
/// <code>
/// abc                       these characters
/// {1000} {DELAY=1000}       a pause in milliseconds, from 0 to 5 only with DELAY=
/// {ENTER} {VK13}            a key by its name or number
/// {ENTER:1500}              held for that many milliseconds
/// {CONTROL:DOWN}            held until {CONTROL:UP}
/// {PASSWORD} {FIELD:pin}    a value of the login
/// {CLEARFIELD}              empties the field
/// {NEXT}                    the rest follows at the next press of the hotkey
/// </code>
/// </remarks>
public static partial class SequenceParser
{
    private const int OldNumbers = 6;

    private static readonly Dictionary<string, LoginValue> LoginValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NAME"] = LoginValue.Name,
        ["USERNAME"] = LoginValue.UserName,
        ["PASSWORD"] = LoginValue.Password,
        ["URL"] = LoginValue.Url,
        ["NOTES"] = LoginValue.Notes,
        ["TOTP"] = LoginValue.OneTimeCode,
    };

    private static readonly Dictionary<string, VirtualKeys> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SHIFT"] = VirtualKeys.Shift,
        ["LEFTSHIFT"] = VirtualKeys.LeftShift,
        ["RIGHTSHIFT"] = VirtualKeys.RightShift,
        ["ALT"] = VirtualKeys.Menu,
        ["LEFTALT"] = VirtualKeys.LeftMenu,
        ["RIGHTALT"] = VirtualKeys.RightMenu,
        ["CONTROL"] = VirtualKeys.Control,
        ["LEFTCONTROL"] = VirtualKeys.LeftControl,
        ["RIGHTCONTROL"] = VirtualKeys.RightControl,
        ["LEFTWINDOWS"] = VirtualKeys.LeftWindows,
        ["RIGHTWINDOWS"] = VirtualKeys.RightWindows,
        ["TAB"] = VirtualKeys.Tab,
        ["ENTER"] = VirtualKeys.Return,
        ["BACK"] = VirtualKeys.Back,
        ["SPACE"] = VirtualKeys.Space,
        ["LEFT"] = VirtualKeys.Left,
        ["DOWN"] = VirtualKeys.Down,
        ["RIGHT"] = VirtualKeys.Right,
        ["UP"] = VirtualKeys.Up,
        ["INSERT"] = VirtualKeys.Insert,
        ["DELETE"] = VirtualKeys.Delete,
        ["HOME"] = VirtualKeys.Home,
        ["END"] = VirtualKeys.End,
        ["PGUP"] = VirtualKeys.Prior,
        ["PGDOWN"] = VirtualKeys.Next,
        ["CAPSLOCK"] = VirtualKeys.CapsLock,
        ["ESCAPE"] = VirtualKeys.Escape,
        ["NUMLOCK"] = VirtualKeys.NumLock,
        ["PRINTSCREEN"] = VirtualKeys.Snapshot,
        ["SCROLLLOCK"] = VirtualKeys.ScrollLock,
        ["F1"] = VirtualKeys.F1,
        ["F2"] = VirtualKeys.F2,
        ["F3"] = VirtualKeys.F3,
        ["F4"] = VirtualKeys.F4,
        ["F5"] = VirtualKeys.F5,
        ["F6"] = VirtualKeys.F6,
        ["F7"] = VirtualKeys.F7,
        ["F8"] = VirtualKeys.F8,
        ["F9"] = VirtualKeys.F9,
        ["F10"] = VirtualKeys.F10,
        ["F11"] = VirtualKeys.F11,
        ["F12"] = VirtualKeys.F12,
    };

    public static IReadOnlyList<SequencePart> Parse(string sequence)
    {
        var parts = new List<SequencePart>();
        var next = 0;
        foreach (Match token in TokenRegex().Matches(sequence))
        {
            AddText(sequence[next..token.Index]);
            parts.Add(ParseTime(token.Value[1..^1]) is { TotalMilliseconds: < OldNumbers } number
                ? new SequencePart.OldNumber(token.Value, (int)number.TotalMilliseconds)
                : ParseToken(token.Value[1..^1]) ?? new SequencePart.Unknown(token.Value));
            next = token.Index + token.Length;
        }

        AddText(sequence[next..]);
        return parts;

        void AddText(string text)
        {
            if (text.Length > 0)
            {
                parts.Add(new SequencePart.Text(text));
            }
        }
    }

    /// <summary>What each press of the hotkey types. There is always at least one.</summary>
    public static IReadOnlyList<IReadOnlyList<SequencePart>> ParsePresses(string sequence)
    {
        var presses = new List<List<SequencePart>> { new() };
        foreach (var part in Parse(sequence))
        {
            if (part is not SequencePart.NextPress)
            {
                presses[^1].Add(part);
            }
            else if (presses[^1].Count > 0)
            {
                presses.Add([]);
            }
        }

        if (presses is [.., { Count: 0 }] and not [_])
        {
            presses.RemoveAt(presses.Count - 1);
        }

        return presses;
    }

    /// <summary>The names in the order in which older versions counted them.</summary>
    internal static string GetNameOfOldNumber(int number) => LoginValues.First(value => (int)value.Value == number).Key;

    private static SequencePart? ParseToken(string token)
    {
        // Numbers come first, and names are looked up as names only: a number must never stand for a value of the login.
        // Spaces and a plus sign do no harm.
        const string Delay = "DELAY=";
        if (ParseTime(token.TrimStart().StartsWith(Delay, StringComparison.OrdinalIgnoreCase) ? token.TrimStart()[Delay.Length..] : token) is { } pause)
        {
            return new SequencePart.Pause(pause);
        }

        if (LoginValues.TryGetValue(token.Trim(), out var value))
        {
            return new SequencePart.Login(value);
        }

        switch (token.Trim().ToUpperInvariant())
        {
            case "CLEARFIELD":
                return new SequencePart.ClearField();
            case "NEXT":
                return new SequencePart.NextPress();
        }

        var colon = token.IndexOf(':');
        var name = (colon < 0 ? token : token[..colon]).Trim();
        var option = colon < 0 ? null : token[(colon + 1)..];
        if (name.Equals("FIELD", StringComparison.OrdinalIgnoreCase) || name.Equals("CUSTOM", StringComparison.OrdinalIgnoreCase))
        {
            // A space can belong to the name of a field.
            return string.IsNullOrWhiteSpace(option) ? null : new SequencePart.Field(option);
        }

        if (ParseOption(option) is not { } keystroke)
        {
            return null;
        }

        return name.ToUpperInvariant() switch
        {
            "LEFTCURLYBRACE" => new SequencePart.Text("{"),
            "RIGHTCURLYBRACE" => new SequencePart.Text("}"),
            _ => ParseKey(name) is { } key ? new SequencePart.Key(keystroke with { VirtualKey = key }) : null,
        };
    }

    private static byte? ParseKey(string name)
    {
        if (Keys.TryGetValue(name, out var key))
        {
            return (byte)key;
        }

        return name.StartsWith("VK", StringComparison.OrdinalIgnoreCase)
            && byte.TryParse(name[2..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
            && number > 0
                ? number
                : null;
    }

    private static EmulatedKeystroke? ParseOption(string? option)
    {
        return option?.Trim().ToUpperInvariant() switch
        {
            null or "" or "PRESS" => new EmulatedKeystroke(),
            "DOWN" => new EmulatedKeystroke { DirectionType = EmulatedKeystrokeTypes.Down },
            "UP" => new EmulatedKeystroke { DirectionType = EmulatedKeystrokeTypes.Up },
            _ => ParseTime(option) is { } time ? new EmulatedKeystroke { PressTime = time } : null,
        };
    }

    private static TimeSpan? ParseTime(string text)
    {
        return int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var milliseconds) && milliseconds >= 0
            ? TimeSpan.FromMilliseconds(milliseconds)
            : null;
    }

    [GeneratedRegex("{.*?}")]
    private static partial Regex TokenRegex();
}
