using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TargetTypes
{
    Title,
    Process,
    Class
}

public class AutoTypeCustomField
{
    [JsonIgnore]
    public string? Name { get; set; }

    [JsonIgnore]
    public string? UserName { get; set; }

    public string? Target { get; set; }
    public TargetTypes? Type { get; set; }
    public string? Title { get; set; }
    public string? Process { get; set; }
    public string? Class { get; set; }
    public string? ExcludeTitle { get; set; }
    public string? ExcludeProcess { get; set; }
    public string? ExcludeClass { get; set; }
    public string? Sequence { get; set; }
}

/// <summary>
/// Holds compiled target matchers for a rule.
/// </summary>
public record CompiledTargetMatcher(
    Regex? Title,
    Regex? Process,
    Regex? Class,
    Regex? ExcludeTitle,
    Regex? ExcludeProcess,
    Regex? ExcludeClass,
    Regex? LegacyTarget,
    TargetTypes? LegacyType);

/// <summary>
/// Holds an AutoTypeCustomField with its pre-compiled matchers for efficient matching.
/// </summary>
public record CachedAutoTypeEntry(AutoTypeCustomField Field, CompiledTargetMatcher Matcher, Cipher Cipher);

[INotifyPropertyChanged]
public partial class AutoTypeViewModel : IDisposable, IHotkeyOptions
{
    private readonly ILogger<AutoTypeViewModel> _logger;
    private readonly HotkeyService _hotkeyService;
    private readonly BitwardenService _bitwardenService;
    private readonly AutoTypeSettings _autoTypeSettings;
    private readonly Action<AutoTypeSettings> _save;
    private readonly StateController<AutoTypeConfigurationStates> _state;
    private readonly HotkeyRunner _runner;
    private HotkeyVault? _vault;

    /// <summary>What the last sync brought, or null.</summary>
    public HotkeyVault? Vault => _vault;

    /// <summary>Comes on any thread.</summary>
    public event EventHandler? VaultChanged;

    /// <summary>What came out of a press of the hotkey. A press that starts nothing on purpose is not told.</summary>
    public event EventHandler<HotkeyResult>? HotkeyHandled
    {
        add => _runner.Handled += value;
        remove => _runner.Handled -= value;
    }

    /// <summary>Which login was picked in which program.</summary>
    public PlaceMemory Places { get; }

    #region Bound

    [ObservableProperty]
    private bool _isPinned;

    [RelayCommand]
    public void TogglePin()
    {
        IsPinned = !IsPinned;
    }

    /// <summary>The state of the connection and the reason, for the view.</summary>
    [ObservableProperty]
    private SyncStatus _syncStatus;

    [ObservableProperty]
    private ObservableCollection<CipherDisplay>? _filteredCiphers;

    [ObservableProperty]
    private string? _filterSearchText;

    void OnFilterSearchTextChanged()
    {
        OnFilterSearchTextChanged(FilterSearchText);
    }

    partial void OnFilterSearchTextChanged(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            if (Ciphers is null)
            {
                FilteredCiphers = null;
                return;
            }

            FilteredCiphers = new ObservableCollection<CipherDisplay>(Ciphers);
        }
        else
        {
            if (Ciphers is null)
            {
                FilteredCiphers = null;
                return;
            }

            FilteredCiphers = new ObservableCollection<CipherDisplay>(
                Ciphers.Where(c => c?.Name is not null && c.Name.Contains(value, StringComparison.OrdinalIgnoreCase)));
        }

