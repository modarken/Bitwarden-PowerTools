using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Tells the user near the window what came out of a press of the hotkey, whenever it is not what they expect.</summary>
/// <param name="getStatus">The state of the connection, for the reason why there are no logins.</param>
/// <param name="openSettings">Opens the page for the sign-in.</param>
/// <param name="openRules">Opens the page for making a rule.</param>
public sealed class HotkeyNotes(NoteService notes, AdminRestart restart, Func<SyncStatus> getStatus, Action openSettings, Action openRules)
{
    private bool _isRestarting;

    public void Show(HotkeyResult result)
    {
        var place = new ScreenPlace(result.Window.Handle);
        Note? note = result.Outcome switch
        {
            HotkeyOutcome.NeedsAdministrator => NeedsAdministrator(result.Title, place),
            HotkeyOutcome.NoLogins => NoLogins(getStatus()),
            HotkeyOutcome.NoMatch => new Note(Tone.Quiet, IconKind.Search, "No rule fits this window", $"Nothing was typed into {Quote(result.Title, "this window")}.",
                [new NoteButton("Make a rule", openRules)]),
            HotkeyOutcome.Stopped when result.Typing is { } typing => Stopped(typing, result.Title),
            HotkeyOutcome.Failed => new Note(Tone.Red, IconKind.Exclamation, "Typing stopped", $"Something went wrong in {AppName.Short}. Look at the fields before you try again.", []),
            _ => null,
        };

        if (note is not null)
        {
            notes.Show(note, place);
        }
    }

    private Note NeedsAdministrator(string title, ScreenPlace place)
    {
        return new Note(Tone.Amber, IconKind.Lock, "Nothing was typed",
            $"{Quote(title)} needs administrator rights, and {AppName.Short} does not have them. After the restart, press the hotkey again.",
            [new NoteButton("Restart as administrator", () => _ = RestartAsync(title, place), IsMain: true), new NoteButton("Close")])
        {
            IsStrong = true,
            Fallback = $"{Quote(title)} needs administrator rights. Click here to restart {AppName.Short} as administrator.",
        };
    }

    private async Task RestartAsync(string title, ScreenPlace place)
    {
        if (_isRestarting)
        {
            return;
        }

        _isRestarting = true;
        var result = await restart.RunAsync();
        _isRestarting = false;
        if (result == AdminRestartResult.Started)
        {
            return;
        }

        var reason = result == AdminRestartResult.Refused ? "and you did not allow them" : $"and Windows did not give them to {AppName.Short}";
        notes.Show(new Note(Tone.Amber, IconKind.Lock, $"{AppName.Short} keeps running as before",
            $"{Quote(title)} needs administrator rights, {reason}. Nothing was typed.",
            [new NoteButton("Restart as administrator", () => _ = RestartAsync(title, place)), new NoteButton("Close", IsMain: true)]) { IsStrong = true }, place);
    }

    private Note NoLogins(SyncStatus status)
    {
        return status.State switch
        {
            SyncState.Connecting or SyncState.Connected => new Note(Tone.Quiet, IconKind.Sync, "One moment",
                $"{AppName.Short} is still getting your logins from the server. Press the hotkey again shortly.", []),
            SyncState.NotConfigured => new Note(Tone.Red, IconKind.Exclamation, "Nothing was typed",
                $"{AppName.Short} has no logins, because you are not signed in.", [new NoteButton("Sign in", openSettings, IsMain: true)]),
            _ => new Note(Tone.Red, IconKind.Exclamation, "Nothing was typed",
                $"{AppName.Short} has no logins. {status.Message}".TrimEnd(), [new NoteButton("Open the settings", openSettings, IsMain: true)]),
        };
    }

    private static Note Stopped(TypingResult typing, string title)
    {
        var reason = typing.End switch
        {
            TypingEnd.NotBroughtToFront => "Windows did not bring the window to the front.",
            TypingEnd.WindowClosed => "The window was closed.",
            TypingEnd.OtherWindow => "Another window came to the front.",
            TypingEnd.TitleChanged => "The title of the window changed.",
            TypingEnd.KeyStillHeld => "A key or mouse button was still held down.",
            TypingEnd.UserInput => "You pressed a key or a mouse button.",
            _ => typing.Message ?? "",
        };

        return typing.HasTyped && typing.End != TypingEnd.WindowClosed
            ? new Note(Tone.Amber, IconKind.Pause, "Typing stopped", $"{reason} Empty the field in {Quote(title, "this window")} before you try again.", [])
            : new Note(Tone.Amber, IconKind.Pause, typing.HasTyped ? "Typing stopped" : "Nothing was typed", reason, []);
    }

    /// <summary>Titles of windows can be very long. The beginning is enough to recognize them.</summary>
    internal static string Quote(string title, string ifEmpty = "This window")
    {
        const int Longest = 80;
        title = title.Trim();
        return title.Length == 0 ? ifEmpty
            : title.Length <= Longest ? $"“{title}”"
            : $"“{title[..(Longest - 1)].TrimEnd()}…”";
    }
}
