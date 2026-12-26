using System;
using System.Collections.Generic;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>How a state is coloured.</summary>
public enum Tone
{
    Quiet,
    Good,
    Amber,
    Red,
}

/// <param name="Run">What a click does after the note is closed. Null when it only closes.</param>
public sealed record NoteButton(string Text, Action? Run = null, bool IsMain = false);

/// <summary>A few words near the window that the user works in. Never has a password, a code or the contents of a field.</summary>
public sealed record Note(Tone Tone, IconKind Icon, string Title, string Text, IReadOnlyList<NoteButton> Buttons)
{
    /// <summary>Stays until it is answered or closed, and is drawn larger.</summary>
    public bool IsStrong { get; init; }

    /// <summary>Said by Windows when the note could not be placed on top. Null when that is not needed.</summary>
    public string? Fallback { get; init; }

    /// <summary>One text for a screen reader.</summary>
    public string Spoken => $"{Title}. {Text}";

    public bool SaysTheSameAs(Note other) => Spoken == other.Spoken;
}