        OnPropertyChanged(nameof(FilteredCiphers));
    }

    [ObservableProperty]
    private ObservableCollection<CipherDisplay>? _ciphers;

    /// <summary>What of the vault could not be used, or null.</summary>
    [ObservableProperty]
    private string? _vaultNotice;

    [ObservableProperty]
    private bool _isAutoTypeEnabled = false;

    partial void OnIsAutoTypeEnabledChanged(bool value)
    {
        if (value)
        {
            _hotkeyService.Enable();
        }
        else
        {
            _hotkeyService.Disable();
        }
        _autoTypeSettings.AutoTypeOnOff = IsAutoTypeEnabled;
        _save(_autoTypeSettings);
    }

    [RelayCommand]
    public async Task Refresh()
    {
        try
        {
            await _bitwardenService.SyncNowAsync();
        }
        catch (Exception e)
        {
            _logger.Log(LogLevel.Error, $"{nameof(AutoTypeViewModel)}.{nameof(Refresh)}() Exception:'{e.GetType().Name}'");
        }
    }

    #endregion Bound

    public AutoTypeViewModel(ILogger<AutoTypeViewModel> logger,
        HotkeyService hotkeyService,
        BitwardenService bitwardenService,
        AutoTypeSettings autoTypeSettings,
        Action<AutoTypeSettings> save,
        StateController<AutoTypeConfigurationStates> state,
        AutoTyper autoTyper,
        IWindowInspector? windows = null,
        IPicker? picker = null,
        PlaceMemory? places = null,
        TimeProvider? clock = null,
        IUserProof? proof = null)
    {
        Places = places ?? new PlaceMemory(clock);
        _runner = new HotkeyRunner(logger, autoTyper, windows ?? new WindowInspector(), picker ?? new ScreenPicker(),
            proof ?? new UserProof(new WindowsConsent(new WindowsConsentCalls(), TimeProvider.System, logger), new ProofScreen(), bitwardenService.GetMasterPasswordFacts, TimeProvider.System), Places, this, () => _vault, clock);
        _logger = logger;
        _hotkeyService = hotkeyService;
        _bitwardenService = bitwardenService;
        _autoTypeSettings = autoTypeSettings;
        _save = save;
        _state = state;
        _syncStatus = bitwardenService.Status;
        _bitwardenService.StatusChanged += OnSyncStatusChanged;

        if (_autoTypeSettings.AutoTypeOnOff is null)
        {
            IsAutoTypeEnabled = true;
        }
        else
        {
            IsAutoTypeEnabled = _autoTypeSettings.AutoTypeOnOff.Value;
        }

        Task.Run(() => InitializeRegexListAsync()); // Run the method asynchronously
        _hotkeyService.RegisterOnHotKeyAction(OnHotKeyHandler);
        _state.StateChanged += OnConfigurationStateChanged;
    }

    private void OnSyncStatusChanged(object? sender, SyncStatus status)
    {
        SyncStatus = status;
    }

    #region Database Management

    private void OnConfigurationStateChanged(object? sender, StateChangedEventArgs<AutoTypeConfigurationStates> e)
    {
        if (e.NewState == AutoTypeConfigurationStates.NotConfigured)
        {
            ClearCachedVaultData();
        }
    }

    private void ClearCachedVaultData()
    {
        _vault = null;
        _runner.ForgetLastRun();
        Ciphers = null;
        FilteredCiphers = null;
        VaultNotice = null;
        OnPropertyChanged(nameof(Ciphers));
        OnPropertyChanged(nameof(FilteredCiphers));
        VaultChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task InitializeRegexListAsync()
    {
        if (_state.GetState() == AutoTypeConfigurationStates.Configured)
        {
            try
            {
                OnDatabaseUpdated(await _bitwardenService.GetDatabase());
            }
            catch (Exception e)
            {
                _logger.Log(LogLevel.Error, $"{nameof(AutoTypeViewModel)}.{nameof(InitializeRegexListAsync)}() Exception:'{e.GetType().Name}'");
            }
        }
        else
        {
            _logger.Log(LogLevel.Warning, $"{nameof(AutoTypeViewModel)}.{nameof(InitializeRegexListAsync)}() Not configured.");
        }

        _bitwardenService.RegisterOnDatabaseUpdated(OnDatabaseUpdated);
    }

    private void OnDatabaseUpdated(SyncResponse syncResponse)
    {
        var accountKey = _bitwardenService.GetEncryptionKey()
            ?? throw new InvalidOperationException("Unable to get decryption key from configuration");

        var vault = VaultRules.Read(syncResponse, accountKey, _logger);
        Ciphers = vault.Logins.Count > 0 ? new ObservableCollection<CipherDisplay>(vault.Logins) : null;
        var index = LoginIndex.Create(syncResponse.Ciphers ?? [], cipher =>
        {
            var key = VaultRules.GetKey(cipher, accountKey);
            return text => BitwardenCrypto.DecryptEntry(text, key);
        });
        _vault = new HotkeyVault(vault.Rules, index, accountKey) { BrokenRules = vault.Broken };
        VaultNotice = vault.Notice;
        OnFilterSearchTextChanged(FilterSearchText);
        VaultChanged?.Invoke(this, EventArgs.Empty);
    }

    #endregion Database Management

    #region OnHotKey pressed

    private async void OnHotKeyHandler(WindowsHotKey windowsHotKey) => await _runner.PressAsync();

    bool IHotkeyOptions.IsOn => IsAutoTypeEnabled;

    SearchCover IHotkeyOptions.Cover => _autoTypeSettings.SearchCover ?? SearchCover.AllLogins;

    #endregion OnHotKey pressed

    #region IDisposable

    public void Dispose()
    {
        _state.StateChanged -= OnConfigurationStateChanged;
        _bitwardenService.StatusChanged -= OnSyncStatusChanged;
    }

    #endregion IDisposable
}