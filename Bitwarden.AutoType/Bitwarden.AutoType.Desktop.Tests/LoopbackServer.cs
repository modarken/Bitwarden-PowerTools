using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Bitwarden.AutoType.Desktop.Tests;

internal sealed record ReceivedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

internal sealed record Reply(int Status, string Body, string? RetryAfter = null, string? Location = null);

/// <summary>A small HTTP server on 127.0.0.1, so that the tests see what really goes over the wire.</summary>
internal sealed class LoopbackServer : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentQueue<ReceivedRequest> _requests = new();

    public LoopbackServer(Func<ReceivedRequest, Reply> answer, X509Certificate2? certificate = null)
    {
        Certificate = certificate;
        Answer = answer;
        _listener.Start();
        _ = AcceptAsync();
    }

    public Func<ReceivedRequest, Reply> Answer { get; set; }

    /// <summary>With a certificate the server speaks https. It may change while the server runs.</summary>
    public X509Certificate2? Certificate { get; set; }

    public string Address => $"{(Certificate is null ? "http" : "https")}://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}";

    public IReadOnlyList<ReceivedRequest> Requests => [.. _requests];

    public int CountOf(string path) => _requests.Count(r => r.Path == path);

    /// <summary>A certificate that signed itself, so no PC trusts it. It is in memory only and in no certificate store.</summary>
    public static X509Certificate2 CreateCertificate(string name = "autotype.test", int validDays = 30)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(new X500DistinguishedName($"CN=\"{name}\""), key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var start = DateTimeOffset.UtcNow.AddDays(-60);
        using var certificate = request.CreateSelfSigned(start, DateTimeOffset.UtcNow.AddDays(validDays));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync());
            }
        }
        catch (Exception e) when (e is SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            Stream stream = client.GetStream();
            if (Certificate is not null)
            {
                var secure = new SslStream(stream);
                try
                {
                    await secure.AuthenticateAsServerAsync(Certificate);
                }
                catch (Exception e) when (e is IOException or AuthenticationException)
                {
                    return; // the client did not like the certificate
                }

                stream = secure;
            }

            using var reader = new StreamReader(stream, Encoding.ASCII);
            var requestLine = (await reader.ReadLineAsync())?.Split(' ');
            if (requestLine is not { Length: 3 })
            {
                return;
            }

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (await reader.ReadLineAsync() is { Length: > 0 } line)
            {
                var colon = line.IndexOf(':');
                headers[line[..colon]] = line[(colon + 1)..].Trim();
            }

            var body = headers.TryGetValue("Transfer-Encoding", out _)
                ? await ReadChunkedAsync(reader)
                : await ReadAsync(reader, headers.TryGetValue("Content-Length", out var length) ? int.Parse(length) : 0);

            var request = new ReceivedRequest(requestLine[0], requestLine[1], headers, body);
            _requests.Enqueue(request);
            var reply = Answer(request);
            var location = reply.Location is null ? "" : $"Location: {reply.Location}\r\n";
            var retryAfter = reply.RetryAfter is null ? "" : $"Retry-After: {reply.RetryAfter}\r\n";
            await stream.WriteAsync(Encoding.UTF8.GetBytes(
                $"HTTP/1.1 {reply.Status} Test\r\nContent-Type: application/json\r\n{retryAfter}{location}" +
                $"Content-Length: {Encoding.UTF8.GetByteCount(reply.Body)}\r\nConnection: close\r\n\r\n{reply.Body}"));
        }
    }

    private static async Task<string> ReadAsync(StreamReader reader, int length)
    {
        if (length == 0)
        {
            return string.Empty; // reading nothing would still wait for the client
        }

        var buffer = new char[length];
        await reader.ReadBlockAsync(buffer);
        return new string(buffer);
    }

    private static async Task<string> ReadChunkedAsync(StreamReader reader)
    {
        var body = new StringBuilder();
        while (Convert.ToInt32(await reader.ReadLineAsync(), 16) is > 0 and var size)
        {
            body.Append(await ReadAsync(reader, size));
            await reader.ReadLineAsync();
        }

        return body.ToString();
    }

    public void Dispose()
    {
        _listener.Stop();
    }
}