using System.Collections.Generic;

namespace Bitwarden.AutoType.Desktop.Models;

/// <summary>What AutoType knows about a login without opening its secrets. Never has a password, a code or the contents of a field.</summary>
public sealed record LoginInfo(string Id, string Name, string User)
{
    /// <summary>The servers in its addresses, for the search and for guesses.</summary>
    public IReadOnlyList<string> Hosts { get; init; } = [];

    public bool IsFavourite { get; init; }

    /// <summary>Marked in Bitwarden with "ask for master password again".</summary>
    public bool AsksForMasterPassword { get; init; }

    public bool HasPassword { get; init; } = true;

    public bool HasCode { get; init; }

    /// <summary>The names of its own fields, not what is in them.</summary>
    public IReadOnlyList<string> FieldNames { get; init; } = [];

    public bool HasPreviousPassword { get; init; }
}
