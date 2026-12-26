using System.Buffers.Text;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>What the app sends to which server, seen from the server.</summary>
public sealed partial class ServerTrustTests : IDisposable
{
    private const string Password = "made-up password";
    private const string Email = "user@example.com";
    private const string Prelogin = "/identity/accounts/prelogin";
    private const string Token = "/identity/connect/token";

    private readonly StateController<AutoTypeConfigurationStates> _state = new();
    private readonly List<IDisposable> _cleanup = [];
    private readonly FakeWindowsCheck _windows = new();
    private int _iterations = 600_000;
    private int _saves;

    public void Dispose() => _cleanup.ForEach(item => item.Dispose());

    [Fact]
    public async Task UntrustedCertificateGetsNoRequestAndTheSignInStays()
    {
        var server = StartServer(LoopbackServer.CreateCertificate(validDays: -1));
        // The file of version 1.4.1, where everything was accepted.
        var configuration = JsonSerializer.Deserialize<BitwardenClientConfiguration>(
            $$"""
            {"base_address":"{{server.Address}}","email":"user@example.com","encryption_key":"key","refresh_token":"REFRESH",
             "device_name":"name","device_identifier":"device","AllowInvalidCertificates":true}
            """)!;
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Empty(server.Requests);
        Assert.Equal(("key", "REFRESH", false), (configuration.encryption_key, configuration.refresh_token, configuration.authorization_invalidated));
        Assert.Equal(BitwardenFailureKind.CertificateNotTrusted, service.Status.Reason);
        Assert.True(service.Status.NeedsAttention);
        var question = Assert.IsType<CertificateQuestion>(service.Status.Question);
        Assert.Equal(("autotype.test", "autotype.test"), (question.Certificate.Name, question.Certificate.Issuer));
        Assert.Equal(server.Certificate!.GetCertHashString(HashAlgorithmName.SHA256), question.Certificate.Sha256);
        Assert.False(question.Certificate.ReplacesTrusted);
        Assert.Contains("\"AllowInvalidCertificates\":false", JsonSerializer.Serialize(configuration));
    }

    [Fact]
    public async Task AcceptedCertificateWorksAndAnotherOneAsksAgain()
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        service.Accept(service.Status.Question!);
        await service.SyncNowAsync();

        Assert.Equal(SyncState.Connected, service.Status.State);
        var requests = server.Requests.Count;

