using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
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
public partial class AutoTypeViewModel : IDisposable
{
    private readonly ILogger<AutoTypeViewModel> _logger;
    private readonly HotkeyService _hotkeyService;
    private readonly AutoTyper _autoTyper;
    private readonly BitwardenService _bitwardenService;
    private readonly AutoTypeSettings _autoTypeSettings;
    private readonly Action<AutoTypeSettings> _save;
    private readonly StateController<AutoTypeConfigurationStates> _state;
    private List<CachedAutoTypeEntry>? _regexLookup;

    private readonly IWindowInspector _windows;
    private readonly IPicker _picker;

    /// <summary>What came out of a press of the hotkey. A press that starts nothing on purpose is not told.</summary>
    public event EventHandler<HotkeyResult>? HotkeyHandled;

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
        IPicker? picker = null)
    {
        _autoTyper = autoTyper;
        _windows = windows ?? new WindowInspector();
        _picker = picker ?? new ScreenPicker();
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
        _regexLookup = null;
        Ciphers = null;
        FilteredCiphers = null;
        OnPropertyChanged(nameof(Ciphers));
        OnPropertyChanged(nameof(FilteredCiphers));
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
        List<CachedAutoTypeEntry> expressions = new();

        var decryptionKey = _bitwardenService.GetEncryptionKey();

        if (decryptionKey is null)
        {
            throw new Exception("Unable to get decryption key from configuration");
        }

        var serializerOptions = new JsonSerializerOptions() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var ciphers = new List<CipherDisplay>();

        if (syncResponse.Ciphers != null && decryptionKey != null)
        {
            // Iterate through ciphers and check for custom fields with the specified title name
            foreach (Cipher cipher in syncResponse.Ciphers)
            {
                if (cipher is null)
                {
                    continue;
                }

                if (cipher.Fields != null && cipher.Fields.Any())
                {
                    foreach (Field1 field in cipher.Fields)
                    {
                        var name = BitwardenCrypto.DecryptEntry(field.Name!, decryptionKey!, true);

                        if (name is not null && name.Equals(Constants.BitwardenCustomFieldName, StringComparison.OrdinalIgnoreCase))
                        {
                            try
                            {
                                var value = BitwardenCrypto.DecryptEntry(field.Value!, decryptionKey!, true);

                                if (value is not null
                                    && JsonSerializer.Deserialize<AutoTypeCustomField>(value, serializerOptions)
                                    is AutoTypeCustomField autoTypeCustomField)
                                {
                                    string? cipherName = null;
                                    if (cipher.Name is string)
                                    {
                                        cipherName = BitwardenCrypto.DecryptEntry(cipher.Name, decryptionKey!, true);
                                    }

                                    string? userName = null;
                                    if (cipher.Login?.Username is not null)
                                    {
                                        userName = BitwardenCrypto.DecryptEntry(cipher.Login.Username, decryptionKey!, true);
                                    }

                                    autoTypeCustomField.Name = cipherName;
                                    autoTypeCustomField.UserName = userName;

                                    if (!AutoTypeRuleMatcher.TryCreateMatcher(autoTypeCustomField, out var matcher, out var error))
                                    {
                                        throw new InvalidOperationException(error ?? "Unable to build matcher.");
                                    }

                                    expressions.Add(new CachedAutoTypeEntry(autoTypeCustomField, matcher!, cipher));

                                    if (cipherName is not null)
                                    {
                                        var id = cipher.Id;

                                        if (!ciphers.Any(c => c.Id == id))
                                        {
                                            ciphers.Add(new CipherDisplay { Id = id, Name = cipherName, User = userName });
                                        }
                                    }
                                }
                                else
                                {
                                    throw new Exception("Unable to Deserialize field.Value");
                                }
                            }
                            catch (Exception ex)
                            {
                                _logger.LogWarning(ex,
                                    "Skipping invalid AutoType rule for cipher '{CipherId}'",
                                    cipher.Id ?? "unknown");
                            }
                        }
                    }
                }
            }
        }

        if (ciphers.Count > 0)
        {
            Ciphers = new ObservableCollection<CipherDisplay>(ciphers.OrderBy(c => c.Name));
        }
        else
        {
            Ciphers = null;
        }

        _regexLookup = expressions;

        OnFilterSearchTextChanged(FilterSearchText);
    }

    #endregion Database Management

    #region OnHotKey pressed

    private async void OnHotKeyHandler(WindowsHotKey windowsHotKey)
    {
        // One run at a time, and the list of logins belongs to it.
        using var run = _autoTyper.TryStartRun();
        if (run is null)
        {
            _picker.BringToFront();
            return;
        }

        var target = _autoTyper.Desktop.GetForeground();
        var title = _autoTyper.Desktop.GetTitle(target);
        HotkeyResult? result;
        try
        {
            result = await OnHotKeyAsync(target, title);
        }
        catch (Exception e)
        {
            _logger.LogError("Auto-type failed: {Reason}", e.GetType().Name);
            result = new HotkeyResult(HotkeyOutcome.Failed, target, title);
        }

        if (result is not null)
        {
            HotkeyHandled?.Invoke(this, result);
        }
    }

    /// <summary>Null when nothing had to happen.</summary>
    private async Task<HotkeyResult?> OnHotKeyAsync(TargetWindow target, string title)
    {
        if (!IsAutoTypeEnabled || target.ProcessId == Environment.ProcessId || _windows.Describe(target) is not { } facts)
        {
            return null;
        }

        if (_windows.GetElevationNeed(target) != ElevationNeed.No)
        {
            _logger.LogWarning("Auto-type needs administrator rights for the window in front.");
            return new HotkeyResult(HotkeyOutcome.NeedsAdministrator, target, title);
        }

        if (_regexLookup is not { } rules)
        {
            return new HotkeyResult(HotkeyOutcome.NoLogins, target, title);
        }

        var matches = rules.Where(r => AutoTypeRuleMatcher.IsMatch(r, title, facts.Program, facts.Class)).ToList();
        if (matches.Count == 0)
        {
            return new HotkeyResult(HotkeyOutcome.NoMatch, target, title);
        }

        if (matches.Count == 1)
        {
            return await TypeAsync(matches[0], matches[0].Field.Sequence!, target, title);
        }

        var known = matches.ConvertAll(match => new PickerRow(Describe(match), LoginOrigin.Rule, match.Field.Sequence ?? ""));
        var request = new PickerRequest(title, facts.Program, known, [], known)
        {
            SearchedWords = $"these {known.Count} logins",
            SearchedHeading = "Fit this window",
        };
        return await _picker.ChooseAsync(request, target) is { } choice
            ? await TypeAsync(matches[known.FindIndex(row => ReferenceEquals(row, choice.Row))], GetSequence(choice), target, title)
            : null;
    }

    private static LoginInfo Describe(CachedAutoTypeEntry entry)
    {
        return new LoginInfo(entry.Cipher.Id ?? "", entry.Field.Name ?? "", entry.Field.UserName ?? "")
        {
            AsksForMasterPassword = entry.Cipher.Reprompt == 1,
            HasPassword = entry.Cipher.Login?.Password is not null,
            HasCode = entry.Cipher.Login?.Totp is not null,
        };
    }

    /// <summary>A single piece never presses Enter.</summary>
    private static string GetSequence(PickerChoice choice) => choice.Piece.Kind switch
    {
        PieceKind.UserName => "{USERNAME}",
        PieceKind.Password => "{PASSWORD}",
        PieceKind.Code => "{TOTP}",
        PieceKind.All => choice.Row.Sequence,
        _ => throw new NotSupportedException(),
    };

    private async Task<HotkeyResult> TypeAsync(CachedAutoTypeEntry match, string typed, TargetWindow target, string title)
    {
        var decryptionKey = _bitwardenService.GetEncryptionKey();

        var config = new DefaultKeystrokeConfiguration
        {
            DelayBetweenKeystrokes = TimeSpan.FromMilliseconds(25),
            PressKeyTime = TimeSpan.FromMilliseconds(15)
        };

        BitwardenKeystrokeSequence sequence = new(typed, config, match.Cipher,
            s => BitwardenCrypto.DecryptEntry(s, decryptionKey!, true));

        var result = await _autoTyper.TypeAsync(target, title, sequence);
        if (result.End != TypingEnd.Typed)
        {
            _logger.LogWarning("Auto-type stopped: {Reason}", result.End);
        }

        return new HotkeyResult(result.End == TypingEnd.Typed ? HotkeyOutcome.Typed : HotkeyOutcome.Stopped, target, title) { Typing = result, Login = match.Field.Name };
    }

    #endregion OnHotKey pressed

    #region IDisposable

    public void Dispose()
    {
        _state.StateChanged -= OnConfigurationStateChanged;
        _bitwardenService.StatusChanged -= OnSyncStatusChanged;
    }

    #endregion IDisposable
}