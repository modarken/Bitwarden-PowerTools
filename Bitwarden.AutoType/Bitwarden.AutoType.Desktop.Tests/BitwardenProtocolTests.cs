using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class BitwardenProtocolTests
{
    private const string VersionHeaderMissing =
        """{"error":"version_header_missing","error_description":"No client version header found","ErrorModel":{"Message":"No client version header found","Object":"error"}}""";

    private const string InvalidClientVersion =
        """{"error":"invalid_client_version","error_description":"Please update your app to continue using Bitwarden","ErrorModel":{"Message":"Please update your app to continue using Bitwarden","Object":"error"}}""";

    // Every call the app can make. A new method on BitwardenProtocol belongs here too, see the count below.
    private static readonly Func<ServerConnection, Task>[] AllCalls =
    [
        a => BitwardenProtocol.PostPreLogin(a, "user@example.com"),
        a => BitwardenProtocol.PostAccessTokenFromAPIKey(a, "user.id", "secret", "name", "device"),
        a => BitwardenProtocol.PostAccessTokenFromRefreshToken(a, "refresh", "name", "device"),
        a => BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(a, "user@example.com", "hash", deviceIdentifier: "device", deviceName: "name"),
        a => BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(a, "user@example.com", "hash", "123456", "device", "name"),
        a => BitwardenProtocol.GetRevisionDate(a, "token"),
        a => BitwardenProtocol.GetProfile(a, "token"),
        a => BitwardenProtocol.GetSync(a, "token"),
    ];

    [Fact]
    public async Task EveryRequestSaysWhichClientItIs()
    {
        using var server = new LoopbackServer(_ => new Reply(200, "{}"));

        foreach (var call in AllCalls)
        {
            await call(new(server.Address));
        }

        Assert.Equal(typeof(BitwardenProtocol).GetMethods().Count(m => m.IsStatic), server.Requests.Count);
        Assert.All(server.Requests, request =>
        {
            Assert.Equal(BitwardenClientIdentity.ClientVersion, request.Headers["Bitwarden-Client-Version"]);
            Assert.Equal("desktop", request.Headers["Bitwarden-Client-Name"]);
            Assert.Equal("6", request.Headers["Device-Type"]);
        });
        Assert.All(server.Requests.Where(r => r.Body.Contains("device_type")), r => Assert.Contains("device_type=6", r.Body));
    }

    [Fact]
    public void VersionIsTheAppsOwnAndBelowTheLimitForV2Accounts()
    {
        var app = typeof(BitwardenService).Assembly;

        Assert.Equal(app.GetName().Version!.ToString(3), BitwardenClientIdentity.FormatVersion(app));
        Assert.Matches(@"^\d+\.\d+\.\d+$", BitwardenClientIdentity.FormatVersion(app));
        Assert.True(app.GetName().Version < BitwardenClientIdentity.FirstVersionForV2Encryption);
    }

    [Theory]
    [InlineData(400, VersionHeaderMissing, BitwardenFailureKind.ClientVersionMissing, true)]
    [InlineData(400, InvalidClientVersion, BitwardenFailureKind.UnsupportedEncryption, true)]
    [InlineData(400, """{"error":"","message":"Username or password is incorrect. Try again"}""", BitwardenFailureKind.PasswordRejected, true)]
    [InlineData(400, """{"error":"invalid_grant","error_description":"invalid_username_or_password"}""", BitwardenFailureKind.PasswordRejected, true)]
    [InlineData(400, """{"error":"invalid_grant","error_description":"Two factor required.","TwoFactorProviders":["0"]}""", BitwardenFailureKind.TwoFactorRequired, true)]
    [InlineData(400, """{"message":"This user has been disabled"}""", BitwardenFailureKind.SignInNotAllowed, true)]
    [InlineData(401, "", BitwardenFailureKind.PasswordRejected, true)]
    [InlineData(400, """{"message":"database is locked"}""", BitwardenFailureKind.UnexpectedResponse, false)]
    [InlineData(400, "<html>Bad Request</html>", BitwardenFailureKind.UnexpectedResponse, false)]
    [InlineData(403, "", BitwardenFailureKind.UnexpectedResponse, false)]
    [InlineData(404, "", BitwardenFailureKind.UnexpectedResponse, false)]
    [InlineData(429, """{"message":"Too many login requests"}""", BitwardenFailureKind.TooManyRequests, false)]
    [InlineData(500, "", BitwardenFailureKind.ServerUnavailable, false)]
    [InlineData(503, VersionHeaderMissing, BitwardenFailureKind.ServerUnavailable, false)]
    [InlineData(200, "<html>Welcome to the hotel network</html>", BitwardenFailureKind.UnexpectedResponse, false)]
    public async Task PasswordSignInRefusalsAreToldApart(int status, string body, BitwardenFailureKind kind, bool isLasting)
    {
        using var server = new LoopbackServer(_ => new Reply(status, body));

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() =>
            BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(new(server.Address), "user@example.com", "hash", deviceIdentifier: "device", deviceName: "name"));

        Assert.Equal((kind, isLasting), (failure.Kind, failure.IsLasting));
    }

    [Fact]
    public async Task RefusedApiKeyRefreshTokenAndAccessTokenAreToldApart()
    {
        using var server = new LoopbackServer(r => r.Path == "/api/sync"
            ? new Reply(401, "")
            : new Reply(400, """{"error":"invalid_grant","message":"Incorrect client_secret"}"""));

        async Task<BitwardenFailureKind> KindOf(Func<ServerConnection, Task> call)
        {
            return (await Assert.ThrowsAsync<BitwardenRequestException>(() => call(new(server.Address)))).Kind;
        }

        Assert.Equal(BitwardenFailureKind.ApiKeyRejected, await KindOf(a => BitwardenProtocol.PostAccessTokenFromAPIKey(a, "user.id", "secret")));
        Assert.Equal(BitwardenFailureKind.SavedSignInRejected, await KindOf(a => BitwardenProtocol.PostAccessTokenFromRefreshToken(a, "refresh")));
        Assert.Equal(BitwardenFailureKind.AccessTokenRejected, await KindOf(a => BitwardenProtocol.GetSync(a, "token")));
    }

    [Fact]
    public async Task RetryAfterIsReadAsSecondsAndAsDate()
    {
        var retryAfter = "120";
        using var server = new LoopbackServer(_ => new Reply(429, "", retryAfter));
        async Task<TimeSpan?> Wait() =>
            (await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.GetSync(new(server.Address), "token"))).RetryAfter;

        Assert.Equal(TimeSpan.FromSeconds(120), await Wait());

        retryAfter = DateTimeOffset.UtcNow.AddMinutes(10).ToString("r");
        Assert.InRange((await Wait())!.Value, TimeSpan.FromMinutes(9), TimeSpan.FromMinutes(10));

        retryAfter = DateTimeOffset.UtcNow.AddMinutes(-10).ToString("r");
        Assert.Null(await Wait());
    }

    [Fact]
    public async Task UnreachableServerIsPassingAndDoesNotGiveItsAddressAway()
    {
        string address;
        using (var server = new LoopbackServer(_ => new Reply(200, "{}")))
        {
            address = server.Address;
        }

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.PostPreLogin(new(address), "user@example.com"));

        Assert.Equal((BitwardenFailureKind.NetworkUnavailable, false), (failure.Kind, failure.IsLasting));
        Assert.DoesNotContain("127.0.0.1", failure.ToString());
        Assert.DoesNotContain("example.com", failure.ToString());
    }
}