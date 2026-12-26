using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// Says in words what a sequence types. Text that stands in the sequence itself is always called "fixed text", because
/// people put passwords there.
/// </summary>
public static partial class SequenceSummary
{
    private const string FixedText = "fixed text";

    private static readonly Dictionary<string, string> Words = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NAME"] = "name of the login", ["USERNAME"] = "user name", ["PASSWORD"] = "password", ["URL"] = "address", ["NOTES"] = "notes", ["TOTP"] = "one-time code",
        ["TAB"] = "Tab", ["ENTER"] = "Enter", ["SPACE"] = "Space", ["BACK"] = "Backspace", ["DELETE"] = "Delete", ["INSERT"] = "Insert", ["ESCAPE"] = "Esc",
        ["SHIFT"] = "Shift", ["LEFTSHIFT"] = "left Shift", ["RIGHTSHIFT"] = "right Shift", ["ALT"] = "Alt", ["LEFTALT"] = "left Alt", ["RIGHTALT"] = "right Alt",
        ["CONTROL"] = "Ctrl", ["LEFTCONTROL"] = "left Ctrl", ["RIGHTCONTROL"] = "right Ctrl", ["LEFTWINDOWS"] = "Windows key", ["RIGHTWINDOWS"] = "right Windows key",
        ["LEFT"] = "arrow left", ["RIGHT"] = "arrow right", ["UP"] = "arrow up", ["DOWN"] = "arrow down", ["HOME"] = "Home", ["END"] = "End",
        ["PGUP"] = "Page Up", ["PGDOWN"] = "Page Down", ["CAPSLOCK"] = "Caps Lock", ["NUMLOCK"] = "Num Lock", ["PRINTSCREEN"] = "Print Screen", ["SCROLLLOCK"] = "Scroll Lock",
    };

    [GeneratedRegex("{.*?}")]
    private static partial Regex TokenPattern { get; }

    [GeneratedRegex(@"^F([1-9]|1[0-2])$", RegexOptions.IgnoreCase)]
    private static partial Regex FunctionKeyPattern { get; }

    /// <summary>One entry for each thing that is typed, in order.</summary>
    public static IReadOnlyList<string> Describe(string sequence)
    {
        var parts = new List<string>();
        void Add(string part)
        {
            if (part != FixedText || parts.LastOrDefault() != FixedText)
            {
                parts.Add(part);
            }
        }

        var end = 0;
        foreach (var match in TokenPattern.EnumerateMatches(sequence))
        {
            if (match.Index > end)
            {
                Add(FixedText);
            }

            Add(DescribeToken(sequence.Substring(match.Index + 1, match.Length - 2)));
            end = match.Index + match.Length;
        }

        if (end < sequence.Length)
        {
            Add(FixedText);
        }

        return parts;
    }

    private static string DescribeToken(string token)
    {
        var parts = token.Split(':', 2);
        var (word, detail) = (parts[0], parts.Length == 2 ? parts[1] : null);
        if (int.TryParse(token, out _))
        {
            return "a pause";
        }

        if (word.Equals("FIELD", StringComparison.OrdinalIgnoreCase) || word.Equals("CUSTOM", StringComparison.OrdinalIgnoreCase))
        {
            return string.IsNullOrWhiteSpace(detail) ? FixedText : $"field “{detail}”";
        }

        var name = Words.TryGetValue(word, out var known) ? known
            : FunctionKeyPattern.IsMatch(word) ? word.ToUpperInvariant()
            : word.StartsWith("VK", StringComparison.OrdinalIgnoreCase) && byte.TryParse(word[2..], out _) ? "a key"
            : null;

        return name is null ? FixedText
            : string.Equals(detail, "Down", StringComparison.OrdinalIgnoreCase) ? $"hold {name}"
            : string.Equals(detail, "Up", StringComparison.OrdinalIgnoreCase) ? $"let go of {name}"
            : name;
    }
}
