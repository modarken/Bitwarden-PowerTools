using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace Bitwarden.Core.API;

/// <summary>What Windows says about the certificates of servers, and what it said last. Tests answer in its place.</summary>
public class WindowsCertificateCheck
{
    private readonly ConcurrentDictionary<string, bool> _lastAnswers = new();

    internal static WindowsCertificateCheck Default { get; } = new();

    /// <summary>True when Windows trusted the certificate of this server (host and port) at the last handshake.</summary>
    public bool HasTrusted(string server) => _lastAnswers.GetValueOrDefault(server);

    public void Forget(string server) => _lastAnswers.TryRemove(server, out _);

    internal bool Trusts(string server, X509Certificate2 certificate, SslPolicyErrors errors)
    {
        return _lastAnswers[server] = GetErrors(certificate, errors) == SslPolicyErrors.None;
    }

    /// <param name="errors">What Windows found.</param>
    protected virtual SslPolicyErrors GetErrors(X509Certificate2 certificate, SslPolicyErrors errors) => errors;
}
