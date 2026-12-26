using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

public enum PieceKind
{
    All,
    UserName,
    Password,
    Code,
    Field,
    PreviousPassword,
}

/// <summary>What of a login is typed.</summary>
/// <param name="Field">The name of the field, for <see cref="PieceKind.Field"/> only.</param>
public readonly record struct Piece(PieceKind Kind, string? Field = null)
{
    public static readonly Piece All = new(PieceKind.All);
    public static readonly Piece UserName = new(PieceKind.UserName);
    public static readonly Piece Password = new(PieceKind.Password);
    public static readonly Piece Code = new(PieceKind.Code);
    public static readonly Piece PreviousPassword = new(PieceKind.PreviousPassword);

    public string Words => Kind switch
    {
        PieceKind.UserName => "user name",
        PieceKind.Password => "password",
        PieceKind.Code => "one-time code",
        PieceKind.Field => $"field “{Field}”",
        PieceKind.PreviousPassword => "previous password",
        _ => "all",
    };

    public bool IsIn(LoginInfo login) => Kind switch
    {
        PieceKind.UserName => login.User.Length > 0,
        PieceKind.Password => login.HasPassword,
        PieceKind.Code => login.HasCode,
        PieceKind.PreviousPassword => login.HasPreviousPassword,
        _ => true,
    };
}

/// <summary>Why a login is offered.</summary>
public enum LoginOrigin
{
    /// <summary>The field AutoType:Custom in the vault.</summary>
    Rule,

    /// <summary>One of the two marks of Bitwarden's own app.</summary>
    Bitwarden,
    Remembered,
    Guess,
    Search,
}

/// <param name="Sequence">What the piece "All" types.</param>
/// <param name="IsFirstTime">The whole sequence was never typed in this program, so it has no Enter at its end.</param>
public sealed record PickerRow(LoginInfo Login, LoginOrigin Origin, string Sequence, bool IsFirstTime = false)
{
    /// <summary>
    /// Nobody said yet that this login belongs to this program: no rule, no path in the vault, no earlier pick. Windows asks
    /// for the PIN then.
    /// </summary>
    public bool IsNewHere { get; init; }

    /// <summary>It was typed in this program a moment ago.</summary>
    public bool IsJustTyped { get; init; }
}

/// <summary>Everything that the list shows.</summary>
/// <param name="Title">The title of the window that will be typed into.</param>
/// <param name="Program">The name of its program.</param>
/// <param name="Known">Rules and remembered logins, the best first.</param>
/// <param name="Guesses">From the name of the window.</param>
/// <param name="Searched">What the search covers.</param>
public sealed record PickerRequest(string Title, string Program, IReadOnlyList<PickerRow> Known, IReadOnlyList<PickerRow> Guesses, IReadOnlyList<PickerRow> Searched)
{
    public string KnownHeading { get; init; } = "Fit this window";

    /// <summary>What the search covers, as in "all 214 logins".</summary>
    public string SearchedWords { get; init; } = "";

    /// <summary>The same after "None of", as in "your 214 logins".</summary>
    public string NoneOfWords => SearchedWords.StartsWith("all ", StringComparison.Ordinal) ? $"your {SearchedWords[4..]}" : SearchedWords;

    /// <summary>The heading above what the search found.</summary>
    public string SearchedHeading { get; init; } = "All logins";

    public Piece Piece { get; init; } = Piece.All;

    /// <summary>Some logins belong to an organization, and AutoType cannot read those.</summary>
    public bool HasUnreadableLogins { get; init; }

    /// <summary>How long the code of a login is still good. Null when nobody knows.</summary>
    public Func<LoginInfo, TimeSpan?>? GetCodeTime { get; init; }
}

public sealed record PickerChoice(PickerRow Row, Piece Piece);

/// <summary>Lets the user pick a login. Tests put an answer in its place.</summary>
public interface IPicker
{
    /// <summary>Null when the user closed the list, or when it lost the keyboard.</summary>
    Task<PickerChoice?> ChooseAsync(PickerRequest request, TargetWindow target);

    /// <summary>For another press of the hotkey while the list is open.</summary>
    void BringToFront();
}
