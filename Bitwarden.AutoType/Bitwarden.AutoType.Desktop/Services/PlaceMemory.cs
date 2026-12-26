using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Bitwarden.AutoType.Desktop.Helpers;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>A kind of window: the program with its full path, and the class of the window.</summary>
public sealed partial record Place(string Path, string Class)
{
    /// <summary>Null when Windows does not tell the path. Nothing can be remembered then.</summary>
    public static Place? Create(string? path, string windowClass)
    {
        return string.IsNullOrEmpty(path) ? null
            : new Place(ProgramPath.NormalizeForPlace(path), ChangingPart.Replace(windowClass, ""));
    }

    /// <summary>The name of the program as people know it from the file.</summary>
    public string Program => System.IO.Path.GetFileNameWithoutExtension(Path);

    public bool Equals(Place? other) => other is not null && Class == other.Class && string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Class, StringComparer.OrdinalIgnoreCase.GetHashCode(Path));

    /// <summary>
    /// Some frameworks put something into the name of the class that differs in each start or version:
    /// "HwndWrapper[Program;;a GUID]" of WPF, "WindowsForms10.Window.8.app.0.141b42a_r6_ad1" and "Afx:00400000:b:..." of MFC.
    /// </summary>
    [GeneratedRegex(@"(?<=^HwndWrapper\[[^;\]]*);.*|(?<=^WindowsForms10\..*)\.app\..*|(?<=^Afx):.*")]
    private static partial Regex ChangingPart { get; }
}

/// <summary>A login that was picked at a place.</summary>
public sealed record RememberedLogin(string Id)
{
    /// <summary>The titles of the windows in which everything was typed, the newest first. Empty when it was only a piece.</summary>
    public IReadOnlyList<string> Titles { get; init; } = [];

    public bool PressesEnter { get; init; } = true;

    /// <summary>False when the user always wants the list.</summary>
    public bool TypesAtOnce { get; init; } = true;

    public DateTimeOffset LastUsed { get; init; }
}

/// <summary>
/// Which login was picked in which program. Holds paths, titles and the ids of logins, never a name, a user name or a
/// password.
/// </summary>
public sealed class PlaceMemory(TimeProvider? clock = null)
{
    public const int MostLogins = 20;
    public const int MostTitles = 5;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _lock = new();
    private readonly Dictionary<Place, List<RememberedLogin>> _places = [];

    /// <summary>When a login of a rule was used. Only for the order in the list, so it is not kept.</summary>
    private readonly Dictionary<(Place, string), DateTimeOffset> _uses = [];

    /// <summary>Something has to be saved. Comes on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>All of it, the place that was used last first.</summary>
    public IReadOnlyList<(Place Place, IReadOnlyList<RememberedLogin> Logins)> Places
    {
        get
        {
            lock (_lock)
            {
                return [.. _places.Select(place => (place.Key, (IReadOnlyList<RememberedLogin>)[.. place.Value]))
                    .OrderByDescending(place => place.Item2.Max(login => login.LastUsed))];
            }
        }
    }

    public IReadOnlyList<RememberedLogin> Find(Place? place)
    {
        lock (_lock)
        {
            return place is not null && _places.TryGetValue(place, out var logins) ? [.. logins] : [];
        }
    }

    public DateTimeOffset? GetLastUse(Place? place, string loginId)
    {
        lock (_lock)
        {
            return place is null ? null
                : _uses.TryGetValue((place, loginId), out var use) ? use
                : Find(place).FirstOrDefault(login => login.Id == loginId)?.LastUsed;
        }
    }

    /// <summary>For a login that needs no memory, because a rule names it.</summary>
    public void NoteUse(Place? place, string loginId)
    {
        if (place is not null)
        {
            lock (_lock)
            {
                _uses[(place, loginId)] = _clock.GetUtcNow();
            }
        }
    }

    /// <summary>Call this only after a run that typed everything it wanted to type.</summary>
    /// <param name="wasAll">False when only a piece was typed. The login is then offered first, but never typed at once.</param>
    public void Remember(Place place, string loginId, string title, bool wasAll)
    {
        lock (_lock)
        {
            var logins = _places.TryGetValue(place, out var known) ? known : _places[place] = [];
            var login = logins.Find(l => l.Id == loginId) ?? new RememberedLogin(loginId);
            logins.RemoveAll(l => l.Id == loginId);
            logins.Insert(0, login with
            {
                LastUsed = _clock.GetUtcNow(),
                Titles = wasAll && title.Length > 0 ? [.. login.Titles.Where(t => t != title).Prepend(title).Take(MostTitles)] : login.Titles,
            });
            if (logins.Count > MostLogins)
            {
                logins.RemoveRange(MostLogins, logins.Count - MostLogins);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes a login away and gives it back for <see cref="PutBack"/>. Null when it was not there.</summary>
    public RememberedLogin? Forget(Place place, string loginId)
    {
        RememberedLogin? login;
        lock (_lock)
        {
            if (!_places.TryGetValue(place, out var logins) || (login = logins.Find(l => l.Id == loginId)) is null)
            {
                return null;
            }

            logins.Remove(login);
            if (logins.Count == 0)
            {
                _places.Remove(place);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return login;
    }

    /// <summary>Undoes <see cref="Forget"/>, or changes the choices of the user for this login.</summary>
    public void PutBack(Place place, RememberedLogin login)
    {
        lock (_lock)
        {
            var logins = _places.TryGetValue(place, out var known) ? known : _places[place] = [];
            logins.RemoveAll(l => l.Id == login.Id);
            var index = logins.FindIndex(l => l.LastUsed < login.LastUsed);
            logins.Insert(index < 0 ? logins.Count : index, login);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>For the file.</summary>
    public string Serialize()
    {
        lock (_lock)
        {
            return JsonSerializer.Serialize(_places.Select(place => new StoredPlace(place.Key.Path, place.Key.Class, place.Value)), Options);
        }
    }

    /// <summary>False when the text is damaged. The memory is empty then, and everything else works.</summary>
    public bool TryLoad(string text)
    {
        StoredPlace[] places;
        try
        {
            places = JsonSerializer.Deserialize<StoredPlace[]>(text, Options) ?? [];
            if (places.Any(place => place is not { Path.Length: > 0, Class: not null, Logins: not null }
                || place.Logins.Any(login => login is not { Id.Length: > 0, Titles: not null })))
            {
                throw new JsonException();
            }
        }
        catch (JsonException)
        {
            return false;
        }

        lock (_lock)
        {
            _places.Clear();
            foreach (var place in places.Where(place => place.Logins.Count > 0))
            {
                _places[new Place(place.Path, place.Class)] = [.. place.Logins];
            }
        }

        return true;
    }

    private sealed record StoredPlace(string Path, string Class, List<RememberedLogin> Logins);
}
