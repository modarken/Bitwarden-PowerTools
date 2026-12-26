using System;
using System.Collections.Generic;
using System.Linq;
using Bitwarden.AutoType.Desktop.Models;

namespace Bitwarden.AutoType.Desktop.Services;

public enum KnownFrom
{
    Rule,
    Bitwarden,
    Remembered,
}

/// <summary>A rule in the vault that cannot be used.</summary>
/// <param name="Problem">What is wrong with it, in one or two sentences.</param>
public sealed record BrokenRule(string Name, string User, string Problem);

/// <summary>A login together with the program it is typed into, and from where AutoType knows that.</summary>
/// <param name="Where">For which windows.</param>
/// <param name="How">Whether it is typed at once.</param>
public sealed record KnownLogin(string Name, string User, string Where, string How, KnownFrom From)
{
    private const string AtOnce = "Types at once";

    /// <summary>Why the list comes first, where nobody can see it from the rest. Null otherwise.</summary>
    public string? Reason { get; init; }

    /// <summary>Set for what was remembered.</summary>
    public (Place Place, RememberedLogin Login)? Memory { get; init; }

    /// <summary>What "All" types without a rule.</summary>
    public string Sequence { get; init; } = "";

    public AutoTypeCustomField? Rule { get; init; }

    /// <summary>A mark of Bitwarden that looks at nothing but the title.</summary>
    public bool IsTitleMark { get; init; }

    public bool TypesAtOnce => How == AtOnce;

    /// <summary>Why it cannot be used, or null.</summary>
    public string? Problem { get; init; }

    /// <summary>All logins that AutoType knows a program for, in the order of their names.</summary>
    public static IReadOnlyList<KnownLogin> Read(HotkeyVault vault, PlaceMemory memory, SearchCover cover)
    {
        const string List = "Shows the list first", Rests = "Not used with “Rules only”";
        var found = new List<KnownLogin>();
        var places = memory.Places.Select(place => (place.Place, Logins: place.Logins.Where(login => vault.Index.Find(login.Id) is not null).ToList())).ToList();

        foreach (var rule in vault.Rules)
        {
            var hasOthers = vault.Rules.Any(other => other.Cipher.Id != rule.Cipher.Id && HasSameWindows(other.Field, rule.Field))
                || (cover != SearchCover.RulesOnly && places.Any(place => place.Logins.Any(login => login.Id != rule.Cipher.Id && Fits(rule, place.Place, login))));
            found.Add(new KnownLogin(rule.Field.Name ?? "", rule.Field.UserName ?? "", RuleText.Describe(rule.Field), hasOthers ? List : AtOnce, KnownFrom.Rule)
            {
                Rule = rule.Field,
                Reason = hasOthers ? "More than one login fits this window." : null,
            });
        }

        found.AddRange(vault.BrokenRules.Select(rule => new KnownLogin(rule.Name, rule.User, "", "", KnownFrom.Rule) { Problem = rule.Problem }));

        foreach (var (login, program) in vault.Index.Marks)
        {
            var name = program.Path is { } path ? System.IO.Path.GetFileNameWithoutExtension(path) : null;
            found.Add(new KnownLogin(login.Name, login.User, name ?? $"Title contains “{program.Title}”", name is null || HotkeyDecision.IsShared(name) ? List : AtOnce, KnownFrom.Bitwarden) { IsTitleMark = name is null });
        }

        foreach (var (place, logins) in places)
        {
            foreach (var login in logins)
            {
                var info = vault.Index.Find(login.Id)!;
                var isAlone = logins.Count == 1 && !vault.Rules.Any(rule => rule.Cipher.Id != login.Id && Fits(rule, place, login));
                var how = cover == SearchCover.RulesOnly ? Rests
                    : isAlone && login is { TypesAtOnce: true, Titles.Count: > 0 } && !HotkeyDecision.IsShared(place.Program) ? AtOnce : List;
                found.Add(new KnownLogin(info.Name, info.User, place.Program, how, KnownFrom.Remembered)
                {
                    Memory = (place, login),
                    Sequence = vault.Index.GetSequence(info),
                });
            }
        }

        return [.. found.OrderBy(login => login.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(login => login.Where, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static bool Fits(CachedAutoTypeEntry rule, Place place, RememberedLogin login)
    {
        return login.Titles.Any(title => AutoTypeRuleMatcher.IsMatch(rule, title, place.Program, place.Class));
    }

    private static bool HasSameWindows(AutoTypeCustomField a, AutoTypeCustomField b)
    {
        return (a.Title, a.Process, a.Class, a.Target, a.Type) == (b.Title, b.Process, b.Class, b.Target, b.Type);
    }
}