using System;
using System.Threading;
using Bitwarden.AutoType.Desktop.Models;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What was typed a moment ago.</summary>
/// <param name="Sequence">The sequence of the row that was used.</param>
/// <param name="NextPress">Which part of the sequence comes next, when it is cut by {NEXT} and not at its end.</param>
/// <param name="WasMasterPasswordAsked">The user proved for this login who they are.</param>
public sealed record RecentRun(string LoginId, Piece Piece, string Sequence, int? NextPress = null, bool WasMasterPasswordAsked = false)
{
    /// <summary>What most sign-ins ask for next. Always something that the login has.</summary>
    public Piece GetNextPiece(LoginInfo login)
    {
        var next = Piece.Kind switch
        {
            PieceKind.Password or PieceKind.All => login.HasCode ? Piece.Code : Piece.Password,

            // The last page of a sign-in was this one, so another press is a new try.
            PieceKind.Code => Piece.All,
            _ => Piece.Password,
        };

        return next.IsIn(login) ? next : Piece.All;
    }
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

    public void Clear()
    {
        lock (_lock)
        {
            _last = null;
        }
    }
}
