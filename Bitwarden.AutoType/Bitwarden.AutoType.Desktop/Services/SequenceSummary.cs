using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// Says in words what a sequence types. Text that stands in the sequence itself is always called "fixed text", because
/// people put passwords there.
/// </summary>
public static class SequenceSummary
{
    private const string FixedText = "fixed text";

    private static readonly Dictionary<LoginValue, string> Values = new()
    {
        [LoginValue.Name] = "name of the login",
        [LoginValue.UserName] = "user name",
        [LoginValue.Password] = "password",
        [LoginValue.Url] = "address",
        [LoginValue.Notes] = "notes",
        [LoginValue.OneTimeCode] = "one-time code",
        [LoginValue.PreviousPassword] = "previous password",
    };

    private static readonly Dictionary<VirtualKeys, string> Keys = new()
    {
        [VirtualKeys.Tab] = "Tab", [VirtualKeys.Return] = "Enter", [VirtualKeys.Space] = "Space", [VirtualKeys.Back] = "Backspace",
        [VirtualKeys.Delete] = "Delete", [VirtualKeys.Insert] = "Insert", [VirtualKeys.Escape] = "Esc",
        [VirtualKeys.Shift] = "Shift", [VirtualKeys.LeftShift] = "left Shift", [VirtualKeys.RightShift] = "right Shift",
        [VirtualKeys.Menu] = "Alt", [VirtualKeys.LeftMenu] = "left Alt", [VirtualKeys.RightMenu] = "right Alt",
        [VirtualKeys.Control] = "Ctrl", [VirtualKeys.LeftControl] = "left Ctrl", [VirtualKeys.RightControl] = "right Ctrl",
        [VirtualKeys.LeftWindows] = "Windows key", [VirtualKeys.RightWindows] = "right Windows key",
        [VirtualKeys.Left] = "arrow left", [VirtualKeys.Right] = "arrow right", [VirtualKeys.Up] = "arrow up", [VirtualKeys.Down] = "arrow down",
        [VirtualKeys.Home] = "Home", [VirtualKeys.End] = "End", [VirtualKeys.Prior] = "Page Up", [VirtualKeys.Next] = "Page Down",
        [VirtualKeys.CapsLock] = "Caps Lock", [VirtualKeys.NumLock] = "Num Lock", [VirtualKeys.ScrollLock] = "Scroll Lock", [VirtualKeys.Snapshot] = "Print Screen",
    };

    /// <summary>One entry for each thing that is typed, in order.</summary>
    public static IReadOnlyList<string> Describe(string sequence)
    {
        var words = new List<string>();
        foreach (var part in SequenceParser.Parse(sequence).Select(Describe))
        {
            if (part != FixedText || words.LastOrDefault() != FixedText)
            {
                words.Add(part);
            }
        }

        return words;
    }

    private static string Describe(SequencePart part) => part switch
    {
        SequencePart.Text => FixedText,
        SequencePart.Pause => "a pause",
        SequencePart.ClearField => "empty the field",
        SequencePart.NextPress => "wait for the next press",
        SequencePart.Login login => Values[login.Value],
        SequencePart.Field field => $"field “{field.Name}”",
        SequencePart.Key { Keystroke: var keystroke } => keystroke.DirectionType switch
        {
            EmulatedKeystrokeTypes.Down => $"hold {Describe((VirtualKeys)keystroke.VirtualKey!)}",
            EmulatedKeystrokeTypes.Up => $"let go of {Describe((VirtualKeys)keystroke.VirtualKey!)}",
            _ => Describe((VirtualKeys)keystroke.VirtualKey!),
        },

        // Its text is not shown, because it can be a password with braces.
        _ => "something unknown",
    };

    internal static string Describe(VirtualKeys key)
    {
        return Keys.TryGetValue(key, out var name) ? name
            : key is >= VirtualKeys.F1 and <= VirtualKeys.F12 ? $"F{key - VirtualKeys.F1 + 1}"
            : "a key";
    }
}