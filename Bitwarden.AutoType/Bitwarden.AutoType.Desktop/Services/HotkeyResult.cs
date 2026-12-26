using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

public enum HotkeyOutcome
{
    Typed,

    /// <summary>Not everything was typed. <see cref="HotkeyResult.Typing"/> says why.</summary>
    Stopped,

    /// <summary>Something went wrong in AutoType.</summary>
    Failed,

    /// <summary>No rule fits the window.</summary>
    NoMatch,

    /// <summary>The window needs administrator rights, or nobody can say whether it does.</summary>
    NeedsAdministrator,

    /// <summary>There is nothing to type, because the logins are not here.</summary>
    NoLogins,
}

/// <summary>What came out of one press of the hotkey. Never has a password or a code.</summary>
/// <param name="Window">The window that was in front.</param>
/// <param name="Title">Its title at that moment.</param>
public sealed record HotkeyResult(HotkeyOutcome Outcome, TargetWindow Window, string Title)
{
    public TypingResult? Typing { get; init; }

    /// <summary>The name of the login that was typed or should have been.</summary>
    public string? Login { get; init; }
}
