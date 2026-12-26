using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Bitwarden.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop;

[INotifyPropertyChanged]
public partial class SettingsControlViewModel
{
    private readonly ILogger<SettingsControlViewModel>? _logger;

    [ObservableProperty]
    private BitwardenClientConfiguration? _bitwardenClientConfiguration;

    /// <summary>The address as it stands in the text box. Nothing uses it before it is saved.</summary>
    [ObservableProperty]
    private string? _baseAddress;

    /// <summary>The email as it stands in the text box. Nothing uses it before it is saved.</summary>
    [ObservableProperty]
    private string? _email;

    /// <summary>What the user has to decide about the server. Null when there is nothing.</summary>
    [ObservableProperty]
    private ServerQuestionInfo? _question;

    [ObservableProperty]
    private bool _isQuestionVisible;

    /// <summary>The certificate that the user accepted for this server. Null when there is none.</summary>
    [ObservableProperty]
    private string? _trustedCertificateText;

    [ObservableProperty]
    private bool _isTrustedCertificateVisible;

    private readonly object _questionLock = new();
    private ServerQuestion? _openQuestion;
    private ServerQuestion? _signInQuestion;
    private ServerQuestion? _declinedQuestion;

    [ObservableProperty]
    private string? _totp;

    [ObservableProperty]
    private string? _masterPassword;

    [ObservableProperty]
    private string? _authorizationClientId;

    [ObservableProperty]
    private string? _authorizationClientSecret;

    [ObservableProperty]
    private AuthorizationInputMode _authorizationInputMode;

    [ObservableProperty]
    private bool _isAuthorizationInputVisible;

    [ObservableProperty]
    private bool _isApiKeyInputVisible;

    [ObservableProperty]
    private bool _isPasswordInputVisible;

    [ObservableProperty]
    private bool _canStartAuthorization;

    [ObservableProperty]
    private bool _canClearStoredAuthorization;

    [ObservableProperty]
    private string _authorizationStatusText = "Status: Not authorized";

    [ObservableProperty]
    private string _authorizationMethodText = "Authorization path: Not set";

    [ObservableProperty]
    private string _authorizationDetailText = "Save your account settings before authorizing this device.";

    /// <summary>The state of the connection and the reason, for the view.</summary>
    [ObservableProperty]
    private SyncStatus _syncStatus = new(SyncState.NotConfigured);

    private string? _authorizationFailure;

    private readonly Action<BitwardenClientConfiguration>? _save;
    private readonly BitwardenService? _bitwardenService;
    private readonly StateController<AutoTypeConfigurationStates> _state;

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsControlViewModel"/> class.
    ///
    /// This is only for WPF
    ///
    /// </summary>
    public SettingsControlViewModel()
    {
        _logger = null;
        _bitwardenClientConfiguration = default;
        _save = default;
        _bitwardenService = default;
        _state = new StateController<AutoTypeConfigurationStates>();
        AuthorizationInputMode = AuthorizationInputMode.None;
    }

    public SettingsControlViewModel(ILogger<SettingsControlViewModel> logger,
        BitwardenClientConfiguration bitwardenClientConfiguration,
        Action<BitwardenClientConfiguration> save,
        BitwardenService bitwardenService,
        StateController<AutoTypeConfigurationStates> state)
    {
        _logger = logger;
        _bitwardenClientConfiguration = bitwardenClientConfiguration;
        _save = save;
        _bitwardenService = bitwardenService;
        _state = state;
        _syncStatus = bitwardenService.Status;
        _bitwardenService.StatusChanged += (_, status) => SyncStatus = status;
        _baseAddress = bitwardenClientConfiguration.base_address;
        _email = bitwardenClientConfiguration.email;
        RefreshAuthorizationState();
    }

    partial void OnBaseAddressChanged(string? value) => RefreshAuthorizationState();

    partial void OnEmailChanged(string? value) => RefreshAuthorizationState();

    partial void OnSyncStatusChanged(SyncStatus value)
    {
        RefreshAuthorizationState();
    }

    partial void OnAuthorizationInputModeChanged(AuthorizationInputMode value)
    {
        IsApiKeyInputVisible = value == AuthorizationInputMode.ApiKey;
        IsPasswordInputVisible = value == AuthorizationInputMode.Password;
        IsAuthorizationInputVisible = value != AuthorizationInputMode.None;
    }

