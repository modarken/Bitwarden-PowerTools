using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.Core.Models;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// The logins of the vault as far as the list needs them: names, user names and servers. Passwords, codes and the contents
/// of fields stay encrypted until they are typed. Only in memory.
/// </summary>
public sealed partial class LoginIndex
{
    private const int LoginType = 1;
    private const string SequenceField = "AutoType";

    private readonly Dictionary<string, (LoginInfo Info, Cipher Cipher)> _logins;

    /// <summary>From the plain field "AutoType". Can have a password in it, so it is never shown.</summary>
    private readonly Dictionary<string, string> _sequences = [];

    private LoginIndex(Dictionary<string, (LoginInfo Info, Cipher Cipher)> logins, int organizationLogins)
    {
        _logins = logins;
        OrganizationLogins = organizationLogins;
        Logins = [.. logins.Values.Select(login => login.Info).OrderBy(login => login.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static LoginIndex Empty { get; } = new([], 0);

    /// <summary>In the order of their names.</summary>
    public IReadOnlyList<LoginInfo> Logins { get; }

    /// <summary>How many logins only the key of an organization opens. They cannot be read yet.</summary>
    public int OrganizationLogins { get; }

    /// <summary>The desktop programs that Bitwarden's own app wrote into the logins.</summary>
    public IReadOnlyList<(LoginInfo Login, MarkedProgram Program)> Marks { get; private init; } = [];

    /// <summary>How many of those cannot be used, because they are damaged or of another version.</summary>
    public int UnusableMarks { get; private init; }

    /// <param name="open">Gives for an entry the way to read its values. An entry for which it fails is left out.</param>
    public static LoginIndex Create(IEnumerable<Cipher?> ciphers, Func<Cipher, Func<string, string?>> open)
    {
        var logins = new Dictionary<string, (LoginInfo, Cipher)>();
        var marks = new List<(LoginInfo, MarkedProgram)>();
        var sequences = new Dictionary<string, string>();
        var (organizationLogins, unusableMarks) = (0, 0);
        foreach (var cipher in ciphers)
        {
            if (cipher is not { Type: LoginType, Id: { Length: > 0 } id, DeletedDate: null, ArchivedDate: null, Login: { } login })
            {
                continue;
            }

            if (!string.IsNullOrEmpty(cipher.OrganizationId))
            {
                organizationLogins++;
                continue;
            }

            if (string.IsNullOrEmpty(login.Username) && string.IsNullOrEmpty(login.Password) && string.IsNullOrEmpty(login.Totp))
            {
                continue; // nothing to type
            }

            Func<string, string?> decrypt;
            try
            {
                decrypt = open(cipher);
            }
            catch (Exception)
            {
                continue;
            }

            if (Read(cipher.Name) is not { } name)
            {
                continue;
            }

            string[] addresses = [.. (login.Uris ?? []).Select(uri => uri?.Uri).Append(login.Uri).Select(Read).OfType<string>().Distinct()];
            var info = new LoginInfo(id, name, Read(login.Username) ?? "")
            {
                Hosts = [.. addresses.Select(GetHost).OfType<string>().Distinct()],
                IsFavourite = cipher.Favorite,
                AsksForMasterPassword = cipher.Reprompt == 1,
                HasPassword = !string.IsNullOrEmpty(login.Password),
                HasCode = !string.IsNullOrEmpty(login.Totp),
                FieldNames = [.. (cipher.Fields ?? []).Where(field => !string.IsNullOrEmpty(field?.Value)).Select(field => Read(field.Name)).OfType<string>()
                    .Where(field => field.Length > 0 && !IsForAutoType(field)).Distinct(StringComparer.OrdinalIgnoreCase)],
                HasPreviousPassword = cipher.PasswordHistory is { } history && history.Any(old => !string.IsNullOrEmpty(old?.Password)),
            };
            logins[id] = (info, cipher);
            foreach (var address in addresses)
            {
                if (!BitwardenMarks.TryRead(address, out var program))
                {
                    unusableMarks++;
                }
                else if (program is not null)
                {
                    marks.Add((info, program));
                }
            }

            if ((cipher.Fields ?? []).FirstOrDefault(field => SequenceField.Equals(Read(field?.Name), StringComparison.OrdinalIgnoreCase)) is { } own
                && Read(own.Value) is { } sequence && !string.IsNullOrWhiteSpace(sequence))
            {
                sequences[id] = sequence;
            }

            string? Read(string? text)
            {
                try
                {
                    return string.IsNullOrEmpty(text) ? null : decrypt(text);
                }
                catch (Exception)
                {
                    return null;
                }
            }
        }

        var index = new LoginIndex(logins, organizationLogins) { Marks = marks, UnusableMarks = unusableMarks };
        foreach (var (id, sequence) in sequences)
        {
            index._sequences[id] = sequence;
        }

        return index;
    }

    public LoginInfo? Find(string id) => _logins.TryGetValue(id, out var login) ? login.Info : null;

    /// <summary>The entry with its encrypted values, for typing.</summary>
    public Cipher? FindCipher(string id) => _logins.TryGetValue(id, out var login) ? login.Cipher : null;

    /// <summary>The marks that fit a window.</summary>
    /// <param name="path">The path of its program, or null when Windows does not tell it.</param>
    public IReadOnlyList<BitwardenMark> FindMarks(string title, string? path)
    {
        var normalized = path is null ? null : ProgramPath.Normalize(path);
        return [.. Marks.Where(mark => mark.Program.Fits(title, normalized)).Select(mark => new BitwardenMark(mark.Login, mark.Program.Path is not null))];
    }

    /// <summary>
    /// What "All" types for a login without a rule: the sequence of its field "AutoType", or else as much of name, Tab,
    /// password and Enter as it has.
    /// </summary>
    public string GetSequence(LoginInfo login) => _sequences.TryGetValue(login.Id, out var own) ? own : GetStandardSequence(login);

    public static string GetStandardSequence(LoginInfo login) => (login.User.Length > 0, login.HasPassword) switch
    {
        (true, true) => Constants.BitwardenDefaultSequence,
        (true, false) => "{USERNAME}{ENTER}",
        (false, true) => "{PASSWORD}{ENTER}",
        _ => "{TOTP}{ENTER}",
    };

    public static string WithoutEnter(string sequence) => EnterAtEnd.Replace(sequence, "");

    private static bool IsForAutoType(string field)
    {
        return field.Equals(Constants.BitwardenCustomFieldName, StringComparison.OrdinalIgnoreCase) || field.Equals(SequenceField, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Null for an address of a desktop program and for one that is no address. Many people leave out "https://".</summary>
    private static string? GetHost(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        address = address.Trim();
        var full = address.Contains("://", StringComparison.Ordinal) ? address : $"https://{address}";
        return System.Uri.TryCreate(full, UriKind.Absolute, out var uri) && uri.Scheme is not ("apptitle" or "desktopapp" or "androidapp" or "iosapp") && uri.Host.Length > 0
            ? uri.Host.ToLowerInvariant()
            : null;
    }

    [GeneratedRegex(@"(\{ENTER(:[^{}]*)?\})+$", RegexOptions.IgnoreCase)]
    private static partial Regex EnterAtEnd { get; }
}
