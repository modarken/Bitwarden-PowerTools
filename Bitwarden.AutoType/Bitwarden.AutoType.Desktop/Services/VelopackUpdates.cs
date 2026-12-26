using System;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Velopack;
using Velopack.Sources;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Where new versions come from. Tests put a stand-in there.</summary>
public interface IUpdateSource
{
    /// <summary>False when the program was not set up by its installer. Then nothing can be updated.</summary>
    bool IsInstalled { get; }

    /// <summary>The number of a newer version, or null.</summary>
    Task<string?> FindAsync();

    /// <summary>Loads what <see cref="FindAsync"/> found. From then on the next start uses it.</summary>
    /// <param name="progress">Gets the percent.</param>
    Task LoadAsync(Action<int> progress);

    /// <summary>Installs what was loaded as soon as this program has ended, and starts it again.</summary>
    void InstallAfterExit();
}

/// <summary>The releases on GitHub.</summary>
public sealed class VelopackUpdates : IUpdateSource
{
    private readonly UpdateManager _manager = new(new GithubSource(UpdateService.GitHubRepoUrl, accessToken: null, prerelease: false));
    private UpdateInfo? _found;

    public bool IsInstalled => _manager.IsInstalled && !TestCopy.IsActive;

    public async Task<string?> FindAsync()
    {
        _found = await _manager.CheckForUpdatesAsync();
        return _found?.TargetFullRelease.Version.ToString();
    }

    public Task LoadAsync(Action<int> progress) => _manager.DownloadUpdatesAsync(_found ?? throw new InvalidOperationException(), progress);

    public void InstallAfterExit() => _manager.WaitExitThenApplyUpdates(_found?.TargetFullRelease, silent: false, restart: true);
}