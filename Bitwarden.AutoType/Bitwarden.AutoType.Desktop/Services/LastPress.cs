using System;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What came out of the last press of the hotkey, for Home. Only in memory: never in a file and never in the log.</summary>
public sealed record LastPress(HotkeyResult Result, DateTimeOffset At)
{
    /// <summary>Null for a result that is not the end of a run.</summary>
    public static LastPress? Create(HotkeyResult result, DateTimeOffset now) => result.Outcome == HotkeyOutcome.WaitingForCode ? null : new LastPress(result, now);

    public string Headline => Result switch
    {
        { Outcome: HotkeyOutcome.Typed } => $"Typed “{Result.Login}”",
        { Outcome: HotkeyOutcome.NoMatch } => "Nothing was typed, because no login fits the window",
        { Outcome: HotkeyOutcome.NoLogins } => "Nothing was typed, because there are no logins",
        { Outcome: HotkeyOutcome.NeedsAdministrator } => "Nothing was typed, because the window needs administrator rights",
        { Outcome: HotkeyOutcome.CannotCheckMasterPassword } => "Nothing was typed, because your master password could not be checked",
        { Outcome: HotkeyOutcome.TooManyWrongAnswers } => "Nothing was typed, because the master password was wrong",
        { Typing: { } typing } => $"{(typing.HasTyped ? "Only a part was typed" : "Nothing was typed")}, because {GetReason(typing)}",
        _ => $"Something went wrong in {AppName.Visible}, so not everything may be typed",
    };

    public string GetDetail(DateTimeOffset now)
    {
        var window = HotkeyNotes.Quote(Result.Title, "A window without a title");
        return Result.Outcome == HotkeyOutcome.Typed ? $"Into {(Result.Title.Trim().Length == 0 ? "a window without a title" : window)}, {TimeText.Say(At, now)}" : $"{window}, {TimeText.Say(At, now)}";
    }

    public StatusButton? Button => Result.Outcome == HotkeyOutcome.NoMatch ? new StatusButton("Make a rule", AppAction.MakeRule) : null;

    private static string GetReason(TypingResult typing) => typing.End switch
    {
        TypingEnd.NotBroughtToFront => "Windows did not bring the window to the front",
        TypingEnd.WindowClosed => "the window was closed",
        TypingEnd.OtherWindow => "another window came to the front",
        TypingEnd.TitleChanged => "the title of the window changed",
        TypingEnd.KeyStillHeld => "a key or mouse button was still held down",
        TypingEnd.UserInput => "you pressed a key or a mouse button",
        TypingEnd.RuleNotUsable => "the rule cannot be used",
        _ => "something was missing",
    };
}