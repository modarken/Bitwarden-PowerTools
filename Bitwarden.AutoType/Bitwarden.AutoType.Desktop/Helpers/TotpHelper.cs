using System;
using System.Globalization;
using System.Web;
using OtpNet;

namespace Bitwarden.AutoType.Desktop.Helpers;

public static class TotpHelper
{
    /// <summary>A code that ends sooner than this may be refused before it is sent.</summary>
    private static readonly TimeSpan ShortestLife = TimeSpan.FromSeconds(3);

    /// <summary>How long to wait for a code that lives long enough. Zero when the present one does.</summary>
    /// <exception cref="NotSupportedException">As with <see cref="GenerateTotpCode"/>.</exception>
    public static TimeSpan GetWait(string secret, DateTime utcNow)
    {
        var (_, period) = Read(secret);
        var left = GetTimeLeft(period, utcNow);

        // Half the period, so that a very short one does not wait for ever.
        return left < ShortestLife && left < period / 2 ? left : TimeSpan.Zero;
    }

    /// <summary>How long the present code is still good.</summary>
    /// <exception cref="NotSupportedException">As with <see cref="GenerateTotpCode"/>.</exception>
    public static TimeSpan GetTimeLeft(string secret, DateTime utcNow) => GetTimeLeft(Read(secret).Period, utcNow);

    private static TimeSpan GetTimeLeft(TimeSpan period, DateTime utcNow) => period - TimeSpan.FromTicks((utcNow - DateTime.UnixEpoch).Ticks % period.Ticks);

    /// <param name="secret">What stands in the login: a base32 secret or an "otpauth://totp/" address.</param>
    /// <exception cref="NotSupportedException">Its message says in a part of a sentence why there is no code.</exception>
    public static string GenerateTotpCode(string secret, DateTime utcNow) => Read(secret).Codes.ComputeTotp(utcNow);

    private static (Totp Codes, TimeSpan Period) Read(string secret)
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
                _ => throw new NotSupportedException($"the one-time code uses a method that {AppName.Visible} does not know"),
            };
        }

        return (new Totp(Decode(secret), period, algorithm, digits), TimeSpan.FromSeconds(period));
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
