using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Bitwarden.Core.API;

/// <summary>One certificate that the user accepted for one server (host and port) although Windows does not trust it.</summary>
public sealed record TrustedCertificate(string Server, string Sha256);

/// <summary>What the user needs to see to decide about a certificate. The names are cleaned, because the server chooses them.</summary>
/// <param name="ReplacesTrusted">True when the user trusted another certificate of this server before.</param>
public sealed record ServerCertificate(
    string Server,
    string Name,
    string Issuer,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    string Sha256,
    bool IsForAnotherName,
    bool ReplacesTrusted)
{
    /// <summary>True when Windows trusted the certificate that this server had before.</summary>
    public bool WasTrustedByWindows { get; init; }

    internal static ServerCertificate From(string server, X509Certificate2 certificate, SslPolicyErrors errors, TrustedCertificate? trusted)
    {
        return new ServerCertificate(
            server,
            Clean(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false)),
            Clean(certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: true)),
            certificate.NotBefore,
            certificate.NotAfter,
            certificate.GetCertHashString(HashAlgorithmName.SHA256),
            errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch),
            trusted?.Server == server);
    }

    /// <summary>One short line, so that a name cannot pass for a part of the question.</summary>
    private static string Clean(string name)
    {
        var line = new string([.. name.Where(c => char.IsLetterOrDigit(c) || char.IsAscii(c) && !char.IsControl(c))]).Trim();
        return line.Length switch
        {
            0 => "(none)",
            > 80 => line[..80] + "...",
            _ => line,
        };
    }
}

/// <summary>Something that only the user can decide. Nothing is sent before the answer.</summary>
public abstract record ServerQuestion;

public sealed record CertificateQuestion(ServerCertificate Certificate) : ServerQuestion;

/// <summary>The server address uses http.</summary>
public sealed record PlainHttpQuestion(string Server) : ServerQuestion;

/// <summary>The server asks for fewer key iterations than it did for the same account before.</summary>
public sealed record WeakerKeyQuestion(int KnownIterations, int AskedIterations) : ServerQuestion;

/// <summary>A server address with what the user decided about it.</summary>
/// <param name="Address">The base address, for example "https://vault.bitwarden.com".</param>
/// <param name="TrustedCertificate">Counts only for the server it names.</param>
/// <param name="ConfirmedHttpServer">The server (host and port) that the user allowed to be used over http.</param>
/// <param name="WindowsTrustedServer">The server (host and port) whose certificate Windows trusted before.</param>
/// <param name="AsksAgain">The user signed out since then, so another certificate of that server is not refused at once.</param>
public sealed record ServerConnection(
    string Address,
    TrustedCertificate? TrustedCertificate = null,
    string? ConfirmedHttpServer = null,
    string? WindowsTrustedServer = null,
    bool AsksAgain = false)
{
    public WindowsCertificateCheck Windows { get; init; } = WindowsCertificateCheck.Default;

    /// <summary>Host and port, or null when the address is not one.</summary>
    public string? Server => Uri.TryCreate(Address, UriKind.Absolute, out var uri) ? GetServer(uri) : null;

    /// <summary>The address, or a <see cref="BitwardenRequestException"/> when nothing may be sent to it.</summary>
    internal Uri GetUsableAddress()
    {
        if (!Uri.TryCreate(Address, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            throw new BitwardenRequestException(BitwardenFailureKind.AddressNotValid);
        }

        return GetPlainHttpQuestion(uri) is { } question
            ? throw new BitwardenRequestException(BitwardenFailureKind.HttpNotConfirmed, question: question)
            : uri;
    }

    /// <summary>The question about http that is still open for this address, or null.</summary>
    public PlainHttpQuestion? GetPlainHttpQuestion()
    {
        return Uri.TryCreate(Address, UriKind.Absolute, out var uri) ? GetPlainHttpQuestion(uri) : null;
    }

    private PlainHttpQuestion? GetPlainHttpQuestion(Uri uri)
    {
        return uri.Scheme != Uri.UriSchemeHttp || IsThisComputer(uri) || GetServer(uri) == ConfirmedHttpServer
            ? null
            : new PlainHttpQuestion(GetServer(uri));
    }

    /// <summary>
    /// Windows checks first. When that fails, only the certificate that the user accepted for this server will do.
    /// Any other one ends the handshake, before a request is sent. The user is asked about it, but not when Windows
    /// trusted this server before: then it is most likely the sign-in page of a network, or a false server.
    /// </summary>
    internal bool AcceptCertificate(Uri? requestUri, X509Certificate2? certificate, SslPolicyErrors errors)
    {
        if (requestUri is null || certificate is null)
        {
            return false;
        }

        // A redirect may stay on the server. Another one would get what was meant for this one.
        var server = GetServer(requestUri);
        if (server != Server)
        {
            throw new RedirectedToAnotherServerException(requestUri.IdnHost);
        }

        if (Windows.Trusts(server, certificate, errors)
            || new TrustedCertificate(server, certificate.GetCertHashString(HashAlgorithmName.SHA256)) == TrustedCertificate)
        {
            return true;
        }

        var question = ServerCertificate.From(server, certificate, errors, TrustedCertificate) with { WasTrustedByWindows = server == WindowsTrustedServer };
        throw new CertificateNotTrustedException(question, isRefused: question.WasTrustedByWindows && !AsksAgain);
    }

    private static bool IsThisComputer(Uri uri)
    {
        return uri.IdnHost.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(uri.IdnHost, out var address) && IPAddress.IsLoopback(address));
    }

    private static string GetServer(Uri uri) => $"{uri.IdnHost.ToLowerInvariant()}:{uri.Port}";
}

/// <summary>Ends the handshake with a server that nobody entered.</summary>
internal sealed class RedirectedToAnotherServerException(string host) : Exception("The server points to another one.")
{
    public string Host { get; } = host;
}

/// <summary>Carries the certificate out of the handshake.</summary>
/// <param name="isRefused">The user is not asked.</param>
internal sealed class CertificateNotTrustedException(ServerCertificate certificate, bool isRefused) : Exception("The certificate is not trusted.")
{
    public ServerCertificate Certificate { get; } = certificate;

    public bool IsRefused { get; } = isRefused;
}
