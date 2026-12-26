using System;
using Bitwarden.AutoType.Desktop.Services;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>The version of AutoType, the way to a newer one, and where it comes from.</summary>
public sealed partial class AboutViewModel : PageViewModel
{
    public const string StartupSettings = "ms-settings:startupapps";

    private readonly UpdateService _updates;
    private readonly Action<string> _open;
    private readonly Action _restart;

    /// <param name="open">Opens an address in the browser or in the settings of Windows.</param>
    /// <param name="restart">Ends the program, so that the new version can start.</param>
    public AboutViewModel(AppState state, Action<AppAction> run, UpdateService updates, Action<string> open, Action restart)
        : base(state, run)
    {
        (_updates, _open, _restart) = (updates, open, restart);
        updates.StatusChanged += (_, _) => base.Refresh();
    }

    public static string Version { get; } = $"Version {UpdateService.CurrentVersion}";

    public static string SourceText { get; } = UpdateService.GitHubRepoUrl["https://".Length..];

    public static string DailyText { get; } = $"{AppName.Visible} asks GitHub for the newest version and tells you. It installs nothing by itself.";

    private UpdateStatus Update => _updates.Status;

    public bool LooksDaily
    {
        get => _updates.LooksDaily;
        set
        {
            _updates.LooksDaily = value;
            OnPropertyChanged(nameof(LooksDaily));
        }
    }

    /// <summary>Another copy never looks, so there is nothing to switch.</summary>
    public bool IsInstalled => _updates.IsInstalled;

    public string Headline => !_updates.IsInstalled ? "This copy does not look for new versions" : Update.State switch
    {
        UpdateState.Looking => "Looking for a new version",
        UpdateState.UpToDate => "You have the newest version",
        UpdateState.Available => $"Version {Update.Version} is there",
        UpdateState.Loading => $"Loading version {Update.Version}",
        UpdateState.Loaded => $"Version {Update.Version} is ready",
        UpdateState.LookFailed => "It is not known whether there is a new version",
        UpdateState.LoadFailed => $"Version {Update.Version} could not be loaded",
        UpdateState.InstallFailed => $"Version {Update.Version} could not be installed",
        _ => "New versions",
    };

    public string Text => !_updates.IsInstalled ? "Only a copy that was set up with the installer can be updated." : Update.State switch
    {
        UpdateState.Available => $"To install it, {AppName.Visible} closes for a moment and starts again.",
        UpdateState.Loaded => "Restart now, or it installs at the next start.",
        UpdateState.LookFailed => $"GitHub did not answer. {LastLook}",
        UpdateState.LoadFailed => "GitHub did not answer. Your version keeps working.",
        UpdateState.InstallFailed => "Your version keeps working. Exit it and start it again to try once more.",
        UpdateState.Loading => "",
        _ => LastLook,
    };

    public bool IsFailure => Update.State is UpdateState.LoadFailed or UpdateState.InstallFailed;

    public bool IsLoading => Update.State == UpdateState.Loading;

    public int Percent => Update.Percent;

    public string PercentText => $"{Update.Percent} %";

    public bool CanLook => _updates.IsInstalled && Update.State is UpdateState.Unknown or UpdateState.UpToDate or UpdateState.LookFailed;

    /// <summary>A newer version is there, and its notes can be read.</summary>
    public bool HasNews => Update.State is UpdateState.Available or UpdateState.Loaded;

    /// <summary>The green button, or null.</summary>
    public string? MainButton => Update.State switch
    {
        UpdateState.Available => "Install",
        UpdateState.Loaded => "Restart now",
        UpdateState.LoadFailed => "Try again",
        _ => null,
    };

    private string LastLook => _updates.LastLook is { } last ? $"Last looked {TimeText.SayWithOn(last, State.Now)}." : "Nobody has looked yet.";

    [RelayCommand]
    private void Look() => _ = _updates.LookAsync();

    /// <summary>Loads first. The restart is a click of its own, because somebody may be typing by then.</summary>
    [RelayCommand]
    private void Install()
    {
        if (Update.State != UpdateState.Loaded)
        {
            _ = _updates.LoadAsync();
        }
        else if (_updates.TryInstall())
        {
            _restart();
        }
    }

    [RelayCommand]
    private void ShowNews() => _open($"{UpdateService.GitHubRepoUrl}/releases/tag/v{Update.Version}");

    [RelayCommand]
    private void OpenStartup() => _open(StartupSettings);

    [RelayCommand]
    private void OpenSource() => _open(UpdateService.GitHubRepoUrl);
}