        server.Certificate = LoopbackServer.CreateCertificate();
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal(requests, server.Requests.Count);
        Assert.True(Assert.IsType<CertificateQuestion>(service.Status.Question).Certificate.ReplacesTrusted);
        Assert.NotNull(configuration.refresh_token);
    }

    [Fact]
    public async Task ServerThatWindowsTrustedCannotBeReplacedByAYes()
    {
        var proper = LoopbackServer.CreateCertificate();
        var server = StartServer(proper);
        _windows.Trusted.Add(proper);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        var settings = CreateSettings(configuration, service);
        await service.SyncNowAsync();
        var requests = server.Requests.Count;

        var other = server.Certificate = LoopbackServer.CreateCertificate();
        // A new client has a new connection and a new handshake, as after a restart.
        service = CreateService(JsonSerializer.Deserialize<BitwardenClientConfiguration>(JsonSerializer.Serialize(configuration))!);
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal(requests, server.Requests.Count);
        Assert.Equal((SyncState.Retrying, BitwardenFailureKind.CertificateNoLongerTrusted), (service.Status.State, service.Status.Reason!.Value));
        Assert.Null(service.Status.Question);
        Assert.False(service.Status.NeedsAttention);
        Assert.NotNull(service.Status.NextAttempt);

        // A sign-in is refused in the same way, and says what to do.
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();
        Assert.Null(settings.Question);
        Assert.Contains("choose Sign out on the page Account", settings.AuthorizationDetailText);
        Assert.Equal(requests, server.Requests.Count);

        // The right one is back.
        server.Certificate = proper;
        await service.SyncNowAsync();
        Assert.Equal(SyncState.Connected, service.Status.State);

        // Somebody who really changed it signs out first.
        server.Certificate = other;
        Assert.True(settings.CanClearStoredAuthorization);
        settings.ClearStoredAuthorization();
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();
        Assert.Equal("Trust this certificate?", settings.Question!.Title);
        Assert.Contains("Until now this server had a certificate that Windows trusts", settings.Question.Advice);
        settings.AcceptQuestion();
        await settings.CompleteAuthorization();
        Assert.Equal(AutoTypeConfigurationStates.Configured, _state.GetState());
        Assert.Null(configuration.windows_trusted_server);
    }

    [Fact]
    public async Task CertificateAcceptedEarlierEndsWhenWindowsTrustsTheServer()
    {
        var accepted = LoopbackServer.CreateCertificate();
        var proper = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(proper);
        var server = StartServer(accepted);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        service.Accept(service.Status.Question!);

        server.Certificate = proper;
        await service.SyncNowAsync();
        var requests = server.Requests.Count;
        server.Certificate = accepted;
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal((null, null), (configuration.trusted_certificate_server, configuration.trusted_certificate_sha256));
        Assert.Equal(BitwardenFailureKind.CertificateNoLongerTrusted, service.Status.Reason);
        Assert.Equal(requests, server.Requests.Count);
    }

    [Fact]
    public async Task YesThatComesAfterTheTrustOfWindowsDoesNothing()
    {
        var other = LoopbackServer.CreateCertificate();
        var proper = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(proper);
        var server = StartServer(other);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        var settings = CreateSettings(configuration, service);
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();
        var question = new CertificateQuestion(((CertificateQuestion)(await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync())).Question!).Certificate);
        Assert.True(settings.IsQuestionVisible);

        server.Certificate = proper;
        await service.SyncNowAsync();
        Assert.False(settings.IsQuestionVisible);
        var requests = server.Requests.Count;

        service.Accept(question);
        server.Certificate = other;
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Null(configuration.trusted_certificate_sha256);
        Assert.Equal(requests, server.Requests.Count);
    }

    [Fact]
    public async Task SignOutKeepsTheKnownKeySetting()
    {
        var server = StartServer();
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        service.ClearStoredAuthorization(clearApiCredentials: true);
        _iterations = 5_000;

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithPasswordAsync(Password, null));

        Assert.Equal(new WeakerKeyQuestion(600_000, 5_000), failure.Question);
        Assert.All(server.Requests, r => Assert.Equal(Prelogin, r.Path));
        Assert.True(service.SaveAccount(server.Address, "other@example.com"));
        Assert.Null(configuration.last_known_kdf_iterations);
    }

    [Fact]
    public async Task SignInWithoutANetworkAfterTheSignOutDoesNotBringTheRefusalBack()
    {
        var proper = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(proper);
        var server = StartServer(proper);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        await service.SyncNowAsync();
        service.ClearStoredAuthorization(clearApiCredentials: true);

        server.Dispose();
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithPasswordAsync(Password, null));

        Assert.True(configuration.asks_about_certificate_again);
    }

    [Fact]
    public async Task RefusalIsBackAfterASignInThatWindowsTrusts()
    {
        var proper = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(proper);
        var server = StartServer(proper);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        await service.SyncNowAsync();
        service.ClearStoredAuthorization(clearApiCredentials: true);
        Assert.True(configuration.asks_about_certificate_again);

        Assert.True(await service.AuthorizeWithPasswordAsync(Password, null));

        Assert.False(configuration.asks_about_certificate_again);
        var requests = server.Requests.Count;
        server.Certificate = LoopbackServer.CreateCertificate();
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.Equal(BitwardenFailureKind.CertificateNoLongerTrusted, service.Status.Reason);
        Assert.Null(service.Status.Question);
        Assert.Equal(requests, server.Requests.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task YesForOneServerKeepsTheTrustOfWindowsInAnother(bool asksAgain)
    {
        var first = StartServer(LoopbackServer.CreateCertificate());
        var service = CreateService(CreateConfiguration(first));
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        var question = service.Status.Question!;
        var configuration = CreateConfiguration(first);
        (configuration.windows_trusted_server, configuration.asks_about_certificate_again) = ("other.example.test:443", asksAgain);

        CreateService(configuration).Accept(question);

        Assert.Equal(("other.example.test:443", asksAgain), (configuration.windows_trusted_server, configuration.asks_about_certificate_again));
        Assert.NotNull(configuration.trusted_certificate_sha256);
    }

    [Fact]
    public async Task ExpiredCertificateIsNamed()
    {
        var expired = LoopbackServer.CreateCertificate(validDays: -1);
        var server = StartServer(expired);
        var configuration = CreateConfiguration(server);
        configuration.windows_trusted_server = configuration.GetServerConnection().Server;
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal((BitwardenFailureKind.CertificateExpired, SyncState.Retrying), (service.Status.Reason!.Value, service.Status.State));
        Assert.Null(service.Status.Question);
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("true", true)]
    public async Task OldChoiceToCheckCertificatesStays(string old, bool asks)
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var configuration = JsonSerializer.Deserialize<BitwardenClientConfiguration>(
            $$"""
            {"base_address":"{{server.Address}}","email":"user@example.com","encryption_key":"key","refresh_token":"REFRESH",
             "device_name":"name","device_identifier":"device","AllowInvalidCertificates":{{old}}}
            """)!;
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal(asks, service.Status.Question is CertificateQuestion);
        Assert.Empty(server.Requests);

        // 1.4.1 must not accept any certificate when it comes back, and this version must not take its own "false" for a choice.
        var saved = JsonSerializer.Serialize(configuration);
        Assert.Contains("\"AllowInvalidCertificates\":false,\"settings_version\":2", saved);
        Assert.True(_saves > 0);
        var again = JsonSerializer.Deserialize<BitwardenClientConfiguration>(saved)!;
        again.windows_trusted_server = null;
        CreateService(again);
        Assert.Null(again.windows_trusted_server);
    }

    /// <summary>1.4.1 was installed again for a while. It saves only what it knows, with the "false" that it found.</summary>
    [Fact]
    public void ComingBackFromTheOldVersionIsTheSafeWay()
    {
        var configuration = CreateConfiguration("https://vault.example.com");
        CreateService(configuration);
        Assert.Null(configuration.windows_trusted_server);

        configuration.settings_version = null;
        CreateService(configuration);
        Assert.Equal(("vault.example.com:443", 2), (configuration.windows_trusted_server, configuration.settings_version));
    }

    [Fact]
    public async Task AcceptedCertificateCountsForItsOwnServerOnly()
    {
        var certificate = LoopbackServer.CreateCertificate();
        var first = StartServer(certificate);
        var second = StartServer(certificate);
        var trusted = new TrustedCertificate(first.Address["https://".Length..], certificate.GetCertHashString(HashAlgorithmName.SHA256));

        await BitwardenProtocol.PostPreLogin(new(first.Address, trusted), Email);
        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.PostPreLogin(new(second.Address, trusted), Email));

        Assert.Equal(BitwardenFailureKind.CertificateNotTrusted, failure.Kind);
        Assert.Empty(second.Requests);
        Assert.DoesNotContain("127.0.0.1", failure.ToString());
    }

    [Fact]
    public async Task ForgottenCertificateIsRefusedAgain()
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var service = CreateService(CreateConfiguration(server));
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        service.Accept(service.Status.Question!);
        await service.SyncNowAsync();
        var requests = server.Requests.Count;

        service.ForgetTrustedCertificate();

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.Equal(requests, server.Requests.Count);
    }

    [Theory]
    [InlineData("http://vault.example.test", true)]
    [InlineData("http://192.0.2.1:8080", true)]
    [InlineData("http://localhost.example.test", true)]
    [InlineData("http://127.0.0.1:8080", false)]
    [InlineData("http://[::1]:8080", false)]
    [InlineData("http://LOCALHOST", false)]
    [InlineData("https://vault.example.test", false)]
    public void HttpNeedsAYesExceptForThisComputer(string address, bool asks)
    {
        Assert.Equal(asks, new ServerConnection(address).GetPlainHttpQuestion() is not null);
    }

    [Fact]
    public async Task NothingIsSentOverHttpBeforeTheYesAndTheYesIsForOneServer()
    {
        // Names under .test never lead anywhere, so without the rule this would end as "cannot be reached".
        var configuration = CreateConfiguration("http://vault.example.test");
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal((SyncState.Stopped, BitwardenFailureKind.HttpNotConfirmed), (service.Status.State, service.Status.Reason!.Value));
        Assert.Equal(new PlainHttpQuestion("vault.example.test:80"), service.Status.Question);

        service.Accept(service.Status.Question!);

        Assert.Null(configuration.GetServerConnection().GetPlainHttpQuestion());
        Assert.NotNull((configuration.GetServerConnection() with { Address = "http://vault.example.test:81" }).GetPlainHttpQuestion());
        Assert.Null(configuration.trusted_certificate_server);
    }

    [Fact]
    public async Task RedirectFromHttpIsNotFollowed()
    {
        var other = StartServer();
        using var server = new LoopbackServer(_ => new Reply(307, "", Location: other.Address + Token));

        await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.PostAccessTokenFromRefreshToken(new(server.Address), "REFRESH"));

        Assert.Empty(other.Requests);
    }

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    [InlineData(302)]
    public async Task NoTokenOverHttpWhenTheServerPointsToHttps(int status)
    {
        var server = StartServer();
        server.Answer = r => new Reply(status, "", Location: "https://127.0.0.1" + r.Path);
        var service = CreateService(CreateConfiguration(server));

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.All(server.Requests, r => Assert.Equal(Prelogin, r.Path));
        Assert.Equal((SyncState.Stopped, BitwardenFailureKind.AddressNeedsHttps), (service.Status.State, service.Status.Reason!.Value));
    }

    [Fact]
    public async Task NoTokenAfterARedirectToAnotherHost()
    {
        var server = StartServer();
        server.Answer = _ => new Reply(302, "", Location: "https://portal.example.test/welcome");
        var service = CreateService(CreateConfiguration(server));

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.All(server.Requests, r => Assert.Equal(Prelogin, r.Path));
        Assert.Equal((SyncState.Retrying, BitwardenFailureKind.RedirectedToAnotherAddress), (service.Status.State, service.Status.Reason!.Value));
        Assert.Contains(" to portal.example.test, and VaultHand does not follow.", service.Status.Message);
    }

    [Theory]
    [InlineData(Prelogin)]
    [InlineData(Token)]
    [InlineData("/api/sync")]
    public async Task HttpsServerCannotSendAnythingOnToAnotherServer(string path)
    {
        var certificate = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(certificate);
        var other = StartServer(certificate);
        var server = StartServer(certificate);
        var usual = server.Answer;
        server.Answer = r => r.Path.StartsWith(path) ? new Reply(307, "", Location: other.Address + r.Path) : usual(r);
        var service = CreateService(CreateConfiguration(server));

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal(BitwardenFailureKind.RedirectedToAnotherAddress, service.Status.Reason);
        Assert.Empty(other.Requests);
    }

    /// <summary>The proxy speaks https, the server behind it http, and the proxy moves the paths of the sign-in.</summary>
    [Fact]
    public async Task ServerBehindAProxySignsInAndSyncs()
    {
        var server = StartServer();
        var certificate = LoopbackServer.CreateCertificate();
        _windows.Trusted.Add(certificate);
        using var client = new HttpClient();
        var proxy = StartServer(certificate);
        proxy.Answer = r => r.Path.StartsWith("/identity") ? new Reply(307, "", Location: "/moved" + r.Path) : Forward(r);
        var configuration = CreateConfiguration(proxy);
        var service = CreateService(configuration);

        Assert.True(await service.AuthorizeWithPasswordAsync(Password, null));

        Assert.Equal(SyncState.Connected, service.Status.State);
        Assert.Equal("NEW", configuration.refresh_token);
        Assert.Equal(proxy.Address, configuration.authorization_address);
        Assert.Contains(server.Requests, r => r.Path == Token && r.Body.Contains("grant_type=password"));
        Assert.Contains(server.Requests, r => r.Path.StartsWith("/api/sync") && r.Headers.ContainsKey("Authorization"));

        Reply Forward(ReceivedRequest r)
        {
            using var message = new HttpRequestMessage(new HttpMethod(r.Method), server.Address + r.Path.Replace("/moved", ""));
            if (r.Method == "POST")
            {
                message.Content = new StringContent(r.Body, Encoding.UTF8, r.Headers["Content-Type"].Split(';')[0]);
            }

            if (r.Headers.TryGetValue("Authorization", out var authorization))
            {
                message.Headers.TryAddWithoutValidation("Authorization", authorization);
            }

            using var answer = client.Send(message);
            using var body = new StreamReader(answer.Content.ReadAsStream());
            return new Reply((int)answer.StatusCode, body.ReadToEnd());
        }
    }

    [Theory]
    [InlineData("vault.example.test")]
    [InlineData("ftp://vault.example.test")]
    [InlineData("")]
    public async Task AddressWithoutHttpsIsRefused(string address)
    {
        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.PostPreLogin(new(address), Email));

        Assert.Equal((BitwardenFailureKind.AddressNotValid, true), (failure.Kind, failure.IsLasting));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(4_999, false)]
    [InlineData(5_000, true)]
    public async Task PasswordIsNotUsedBelowTheLimitOfBitwardensOwnClients(int iterations, bool isSent)
    {
        _iterations = iterations;
        var server = StartServer();
        var configuration = CreateConfiguration(server);
        configuration.last_known_kdf = null;
        configuration.last_known_kdf_iterations = null;
        var service = CreateService(configuration);

        if (isSent)
        {
            Assert.True(await service.AuthorizeWithPasswordAsync(Password, null));
            Assert.Equal(1, server.Requests.Count(r => r.Body.Contains("grant_type=password")));
            return;
        }

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithPasswordAsync(Password, null));
        Assert.Equal((BitwardenFailureKind.KeyDerivationTooWeak, true), (failure.Kind, failure.IsLasting));
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithApiKeyAsync(Password, "id", "secret"));
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.All(server.Requests, r => Assert.Equal(Prelogin, r.Path));
        Assert.Equal(("REFRESH", false), (configuration.refresh_token, configuration.authorization_invalidated));
    }

    [Fact]
    public async Task WeakerKeySettingThanBeforeWaitsForAYes()
    {
        _iterations = 100_000;
        var server = StartServer();
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithPasswordAsync(Password, null));

        Assert.All(server.Requests, r => Assert.Equal(Prelogin, r.Path));
        Assert.Equal(new WeakerKeyQuestion(600_000, 100_000), service.Status.Question);
        Assert.Equal(SyncState.Stopped, service.Status.State);
        Assert.Equal(("REFRESH", 600_000), (configuration.refresh_token, configuration.last_known_kdf_iterations));

        service.Accept(service.Status.Question!);
        await service.SyncNowAsync();
        Assert.Equal(SyncState.Connected, service.Status.State);

        _iterations = 50_000;
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.Equal(new WeakerKeyQuestion(100_000, 50_000), service.Status.Question);
    }

    [Theory]
    [InlineData("""{"kdf":0,"kdfIterations":700000}""", 700_000)]
    [InlineData("""{"kdf":1,"kdfIterations":3,"kdfMemory":64,"kdfParallelism":4}""", 600_000)]
    [InlineData("""{}""", 600_000)]
    public async Task OtherAnswersAboutTheKeySettingNeverTouchTheSignIn(string answer, int known)
    {
        var server = StartServer();
        var usual = server.Answer;
        server.Answer = r => r.Path == Prelogin ? new Reply(200, answer) : usual(r);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);

        await service.SyncNowAsync();

        Assert.Equal(SyncState.Connected, service.Status.State);
        Assert.Equal(("key", "NEW", known), (configuration.encryption_key, configuration.refresh_token, configuration.last_known_kdf_iterations));
    }

    [Fact]
    public async Task SignInWithoutARefreshTokenInTheAnswerKeepsTheOldOne()
    {
        var server = StartServer();
        var usual = server.Answer;
        server.Answer = r => r.Path == Token ? new Reply(200, usual(r).Body.Replace("refresh_token", "other")) : usual(r);
        var configuration = CreateConfiguration(server);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => CreateService(configuration).AuthorizeWithPasswordAsync(Password, null));

        Assert.Equal(("key", "REFRESH"), (configuration.encryption_key, configuration.refresh_token));
    }

    [Fact]
    public async Task AddressInTheTextBoxIsNotUsedBeforeItIsSaved()
    {
        var first = StartServer();
        var second = StartServer();
        var configuration = CreateConfiguration(first);
        var service = CreateService(configuration);
        var settings = CreateSettings(configuration, service);

        settings.BaseAddress = second.Address;
        await service.SyncNowAsync();
        Assert.False(settings.CanStartAuthorization);
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();

        Assert.NotEmpty(first.Requests);
        Assert.Empty(second.Requests);

        settings.SaveSettings();

        Assert.Equal(second.Address, configuration.base_address);
        Assert.Null(configuration.refresh_token);
        Assert.True(settings.CanStartAuthorization);
        Assert.Equal(AutoTypeConfigurationStates.NotConfigured, _state.GetState());
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SyncNowAsync());
        Assert.Empty(second.Requests);
    }

    [Theory]
    [InlineData("https://other.example.test", Email)]
    [InlineData("https://vault.example.test", "other@example.com")]
    public void AnotherAccountStartsWithoutTheApiKeyOfTheOldOne(string address, string email)
    {
        var configuration = CreateConfiguration("https://vault.example.test");
        (configuration.refresh_token, configuration.client_id, configuration.client_secret) = (null, "id", "secret");
        var settings = CreateSettings(configuration, CreateService(configuration));
        settings.BeginApiKeyAuthorization();
        Assert.Equal("secret", settings.AuthorizationClientSecret);

        (settings.BaseAddress, settings.Email) = (address, email);
        settings.SaveSettings();

        Assert.Equal((null, null), (configuration.client_id, configuration.client_secret));
        Assert.Equal((null, null), (settings.AuthorizationClientId, settings.AuthorizationClientSecret));
        settings.BeginApiKeyAuthorization();
        Assert.Equal((null, null), (settings.AuthorizationClientId, settings.AuthorizationClientSecret));
    }

    [Fact]
    public async Task SpaceInAnOldFileIsNotAnotherAccount()
    {
        var server = StartServer();
        var configuration = CreateConfiguration($"{server.Address} ");
        configuration.email = $"{Email} ";
        configuration.authorization_address = configuration.base_address;
        var service = CreateService(configuration);

        CreateSettings(configuration, service).SaveSettings();
        await service.SyncNowAsync();

        Assert.Equal((server.Address, Email, "NEW"), (configuration.base_address, configuration.email, configuration.refresh_token));
        Assert.Equal(SyncState.Connected, service.Status.State);
    }

    [Fact]
    public async Task SyncUnderWayDoesNotFollowTheAccountToAnotherServer()
    {
        var first = StartServer();
        var second = StartServer();
        var configuration = CreateConfiguration(first);
        var service = CreateService(configuration);
        var updates = 0;
        service.RegisterOnDatabaseUpdated(_ => updates++);
        var usual = first.Answer;
        first.Answer = r =>
        {
            if (r.Path == Token)
            {
                service.SaveAccount(second.Address, Email);
            }

            return usual(r);
        };

        await service.SyncNowAsync();

        Assert.Empty(second.Requests);
        Assert.Equal(0, updates);
    }

    [Fact]
    public async Task SignInBelongsToTheServerItWasMadeWithWhenTheAddressChangesMeanwhile()
    {
        var first = StartServer();
        var second = StartServer();
        var configuration = CreateConfiguration(first);
        var service = CreateService(configuration);
        var usual = first.Answer;
        first.Answer = r =>
        {
            if (r.Path == Token)
            {
                service.SaveAccount(second.Address, Email);
            }

            return usual(r);
        };

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.AuthorizeWithPasswordAsync(Password, null));

        Assert.Equal((first.Address, second.Address), (configuration.authorization_address, configuration.base_address));
        Assert.Equal(BitwardenFailureKind.SignInForAnotherServer, service.Status.Reason);
        Assert.Empty(second.Requests);
    }

    [Fact]
    public async Task StoredSignInIsNotSentToAnotherServer()
    {
        var server = StartServer();
        var configuration = CreateConfiguration(server);
        configuration.authorization_address = "https://vault.example.test";
        var service = CreateService(configuration);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());

        Assert.Equal(BitwardenFailureKind.SignInForAnotherServer, service.Status.Reason);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task SettingsAskAndGoOnAfterTheAnswer()
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var configuration = new BitwardenClientConfiguration();
        var service = CreateService(configuration);
        var settings = CreateSettings(configuration, service);
        settings.BaseAddress = $" {server.Address} ";
        settings.Email = Email;
        settings.SaveSettings();
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;

        await settings.CompleteAuthorization();

        Assert.True(settings.IsQuestionVisible);
        Assert.Equal("Trust this certificate?", settings.Question!.Title);
        Assert.Empty(server.Requests);
        Assert.Equal(Password, settings.MasterPassword);

        settings.DeclineQuestion();
        Assert.False(settings.IsQuestionVisible);
        Assert.Null(settings.MasterPassword);
        Assert.Null(configuration.trusted_certificate_sha256);

        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();
        settings.AcceptQuestion();
        Assert.False(settings.IsQuestionVisible);
        Assert.NotNull(settings.TrustedFingerprint);

        await settings.CompleteAuthorization();
        Assert.Equal(SyncState.Connected, service.Status.State);
        Assert.Null(settings.MasterPassword);
        Assert.True(_saves > 0);
    }

    [Fact]
    public async Task ShownQuestionStaysUntilItIsAnswered()
    {
        var shown = LoopbackServer.CreateCertificate();
        var server = StartServer(shown);
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        var settings = CreateSettings(configuration, service);
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        var question = settings.Question;
        Assert.NotNull(question);

        // Both the next attempts and a sign-in meet another certificate while the user compares the first one.
        server.Certificate = LoopbackServer.CreateCertificate();
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.Same(question, settings.Question);
        settings.BeginPasswordAuthorization();
        settings.MasterPassword = Password;
        await settings.CompleteAuthorization();
        Assert.Same(question, settings.Question);
        settings.CancelAuthorizationInput();
        Assert.Same(question, settings.Question);

        settings.AcceptQuestion();

        Assert.Equal(shown.GetCertHashString(HashAlgorithmName.SHA256), configuration.trusted_certificate_sha256);
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.StartsWith("The certificate of your server has changed", settings.Question!.Title);
        Assert.Empty(server.Requests);

        server.Certificate = shown;
        await service.SyncNowAsync();
        Assert.False(settings.IsQuestionVisible);
    }

    [Fact]
    public void QuestionGoesWithTheAccountItIsAbout()
    {
        var configuration = CreateConfiguration("http://vault.example.test");
        var settings = CreateSettings(configuration, CreateService(configuration));
        Assert.Contains("vault.example.test:80", settings.Question!.Text);

        settings.BaseAddress = "http://other.example.test";
        settings.SaveSettings();
        Assert.Contains("other.example.test:80", settings.Question!.Text);

        settings.BaseAddress = "https://other.example.test";
        settings.SaveSettings();
        Assert.Null(settings.Question);
    }

    [Fact]
    public void SettingsAskAboutHttpAsSoonAsTheAddressIsSaved()
    {
        var configuration = new BitwardenClientConfiguration();
        var settings = CreateSettings(configuration, CreateService(configuration));
        settings.BaseAddress = "http://vault.example.test";
        settings.Email = Email;

        settings.SaveSettings();

        Assert.Equal("Use this server without encryption?", settings.Question!.Title);
        settings.AcceptQuestion();
        Assert.Null(settings.Question);
    }

    [Fact]
    public async Task NamesInACertificateCannotPassForAPartOfTheQuestion()
    {
        var server = StartServer(LoopbackServer.CreateCertificate("ok\n\nWindows trusts this. " + new string('x', 200)));

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => BitwardenProtocol.PostPreLogin(new(server.Address), Email));

        var question = (CertificateQuestion)failure.Question!;
        Assert.InRange(question.Certificate.Name.Length, 1, 83);
        Assert.Equal(4, ServerQuestionText.Describe(question, DateTimeOffset.UtcNow).Facts.Split('\n').Length);
    }

    [Fact]
    public void QuestionsSayWhatIsWrong()
    {
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var certificate = new ServerCertificate("vault.example.test:443", "name", "issuer", now.AddDays(-9), now.AddDays(9), "AB12", true, false);
        string Text(ServerCertificate c) => ServerQuestionText.Describe(new CertificateQuestion(c), now).Text;

        Assert.Contains("issued for another address", Text(certificate));
        Assert.StartsWith("Windows does not know who issued the certificate of vault.example.test. ", Text(certificate with { IsForAnotherName = false }));
        Assert.Contains("vault.example.test:8443", Text(certificate with { Server = "vault.example.test:8443" }));
        Assert.Contains("has expired", Text(certificate with { NotAfter = now.AddDays(-1) }));
        Assert.Contains("not valid yet", Text(certificate with { NotBefore = now.AddDays(1) }));
        Assert.Contains("another certificate than the one you accepted", Text(certificate with { ReplacesTrusted = true }));
        Assert.Contains("AB 12", ServerQuestionText.Describe(new CertificateQuestion(certificate), now).Facts);
        Assert.Contains("600,000", ServerQuestionText.Describe(new WeakerKeyQuestion(600_000, 5_000), now).Facts);
    }

    private LoopbackServer StartServer(X509Certificate2? certificate = null)
    {
        var server = new LoopbackServer(r => new Reply(200, r.Path switch
        {
            Prelogin => $$"""{"kdf":0,"kdfIterations":{{_iterations}}}""",
            Token => CreateToken(),
            "/api/accounts/revision-date" => "1767268800000",
            _ => """{"ciphers":[],"profile":{"privateKey":"2.a|b|c"}}""",
        }), certificate);
        _cleanup.Add(server);
        return server;
    }

    private static BitwardenClientConfiguration CreateConfiguration(LoopbackServer server) => CreateConfiguration(server.Address);

    private static BitwardenClientConfiguration CreateConfiguration(string address) => new()
    {
        base_address = address,
        email = Email,
        encryption_key = "key",
        refresh_token = "REFRESH",
        device_name = "name",
        device_identifier = "device",
        last_known_kdf = 0,
        last_known_kdf_iterations = 600_000,
    };

    private BitwardenService CreateService(BitwardenClientConfiguration configuration)
    {
        _state.SetState(configuration.Validate() ? AutoTypeConfigurationStates.Configured : AutoTypeConfigurationStates.NotConfigured);
        var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, _ => _saves++, _state, windowsCheck: _windows);
        _cleanup.Add(service);
        return service;
    }

    private SettingsControlViewModel CreateSettings(BitwardenClientConfiguration configuration, BitwardenService service)
    {
        return new SettingsControlViewModel(NullLogger<SettingsControlViewModel>.Instance, configuration, _ => { }, service, _state);
    }

    /// <summary>Says for some certificates that Windows trusts them. The certificate store is not touched.</summary>
    private sealed class FakeWindowsCheck : WindowsCertificateCheck
    {
        public List<X509Certificate2> Trusted { get; } = [];

        protected override SslPolicyErrors GetErrors(X509Certificate2 certificate, SslPolicyErrors errors)
        {
            return Trusted.Any(t => t.Thumbprint == certificate.Thumbprint) ? SslPolicyErrors.None : errors;
        }
    }

    /// <summary>A sign-in answer whose vault key opens with the made-up password.</summary>
    private string CreateToken()
    {
        var stretched = BitwardenCrypto.StretchKey(BitwardenCrypto.DeriveMasterKey(Password, Email, _iterations));
        var iv = new byte[16];
        using var aes = Aes.Create();
        aes.Key = stretched[..32];
        var data = aes.EncryptCbc(new byte[64], iv);
        var mac = HMACSHA256.HashData(stretched[32..], (byte[])[.. iv, .. data]);
        var key = $"2.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(data)}|{Convert.ToBase64String(mac)}";

        var expires = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var parts = new[] { """{"alg":"none"}""", $$"""{"exp":{{expires}}}""", "signature" };
        var token = string.Join('.', parts.Select(p => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(p))));
        return $$"""{"access_token":"{{token}}","refresh_token":"NEW","expires_in":3600,"token_type":"Bearer","Key":"{{key}}"}""";
    }
}
