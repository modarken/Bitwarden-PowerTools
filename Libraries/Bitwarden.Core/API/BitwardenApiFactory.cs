using System.Text.Json;
using Refit;

namespace Bitwarden.Core.API;

/// <summary>Creates the HTTP client for a server. This is the one place that decides whether a server may be talked to.</summary>
public static class BitwardenApiFactory
{
    private static readonly object _lock = new();
    private static ServerConnection? _currentServer;
    private static IBitwardenApi? _cachedApi;

    /// <summary>
    /// Returns the client for this server. It is reused until the server, or what the user decided about it, changes.
    /// </summary>
    /// <exception cref="BitwardenRequestException">Nothing may be sent to this address.</exception>
    public static IBitwardenApi GetApi(ServerConnection server)
    {
        lock (_lock)
        {
            if (_cachedApi is null || _currentServer != server)
            {
                _cachedApi = CreateApi(server);
                _currentServer = server;
            }

            return _cachedApi;
        }
    }

    private static IBitwardenApi CreateApi(ServerConnection server)
    {
        var address = server.GetUsableAddress();
        var handler = new HttpClientHandler
        {
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (request, certificate, _, errors) =>
                server.AcceptCertificate(request.RequestUri, certificate, errors),

            // .NET never follows a redirect from https to http, and AcceptCertificate stops one to another server. From
            // http nothing would stop it.
            AllowAutoRedirect = address.Scheme == Uri.UriSchemeHttps,
        };

        var httpClient = new HttpClient(handler)
        {
            BaseAddress = address
        };
        BitwardenClientIdentity.ApplyTo(httpClient.DefaultRequestHeaders);

        var settings = new RefitSettings
        {
            ContentSerializer = new SystemTextJsonContentSerializer(new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            })
        };

        return RestService.For<IBitwardenApi>(httpClient, settings);
    }
}
