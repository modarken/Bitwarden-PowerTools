using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.Core.API;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

public class BitwardenService : WPFBackgroundService
{
    private readonly ILogger<BitwardenService> _logger;
    private readonly BitwardenClientConfiguration _bitwardenClientConfiguration;

    private readonly Action<BitwardenClientConfiguration> _save;
    private readonly StateController<AutoTypeConfigurationStates> _state;
    private readonly WindowsCertificateCheck _windowsCheck;
    private readonly ISettingsFile? _settingsFile;
    private ImmutableList<Action<SyncResponse>> _syncResponseActions = [];
    private readonly SemaphoreSlim _syncLock = new SemaphoreSlim(1, 1);
    private Session _session = new();

    private readonly TimeProvider _timeProvider;
    private readonly object _scheduleLock = new();
    private readonly object _accountLock = new();
    private TaskCompletionSource _scheduleChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Attempt? _nextAttempt;
    private int _settingsVersion;
    private volatile SyncStatus _status;

    public BitwardenService(ILogger<BitwardenService> logger,
        BitwardenClientConfiguration bitwardenClientConfiguration,
        Action<BitwardenClientConfiguration> save,
        StateController<AutoTypeConfigurationStates> state,
        TimeProvider? timeProvider = null,
        WindowsCertificateCheck? windowsCheck = null,
        ISettingsFile? settingsFile = null)
    {
        _settingsFile = settingsFile;
        _windowsCheck = windowsCheck ?? new WindowsCertificateCheck();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _nextAttempt = new Attempt(_timeProvider.GetTimestamp(), TimeSpan.Zero);
        _status = CreateInitialStatus(state);
        _logger = logger;
        _bitwardenClientConfiguration = bitwardenClientConfiguration;
        _save = save;
        _state = state;
        _state.StateChanged += OnConfigurationStateChanged;

        TakeOverOldSettings();
    }

    /// <summary>
    /// Runs once with the settings of a version up to 1.4.1. They are saved at once, because that version must not accept
    /// any certificate when it is installed again.
    /// </summary>
    private void TakeOverOldSettings()
    {
        var configuration = _bitwardenClientConfiguration;
        if (configuration.settings_version is not null)
        {
            return;
        }

        if (configuration.old_allow_invalid_certificates == false)
        {
            configuration.windows_trusted_server ??= GetServerConnection().Server;
        }

        (configuration.old_allow_invalid_certificates, configuration.settings_version) = (false, 2);
        try
        {
            _save(configuration);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next change is saved with it.
            _logger.LogWarning("The settings could not be saved: {Reason}", e.GetType().Name);
        }
    }

    private static readonly TimeSpan LongestTimer = TimeSpan.FromSeconds(30);

    /// <summary>
    /// When to sync next, on the clock that only runs forward. The one on the wall can be set back or ahead.
    /// </summary>
    private sealed record Attempt(long PlannedAt, TimeSpan Wait);

    /// <summary>
    /// What was fetched with one stored sign-in. A change of the account starts a new one, and a sync that is still
    /// under way then ends in the old one.
    /// </summary>
    private sealed class Session
    {
        public TokenResponse? AccessToken { get; set; }

        /// <summary>The newest one from the server. It takes the place of the one this sign-in started with.</summary>
        public string? RefreshToken { get; set; }

        /// <summary>Whether <see cref="RefreshToken"/> is not in the settings file yet, so that a restart would lose it.</summary>
        public bool IsRefreshTokenUnsaved { get; set; }

        public SyncResponse? SyncResponse { get; set; }
        public DateTimeOffset? RevisionDate { get; set; }
    }

    /// <summary>Where the connection stands. Safe to read from any thread.</summary>
    public SyncStatus Status => _status;

    /// <summary>Raised when <see cref="Status"/> changes, on whatever thread changed it.</summary>
    public event EventHandler<SyncStatus>? StatusChanged;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                Task scheduleChanged;
                Attempt? nextAttempt;
                lock (_scheduleLock)
                {
                    scheduleChanged = _scheduleChanged.Task;
                    nextAttempt = _nextAttempt;
                }

