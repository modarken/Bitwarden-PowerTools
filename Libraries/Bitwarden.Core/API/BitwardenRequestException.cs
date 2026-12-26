using System.Net;
using System.Text.Json;
using Refit;

namespace Bitwarden.Core.API;

public enum BitwardenRequestType
{
    /// <summary>A call that carries an access token, or needs none.</summary>
    Api,
    ApiKeySignIn,
    PasswordSignIn,
    TokenRefresh,
}

/// <summary>Why a request to the server failed.</summary>
public enum BitwardenFailureKind
{
    // Passing: worth another try later.
    NetworkUnavailable,
    SecureConnectionFailed,
    CertificateNotTrusted,
    CertificateNoLongerTrusted,
    CertificateExpired,
    ServerUnavailable,
    TooManyRequests,
    UnexpectedResponse,
    RedirectedToAnotherAddress,

    // Lasting: the same request gets the same answer until somebody changes something.
    PasswordRejected,
    ApiKeyRejected,
    SavedSignInRejected,
    AccessTokenRejected,
    TwoFactorRequired,
    SignInNotAllowed,
    ClientVersionMissing,
    UnsupportedEncryption,
    UnsupportedKeyDerivation,
    KeyDerivationTooWeak,
    KeyDerivationWeakened,
    AddressNotValid,
    AddressNeedsHttps,
    HttpNotConfirmed,
    SignInForAnotherServer,
}

/// <summary>
/// A failed request, reduced to what may be shown and logged. It deliberately keeps neither the original exception nor
/// the server's text, because those can contain the server address or the account.
/// </summary>
public sealed class BitwardenRequestException : Exception
{
    public BitwardenRequestException(BitwardenFailureKind kind, HttpStatusCode? statusCode = null, TimeSpan? retryAfter = null,
        ServerQuestion? question = null, string? redirectHost = null)
        : base(statusCode is null ? $"Bitwarden request failed: {kind}" : $"Bitwarden request failed: {kind} (HTTP {(int)statusCode})")
    {
        Kind = kind;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
        Question = question;
        RedirectHost = redirectHost;
    }

    public BitwardenFailureKind Kind { get; }

    public HttpStatusCode? StatusCode { get; }

    /// <summary>How long the server asked to wait.</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>What the user has to decide first. It names the server, so it may be shown but not logged.</summary>
    public ServerQuestion? Question { get; }

    /// <summary>Where the server points to. May be shown but not logged.</summary>
    public string? RedirectHost { get; }

    public bool IsLasting => Kind >= BitwardenFailureKind.PasswordRejected;

    /// <summary>Translates what the HTTP layer throws, or returns null when the exception is not about a request.</summary>
    internal static BitwardenRequestException? From(Exception exception, BitwardenRequestType requestType, DateTimeOffset utcNow)
    {
        return exception switch
        {
            ApiException { StatusCode: >= HttpStatusCode.MultipleChoices and < HttpStatusCode.BadRequest } e => FromRedirect(e),
            ApiException e => FromResponse(e.StatusCode, e.Content, GetRetryAfter(e, utcNow), requestType),
            ApiRequestException { InnerException: { } inner } => FromTransport(inner),
            ApiRequestException or HttpRequestException or OperationCanceledException => FromTransport(exception),
            _ => null,
        };
    }

    /// <summary>A redirect that was not followed.</summary>
    private static BitwardenRequestException FromRedirect(ApiException exception)
    {
        if (exception.RequestMessage.RequestUri is not { } from
            || exception.Headers.Location is not { } location
            || !Uri.TryCreate(from, location, out var to))
        {
            return new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse, exception.StatusCode);
        }

