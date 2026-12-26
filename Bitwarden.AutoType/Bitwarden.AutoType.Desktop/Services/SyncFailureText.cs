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
            ? Describe(failure.Kind, failure.StatusCode)
            : "The vault data could not be read.";
    }

    public static string Describe(BitwardenFailureKind kind, HttpStatusCode? statusCode = null)
    {
        return kind switch
        {
            BitwardenFailureKind.NetworkUnavailable => "The server cannot be reached.",
            BitwardenFailureKind.SecureConnectionFailed => "A secure connection to the server could not be made, so check its certificate.",
            BitwardenFailureKind.ServerUnavailable => "The server has a problem at the moment.",
            BitwardenFailureKind.TooManyRequests => "The server asked AutoType to wait before it tries again.",
            BitwardenFailureKind.PasswordRejected => "The email address or master password is not correct.",
            BitwardenFailureKind.ApiKeyRejected => "The server did not accept the API key, so authorize this device again.",
            BitwardenFailureKind.SavedSignInRejected => "The saved sign-in is no longer valid, so authorize this device again.",
            BitwardenFailureKind.AccessTokenRejected => "The server no longer accepts this device, so authorize it again.",
            BitwardenFailureKind.TwoFactorRequired => "The two-step login code is missing or not correct.",
            BitwardenFailureKind.SignInNotAllowed => "The server does not let this account sign in, because it is disabled, not confirmed or needs single sign-on.",
            BitwardenFailureKind.ClientVersionMissing => "The server refused the sign-in because AutoType's version number did not reach it.",
            BitwardenFailureKind.UnsupportedEncryption => "This account uses Bitwarden's newer encryption, which this version of AutoType cannot read.",
            BitwardenFailureKind.UnsupportedKeyDerivation => "This account uses the Argon2id key setting, which this version of AutoType cannot use.",
            _ when statusCode is { } code => $"The server gave an answer that AutoType does not understand (HTTP {(int)code}).",
            _ => "The server gave an answer that AutoType does not understand.",
        };
    }
}