                if (nextAttempt is null || _state.GetState() == AutoTypeConfigurationStates.NotConfigured)
                {
                    // Nothing to try until the user acts or the settings change.
                    await scheduleChanged.WaitAsync(stoppingToken).ConfigureAwait(false);
                    continue;
                }

                var wait = nextAttempt.Wait - _timeProvider.GetElapsedTime(nextAttempt.PlannedAt);
                if (wait > TimeSpan.Zero)
                {
                    // Timers stand still while the PC sleeps, the timestamp does not. So look at it again now and then.
                    wait = wait < LongestTimer ? wait : LongestTimer;
                    using var delayCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    var delay = Task.Delay(wait, _timeProvider, delayCancellation.Token);
                    await Task.WhenAny(delay, scheduleChanged).ConfigureAwait(false);
                    await delayCancellation.CancelAsync().ConfigureAwait(false);
                    stoppingToken.ThrowIfCancellationRequested();
                    continue;
                }

                try
                {
                    await SyncNowAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception) when (!stoppingToken.IsCancellationRequested)
                {
                    // Logged, published and scheduled where it happened.
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogDebug("Background sync stopped.");
        }
    }

    /// <summary>Syncs now, whatever the schedule says. Throws when it fails; <see cref="Status"/> then has the reason.</summary>
    public async Task SyncNowAsync(CancellationToken cancellationToken = default)
    {
        await _syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await SyncAndRecordAsync().ConfigureAwait(false);
        }
        finally
        {
            _syncLock.Release();
        }
    }

    /// <summary>Call after a change of settings: forgets earlier failures and lets the background sync try again.</summary>
    public void OnSettingsChanged()
    {
        Interlocked.Increment(ref _settingsVersion);
        Publish(CreateInitialStatus(_state) with { LastSuccess = _status.LastSuccess });
        Schedule(TimeSpan.Zero);
    }

    private void OnConfigurationStateChanged(object? sender, StateChangedEventArgs<AutoTypeConfigurationStates> e)
    {
        OnSettingsChanged();
    }

    private static SyncStatus CreateInitialStatus(StateController<AutoTypeConfigurationStates> state)
    {
        return new SyncStatus(state.GetState() == AutoTypeConfigurationStates.Configured ? SyncState.Connecting : SyncState.NotConfigured);
    }

    // Only while holding _syncLock.
    private async Task SyncAndRecordAsync()
    {
        var settingsVersion = Volatile.Read(ref _settingsVersion);
        Exception? failure = null;
        try
        {
            await RefreshLocalDatabaseAsync().ConfigureAwait(false);
        }
        catch (Exception e)
        {
            failure = e;
            throw;
        }
        finally
        {
            // An answer to settings that are no longer the current ones says nothing about the new ones.
            if (settingsVersion == Volatile.Read(ref _settingsVersion)
                && _state.GetState() == AutoTypeConfigurationStates.Configured)
            {
                Record(failure);
            }
        }
    }

    private void Record(Exception? exception)
    {
        var now = _timeProvider.GetUtcNow();
        if (exception is null)
        {
            // Plan first: whatever a listener does, the next attempt comes at its time.
            Schedule(SyncRetryPolicy.SyncInterval);
            Publish(new SyncStatus(SyncState.Connected, LastSuccess: now));
            return;
        }

        var failure = exception as BitwardenRequestException;
        var isLasting = failure?.IsLasting == true;
        var failures = _status.ConsecutiveFailures + 1;
        TimeSpan? wait = isLasting ? null : SyncRetryPolicy.GetDelay(failures, failure?.RetryAfter);
        var nextAttempt = now + wait;

        // The type and the kind only: other messages can contain the server address.
        _logger.LogWarning("Sync failed: {Reason} (HTTP {StatusCode}). Attempt {Attempt}, next attempt: {NextAttempt}",
            failure?.Kind.ToString() ?? exception.GetType().Name,
            (int?)failure?.StatusCode,
            failures,
            nextAttempt?.ToString("u") ?? "after a change by the user");

        Schedule(wait);
        Publish(new SyncStatus(
            isLasting ? SyncState.Stopped : SyncState.Retrying,
            failure?.Kind,
            SyncFailureText.Describe(exception),
            nextAttempt,
            _status.LastSuccess,
            failures,
            failure?.Question));
    }

    /// <summary>Plans the next attempt, or none until something changes.</summary>
    private void Schedule(TimeSpan? wait)
    {
        TaskCompletionSource changed;
        lock (_scheduleLock)
        {
            _nextAttempt = wait is { } value ? new Attempt(_timeProvider.GetTimestamp(), value) : null;
            changed = _scheduleChanged;
            _scheduleChanged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        changed.SetResult();
    }

    private void Publish(SyncStatus status)
    {
        _status = status;
        StatusChanged?.Invoke(this, status);
    }

    //private bool ValidateConfiguration()
    //{
    //    if ( string.IsNullOrWhiteSpace(_bitwardenClientConfiguration.base_address))
    //    {
    //        return false;
    //    }
    //    if (string.IsNullOrWhiteSpace(_bitwardenClientConfiguration.email))
    //    {
    //        return false;
    //    }
    //    //if (string.IsNullOrWhiteSpace(_bitwardenClientConfiguration.encryption_key))
    //    //{
    //    //    return false;
    //    //}
    //    if (string.IsNullOrWhiteSpace(_bitwardenClientConfiguration.device_name))
    //    {
    //        return false;
    //    }
    //    if (string.IsNullOrWhiteSpace(_bitwardenClientConfiguration.device_identifier))
    //    {
    //        return false;
    //    }

    //    return true;
    //}

    private async Task<string> GetAccessTokenAsync(Session session, SignIn signIn)
    {
        // Clear malformed or expired access tokens so the next request forces a refresh.
        if (AccessTokenUtilities.ShouldRefresh(session.AccessToken, _timeProvider.GetUtcNow()))
        {
            if (session.AccessToken is not null)
            {
                _logger.LogDebug("Access token missing, expired, or malformed. Requesting a fresh token.");
            }

            session.AccessToken = null;
        }

        // if access token is null, get a new one
        if (session.AccessToken is null)
        {
            // A device that was authorized with a password has a refresh token, otherwise it has an API key.
            var refreshToken = session.RefreshToken ?? signIn.RefreshToken;
            var accessToken = !string.IsNullOrEmpty(refreshToken)
                ? await BitwardenProtocol.PostAccessTokenFromRefreshToken(
                    signIn.Server,
                    refreshToken,
                    signIn.DeviceName,
                    signIn.DeviceIdentifier)
                    .ConfigureAwait(false)
                : await BitwardenProtocol.PostAccessTokenFromAPIKey(
                    signIn.Server,
                    signIn.ClientId,
                    signIn.ClientSecret,
                    signIn.DeviceName,
                    signIn.DeviceIdentifier)
                    .ConfigureAwait(false);

            if (string.IsNullOrEmpty(accessToken?.access_token))
            {
                throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
            }

            session.AccessToken = accessToken;
            if (!string.IsNullOrEmpty(refreshToken) && !string.IsNullOrEmpty(accessToken.refresh_token) && accessToken.refresh_token != refreshToken)
            {
                KeepRefreshToken(session, refreshToken, accessToken.refresh_token);
            }
        }

        return session.AccessToken.access_token!;
    }

    /// <summary>The old token ends after some time, so without the new one the device would have to be authorized again.</summary>
    private void KeepRefreshToken(Session session, string oldToken, string newToken)
    {
        session.RefreshToken = newToken;
        lock (_accountLock)
        {
            // The user may have signed in again or out while the server answered.
            if (ReferenceEquals(session, _session) && _bitwardenClientConfiguration.refresh_token == oldToken)
            {
                _bitwardenClientConfiguration.refresh_token = newToken;
                SaveRefreshToken(session);
            }
        }
    }

    /// <summary>
    /// The file can be in use for a moment. The sync goes on without it, because the token is known, and the next sync
    /// saves again.
    /// </summary>
    private void SaveRefreshToken(Session session)
    {
        session.IsRefreshTokenUnsaved = true;
        try
        {
            _save(_bitwardenClientConfiguration);
            session.IsRefreshTokenUnsaved = false;
        }
        catch (Exception e)
        {
            _logger.LogWarning("The renewed sign-in could not be saved: {Reason}", e.GetType().Name);
        }
    }

    /// <summary>The stored sign-in together with the one server it is for, read once for a whole sync.</summary>
    private sealed record SignIn(
        ServerConnection Server,
        string Email,
        string? RefreshToken,
        string ClientId,
        string ClientSecret,
        string DeviceName,
        string DeviceIdentifier);

    private (Session, SignIn) GetStoredSignIn()
    {
        lock (_accountLock)
        {
            _settingsFile?.CatchUp();
            var configuration = _bitwardenClientConfiguration;
            if (_state.GetState() == AutoTypeConfigurationStates.NotConfigured || !configuration.HasUsableAuthorization())
            {
                throw new InvalidOperationException("Not configured to refresh local database.");
            }

            if (string.IsNullOrEmpty(configuration.authorization_address))
            {
                // Versions up to 1.4.1 did not write down which server the sign-in is for.
                configuration.authorization_address = configuration.base_address;
                _save(configuration);
            }
            else if (configuration.authorization_address != configuration.base_address)
            {
                throw new BitwardenRequestException(BitwardenFailureKind.SignInForAnotherServer);
            }

            if (_session.IsRefreshTokenUnsaved)
            {
                SaveRefreshToken(_session);
            }

            return (_session, new SignIn(
                GetServerConnection(),
                configuration.email!,
                configuration.refresh_token,
                configuration.client_id ?? string.Empty,
                configuration.client_secret ?? string.Empty,
                configuration.device_name!,
                configuration.device_identifier!));
        }
    }

    private ServerConnection GetServerConnection() => _bitwardenClientConfiguration.GetServerConnection() with { Windows = _windowsCheck };

    /// <summary>The first request to a server, before any secret.</summary>
    private async Task<PreLoginResponse?> GetPreLoginAsync(ServerConnection server, string email)
    {
        try
        {
            return await BitwardenProtocol.PostPreLogin(server, email).ConfigureAwait(false);
        }
        finally
        {
            RememberTrustOfWindows(server);
        }
    }

    private void RememberTrustOfWindows(ServerConnection connection)
    {
        lock (_accountLock)
        {
            var configuration = _bitwardenClientConfiguration;
            if (connection.Server is not { } server
                || !_windowsCheck.HasTrusted(server)
                || configuration.base_address != connection.Address
                || (configuration.RefusesOtherCertificates(server) && configuration.trusted_certificate_server != server))
            {
                return;
            }

            configuration.windows_trusted_server = server;
            configuration.asks_about_certificate_again = false;
            if (configuration.trusted_certificate_server == server)
            {
                // It was accepted when there was nothing better, perhaps in a foreign network.
                configuration.trusted_certificate_server = null;
                configuration.trusted_certificate_sha256 = null;
            }

            _save(configuration);
        }
    }

    private void EnsureDeviceIdentity()
    {
        _settingsFile?.CatchUp(isLastTime: true);
        if (string.IsNullOrEmpty(_bitwardenClientConfiguration.device_identifier))
        {
            _bitwardenClientConfiguration.device_identifier = Guid.NewGuid().ToString();
        }

        if (string.IsNullOrEmpty(_bitwardenClientConfiguration.device_name))
        {
            _bitwardenClientConfiguration.device_name = Constants.BitwardenClientConfigurationDeviceName;
        }
    }

    private void ResetCachedSession()
    {
        _session = new Session();
    }

    private void PersistConfigurationState()
    {
        _state.SetState(_bitwardenClientConfiguration.Validate() ? AutoTypeConfigurationStates.Configured : AutoTypeConfigurationStates.NotConfigured);
        _save(_bitwardenClientConfiguration);
    }

    private static string? DecryptProtectedKey(byte[] masterKey, string? protectedKey)
    {
        if (string.IsNullOrWhiteSpace(protectedKey))
        {
            return null;
        }

        var encryptionKeyBytes = BitwardenCrypto.DecryptEncryptionKey(protectedKey, masterKey);
        if (encryptionKeyBytes is null)
        {
            return null;
        }

        return Convert.ToBase64String(encryptionKeyBytes);
    }

    /// <summary>
    /// Looks at what the server says about the key setting of the account. Nothing derived from the master password is
    /// sent during a sync, so a stronger or another setting does no harm here. A weaker one is a sign of a false server,
    /// or a change the user has to confirm. Either way the stored sign-in stays.
    /// </summary>
    private async Task CheckKeySettingAsync(SignIn signIn)
    {
        PreLoginResponse? preLogin;
        try
        {
            preLogin = await GetPreLoginAsync(signIn.Server, signIn.Email).ConfigureAwait(false);
        }
        catch (BitwardenRequestException e) when ((int?)e.StatusCode >= 400)
        {
            // This check is an extra. When the server answers it with an error, the sign-in itself decides. A redirect
            // is no such answer: the sign-in would go to an address that is not the right one.
            return;
        }

        if (preLogin is null || preLogin.KdfIterations <= 0 || preLogin.Kdf != 0)
        {
            return;
        }

        EnsureStrongEnough(preLogin);

        lock (_accountLock)
        {
            if (_bitwardenClientConfiguration.base_address == signIn.Server.Address
                && _bitwardenClientConfiguration.email == signIn.Email
                && !AuthorizationStateHelper.MatchesKdfMetadata(_bitwardenClientConfiguration, preLogin))
            {
                AuthorizationStateHelper.ApplyKdfMetadata(_bitwardenClientConfiguration, preLogin);
                _save(_bitwardenClientConfiguration);
            }
        }
    }

    private async Task RefreshLocalDatabaseAsync()
    {
        var (session, signIn) = GetStoredSignIn();

        await CheckKeySettingAsync(signIn).ConfigureAwait(false);
        var accessToken = await GetAccessTokenAsync(session, signIn).ConfigureAwait(false);

        string? revisonDate;
        try
        {
            revisonDate = await BitwardenProtocol.GetRevisionDate(signIn.Server, accessToken).ConfigureAwait(false);
        }
        catch (BitwardenRequestException e) when (e.Kind == BitwardenFailureKind.AccessTokenRejected)
        {
            // The server may withdraw an access token before it expires. Only a refused new one is final.
            session.AccessToken = null;
            accessToken = await GetAccessTokenAsync(session, signIn).ConfigureAwait(false);
            revisonDate = await BitwardenProtocol.GetRevisionDate(signIn.Server, accessToken).ConfigureAwait(false);
        }

        if (revisonDate == null)
        {
            throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
        }

        var revDate = Converters.ConvertEpochStringToDateTimeOffset(revisonDate);

        if (session.RevisionDate is null || revDate > session.RevisionDate)
        {
            session.RevisionDate = revDate;
            // since we dont have a revion date or the rev date is stale
            // lets clear out the data so we get a new fresh copy
            session.SyncResponse = null;
        }

        if (session.SyncResponse is null)
        {
            var syncResponse = await BitwardenProtocol.GetSync(signIn.Server, accessToken).ConfigureAwait(false);

            if (syncResponse is null)
            {
                throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
            }

            // The server checks the version at a sign-in, not when a saved one is refreshed, so an account that moved
            // to V2 encryption later arrives here. Its private key is in the new format, type 7.
            if (syncResponse.Profile?.PrivateKey?.StartsWith("7.", StringComparison.Ordinal) == true)
            {
                throw new BitwardenRequestException(BitwardenFailureKind.UnsupportedEncryption);
            }

            session.SyncResponse = syncResponse;

            if (!ReferenceEquals(session, _session))
            {
                return; // The account changed meanwhile, so these are the logins of the earlier one.
            }

            foreach (var action in _syncResponseActions)
            {
                try
                {
                    action(syncResponse);
                }
                catch (Exception e)
                {
                    // The vault did arrive, and the others want it too.
                    _logger.LogError("A receiver of the vault failed: {Reason}", e.GetType().Name);
                }
            }
        }
    }

    public async Task<SyncResponse> GetDatabase()
    {
        await _syncLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_session.SyncResponse is null)
            {
                // A lasting refusal stays one: a scheduled backup does not ask the server again.
                if (_status is { State: SyncState.Stopped, Reason: { } reason })
                {
                    throw new BitwardenRequestException(reason);
                }

                await SyncAndRecordAsync().ConfigureAwait(false);
            }

            return _session.SyncResponse ?? throw new InvalidOperationException("The account changed during the sync.");
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void RegisterOnDatabaseUpdated(Action<SyncResponse> onDatabaseUpdated)
    {
        ImmutableInterlocked.Update(ref _syncResponseActions, actions => actions.Add(onDatabaseUpdated));
    }

    /// <summary>The rule for every sign-in and sync: not below the limit, and not below what this account had before.</summary>
    private void EnsureStrongEnough(PreLoginResponse preLogin)
    {
        if (preLogin.KdfIterations < KeyDerivationLimits.MinPbkdf2Iterations)
        {
            throw new BitwardenRequestException(BitwardenFailureKind.KeyDerivationTooWeak);
        }

        if (_bitwardenClientConfiguration is { last_known_kdf: 0, last_known_kdf_iterations: { } known } && preLogin.KdfIterations < known)
        {
            throw new BitwardenRequestException(
                BitwardenFailureKind.KeyDerivationWeakened,
                question: new WeakerKeyQuestion(known, preLogin.KdfIterations));
        }
    }

    private async Task<PreLoginResponse> GetPreLoginForSignInAsync(ServerConnection server)
    {
        var preLogin = await GetPreLoginAsync(server, _bitwardenClientConfiguration.email!).ConfigureAwait(false);
        EnsureSupportedKeyDerivation(preLogin);
        EnsureStrongEnough(preLogin);
        return preLogin;
    }

    private static void EnsureSupportedKeyDerivation([NotNull] PreLoginResponse? preLogin)
    {
        if (preLogin is null || preLogin.KdfIterations <= 0)
        {
            throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
        }

        // 0 is PBKDF2, the only one BitwardenCrypto has. With another one, the password hash would be wrong and weak,
        // so nothing derived from the password may be sent.
        if (preLogin.Kdf != 0)
        {
            throw new BitwardenRequestException(BitwardenFailureKind.UnsupportedKeyDerivation);
        }
    }

    /// <summary>Returns false when input is missing, and throws <see cref="BitwardenRequestException"/> when it is refused.</summary>
    public async Task<bool> AuthorizeWithApiKeyAsync(string masterPassword, string clientId, string clientSecret)
    {
        if (string.IsNullOrWhiteSpace(masterPassword)
            || string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(clientSecret)
            || !_bitwardenClientConfiguration.HasSavedSettings())
        {
            return false;
        }

        EnsureDeviceIdentity();

        var server = GetServerConnection();
        var preLogin = await GetPreLoginForSignInAsync(server).ConfigureAwait(false);

        var masterKey = BitwardenCrypto.DeriveMasterKey(masterPassword, _bitwardenClientConfiguration.email!, preLogin.KdfIterations);

        var tokenResponse = await BitwardenProtocol.PostAccessTokenFromAPIKey(
            server,
            clientId,
            clientSecret,
            _bitwardenClientConfiguration.device_name!,
            _bitwardenClientConfiguration.device_identifier!)
            .ConfigureAwait(false);

        var encryptionKey = DecryptProtectedKey(masterKey, tokenResponse?.Key)
            ?? throw new BitwardenRequestException(BitwardenFailureKind.PasswordRejected);

        AuthorizationStateHelper.ApplySuccessfulAuthorization(
            _bitwardenClientConfiguration,
            AuthorizationMethodKinds.ApiKey,
            encryptionKey,
            preLogin,
            clientId: clientId,
            clientSecret: clientSecret);

        OnAuthorized(server);
        await SyncNowAsync().ConfigureAwait(false);
        return true;
    }

    /// <inheritdoc cref="AuthorizeWithApiKeyAsync"/>
    public async Task<bool> AuthorizeWithPasswordAsync(string masterPassword, string? twoFactorToken)
    {
        if (string.IsNullOrWhiteSpace(masterPassword) || !_bitwardenClientConfiguration.HasSavedSettings())
        {
            return false;
        }

        EnsureDeviceIdentity();

        var server = GetServerConnection();
        var preLogin = await GetPreLoginForSignInAsync(server).ConfigureAwait(false);

        var masterKey = BitwardenCrypto.DeriveMasterKey(masterPassword, _bitwardenClientConfiguration.email!, preLogin.KdfIterations);
        var masterPasswordHash = BitwardenCrypto.DeriveMasterPasswordHashFromMasterKey(masterKey, masterPassword);

        TokenResponse? tokenResponse;
        if (string.IsNullOrWhiteSpace(twoFactorToken))
        {
            tokenResponse = await BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(
                server,
                _bitwardenClientConfiguration.email!,
                masterPasswordHash,
                _bitwardenClientConfiguration.device_identifier!,
                _bitwardenClientConfiguration.device_name!)
                .ConfigureAwait(false);
        }
        else
        {
            tokenResponse = await BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(
                server,
                _bitwardenClientConfiguration.email!,
                masterPasswordHash,
                twoFactorToken,
                _bitwardenClientConfiguration.device_identifier!,
                _bitwardenClientConfiguration.device_name!)
                .ConfigureAwait(false);
        }

        var encryptionKey = DecryptProtectedKey(masterKey, tokenResponse?.Key)
            ?? throw new BitwardenRequestException(BitwardenFailureKind.PasswordRejected);

        if (string.IsNullOrEmpty(tokenResponse?.refresh_token))
        {
            throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
        }

        AuthorizationStateHelper.ApplySuccessfulAuthorization(
            _bitwardenClientConfiguration,
            AuthorizationMethodKinds.Password,
            encryptionKey,
            preLogin,
            refreshToken: tokenResponse.refresh_token);

        OnAuthorized(server);
        await SyncNowAsync().ConfigureAwait(false);
        return true;
    }

    private void OnAuthorized(ServerConnection server)
    {
        lock (_accountLock)
        {
            _bitwardenClientConfiguration.authorization_address = server.Address;
            ResetCachedSession();
        }

        PersistConfigurationState();
        OnSettingsChanged();
    }

    /// <summary>
    /// Saves the account settings. A stored sign-in belongs to one account on one server, so it is dropped when one of
    /// them changes.
    /// </summary>
    /// <returns>True when it is another account now.</returns>
    public bool SaveAccount(string? address, string? email)
    {
        address = address?.Trim();
        email = email?.Trim();
        bool changed;
        lock (_accountLock)
        {
            _settingsFile?.CatchUp(isLastTime: true);

            // An older version may have saved a space at the end.
            var configuration = _bitwardenClientConfiguration;
            changed = !string.Equals(configuration.base_address?.Trim(), address, StringComparison.Ordinal)
                || !string.Equals(configuration.email?.Trim(), email, StringComparison.OrdinalIgnoreCase);
            if (changed)
            {
                AuthorizationStateHelper.InvalidateStoredAuthorization(configuration, "Account settings changed. Re-authorize this device to continue.");
                configuration.authorization_address = null;
                ResetCachedSession();
            }
            else if (configuration.authorization_address == configuration.base_address)
            {
                configuration.authorization_address = address;
            }

            configuration.base_address = address;
            configuration.email = email;
        }

        PersistConfigurationState();
        OnSettingsChanged();
        return changed;
    }

    /// <summary>The user said yes to this question, and to nothing else. A yes that comes too late does nothing.</summary>
    public void Accept(ServerQuestion question)
    {
        lock (_accountLock)
        {
            _settingsFile?.CatchUp();
            var configuration = _bitwardenClientConfiguration;
            switch (question)
            {
                case CertificateQuestion { Certificate: var certificate } when !configuration.RefusesOtherCertificates(certificate.Server):
                    configuration.trusted_certificate_server = certificate.Server;
                    configuration.trusted_certificate_sha256 = certificate.Sha256;
                    if (configuration.windows_trusted_server == certificate.Server)
                    {
                        configuration.windows_trusted_server = null;
                        configuration.asks_about_certificate_again = false;
                    }

                    break;
                case PlainHttpQuestion { Server: var server }:
                    configuration.confirmed_http_server = server;
                    break;
                case WeakerKeyQuestion weaker when configuration.last_known_kdf_iterations == weaker.KnownIterations:
                    configuration.last_known_kdf_iterations = weaker.AskedIterations;
                    break;
            }
        }

        _save(_bitwardenClientConfiguration);
        OnSettingsChanged();
    }

    /// <summary>From now on only certificates that Windows trusts.</summary>
    public void ForgetTrustedCertificate()
    {
        lock (_accountLock)
        {
            _settingsFile?.CatchUp(isLastTime: true);
            _bitwardenClientConfiguration.trusted_certificate_server = null;
            _bitwardenClientConfiguration.trusted_certificate_sha256 = null;
        }

        _save(_bitwardenClientConfiguration);
        OnSettingsChanged();
    }

    /// <summary>
    /// Signs out. This is also the way for somebody who put a certificate of their own on a server that Windows trusted
    /// before: with nothing stored, the next sign-in asks about it.
    /// </summary>
    /// <returns>What the user has to know when the old sign-in is still in a file, or null.</returns>
    public string? ClearStoredAuthorization(bool clearApiCredentials)
    {
        lock (_accountLock)
        {
            _settingsFile?.CatchUp(isLastTime: true);
            AuthorizationStateHelper.ClearStoredAuthorization(_bitwardenClientConfiguration, clearApiCredentials);
            if (_bitwardenClientConfiguration.windows_trusted_server is { } server)
            {
                _bitwardenClientConfiguration.asks_about_certificate_again = true;
                _windowsCheck.Forget(server);
            }

            ResetCachedSession();
        }

        try
        {
            PersistConfigurationState();
        }
        catch (IOException)
        {
            return $"The sign-in was not cleared, because Windows does not let {AppName.Visible} write its settings. It would be back after the next start. Try again in a moment.";
        }

        var isDeleted = _settingsFile?.DeleteUnreadableFiles() != false;
        if (_settingsFile?.HasOldVersion == true)
        {
            return $"The sign-in was not cleared from every file, because another program uses one of them. {AppName.Visible} does not use it any more and clears it at the next start. Or try again in a moment.";
        }

        return isDeleted
            ? null
            : "An unreadable file that can hold an old sign-in could not be deleted, because another program uses it. Try again in a moment.";
    }

    /// <summary>Whether a file is left that can hold an old sign-in.</summary>
    public bool HasOldSettings => HasUnreadableFiles || _settingsFile is { HasOldVersion: true };

    /// <summary>Whether signing out deletes files that nobody could read.</summary>
    public bool HasUnreadableFiles => _settingsFile is { HasUnreadableFiles: true };

    public byte[]? GetEncryptionKey()
    {
        if (_bitwardenClientConfiguration?.encryption_key is null) return null;

        var encryption_key = Convert.FromBase64String(_bitwardenClientConfiguration.encryption_key!);

        return encryption_key;
    }

    /// <summary>For asking the user again who they are. Null when a part is missing; then nobody can be asked.</summary>
    public MasterPasswordFacts? GetMasterPasswordFacts()
    {
        return _bitwardenClientConfiguration is { email: { } email, last_known_kdf: 0, last_known_kdf_iterations: { } iterations }
            && _session.SyncResponse?.Profile?.Key is { } protectedKey
            && GetEncryptionKey() is { } key
                ? new MasterPasswordFacts(email, iterations, protectedKey, key)
                : null;
    }

    public override void Dispose()
    {
        _state.StateChanged -= OnConfigurationStateChanged;
        base.Dispose();
    }
}