    private bool HasUnsavedAccount => BitwardenClientConfiguration is not null
        && (BaseAddress != BitwardenClientConfiguration.base_address || Email != BitwardenClientConfiguration.email);

    private void RefreshAuthorizationState()
    {
        var snapshot = AuthorizationStateHelper.GetSnapshot(BitwardenClientConfiguration, SyncStatus);
        AuthorizationStatusText = snapshot.StatusText;
        AuthorizationMethodText = snapshot.MethodText;
        AuthorizationDetailText = _authorizationFailure ?? snapshot.DetailText;
        CanStartAuthorization = BitwardenClientConfiguration?.HasSavedSettings() == true && !HasUnsavedAccount;
        CanClearStoredAuthorization = BitwardenClientConfiguration is not null
            && (!BitwardenClientConfiguration.encryption_key.IsNullOrEmpty()
                || BitwardenClientConfiguration.HasStoredAuthorizationMaterial()
                || BitwardenClientConfiguration.RefusesOtherCertificates(BitwardenClientConfiguration.windows_trusted_server)
                || !string.IsNullOrWhiteSpace(BitwardenClientConfiguration.authorization_method)
                || BitwardenClientConfiguration.authorization_invalidated
                || _bitwardenService?.HasUnreadableSettings == true);

        var server = BitwardenClientConfiguration?.GetServerConnection();
        ShowQuestion(_signInQuestion ?? SyncStatus.Question ?? server?.GetPlainHttpQuestion());
        TrustedCertificateText = server?.TrustedCertificate is { } trusted ? ServerQuestionText.DescribeTrusted(trusted) : null;
        IsTrustedCertificateVisible = TrustedCertificateText is not null;
    }

    /// <summary>
    /// A question that is shown stays until it is answered, whatever a later attempt meets, so that the answer is about
    /// what the user has read. Only a connection that works makes it pointless.
    /// </summary>
    private void ShowQuestion(ServerQuestion? question)
    {
        lock (_questionLock)
        {
            // Since then Windows trusted the server.
            var isTooLate = _openQuestion is CertificateQuestion { Certificate.Server: var server }
                && BitwardenClientConfiguration?.RefusesOtherCertificates(server) == true;
            if (_openQuestion is not null && !isTooLate && (SyncStatus.State != SyncState.Connected || _signInQuestion is not null))
            {
                return;
            }

            if (isTooLate)
            {
                _signInQuestion = null;
                question = SyncStatus.Question;
            }

            _openQuestion = question == _declinedQuestion ? null : question;
            Question = _openQuestion is null ? null : ServerQuestionText.Describe(_openQuestion, DateTimeOffset.Now);
            IsQuestionVisible = Question is not null;
        }
    }

    /// <summary>Takes the question away, because it was answered or the account changed.</summary>
    private ServerQuestion? TakeQuestion()
    {
        lock (_questionLock)
        {
            var question = _openQuestion;
            _openQuestion = null;
            _signInQuestion = null;
            return question;
        }
    }

    [RelayCommand]
    public void AcceptQuestion()
    {
        if (_bitwardenService is null || TakeQuestion() is not { } question)
        {
            return;
        }

        _declinedQuestion = null;
        _authorizationFailure = AuthorizationInputMode == AuthorizationInputMode.None
            ? null
            : "Your answer is saved. Confirm the authorization again to continue.";
        _bitwardenService.Accept(question);
        SyncStatus = _bitwardenService.Status;
        RefreshAuthorizationState();
    }

    /// <summary>Hides the question. It comes back with the next save, sign-in or start, and nothing is sent until then.</summary>
    [RelayCommand]
    public void DeclineQuestion()
    {
        _declinedQuestion = TakeQuestion();
        ClearEphemeralAuthorizationInputs();
        RefreshAuthorizationState();
    }

    [RelayCommand]
    public void ForgetTrustedCertificate()
    {
        _bitwardenService?.ForgetTrustedCertificate();
        RefreshAuthorizationState();
    }

    private void ClearEphemeralAuthorizationInputs()
    {
        MasterPassword = null;
        Totp = null;
        AuthorizationClientId = null;
        AuthorizationClientSecret = null;
    }

    private void UpdateConfiguredState()
    {
        _state.SetState(BitwardenClientConfiguration is not null && BitwardenClientConfiguration.Validate()
            ? AutoTypeConfigurationStates.Configured
            : AutoTypeConfigurationStates.NotConfigured);
    }

