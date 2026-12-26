using System;
using System.Net;
using Bitwarden.Core.API;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>One plain sentence for each reason. No addresses, accounts or server texts.</summary>
public static class SyncFailureText
{
    public static string Describe(Exception exception)
    {
        return exception is BitwardenRequestException failure
            ? failure.RedirectHost is { } host
                ? $"The server points to another address ({host}), which {AppName.Visible} does not follow, so save that one if your server has moved."
                : Describe(failure.Kind, failure.StatusCode)
            : "The vault data could not be read.";
    }

    /// <summary>What it may mean and what the user can do, for the settings page. Null when the reason says it all.</summary>
    public static string? GetAdvice(BitwardenFailureKind? kind)
    {
        return kind switch
        {
            BitwardenFailureKind.CertificateNoLongerTrusted => $"You may be in a network that asks for a sign-in first, as in a hotel, or somebody pretends to be your server. If you put another certificate on the server yourself, choose Sign out on the page Account and sign in again. Have your master password, and your API key if you use one, at hand. {AppName.Visible} then shows you the new certificate and asks.",
            BitwardenFailureKind.CertificateExpired => "Renew it on the server, and check the clock of this PC.",
            BitwardenFailureKind.ApiKeyRejected => "Copy the client ID and the client secret again from your web vault. A new key there makes the old one stop working.",
            _ => null,
        };
    }

    public static string Describe(BitwardenFailureKind kind, HttpStatusCode? statusCode = null)
    {
        return kind switch
        {
            BitwardenFailureKind.NetworkUnavailable => "The server cannot be reached.",
            BitwardenFailureKind.SecureConnectionFailed => "A secure connection to the server could not be made, so check its certificate.",
            BitwardenFailureKind.CertificateNotTrusted => $"Windows does not trust the certificate of the server, so {AppName.Visible} sends nothing until you answer the question on the page Account.",
            BitwardenFailureKind.CertificateNoLongerTrusted => $"Windows trusted the certificate of your server before, but not the one that it shows now, so {AppName.Visible} sends nothing and tries again.",
            BitwardenFailureKind.CertificateExpired => $"The certificate of your server has expired, so {AppName.Visible} sends nothing and tries again.",
            BitwardenFailureKind.ServerUnavailable => "The server has a problem at the moment.",
            BitwardenFailureKind.TooManyRequests => $"The server asked {AppName.Visible} to wait before it tries again.",
            BitwardenFailureKind.RedirectedToAnotherAddress => $"The server points to another address, which {AppName.Visible} does not follow.",
            BitwardenFailureKind.PasswordRejected => "The email address or master password is not correct.",
            BitwardenFailureKind.ApiKeyRejected => "The server did not accept the API key.",
            BitwardenFailureKind.SavedSignInRejected => "The server did not accept the saved sign-in.",
            BitwardenFailureKind.AccessTokenRejected => "The server no longer accepts this device.",
            BitwardenFailureKind.TwoFactorRequired => "The two-step login code is missing or not correct.",
            BitwardenFailureKind.SignInNotAllowed => "The server does not let this account sign in, because it is disabled, not confirmed or needs single sign-on.",
            BitwardenFailureKind.ClientVersionMissing => $"The server refused the sign-in because {AppName.Visible}'s version number did not reach it.",
            BitwardenFailureKind.UnsupportedEncryption => $"This account uses Bitwarden's newer encryption, which this version of {AppName.Visible} cannot read.",
            BitwardenFailureKind.UnsupportedKeyDerivation => $"This account uses the Argon2id key setting, which this version of {AppName.Visible} cannot use.",
            BitwardenFailureKind.KeyDerivationTooWeak => $"The server asks for a protection of your master password that is too weak, so {AppName.Visible} sent nothing made from it.",
            BitwardenFailureKind.KeyDerivationWeakened => $"The server asks for a weaker protection of your master password than before, so {AppName.Visible} stopped until you answer the question on the page Account.",
            BitwardenFailureKind.AddressNotValid => "The server address is not complete, because it has to start with https://.",
            BitwardenFailureKind.AddressNeedsHttps => "The server wants an encrypted connection, so change the address to https:// on the page Account.",
            BitwardenFailureKind.HttpNotConfirmed => $"The server address uses http, which is not encrypted, so {AppName.Visible} sends nothing until you answer the question on the page Account.",
            BitwardenFailureKind.SignInForAnotherServer => "The saved sign-in belongs to another server address, so sign in again.",
            _ when statusCode is { } code => $"The server gave an answer that {AppName.Visible} does not understand (HTTP {(int)code}).",
            _ => $"The server gave an answer that {AppName.Visible} does not understand.",
        };
    }
}