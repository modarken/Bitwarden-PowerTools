/*
 * Most useful sites:
 * https://github.com/jcs/rubywarden/blob/master/API.md
 * https://docs.cozy.io/en/cozy-stack/bitwarden/
 * https://bitwarden.com/crypto.html
 * https://bitwarden.com/help/api/
 * https://bitwarden.com/help/vault-management-api/
 * https://bitwarden.com/help/public-api/
 * https://bitwarden.com/help/personal-api-key/
 *
*/

using Bitwarden.Core.Models;

namespace Bitwarden.Core.API;

/// <summary>
/// Static wrapper class for Bitwarden API calls.
/// Now uses Refit under the hood for cleaner HTTP communication.
/// The static methods are preserved for backward compatibility with existing code.
/// </summary>
public static class BitwardenProtocol
{
    // Every method throws BitwardenRequestException when the server cannot be reached or refuses the request.

    public static Task<PreLoginResponse?> PostPreLogin(ServerConnection server, string email)
    {
        return SendAsync(server, BitwardenRequestType.Api,
            api => api.PostPreLoginAsync(new PreLoginRequest { Email = email }));
    }

    public static Task<TokenResponse?> PostAccessTokenFromAPIKey(ServerConnection server, string clientID, string clientSecret, string deviceName = "", string deviceIdentifier = "")
    {
        var content = new Dictionary<string, string>()
        {
            {"grant_type", "client_credentials"},
            {"scope", "api"},
            {"client_id", clientID},
            {"client_secret", clientSecret},
            {"device_type", BitwardenClientIdentity.DeviceType},
            {"device_name", deviceName},
            {"device_identifier", deviceIdentifier},
        };

        return SendAsync(server, BitwardenRequestType.ApiKeySignIn,
            api => api.PostAccessTokenFromApiKeyAsync(content));
    }

    public static Task<TokenResponse?> PostAccessTokenFromRefreshToken(ServerConnection server, string refreshToken, string deviceName = "", string deviceIdentifier = "")
    {
        var content = new Dictionary<string, string>()
        {
            {"grant_type", "refresh_token"},
            {"client_id", BitwardenClientIdentity.OAuthClientId},
            {"refresh_token", refreshToken},
            {"device_name", deviceName},
            {"device_identifier", deviceIdentifier},
        };

        return SendAsync(server, BitwardenRequestType.TokenRefresh,
            api => api.PostAccessTokenFromRefreshTokenAsync(content));
    }

    public static Task<TokenResponse?> PostAccessTokenFromMasterPasswordHash(ServerConnection server, string username, string masterPasswordHash, string deviceIdentifier = "",
        string deviceName = "")
    {
        return SendAsync(server, BitwardenRequestType.PasswordSignIn,
            api => api.PostAccessTokenFromPasswordAsync(CreatePasswordForm(username, masterPasswordHash, deviceIdentifier, deviceName)));
    }

    public static Task<TokenResponse?> PostAccessTokenFromMasterPasswordHash(ServerConnection server, string username, string masterPasswordHash, string twoFactorToken, string deviceIdentifier = "",
        string deviceName = "")
    {
        var content = CreatePasswordForm(username, masterPasswordHash, deviceIdentifier, deviceName);
        content.Add("twoFactorToken", twoFactorToken);
        content.Add("twoFactorProvider", "0");
        content.Add("twoFactorRemember", "1");

        return SendAsync(server, BitwardenRequestType.PasswordSignIn,
            api => api.PostAccessTokenFromPasswordAsync(content));
    }

    public static Task<string?> GetRevisionDate(ServerConnection server, string? bearerToken)
    {
        return SendAsync(server, BitwardenRequestType.Api,
            api => api.GetRevisionDateAsync($"Bearer {bearerToken}"));
    }

    public static Task<ProfileResponse?> GetProfile(ServerConnection server, string? bearerToken)
    {
        return SendAsync(server, BitwardenRequestType.Api,
            api => api.GetProfileAsync($"Bearer {bearerToken}"));
    }

    public static Task<SyncResponse?> GetSync(ServerConnection server, string? bearerToken)
    {
        return SendAsync(server, BitwardenRequestType.Api,
            api => api.GetSyncAsync($"Bearer {bearerToken}"));
    }

    private static Dictionary<string, string> CreatePasswordForm(string username, string masterPasswordHash, string deviceIdentifier, string deviceName)
    {
        return new Dictionary<string, string>()
        {
            {"grant_type", "password"},
            {"scope", "api offline_access"},
            {"username", username},
            {"password", masterPasswordHash},
            {"client_id", BitwardenClientIdentity.OAuthClientId},
            {"device_type", BitwardenClientIdentity.DeviceType},
            {"device_identifier", deviceIdentifier},
            {"device_name", deviceName},
            {"devicePushToken", ""},
        };
    }

    private static async Task<T?> SendAsync<T>(ServerConnection server, BitwardenRequestType requestType,
        Func<IBitwardenApi, Task<T?>> send) where T : class
    {
        var api = BitwardenApiFactory.GetApi(server);
        try
        {
            return await send(api).ConfigureAwait(false);
        }
        catch (Exception e) when (BitwardenRequestException.From(e, requestType, DateTimeOffset.UtcNow) is { } failure)
        {
            // Not kept as an inner exception, see BitwardenRequestException.
            throw failure;
        }
    }
}
