using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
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

    private readonly Dictionary<string, (LoginInfo Info, Cipher Cipher)> _logins;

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

    /// <param name="open">Gives for an entry the way to read its values. An entry for which it fails is left out.</param>
    public static LoginIndex Create(IEnumerable<Cipher?> ciphers, Func<Cipher, Func<string, string?>> open)
    {
        var logins = new Dictionary<string, (LoginInfo, Cipher)>();
        var organizationLogins = 0;
        foreach (var cipher in ciphers)
        {
            if (cipher is not { Type: LoginType, Id: { Length: > 0 } id, DeletedDate: null, Login: { } login })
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

            logins[id] = (new LoginInfo(id, name, Read(login.Username) ?? "")
            {
                Hosts = [.. (login.Uris ?? []).Select(uri => uri?.Uri).Append(login.Uri).Select(Read).Select(GetHost).OfType<string>().Distinct()],
                IsFavourite = cipher.Favorite,
                AsksForMasterPassword = cipher.Reprompt == 1,
                HasPassword = !string.IsNullOrEmpty(login.Password),
                HasCode = !string.IsNullOrEmpty(login.Totp),
                FieldNames = [.. (cipher.Fields ?? []).Where(field => !string.IsNullOrEmpty(field?.Value)).Select(field => Read(field.Name)).OfType<string>()
                    .Where(field => field.Length > 0 && !IsForAutoType(field)).Distinct(StringComparer.OrdinalIgnoreCase)],
                HasPreviousPassword = cipher.PasswordHistory is { } history && history.Any(old => !string.IsNullOrEmpty(old?.Password)),
            }, cipher);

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

        return new LoginIndex(logins, organizationLogins);
    }

    public LoginInfo? Find(string id) => _logins.TryGetValue(id, out var login) ? login.Info : null;

    /// <summary>The entry with its encrypted values, for typing.</summary>
    public Cipher? FindCipher(string id) => _logins.TryGetValue(id, out var login) ? login.Cipher : null;

    /// <summary>What "All" types for a login without a rule of its own: as much of name, Tab, password and Enter as it has.</summary>
    public static string GetSequence(LoginInfo login) => (login.User.Length > 0, login.HasPassword) switch
    {
        (true, true) => Constants.BitwardenDefaultSequence,
        (true, false) => "{USERNAME}{ENTER}",
        (false, true) => "{PASSWORD}{ENTER}",
        _ => "{TOTP}{ENTER}",
    };

    public static string WithoutEnter(string sequence) => EnterAtEnd.Replace(sequence, "");

    private static bool IsForAutoType(string field)
    {
        return field.Equals(Constants.BitwardenCustomFieldName, StringComparison.OrdinalIgnoreCase) || field.Equals("AutoType", StringComparison.OrdinalIgnoreCase);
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
