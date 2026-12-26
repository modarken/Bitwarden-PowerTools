using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Web;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public sealed class BitwardenServiceSyncTests : IDisposable
{
    private const string Prelogin = "/identity/accounts/prelogin";
    private const string Token = "/identity/connect/token";
    private const string RevisionDate = "/api/accounts/revision-date";
    private const string Sync = "/api/sync";

    private readonly TestClock _clock = new(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly LoopbackServer _server;
    private readonly Dictionary<string, Reply> _replies;
    private readonly BitwardenClientConfiguration _configuration;
    private readonly RecordingLogger _logger = new();
    private readonly BitwardenService _service;

    public BitwardenServiceSyncTests()
    {
        _replies = new Dictionary<string, Reply>
        {
            [Prelogin] = new(200, """{"kdf":0,"kdfIterations":600000}"""),
            [Token] = new(200, CreateToken()),
            [RevisionDate] = new(200, "1767268800000"),
            [Sync] = new(200, """{"ciphers":[],"profile":{"privateKey":"2.a|b|c"}}"""),
        };
        _server = new LoopbackServer(r => _replies[r.Path]);
        _configuration = new BitwardenClientConfiguration
        {
            base_address = _server.Address,
            email = "user@example.com",
            encryption_key = Convert.ToBase64String(new byte[64]),
            client_id = "user.id",
            client_secret = "the-client-secret",
            device_name = "autotype",
            device_identifier = "device",
            last_known_kdf = 0,
            last_known_kdf_iterations = 600000,
        };
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        _service = new BitwardenService(_logger, _configuration, _ => { }, state, _clock);
    }

    public void Dispose()
    {
        _service.Dispose();
        _server.Dispose();
    }

    [Fact]
    public async Task ServerThatAcceptsTheSignInIsSyncedEveryFifteenMinutes()
    {
        await _service.StartAsync(default);
        await WaitUntil(() => _service.Status.State == SyncState.Connected);

        Assert.Equal([Prelogin, Token, RevisionDate, Sync], _server.Requests.Select(r => r.Path));
        Assert.False(_service.Status.NeedsAttention);

        _clock.Advance(TimeSpan.FromMinutes(14));
        await Task.Delay(100);
        Assert.Equal(1, _server.CountOf(RevisionDate));

        _clock.Advance(TimeSpan.FromMinutes(1));
        await WaitUntil(() => _server.CountOf(RevisionDate) == 2);
        Assert.Equal(1, _server.CountOf(Token)); // still valid, so no new sign-in
    }

    [Theory]
    [InlineData("""{"error":"version_header_missing"}""", BitwardenFailureKind.ClientVersionMissing)]
    [InlineData("""{"error":"invalid_client_version"}""", BitwardenFailureKind.UnsupportedEncryption)]
    [InlineData("""{"message":"Incorrect client_secret"}""", BitwardenFailureKind.ApiKeyRejected)]
    public async Task LastingRefusalStopsUntilTheSettingsChange(string body, BitwardenFailureKind reason)
    {
        var accepted = _replies[Token];
        _replies[Token] = new Reply(400, body);
        await _service.StartAsync(default);
        await WaitUntil(() => _service.Status.State == SyncState.Stopped);

        Assert.Equal(reason, _service.Status.Reason);
        Assert.Equal(SyncFailureText.Describe(reason), _service.Status.Message);
        Assert.Null(_service.Status.NextAttempt);
        Assert.True(_service.Status.NeedsAttention);

        for (var hour = 0; hour < 48; hour++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
        }

        // A scheduled backup asks for the vault as well. It gets the reason, not another attempt.
        Assert.Equal(reason, (await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.GetDatabase())).Kind);
        await Task.Delay(100);
        Assert.Equal(1, _server.CountOf(Token));

        _replies[Token] = accepted;
        _service.OnSettingsChanged();
        await WaitUntil(() => _service.Status.State == SyncState.Connected);
        Assert.Equal(2, _server.CountOf(Token));
    }

    [Fact]
    public async Task ManualSyncTriesAgainAfterALastingRefusal()
    {
        var accepted = _replies[Token];
        _replies[Token] = new Reply(400, """{"error":"version_header_missing"}""");
        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());
        Assert.Equal(SyncState.Stopped, _service.Status.State);

        _replies[Token] = accepted;
        await _service.SyncNowAsync();

        Assert.Equal(SyncState.Connected, _service.Status.State);
        Assert.Null(_service.Status.Message);
    }

    [Fact]
    public async Task PassingFaultsAreTriedAgainWithGrowingPauses()
    {
        var accepted = _replies[Token];
        _replies[Token] = new Reply(503, "");
        await _service.StartAsync(default);

        double[] pauses = [5, 10, 20, 40, 80, 160, 320, 640, 900, 900];
        for (var i = 0; i < pauses.Length; i++)
        {
            await WaitUntil(() => _service.Status.ConsecutiveFailures == i + 1);
            Assert.Equal(SyncState.Retrying, _service.Status.State);
            Assert.Equal(i >= 2, _service.Status.NeedsAttention);
            Assert.Equal(pauses[i], (_service.Status.NextAttempt - _clock.GetUtcNow())!.Value.TotalSeconds);

            _clock.Advance(TimeSpan.FromSeconds(pauses[i] - 1));
            await Task.Delay(20);
            Assert.Equal(i + 1, _server.CountOf(Token));
            if (i == pauses.Length - 1)
            {
                _replies[Token] = accepted;
            }

            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        await WaitUntil(() => _service.Status.State == SyncState.Connected);
        Assert.Equal(0, _service.Status.ConsecutiveFailures);
    }

    [Fact]
    public async Task RetryAfterIsRespected()
    {
        _replies[Token] = new Reply(429, """{"message":"Too many login requests"}""", RetryAfter: "300");

        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());

        Assert.Equal(BitwardenFailureKind.TooManyRequests, _service.Status.Reason);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(5), _service.Status.NextAttempt);
    }

    [Fact]
    public async Task WithdrawnAccessTokenIsReplacedOnceAndThenCountsAsRefused()
    {
        _replies[RevisionDate] = new Reply(401, "");

        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());

        Assert.Equal(2, _server.CountOf(Token));
        Assert.Equal((SyncState.Stopped, BitwardenFailureKind.AccessTokenRejected), (_service.Status.State, _service.Status.Reason!.Value));
    }

    [Fact]
    public async Task RenewedRefreshTokenIsUsedNextTimeAndAfterARestart()
    {
        _configuration.refresh_token = "REFRESH-1";
        string? file = null;
        using var service = CreateService(_configuration, c => file = JsonSerializer.Serialize(c, HostBuilderExtensions.SerializerOptions));

        // The access token is withdrawn at once, so the same sync renews it twice.
        _replies[Token] = new Reply(200, CreateToken("REFRESH-2"));
        _replies[RevisionDate] = new Reply(401, "");
        await Assert.ThrowsAsync<BitwardenRequestException>(() => service.SyncNowAsync());
        Assert.Equal(["REFRESH-1", "REFRESH-2"], SentRefreshTokens());

        Assert.DoesNotContain("REFRESH", file);

        _replies[RevisionDate] = new Reply(200, "1767268800000");
        using var afterRestart = CreateService(JsonSerializer.Deserialize<BitwardenClientConfiguration>(file!, HostBuilderExtensions.SerializerOptions)!, _ => { });
        await afterRestart.SyncNowAsync();
        Assert.Equal(["REFRESH-1", "REFRESH-2", "REFRESH-2"], SentRefreshTokens());
    }

    [Fact]
    public async Task RenewedRefreshTokenThatCouldNotBeSavedIsSavedAtTheNextSync()
    {
        _configuration.refresh_token = "REFRESH-1";
        var (isInUse, saved) = (true, new List<string?>());
        using var service = CreateService(_configuration, c =>
        {
            if (isInUse && c.refresh_token == "REFRESH-2")
            {
                throw new IOException("secret");
            }

            saved.Add(c.refresh_token);
        });
        _replies[Token] = new Reply(200, CreateToken("REFRESH-2"));

        await service.SyncNowAsync();
        await service.SyncNowAsync();

        Assert.Equal(SyncState.Connected, service.Status.State);
        Assert.DoesNotContain("REFRESH-2", saved);
        Assert.Contains(_logger.Lines, line => line.Contains("could not be saved: IOException"));
        Assert.DoesNotContain(_logger.Lines, line => line.Contains("secret") || line.Contains("REFRESH"));

        isInUse = false;
        await service.SyncNowAsync();
        await service.SyncNowAsync();

        Assert.Equal("REFRESH-2", Assert.Single(saved, token => token == "REFRESH-2"));
        Assert.Equal(["REFRESH-1"], SentRefreshTokens());
    }

    [Fact]
    public async Task AnswerWithoutARefreshTokenKeepsTheOldOne()
    {
        _configuration.refresh_token = "REFRESH-1";

        await _service.SyncNowAsync();

        Assert.Equal("REFRESH-1", _configuration.refresh_token);
    }

    [Fact]
    public async Task RenewedRefreshTokenOfAnEarlierSignInIsNotStored()
    {
        _configuration.refresh_token = "REFRESH-1";
        _server.Answer = r =>
        {
            if (r.Path == Token)
            {
                // The user clears the authorization while the server answers.
                _service.ClearStoredAuthorization(clearApiCredentials: true);
                return new Reply(200, CreateToken("REFRESH-2"));
            }

            return _replies[r.Path];
        };

        await Record.ExceptionAsync(() => _service.SyncNowAsync());

        Assert.Equal(1, _server.CountOf(Token));
        Assert.True(string.IsNullOrEmpty(_configuration.refresh_token));
    }

    [Fact]
    public async Task FaultOfOneReceiverDoesNotReachTheOthers()
    {
        var updates = 0;
        _service.RegisterOnDatabaseUpdated(_ => throw new InvalidOperationException("secret"));
        _service.RegisterOnDatabaseUpdated(_ => updates++);

        await _service.SyncNowAsync();

        Assert.Equal((SyncState.Connected, 1), (_service.Status.State, updates));
        Assert.Contains(_logger.Lines, line => line.Contains("InvalidOperationException"));
        Assert.DoesNotContain(_logger.Lines, line => line.Contains("secret"));
    }

    [Theory]
    [InlineData(200, 15 * 60)]
    [InlineData(503, 5)]
    public async Task NextAttemptIsPlannedEvenWhenAListenerFails(int status, int seconds)
    {
        _replies[RevisionDate] = _replies[RevisionDate] with { Status = status };
        _service.StatusChanged += (_, _) => throw new InvalidOperationException();
        await _service.StartAsync(default);
        await WaitUntil(() => _server.CountOf(RevisionDate) == 1);
        await Task.Delay(200);
        Assert.Equal(1, _server.CountOf(RevisionDate));

        _clock.Advance(TimeSpan.FromSeconds(seconds - 1));
        await Task.Delay(100);
        Assert.Equal(1, _server.CountOf(RevisionDate));
        _clock.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => _server.CountOf(RevisionDate) == 2);
    }

    [Fact]
    public async Task AccountThatMovedToV2AfterTheSignInIsNotRead()
    {
        _replies[Sync] = new Reply(200, """{"ciphers":[],"profile":{"privateKey":"7.new-format"}}""");
        var updates = 0;
        _service.RegisterOnDatabaseUpdated(_ => updates++);

        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());

        Assert.Equal((SyncState.Stopped, BitwardenFailureKind.UnsupportedEncryption), (_service.Status.State, _service.Status.Reason!.Value));
        Assert.Equal(0, updates);
    }

    [Fact]
    public async Task WrongPasswordKeepsTheStoredAuthorization()
    {
        _replies[Token] = new Reply(400, """{"message":"Username or password is incorrect. Try again"}""");

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.AuthorizeWithPasswordAsync("wrong", null));

        Assert.Equal(BitwardenFailureKind.PasswordRejected, failure.Kind);
        Assert.Equal("the-client-secret", _configuration.client_secret);
        Assert.NotNull(_configuration.encryption_key);
    }

    [Fact]
    public async Task NothingDerivedFromThePasswordIsSentForAnUnsupportedKeySetting()
    {
        _replies[Prelogin] = new Reply(200, """{"kdf":1,"kdfIterations":3,"kdfMemory":64,"kdfParallelism":4}""");

        var failure = await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.AuthorizeWithPasswordAsync("password", null));

        Assert.Equal(BitwardenFailureKind.UnsupportedKeyDerivation, failure.Kind);
        Assert.Equal([Prelogin], _server.Requests.Select(r => r.Path));
    }

    [Fact]
    public async Task LogsHoldNoAddressAccountOrSecret()
    {
        _replies[Token] = new Reply(400, """{"message":"Incorrect client_secret the-client-secret user@example.com"}""");
        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());
        _server.Dispose();
        await Assert.ThrowsAsync<BitwardenRequestException>(() => _service.SyncNowAsync());

        var log = string.Join('\n', _logger.Lines);
        Assert.Contains("ApiKeyRejected", log);
        Assert.Contains("NetworkUnavailable", log);
        Assert.DoesNotContain("127.0.0.1", log);
        Assert.DoesNotContain("example.com", log);
        Assert.DoesNotContain("the-client-secret", log);
    }

    [Theory]
    [InlineData(-60)]
    [InlineData(60)]
    public async Task ChangingTheClockOnTheWallDoesNotMoveTheNextSync(int days)
    {
        await _service.StartAsync(default);
        await WaitUntil(() => _service.Status.State == SyncState.Connected);

        _clock.SetWallClock(TimeSpan.FromDays(days));
        await AdvanceInSteps(TimeSpan.FromMinutes(14));
        Assert.Equal(1, _server.CountOf(RevisionDate));

        await AdvanceInSteps(TimeSpan.FromMinutes(1));
        await WaitUntil(() => _server.CountOf(RevisionDate) == 2);
    }

    [Fact]
    public async Task TimeInWhichThePcSleptCounts()
    {
        await _service.StartAsync(default);
        await WaitUntil(() => _service.Status.State == SyncState.Connected);

        _clock.Sleep(TimeSpan.FromHours(8));
        await AdvanceInSteps(TimeSpan.FromSeconds(30));

        await WaitUntil(() => _server.CountOf(RevisionDate) == 2);
    }

    private BitwardenService CreateService(BitwardenClientConfiguration configuration, Action<BitwardenClientConfiguration> save)
    {
        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        return new BitwardenService(_logger, configuration, save, state, _clock);
    }

    private string[] SentRefreshTokens()
    {
        return [.. _server.Requests.Where(r => r.Path == Token).Select(r => HttpUtility.ParseQueryString(r.Body)["refresh_token"] ?? "")];
    }

    private async Task AdvanceInSteps(TimeSpan time)
    {
        for (var passed = TimeSpan.Zero; passed < time; passed += TimeSpan.FromSeconds(30))
        {
            _clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Delay(10);
        }

        await Task.Delay(50);
    }

    private static string CreateToken(string? refreshToken = null)
    {
        var expires = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        var parts = new[] { """{"alg":"none"}""", $$"""{"exp":{{expires}}}""", "signature" };
        var token = string.Join('.', parts.Select(p => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(p))));
        return $$"""{"access_token":"{{token}}","refresh_token":"{{refreshToken}}","expires_in":7200,"token_type":"Bearer"}""";
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(5, timeout.Token);
        }
    }

    private sealed class RecordingLogger : ILogger<BitwardenService>
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Lines.Enqueue($"{formatter(state, exception)} {exception}");
        }
    }
}