    [RelayCommand]
    public void OpenStartupAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "ms-settings:startupapps",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Unable to open Windows Startup Apps settings.");
        }
    }

    [RelayCommand]
    public void SaveSettings()
    {
        if (BitwardenClientConfiguration == null)
        {
            return;
        }

        _authorizationFailure = null;
        TakeQuestion();
        _declinedQuestion = null;
        BaseAddress = BaseAddress?.Trim();
        Email = Email?.Trim();
        if (_bitwardenService?.SaveAccount(BaseAddress, Email) == true)
        {
            // What stands in the fields was meant for the account before.
            AuthorizationInputMode = AuthorizationInputMode.None;
            ClearEphemeralAuthorizationInputs();
        }

        RefreshAuthorizationState();
    }

    [RelayCommand]
    public void BeginApiKeyAuthorization()
    {
        AuthorizationClientId = BitwardenClientConfiguration?.client_id;
        AuthorizationClientSecret = BitwardenClientConfiguration?.client_secret;
        AuthorizationInputMode = AuthorizationInputMode.ApiKey;
    }

    [RelayCommand]
    public void BeginPasswordAuthorization()
    {
        AuthorizationInputMode = AuthorizationInputMode.Password;
    }

    [RelayCommand]
    public void CancelAuthorizationInput()
    {
        AuthorizationInputMode = AuthorizationInputMode.None;
        _authorizationFailure = null;
        if (SyncStatus.Question is null)
        {
            // Without this sign-in there is nothing to decide. Otherwise the saved one still waits for the answer.
            TakeQuestion();
        }

        ClearEphemeralAuthorizationInputs();
        RefreshAuthorizationState();
    }

    [RelayCommand]
    public async Task CompleteAuthorization()
    {
        if (BitwardenClientConfiguration == null || _bitwardenService == null)
        {
            return;
        }

        if (HasUnsavedAccount)
        {
            _authorizationFailure = "Save your account settings before authorizing this device.";
            RefreshAuthorizationState();
            return;
        }

        var success = false;
        _authorizationFailure = null;
        _signInQuestion = null;
        _declinedQuestion = null;
        try
        {
            success = AuthorizationInputMode switch
            {
                AuthorizationInputMode.ApiKey => await _bitwardenService.AuthorizeWithApiKeyAsync(
                    MasterPassword ?? string.Empty,
                    AuthorizationClientId ?? string.Empty,
                    AuthorizationClientSecret ?? string.Empty),
                AuthorizationInputMode.Password => await _bitwardenService.AuthorizeWithPasswordAsync(MasterPassword ?? string.Empty, Totp),
                _ => false,
            };

            if (!success)
            {
                _authorizationFailure = "Fill in all the fields to authorize this device.";
            }
        }
        catch (Exception e)
        {
            var failure = e as BitwardenRequestException;
            _authorizationFailure = SyncFailureText.GetAdvice(failure?.Kind) is { } advice
                ? $"{SyncFailureText.Describe(e)}\n\n{advice}"
                : SyncFailureText.Describe(e);
            _signInQuestion = failure?.Question;
        }

        if (_signInQuestion is null)
        {
            // With an open question nothing was sent, and the user will want to go on after the answer.
            ClearEphemeralAuthorizationInputs();
        }

        RefreshAuthorizationState();

        if (success)
        {
            AuthorizationInputMode = AuthorizationInputMode.None;
            return;
        }

        _logger?.LogWarning("Authorization attempt failed for the current settings workflow.");
    }

    [RelayCommand]
    public void ClearStoredAuthorization()
    {
        if (BitwardenClientConfiguration == null)
        {
            return;
        }

        var isAllGone = true;
        if (_bitwardenService != null)
        {
            isAllGone = _bitwardenService.ClearStoredAuthorization(clearApiCredentials: true);
        }
        else
        {
            AuthorizationStateHelper.ClearStoredAuthorization(BitwardenClientConfiguration, clearApiCredentials: true);
            UpdateConfiguredState();
            _save?.Invoke(BitwardenClientConfiguration);
        }

        AuthorizationInputMode = AuthorizationInputMode.None;
        _authorizationFailure = isAllGone
            ? null
            : "An unreadable file that can hold an old sign-in could not be deleted. Choose Clear Stored Authorization again in a moment.";
        TakeQuestion();
        ClearEphemeralAuthorizationInputs();
        RefreshAuthorizationState();
    }
}