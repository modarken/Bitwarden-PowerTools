using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Tells the user near the window what came out of a press of the hotkey, whenever it is not what they expect.</summary>
/// <param name="places">For taking back what was just remembered.</param>
/// <param name="getStatus">The state of the connection, for the reason why there are no logins.</param>
/// <param name="run">Does what a button says.</param>
public sealed class HotkeyNotes(NoteService notes, PlaceMemory places, AdminRestart restart, Func<SyncStatus> getStatus, Action<AppAction> run, TimeProvider clock)
{
    private static readonly TimeSpan OldCopyAgain = TimeSpan.FromDays(1);

    private DateTimeOffset? _oldCopySaid;
    private bool _isRestarting;
    private bool _isWaitShown;

    public void Show(HotkeyResult result)
    {
        var place = new ScreenPlace(result.Window.Handle);
        var wasWaitShown = _isWaitShown;
        Note? note = result.Outcome switch
        {
            HotkeyOutcome.NeedsAdministrator => NeedsAdministrator(result.Title, place),
            HotkeyOutcome.NoLogins => NoLogins(getStatus()),
            HotkeyOutcome.NoMatch => new Note(Tone.Quiet, IconKind.Search, "No rule fits this window", $"The search is set to “Rules only”. Nothing was typed into {Quote(result.Title, "this window")}.",
                [new NoteButton("Make a rule", () => run(AppAction.MakeRule)), new NoteButton("Change the search", () => run(AppAction.ChangeSearch))]),
            HotkeyOutcome.Typed when result.NewPlace is { } newPlace => new Note(Tone.Good, IconKind.Check, "Typed, without Enter",
                $"Look at the fields, then press Enter yourself. The next time {AppName.Visible} knows the login for {newPlace.Program} and presses Enter too.",
                [new NoteButton("Do not remember", () => places.Forget(newPlace, result.LoginId!)), new NoteButton("Got it")]),
            HotkeyOutcome.Typed => OldCopy(getStatus()),
            HotkeyOutcome.WaitingForCode => new Note(Tone.Quiet, IconKind.Sync, "Waiting for a fresh code",
                $"The old one ends in {SayTime(result.Wait)}. The new one is typed by itself. A key or a click stops it.", []),
            HotkeyOutcome.CannotCheckMasterPassword => new Note(Tone.Amber, IconKind.Exclamation, "Nothing was typed",
                $"{AppName.Visible} cannot check your master password now, so it did not type “{result.Login}”. Get your logins, then try again.",
                [new NoteButton("Get logins now", () => run(AppAction.GetLogins), IsMain: true), new NoteButton("Close")]),
            HotkeyOutcome.TooManyWrongAnswers => new Note(Tone.Amber, IconKind.Lock, "Nothing was typed",
                $"That was not your master password. {AppName.Visible} asks again in {SayTime(result.Wait)}.", []),
            HotkeyOutcome.Stopped when result.Typing is { } typing => Stopped(typing, result.Title),
            HotkeyOutcome.Failed => new Note(Tone.Red, IconKind.Exclamation, "Typing stopped", $"Something went wrong in {AppName.Visible}. Look at the fields before you try again.", []),
            _ => null,
        };

        _isWaitShown = result.Outcome == HotkeyOutcome.WaitingForCode;
        if (note is not null)
        {
            notes.Show(note, place);
        }
        else if (wasWaitShown)
        {
            // The code is typed, so nothing is waited for any more.
            notes.Close();
        }
    }

    private static string SayTime(TimeSpan time) => (int)Math.Ceiling(time.TotalSeconds) is > 1 and var seconds ? $"{seconds} seconds" : "1 second";

    private Note NeedsAdministrator(string title, ScreenPlace place)
    {
        return new Note(Tone.Amber, IconKind.Lock, "Nothing was typed",
            $"{Quote(title)} needs administrator rights, and {AppName.Visible} has none. Restart it, then press the hotkey again.",
            [new NoteButton("Restart as administrator", () => _ = RestartAsync(title, place), IsMain: true), new NoteButton("Close")])
        {
            IsStrong = true,
            Fallback = $"{Quote(title)} needs administrator rights. Click here to restart {AppName.Visible} as administrator.",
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

        var reason = result == AdminRestartResult.Refused ? "and you did not allow them" : $"and Windows did not give them to {AppName.Visible}";
        notes.Show(new Note(Tone.Amber, IconKind.Lock, $"{AppName.Visible} keeps running as before",
            $"{Quote(title)} needs administrator rights, {reason}. Nothing was typed.",
            [new NoteButton("Restart as administrator", () => _ = RestartAsync(title, place)), new NoteButton("Close", IsMain: true)]) { IsStrong = true }, place);
    }

    private Note NoLogins(SyncStatus status)
    {
        return status.State switch
        {
            SyncState.Connecting or SyncState.Connected => new Note(Tone.Quiet, IconKind.Sync, "One moment",
                $"{AppName.Visible} is still getting your logins from the server. Press the hotkey again shortly.", []),
            SyncState.NotConfigured => new Note(Tone.Red, IconKind.Exclamation, "Nothing was typed",
                $"{AppName.Visible} has no logins, because you are not signed in.", [new NoteButton("Sign in", () => run(AppAction.SignIn), IsMain: true)]),
            _ => new Note(Tone.Red, IconKind.Exclamation, "Nothing was typed",
                $"{AppName.Visible} has no logins. {status.Message}".TrimEnd(), [GetWayOut(status)]),
        };
    }

    /// <summary>The same button as on Home.</summary>
    private NoteButton GetWayOut(SyncStatus status) => AppStatus.NeedsNewSignIn(status)
        ? new NoteButton("Sign in again", () => run(AppAction.SignIn), IsMain: true)
        : new NoteButton("Open Account", () => run(AppAction.OpenAccount), IsMain: true);

    /// <summary>Once a day after typing, while the server refuses the sign-in: a password may have changed since then.</summary>
    private Note? OldCopy(SyncStatus status)
    {
        var now = clock.GetUtcNow();
        if (status is not { State: SyncState.Stopped, LastSuccess: { } last } || now - _oldCopySaid < OldCopyAgain)
        {
            return null;
        }

        _oldCopySaid = now;
        return new Note(Tone.Red, IconKind.Exclamation, "Typed, but from an old copy",
            $"{AppName.Visible} got no logins from the server since {TimeText.Say(last, now)}. If the password was changed since then, it did not fit.",
            [GetWayOut(status), new NoteButton("Later")]);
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
