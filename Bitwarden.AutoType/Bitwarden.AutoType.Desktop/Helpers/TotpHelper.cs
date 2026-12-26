using System;
using System.Globalization;
using System.Web;
using OtpNet;

namespace Bitwarden.AutoType.Desktop.Helpers;

public static class TotpHelper
{
    /// <param name="secret">What stands in the login: a base32 secret or an "otpauth://totp/" address.</param>
    /// <exception cref="NotSupportedException">Its message says in a part of a sentence why there is no code.</exception>
    public static string GenerateTotpCode(string secret, DateTime utcNow)
    {
        secret = secret.Trim();
        var (digits, period, algorithm) = (6, 30, OtpHashMode.Sha1);

        if (secret.StartsWith("steam://", StringComparison.OrdinalIgnoreCase))
        {
            throw new NotSupportedException("one-time codes of Steam are not supported");
        }

        if (secret.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(secret, UriKind.Absolute, out var address) || !address.Host.Equals("totp", StringComparison.OrdinalIgnoreCase))
            {
                throw new NotSupportedException("only one-time codes that follow the clock are supported");
            }

            var query = HttpUtility.ParseQueryString(address.Query);
            secret = query["secret"] ?? string.Empty;
            digits = GetNumber(query["digits"], digits, 10);
            period = GetNumber(query["period"], period, 24 * 60 * 60);
            algorithm = query["algorithm"]?.Replace("-", string.Empty).ToUpperInvariant() switch
            {
                null or "" or "SHA1" => OtpHashMode.Sha1,
                "SHA256" => OtpHashMode.Sha256,
                "SHA512" => OtpHashMode.Sha512,
                _ => throw new NotSupportedException("the one-time code uses a method that AutoType does not know"),
            };
        }

        return new Totp(Decode(secret), period, algorithm, digits).ComputeTotp(utcNow);
    }

    private static int GetNumber(string? text, int usual, int highest)
    {
        if (string.IsNullOrEmpty(text))
        {
            return usual;
        }

        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number > 0 && number <= highest
            ? number
            : throw new NotSupportedException("the settings of the one-time code are not valid");
    }

    /// <summary>Many sites show the secret in groups.</summary>
    private static byte[] Decode(string secret)
    {
        secret = secret.Replace(" ", string.Empty).Replace("-", string.Empty);
        try
        {
            return secret.Length == 0 ? throw new ArgumentException("empty") : Base32Encoding.ToBytes(secret);
        }
        catch (ArgumentException)
        {
            throw new NotSupportedException("the secret of the one-time code is not valid");
        }
    }
}
