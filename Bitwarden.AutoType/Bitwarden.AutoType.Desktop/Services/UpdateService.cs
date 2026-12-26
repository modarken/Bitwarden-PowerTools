using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

public enum UpdateState
{
    /// <summary>Nobody has looked since the start.</summary>
    Unknown,
    Looking,
    UpToDate,

    /// <summary>A newer version is there. Nothing of it is loaded.</summary>
    Available,
    Loading,

    /// <summary>The next start uses it.</summary>
    Loaded,
    LookFailed,
    LoadFailed,
    InstallFailed,
}

/// <param name="Version">The newer version, when there is one.</param>
/// <param name="Percent">How much of it is loaded.</param>
public sealed record UpdateStatus(UpdateState State, string? Version = null, int Percent = 0);

/// <summary>
/// Looks for a new version once a day and tells about each one once. It loads and installs nothing before the user
/// says so.
/// </summary>
public sealed class UpdateService : IDisposable
{
    public const string GitHubRepoUrl = "https://github.com/modarken/Bitwarden-PowerTools";

    public static readonly TimeSpan FirstLook = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan LookEvery = TimeSpan.FromDays(1);

    private readonly IUpdateSource _source;
    private readonly AutoTypeSettings _settings;
    private readonly Action<AutoTypeSettings> _save;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly ITimer _timer;
    private int _isBusy;

    public UpdateService(AutoTypeSettings settings, Action<AutoTypeSettings> save, ILogger<UpdateService> logger, IUpdateSource? source = null, TimeProvider? clock = null)
    {
        clock ??= TimeProvider.System;
        _source = source ?? new VelopackUpdates();
        _settings = settings;
        _save = save;
        _clock = clock;
        _logger = logger;
        _timer = clock.CreateTimer(_ => _ = LookWhenDueAsync(), null, FirstLook, FirstLook);
    }

    /// <summary>For example "1.5.0".</summary>
    public static string CurrentVersion { get; } = (Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0)).ToString(3);

    public bool IsInstalled => _source.IsInstalled;

    public UpdateStatus Status { get; private set; } = new(UpdateState.Unknown);

    /// <summary>When somebody last looked and got an answer.</summary>
    public DateTimeOffset? LastLook => _settings.LastLookForUpdate;

    /// <summary>Comes on any thread.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>A version that nobody has told the user about yet. Comes on any thread.</summary>
    public event EventHandler<string>? NewVersionFound;

    public bool LooksDaily
    {
        get => _settings.LooksForUpdates ?? true;
        set
        {
            _settings.LooksForUpdates = value;
            _save(_settings);
        }
    }

    /// <summary>What the user asks for with a click. Says it, whatever comes out.</summary>
    public Task LookAsync() => LookAsync(isQuiet: false);

    public async Task LoadAsync()
    {
        if (Status.Version is not { } version || Interlocked.Exchange(ref _isBusy, 1) == 1)
        {
            return;
        }

        try
        {
            Publish(new UpdateStatus(UpdateState.Loading, version));
            await _source.LoadAsync(percent => Publish(new UpdateStatus(UpdateState.Loading, version, percent)));
            Publish(new UpdateStatus(UpdateState.Loaded, version, 100));
        }
        catch (Exception e)
        {
            _logger.LogWarning("The new version could not be loaded: {Reason}", e.GetType().Name);
            Publish(new UpdateStatus(UpdateState.LoadFailed, version));
        }
        finally
        {
            _isBusy = 0;
        }
    }

    /// <summary>True when the program has to end now, so that the new version can take its place.</summary>
    public bool TryInstall()
    {
        if (Status is not { State: UpdateState.Loaded, Version: { } version })
        {
            return false;
        }

        try
        {
            _source.InstallAfterExit();
            return true;
        }
        catch (Exception e)
        {
            _logger.LogWarning("The new version could not be installed: {Reason}", e.GetType().Name);
            Publish(new UpdateStatus(UpdateState.InstallFailed, version));
            return false;
        }
    }

    public void Dispose() => _timer.Dispose();

    private Task LookWhenDueAsync()
    {
        // A clock that was set back must not stop the looks for a long time.
        var isDue = LastLook is not { } last || (_clock.GetUtcNow() - last).Duration() >= LookEvery;
        return LooksDaily && isDue && Status.State is not (UpdateState.Loading or UpdateState.Loaded) ? LookAsync(isQuiet: true) : Task.CompletedTask;
    }

    private async Task LookAsync(bool isQuiet)
    {
        if (!_source.IsInstalled || Interlocked.Exchange(ref _isBusy, 1) == 1)
        {
            return;
        }

        var before = Status;
        try
        {
            if (!isQuiet)
            {
                Publish(new UpdateStatus(UpdateState.Looking));
            }

            var version = await _source.FindAsync();
            var isNews = version is not null && version != _settings.LastToldVersion;
            _settings.LastLookForUpdate = _clock.GetUtcNow();
            _settings.LastToldVersion = version ?? _settings.LastToldVersion;
            _save(_settings);
            Publish(version is null ? new UpdateStatus(UpdateState.UpToDate) : new UpdateStatus(UpdateState.Available, version));
            if (isNews && isQuiet)
            {
                NewVersionFound?.Invoke(this, version!);
            }
        }
        catch (Exception e)
        {
            _logger.LogWarning("Looking for a new version failed: {Reason}", e.GetType().Name);
            Publish(isQuiet ? before : new UpdateStatus(UpdateState.LookFailed));
        }
        finally
        {
            _isBusy = 0;
        }
    }

    private void Publish(UpdateStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}