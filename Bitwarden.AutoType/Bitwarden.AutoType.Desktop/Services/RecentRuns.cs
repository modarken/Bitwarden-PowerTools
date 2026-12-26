using System;
using System.Linq;
using System.Threading;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What was typed a moment ago.</summary>
/// <param name="Sequence">The sequence of the row that was used.</param>
/// <param name="NextPress">Which part of the sequence comes next, when it is cut by {NEXT} and not at its end.</param>
/// <param name="Title">The title of the window.</param>
/// <param name="AnsweredAt">When the user proved for this login who they are, as a time stamp of the clock.</param>
public sealed record RecentRun(string LoginId, Piece Piece, string Sequence, int? NextPress = null, string Title = "", long? AnsweredAt = null)
{
    /// <summary>What most sign-ins ask for next. Always something that the login has.</summary>
    public Piece GetNextPiece(LoginInfo login)
    {
        // The one who wrote the sequence said what comes next.
        if (NextPress is { } press && SequenceParser.ParsePresses(Sequence)[press].Select(GetPiece).FirstOrDefault(piece => piece?.IsIn(login) == true) is { } part)
        {
            return part;
        }

        var next = Piece.Kind switch
        {
            PieceKind.Password or PieceKind.All => login.HasCode ? Piece.Code : Piece.Password,

            // The last page of a sign-in was this one, so another press is a new try.
            PieceKind.Code => Piece.All,
            _ => Piece.Password,
        };

        return next.IsIn(login) ? next : Piece.All;
    }

    private static Piece? GetPiece(SequencePart part) => part switch
    {
        SequencePart.Login { Value: LoginValue.UserName } => Piece.UserName,
        SequencePart.Login { Value: LoginValue.Password } => Piece.Password,
        SequencePart.Login { Value: LoginValue.OneTimeCode } => Piece.Code,
        SequencePart.Field field => new Piece(PieceKind.Field, field.Name),
        _ => null,
    };
}

/// <summary>
/// Remembers the last run for two minutes, because many sign-ins have several pages. Only in memory, and only for the same
/// program.
/// </summary>
public sealed class RecentRuns(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private readonly Lock _lock = new();
    private (string Path, long Time, RecentRun Run)? _last;

    /// <param name="place">Null when Windows does not tell the program. Then nobody knows later whether it is the same.</param>
    public void Note(Place? place, RecentRun run)
    {
        lock (_lock)
        {
            _last = place is null ? null : (place.Path, clock.GetTimestamp(), run);
        }
    }

    /// <summary>The class of the window does not matter, because the next page can be another kind of window.</summary>
    public RecentRun? Find(Place? place)
    {
        lock (_lock)
        {
            return place is not null && _last is { } last
                && clock.GetElapsedTime(last.Time) < Lifetime
                && string.Equals(last.Path, place.Path, StringComparison.OrdinalIgnoreCase)
                    ? last.Run
                    : null;
        }
    }

    /// <summary>
    /// When the user answered for this login, or null when it has to be asked. No run makes the two minutes longer, and
    /// another login in between ends them.
    /// </summary>
    public long? FindAnswer(Place? place, string loginId)
    {
        return Find(place) is { AnsweredAt: { } time } run && run.LoginId == loginId && clock.GetElapsedTime(time) < Lifetime ? time : null;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _last = null;
        }
    }
}
