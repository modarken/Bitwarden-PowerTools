using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>The rules in a vault, and how much of it could not be used. Never stored.</summary>
/// <param name="UnreadableEntries">Entries with a field that could not be decrypted.</param>
/// <param name="InvalidRules">Fields with the name of a rule and a text that is none.</param>
/// <param name="OrganizationEntries">Entries with custom fields that only the key of an organization opens.</param>
public sealed record VaultRules(
    IReadOnlyList<CachedAutoTypeEntry> Rules,
    int UnreadableEntries,
    int InvalidRules,
    int OrganizationEntries)
{
    /// <summary>The rules that are counted in <see cref="InvalidRules"/>.</summary>
    public IReadOnlyList<BrokenRule> Broken { get; private init; } = [];

    /// <summary>What the user has to know about the rest, or null.</summary>
    public string? Notice
    {
        get
        {
            var lines = new List<string>();
            Add(UnreadableEntries, "1 entry could not be read.", "{0} entries could not be read.");
            Add(InvalidRules, "1 rule is not valid and is not used.", "{0} rules are not valid and are not used.");
            Add(OrganizationEntries, $"1 entry with custom fields belongs to an organization. {AppName.Visible} cannot read it.", $"{{0}} entries with custom fields belong to an organization. {AppName.Visible} cannot read them.");
            return lines.Count == 0 ? null : string.Join('\n', lines);

            void Add(int count, string one, string many)
            {
                if (count > 0)
                {
                    lines.Add(count == 1 ? one : string.Format(many, count));
                }
            }
        }
    }

    /// <summary>A broken entry or rule is counted and left out. It never takes the others with it.</summary>
    public static VaultRules Read(SyncResponse vault, byte[] accountKey, ILogger logger)
    {
        var rules = new List<CachedAutoTypeEntry>();
        var broken = new List<BrokenRule>();
        var (unreadableEntries, invalidRules, organizationEntries) = (0, 0, 0);
        foreach (var cipher in vault.Ciphers ?? [])
        {
            // Bitwarden does not fill in entries from the trash and the archive either.
            if (cipher is not { Fields: { Length: > 0 } fields, DeletedDate: null, ArchivedDate: null })
            {
                continue;
            }

            if (!string.IsNullOrEmpty(cipher.OrganizationId))
            {
                organizationEntries++;
                continue;
            }

            byte[] key;
            try
            {
                key = GetKey(cipher, accountKey);
            }
            catch (Exception e)
            {
                unreadableEntries++;
                LogSkipped(cipher, e);
                continue;
            }

            var isReadable = true;
            foreach (var field in fields)
            {
                string? text;
                try
                {
                    // A field without a name is no rule. Some imports make them.
                    if (string.IsNullOrEmpty(field?.Name) || !IsNameOfRule(Decrypt(field.Name, key)))
                    {
                        continue;
                    }

                    text = string.IsNullOrEmpty(field.Value) ? null : Decrypt(field.Value, key);
                }
                catch (Exception e)
                {
                    isReadable = false;
                    LogSkipped(cipher, e);
                    continue;
                }

                try
                {
                    rules.Add(CreateRule(cipher, text, key));
                }
                catch (Exception e)
                {
                    invalidRules++;
                    broken.Add(new BrokenRule(TryDecrypt(cipher.Name, key) ?? "", TryDecrypt(cipher.Login?.Username, key) ?? "",
                        e is InvalidDataException ? e.Message : "This rule cannot be read. Its text has another form than a rule."));
                    LogSkipped(cipher, e);
                }
            }

            unreadableEntries += isReadable ? 0 : 1;
        }

        return new VaultRules(rules, unreadableEntries, invalidRules, organizationEntries) { Broken = broken };

        // The text of the exception can hold a part of the rule.
        void LogSkipped(Cipher cipher, Exception e) =>
            logger.LogWarning("Skipping entry or field of '{CipherId}': {Reason}", cipher.Id ?? "unknown", e.GetType().Name);
    }

    /// <summary>The key for all values of this entry: its own one, or that of the account.</summary>
    public static byte[] GetKey(Cipher cipher, byte[] accountKey)
    {
        if (string.IsNullOrEmpty(cipher.Key))
        {
            return accountKey;
        }

        return BitwardenCrypto.DecryptBytes(cipher.Key, accountKey) is { Length: 64 } key ? key : throw new InvalidDataException();
    }

    private static bool IsNameOfRule(string name) => name.Equals(Constants.BitwardenCustomFieldName, StringComparison.OrdinalIgnoreCase);

    private static CachedAutoTypeEntry CreateRule(Cipher cipher, string? text, byte[] key)
    {
        if (text is null || JsonSerializer.Deserialize<AutoTypeCustomField>(text) is not { } field)
        {
            throw new InvalidDataException("This rule is empty.");
        }

        if (!AutoTypeRuleMatcher.TryCreateMatcher(field, out var matcher, out _))
        {
            throw new InvalidDataException(DescribeMistake(field));
        }

        field.Name = TryDecrypt(cipher.Name, key);
        field.UserName = TryDecrypt(cipher.Login?.Username, key);
        return new CachedAutoTypeEntry(field, matcher!, cipher);
    }

    /// <summary>In the words of the page that makes rules. It never says what .NET says, because that quotes the pattern.</summary>
    private static string DescribeMistake(AutoTypeCustomField field)
    {
        var word = field.Type switch { TargetTypes.Process => "program", TargetTypes.Class => "class", _ => "title" };
        (string Name, string? Pattern)[] parts =
        [
            ("title pattern", field.Title), ("program pattern", field.Process), ("class pattern", field.Class), ($"{word} pattern", field.Target),
            ("title pattern of the exception", field.ExcludeTitle), ("program pattern of the exception", field.ExcludeProcess), ("class pattern of the exception", field.ExcludeClass),
        ];
        foreach (var (name, pattern) in parts)
        {
            if (RuleMakerViewModel.FindProblem(pattern, saysDetails: false) is { } problem)
            {
                return $"The {name} {problem} Correct it in your vault.";
            }
        }

        return "This rule has a mistake. Correct it in your vault.";
    }

    /// <summary>These are only shown, so a rule works without them.</summary>
    private static string? TryDecrypt(string? text, byte[] key)
    {
        try
        {
            return string.IsNullOrEmpty(text) ? null : Decrypt(text, key);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string Decrypt(string text, byte[] key)
    {
        return BitwardenCrypto.DecryptEntry(text, key) ?? throw new InvalidDataException();
    }
}