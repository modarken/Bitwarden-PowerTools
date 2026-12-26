using System;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// Says once, after a restart as administrator, that the hotkey can be pressed again. AutoType never types by itself
/// then, and it does not know which window the user wanted.
/// </summary>
/// <param name="isAnotherUser">Windows asked for the password of somebody else, whose settings are other ones.</param>
/// <param name="getPlace">Where the user works at that moment.</param>
public sealed class AfterAdminRestart(NoteService notes, bool isAnotherUser, Func<ScreenPlace> getPlace, Action exit)
{
    private bool _isDone;

    public void OnStatus(SyncStatus status)
    {
        if (_isDone || GetNote(status) is not { } note)
        {
            return;
        }

        _isDone = true;
        notes.Show(note, getPlace());
    }

    private Note? GetNote(SyncStatus status)
    {
        if (status.State == SyncState.Connected)
        {
            return new Note(Tone.Good, IconKind.Check, $"{AppName.Visible} runs as administrator",
                $"Click into the user name field and press the hotkey again. {AppName.Visible} types nothing by itself.", [new NoteButton("Got it")]);
        }

        if (status.State == SyncState.NotConfigured)
        {
            return isAnotherUser
                ? new Note(Tone.Amber, IconKind.User, "There are no logins here",
                    $"{AppName.Visible} runs as another Windows user here and has no logins. Exit it, and start {AppName.Visible} again as you always do.",
                    [new NoteButton($"Exit {AppName.Visible}", exit, IsMain: true), new NoteButton("Close")]) { IsStrong = true }
                : new Note(Tone.Amber, IconKind.Attention, $"{AppName.Visible} runs as administrator", "It has no logins, because you are not signed in.", [new NoteButton("Got it")]);
        }

        return status.NeedsAttention
            ? new Note(Tone.Amber, IconKind.Attention, $"{AppName.Visible} runs as administrator", $"It has no logins yet. {status.Message}".TrimEnd(), [new NoteButton("Got it")])
            : null;
    }
}