        return from.Scheme == Uri.UriSchemeHttp && to.Scheme == Uri.UriSchemeHttps && from.IdnHost == to.IdnHost
            ? new BitwardenRequestException(BitwardenFailureKind.AddressNeedsHttps, exception.StatusCode)
            : new BitwardenRequestException(BitwardenFailureKind.RedirectedToAnotherAddress, exception.StatusCode, redirectHost: to.IdnHost);
    }

    private static BitwardenRequestException FromTransport(Exception exception)
    {
        for (Exception? inner = exception; inner is not null; inner = inner.InnerException)
        {
            if (inner is RedirectedToAnotherServerException redirect)
            {
                return new BitwardenRequestException(BitwardenFailureKind.RedirectedToAnotherAddress, redirectHost: redirect.Host);
            }

            if (inner is CertificateNotTrustedException { Certificate: var certificate, IsRefused: var isRefused })
            {
                return !isRefused ? new BitwardenRequestException(BitwardenFailureKind.CertificateNotTrusted, question: new CertificateQuestion(certificate))
                    : certificate.NotAfter < DateTimeOffset.UtcNow ? new BitwardenRequestException(BitwardenFailureKind.CertificateExpired)
                    : new BitwardenRequestException(BitwardenFailureKind.CertificateNoLongerTrusted);
            }
        }

        return new BitwardenRequestException(
            exception is HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError }
                ? BitwardenFailureKind.SecureConnectionFailed
                : BitwardenFailureKind.NetworkUnavailable);
    }

    private static TimeSpan? GetRetryAfter(ApiException exception, DateTimeOffset utcNow)
    {
        var retryAfter = exception.Headers?.RetryAfter;
        var wait = retryAfter?.Delta ?? (retryAfter?.Date - utcNow);
        return wait > TimeSpan.Zero ? wait : null;
    }

    internal static BitwardenRequestException FromResponse(
        HttpStatusCode statusCode, string? body, TimeSpan? retryAfter, BitwardenRequestType requestType)
    {
        var kind = (int)statusCode switch
        {
            429 => BitwardenFailureKind.TooManyRequests,
            408 or >= 500 => BitwardenFailureKind.ServerUnavailable,
            401 when requestType == BitwardenRequestType.Api => BitwardenFailureKind.AccessTokenRejected,
            400 or 401 when requestType != BitwardenRequestType.Api => ClassifySignInRefusal(statusCode, body, requestType),
            _ => BitwardenFailureKind.UnexpectedResponse,
        };

        return new BitwardenRequestException(kind, statusCode, retryAfter);
    }

    private static BitwardenFailureKind ClassifySignInRefusal(HttpStatusCode statusCode, string? body, BitwardenRequestType requestType)
    {
        var refusal = SignInRefusal.Parse(body);

        switch (refusal.Error)
        {
            case "version_header_missing":
                return BitwardenFailureKind.ClientVersionMissing;
            case "invalid_client_version":
                return BitwardenFailureKind.UnsupportedEncryption;
        }

        // Before the credentials: Bitwarden's own server answers "invalid_grant" to both.
        if (refusal.HasTwoFactorProviders || refusal.Mentions("two factor", "two-step", "totp"))
        {
            return BitwardenFailureKind.TwoFactorRequired;
        }

        if (refusal.Mentions("disabled", "verify your email", "sso"))
        {
            return BitwardenFailureKind.SignInNotAllowed;
        }

        if (statusCode == HttpStatusCode.Unauthorized
            || refusal.Error is "invalid_grant" or "invalid_client" or "unauthorized_client"
            || refusal.Mentions("incorrect", "client_id"))
        {
            return requestType switch
            {
                BitwardenRequestType.ApiKeySignIn => BitwardenFailureKind.ApiKeyRejected,
                BitwardenRequestType.PasswordSignIn => BitwardenFailureKind.PasswordRejected,
                _ => BitwardenFailureKind.SavedSignInRejected,
            };
        }

        // Vaultwarden also answers 400 to its own faults, such as a locked database, so an unknown reason may pass.
        return BitwardenFailureKind.UnexpectedResponse;
    }

    private sealed record SignInRefusal(string? Error, string Text, bool HasTwoFactorProviders)
    {
        public bool Mentions(params string[] words)
        {
            return words.Any(word => Text.Contains(word, StringComparison.OrdinalIgnoreCase));
        }

        public static SignInRefusal Parse(string? body)
        {
            try
            {
                using var document = JsonDocument.Parse(body ?? string.Empty);
                var root = document.RootElement;
                var text = string.Join('\n', GetString(root, "error_description"), GetString(root, "message"),
                    GetString(Get(root, "ErrorModel"), "message"));
                return new SignInRefusal(GetString(root, "error"), text,
                    Get(root, "TwoFactorProviders") is { ValueKind: JsonValueKind.Array }
                    || Get(root, "TwoFactorProviders2") is { ValueKind: JsonValueKind.Object });
            }
            catch (JsonException)
            {
                return new SignInRefusal(null, string.Empty, false);
            }
        }

        // Bitwarden's server and the Vaultwarden versions disagree about upper and lower case.
        private static JsonElement? Get(JsonElement? element, string name)
        {
            if (element is not { ValueKind: JsonValueKind.Object } value)
            {
                return null;
            }

            foreach (var property in value.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value;
                }
            }

            return null;
        }

        private static string? GetString(JsonElement? element, string name)
        {
            return Get(element, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
        }
    }
}