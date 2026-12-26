using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Text;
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
    private readonly List<Action<SyncResponse>> _syncResponseActions;
    private readonly SemaphoreSlim _syncLock = new SemaphoreSlim(1, 1);
    private TokenResponse? _accessToken;
    private SyncResponse? _syncResponse;
    private DateTimeOffset? _revisionDate;

    private readonly TimeProvider _timeProvider;
    private readonly object _scheduleLock = new();
    private TaskCompletionSource _scheduleChanged = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private DateTimeOffset? _nextAttempt;
    private int _settingsVersion;
    private volatile SyncStatus _status;

    public BitwardenService(ILogger<BitwardenService> logger,
        BitwardenClientConfiguration bitwardenClientConfiguration,
        Action<BitwardenClientConfiguration> save,
        StateController<AutoTypeConfigurationStates> state,
        TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _nextAttempt = _timeProvider.GetUtcNow();
        _status = CreateInitialStatus(state);
        _logger = logger;
        _bitwardenClientConfiguration = bitwardenClientConfiguration;
        _save = save;
        _state = state;
        _syncResponseActions = new List<Action<SyncResponse>>();
        _state.StateChanged += OnConfigurationStateChanged;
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
                DateTimeOffset? nextAttempt;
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

                var wait = nextAttempt.Value - _timeProvider.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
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
        Schedule(_timeProvider.GetUtcNow());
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
            Publish(new SyncStatus(SyncState.Connected, LastSuccess: now));
            Schedule(now + SyncRetryPolicy.SyncInterval);
            return;
        }

        var failure = exception as BitwardenRequestException;
        var isLasting = failure?.IsLasting == true;
        var failures = _status.ConsecutiveFailures + 1;
        DateTimeOffset? nextAttempt = isLasting ? null : now + SyncRetryPolicy.GetDelay(failures, failure?.RetryAfter);

        // The type and the kind only: other messages can contain the server address.
        _logger.LogWarning("Sync failed: {Reason} (HTTP {StatusCode}). Attempt {Attempt}, next attempt: {NextAttempt}",
            failure?.Kind.ToString() ?? exception.GetType().Name,
            (int?)failure?.StatusCode,
            failures,
            nextAttempt?.ToString("u") ?? "after a change by the user");

        Publish(new SyncStatus(
            isLasting ? SyncState.Stopped : SyncState.Retrying,
            failure?.Kind,
            SyncFailureText.Describe(exception),
            nextAttempt,
            _status.LastSuccess,
            failures));
        Schedule(nextAttempt);
    }

    private void Schedule(DateTimeOffset? nextAttempt)
    {
        TaskCompletionSource changed;
        lock (_scheduleLock)
        {
            _nextAttempt = nextAttempt;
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

    private async Task RefreshAccessTokenIfNeededAsync()
    {
        // Clear malformed or expired access tokens so the next request forces a refresh.
        if (AccessTokenUtilities.ShouldRefresh(_accessToken, _timeProvider.GetUtcNow()))
        {
            if (_accessToken is not null)
            {
                _logger.LogDebug("Access token missing, expired, or malformed. Requesting a fresh token.");
            }

            _accessToken = null;
        }

        // if access token is null, get a new one
        if (_accessToken == null)
        {
            // A device that was authorized with a password has a refresh token, otherwise it has an API key.
            var accessToken = !string.IsNullOrEmpty(_bitwardenClientConfiguration.refresh_token)
                ? await BitwardenProtocol.PostAccessTokenFromRefreshToken(
                    _bitwardenClientConfiguration.base_address!,
                    _bitwardenClientConfiguration.refresh_token,
                    _bitwardenClientConfiguration.device_name!,
                    _bitwardenClientConfiguration.device_identifier!,
                    _bitwardenClientConfiguration.AllowInvalidCertificates)
                    .ConfigureAwait(false)
                : await BitwardenProtocol.PostAccessTokenFromAPIKey(
                    _bitwardenClientConfiguration.base_address!,
                    _bitwardenClientConfiguration.client_id!,
                    _bitwardenClientConfiguration.client_secret!,
                    _bitwardenClientConfiguration.device_name!,
                    _bitwardenClientConfiguration.device_identifier!,
                    _bitwardenClientConfiguration.AllowInvalidCertificates)
                    .ConfigureAwait(false);

            if (string.IsNullOrEmpty(accessToken?.access_token))
            {
                throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
            }
            _accessToken = accessToken;
        }
    }

    private async Task<PreLoginResponse?> GetCurrentPreLoginAsync()
    {
        if (!_bitwardenClientConfiguration.HasSavedSettings())
        {
            return null;
        }

        return await BitwardenProtocol.PostPreLogin(
            _bitwardenClientConfiguration.base_address!,
            _bitwardenClientConfiguration.email!,
            _bitwardenClientConfiguration.AllowInvalidCertificates)
            .ConfigureAwait(false);
    }

    private void EnsureDeviceIdentity()
    {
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
        _accessToken = null;
        _syncResponse = null;
        _revisionDate = null;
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

    private async Task ValidateAuthorizationStateAsync()
    {
        if (!_bitwardenClientConfiguration.HasUsableAuthorization())
        {
            return;
        }

        PreLoginResponse? preLogin;
        try
        {
            preLogin = await GetCurrentPreLoginAsync().ConfigureAwait(false);
        }
        catch (BitwardenRequestException e) when (e.StatusCode is not null)
        {
            // This check is an extra. When the server answers it with an error, the sign-in itself decides.
            return;
        }

        if (preLogin is null || preLogin.KdfIterations <= 0)
        {
            return;
        }

        if (!_bitwardenClientConfiguration.HasStoredKdfMetadata())
        {
            AuthorizationStateHelper.ApplyKdfMetadata(_bitwardenClientConfiguration, preLogin);
            PersistConfigurationState();
            return;
        }

        if (AuthorizationStateHelper.MatchesKdfMetadata(_bitwardenClientConfiguration, preLogin))
        {
            return;
        }

        AuthorizationStateHelper.InvalidateStoredAuthorization(
            _bitwardenClientConfiguration,
            "Bitwarden account security settings changed on the server. Re-authorize this device to continue.");
        ResetCachedSession();
        PersistConfigurationState();

        throw new InvalidOperationException("Stored authorization was invalidated after the server KDF settings changed.");
    }

    private async Task RefreshLocalDatabaseAsync()
    {
        if (_state.GetState() == AutoTypeConfigurationStates.NotConfigured)
        {
            throw new InvalidOperationException("Not configured to refresh local database.");
        }

        await ValidateAuthorizationStateAsync().ConfigureAwait(false);
        await RefreshAccessTokenIfNeededAsync();

        string? revisonDate;
        try
        {
            revisonDate = await GetRevisionDateAsync().ConfigureAwait(false);
        }
        catch (BitwardenRequestException e) when (e.Kind == BitwardenFailureKind.AccessTokenRejected)
        {
            // The server may withdraw an access token before it expires. Only a refused new one is final.
            _accessToken = null;
            await RefreshAccessTokenIfNeededAsync().ConfigureAwait(false);
            revisonDate = await GetRevisionDateAsync().ConfigureAwait(false);
        }

        if (revisonDate == null)
        {
            throw new BitwardenRequestException(BitwardenFailureKind.UnexpectedResponse);
        }
        // If I decide to sync the revsion date, I need to do it here

        //if (revisonDate != null)
        //{
        //    _bitwardenClientConfiguration.revision_date = revisonDate;
        //    _save(_bitwardenClientConfiguration);
        //}

        var revDate = Converters.ConvertEpochStringToDateTimeOffset(revisonDate);

        if (_revisionDate is null || revDate > _revisionDate)
        {
            _revisionDate = revDate;
            // since we dont have a revion date or the rev date is stale
            // lets clear out the data so we get a new fresh copy
            _syncResponse = null;
        }

        if (_syncResponse is null)
        {
            SyncResponse? syncResponse = await BitwardenProtocol.GetSync(
                _bitwardenClientConfiguration!.base_address!,
                _accessToken!.access_token,
                _bitwardenClientConfiguration.AllowInvalidCertificates)
                .ConfigureAwait(false);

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

            _syncResponse = syncResponse;

            if (_syncResponseActions is not null)
            {
                foreach (var action in _syncResponseActions)
                {
                    action?.Invoke(_syncResponse);
                }
            }
        }
    }

    private Task<string?> GetRevisionDateAsync()
    {
        return BitwardenProtocol.GetRevisionDate(
            _bitwardenClientConfiguration.base_address!,
            _accessToken!.access_token,
            _bitwardenClientConfiguration.AllowInvalidCertificates);
    }

    public async Task<SyncResponse> GetDatabase()
    {
        await _syncLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_syncResponse is null)
            {
                // A lasting refusal stays one: a scheduled backup does not ask the server again.
                if (_status is { State: SyncState.Stopped, Reason: { } reason })
                {
                    throw new BitwardenRequestException(reason);
                }

                await SyncAndRecordAsync().ConfigureAwait(false);
            }

            return _syncResponse ?? throw new ArgumentNullException(nameof(_syncResponse));
        }
        finally
        {
            _syncLock.Release();
        }
    }

    public void RegisterOnDatabaseUpdated(Action<SyncResponse> onDatabaseUpdated)
    {
        _syncResponseActions.Add(onDatabaseUpdated);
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

        var preLogin = await GetCurrentPreLoginAsync().ConfigureAwait(false);
        EnsureSupportedKeyDerivation(preLogin);

        var masterKey = BitwardenCrypto.DeriveMasterKey(masterPassword, _bitwardenClientConfiguration.email!, preLogin.KdfIterations);

        var tokenResponse = await BitwardenProtocol.PostAccessTokenFromAPIKey(
            _bitwardenClientConfiguration.base_address!,
            clientId,
            clientSecret,
            _bitwardenClientConfiguration.device_name!,
            _bitwardenClientConfiguration.device_identifier!,
            _bitwardenClientConfiguration.AllowInvalidCertificates)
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

        ResetCachedSession();
        PersistConfigurationState();
        OnSettingsChanged();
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

        var preLogin = await GetCurrentPreLoginAsync().ConfigureAwait(false);
        EnsureSupportedKeyDerivation(preLogin);

        var masterKey = BitwardenCrypto.DeriveMasterKey(masterPassword, _bitwardenClientConfiguration.email!, preLogin.KdfIterations);
        var masterPasswordHash = BitwardenCrypto.DeriveMasterPasswordHashFromMasterKey(masterKey, Encoding.ASCII.GetBytes(masterPassword));

        TokenResponse? tokenResponse;
        if (string.IsNullOrWhiteSpace(twoFactorToken))
        {
            tokenResponse = await BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(
                _bitwardenClientConfiguration.base_address!,
                _bitwardenClientConfiguration.email!,
                masterPasswordHash,
                _bitwardenClientConfiguration.device_identifier!,
                _bitwardenClientConfiguration.device_name!,
                _bitwardenClientConfiguration.AllowInvalidCertificates)
                .ConfigureAwait(false);
        }
        else
        {
            tokenResponse = await BitwardenProtocol.PostAccessTokenFromMasterPasswordHash(
                _bitwardenClientConfiguration.base_address!,
                _bitwardenClientConfiguration.email!,
                masterPasswordHash,
                twoFactorToken,
                _bitwardenClientConfiguration.device_identifier!,
                _bitwardenClientConfiguration.device_name!,
                _bitwardenClientConfiguration.AllowInvalidCertificates)
                .ConfigureAwait(false);
        }

        var encryptionKey = DecryptProtectedKey(masterKey, tokenResponse?.Key)
            ?? throw new BitwardenRequestException(BitwardenFailureKind.PasswordRejected);

        AuthorizationStateHelper.ApplySuccessfulAuthorization(
            _bitwardenClientConfiguration,
            AuthorizationMethodKinds.Password,
            encryptionKey,
            preLogin,
            refreshToken: tokenResponse!.refresh_token);

        ResetCachedSession();
        PersistConfigurationState();
        OnSettingsChanged();
        await SyncNowAsync().ConfigureAwait(false);
        return true;
    }

    public void ClearStoredAuthorization(bool clearApiCredentials)
    {
        AuthorizationStateHelper.ClearStoredAuthorization(_bitwardenClientConfiguration, clearApiCredentials);
        ResetCachedSession();
        PersistConfigurationState();
    }

    public void InvalidateStoredAuthorization(string reason)
    {
        AuthorizationStateHelper.InvalidateStoredAuthorization(_bitwardenClientConfiguration, reason);
        ResetCachedSession();
        PersistConfigurationState();
    }

    public byte[]? GetEncryptionKey()
    {
        if (_bitwardenClientConfiguration?.encryption_key is null) return null;

        var encryption_key = Convert.FromBase64String(_bitwardenClientConfiguration.encryption_key!);

        return encryption_key;
    }

    public override void Dispose()
    {
        _state.StateChanged -= OnConfigurationStateChanged;
        base.Dispose();
    }
}