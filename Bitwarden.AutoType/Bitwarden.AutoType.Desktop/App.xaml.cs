using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop;

/// <summary>Reads the settings, makes the parts, and ends them again.</summary>
public partial class App : Application
{
    private readonly SingleCopy _copy;
    private readonly bool _isRestart;
    private IHost? _host;
    private AppView? _view;
    private AppController? _controller;
    private bool _isEnded;

    /// <param name="copy">Tells when somebody starts the program once more.</param>
    /// <param name="isRestart">By an update or as administrator.</param>
    public App(SingleCopy copy, bool isRestart)
    {
        _copy = copy;
        _isRestart = isRestart;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    /// <summary>Where the settings are. A full path stays as it is.</summary>
    public static string GetSettingsFolder()
    {
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), BitwardenConstants.DefaultDataFolderName);
    }

    /// <exception cref="IOException">Windows does not hand out the settings.</exception>
    private static IHost CreateHost()
    {
        return Host.CreateDefaultBuilder()
            .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "client.settings.json", "sign-in",
                out BitwardenClientConfiguration clientSettings, out Action<BitwardenClientConfiguration> saveClientSettings,
                partProblem: "A part of your sign-in could not be read. Check the address and the email on the page Account, and sign in again.")
            .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "autotype.settings.json", "hotkey",
                out AutoTypeSettings settings, out Action<AutoTypeSettings> saveSettings)
            .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "backup.settings.json", "old backup settings",
                out BackupSettings backupSettings, out Action<BackupSettings> saveBackupSettings,
                partProblem: "")
            .ConfigureServices(services =>
            {
                OldBackups.TurnOff(backupSettings, saveBackupSettings, settings, saveSettings);

                var state = new StateController<AutoTypeConfigurationStates>();
                state.SetState(clientSettings.Validate() ? AutoTypeConfigurationStates.Configured : AutoTypeConfigurationStates.NotConfigured);
                services.AddSingleton(state);
                services.AddSingleton<PlaceMemory>();
                services.AddSingleton(provider => new PlaceFile(GetSettingsFolder(), provider.GetRequiredService<PlaceMemory>(), provider.GetRequiredService<ILogger<PlaceFile>>()));
                services.AddSingleton<HotkeyService>();
                services.AddSingleton<ITypingDesktop, WindowsTypingDesktop>();
                services.AddSingleton<AutoTyper>();
                services.AddSingleton<AutoTypeViewModel>();
                services.AddSingleton<SettingsControlViewModel>();
                services.AddSingleton<UpdateService>();
                services.AddSingleton<UnexpectedErrors>();
                services.AddSingleton(provider => new BitwardenService(provider.GetRequiredService<ILogger<BitwardenService>>(), clientSettings, saveClientSettings, state,
                    settingsFile: provider.GetRequiredService<SettingsFile<BitwardenClientConfiguration>>()));
                services.AddHostedService(provider => provider.GetRequiredService<BitwardenService>());
            })
            .Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            _host = CreateHost();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            SayCannotStart(problem);
            return;
        }

        var parts = _host.Services;

        // Before the hotkey works, so that the first press knows what was remembered.
        var places = parts.GetRequiredService<PlaceFile>();
        var settings = parts.GetRequiredService<AutoTypeSettings>();
        var save = parts.GetRequiredService<Action<AutoTypeSettings>>();
        _view = new AppView(settings, save, parts.GetRequiredService<ILogger<AppView>>(), Later);
        _controller = new AppController(
            new AppParts(parts.GetRequiredService<AutoTypeViewModel>(), parts.GetRequiredService<HotkeyService>(), parts.GetRequiredService<BitwardenService>(),
                parts.GetRequiredService<SettingsControlViewModel>(), parts.GetRequiredService<UpdateService>(), settings, save)
            {
                PlacesNotice = PlaceFile.Describe(places.State),
                SettingsProblem = string.Join(" ", parts.GetServices<ISettingsFile>().Select(file => file.Problem).Where(text => !string.IsNullOrEmpty(text))) is { Length: > 0 } problems ? problems : null,
                BackupFolder = OldBackups.GetFolder(parts.GetRequiredService<BackupSettings>()),
                BackupCopiesFolder = BackupCopies.CopiesFolder,
                ForgetLostBackups = BackupCopies.ForgetLost,
            },
            _view, new NoteScreen(), new AdminRestart(AdminRestart.StartWithWindows, End), Later, End, TimeProvider.System);

        // Not earlier: a program that failed to start would go on without an icon.
        var errors = parts.GetRequiredService<UnexpectedErrors>();
        errors.Occurred += (_, message) => _controller.SayProblem(message);
        DispatcherUnhandledException += (_, args) =>
        {
            errors.Handle(args.Exception);
            args.Handled = true;
        };

        _copy.OpenAsked += (_, _) => Later(_controller.OpenWindow);
        await _host.StartAsync();
        if (_isEnded)
        {
            return;
        }

        if (e.Args.Contains(AdminRestart.Switch))
        {
            _controller.SayAfterAdminRestart(ElevationHelper.IsAnotherUser(), () => new ScreenPlace(WindowsDLLs.GetForegroundWindow()));
        }

        _controller.Start(_isRestart, StartWindow.GetTimeSinceSignIn());
        await CopyBackupsAsync(_controller, OldBackups.GetFolder(parts.GetRequiredService<BackupSettings>()), settings.CopiedBackups, !settings.WereBackupNewsRead);
    }

    /// <summary>Not before the start, because the documents can be on a server that takes its time.</summary>
    private async Task CopyBackupsAsync(AppController controller, string folder, string[] known, bool checksKnown)
    {
        // A copy for tests has nothing to do with the installed program and the documents.
        var copies = TestCopy.IsActive ? BackupCopyResult.Nothing : await Task.Run(() => BackupCopies.Create(folder, known, checksKnown));
        if (!_isEnded)
        {
            controller.TellAboutBackups(copies);
        }
    }

    /// <summary>Nothing else is there yet, so this note stands alone, and the program ends with it.</summary>
    private void SayCannotStart(Exception problem)
    {
        var screen = new NoteScreen();
        screen.Answered += (_, _) => End();
        screen.Show(new Note(Tone.Red, IconKind.Attention, $"{AppName.Visible} could not start",
            $"Windows did not let it read or write its settings ({problem.GetType().Name}). Start it again in a moment.", [new NoteButton("Close")]) { IsStrong = true },
            new ScreenPlace(IntPtr.Zero, IsAtClock: true));
    }

    /// <summary>Somebody signs out of Windows or shuts it down.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        base.OnSessionEnding(e);
        EndParts();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        EndParts();
        base.OnExit(e);
    }

    private void Later(Action action) => Dispatcher.BeginInvoke(action);

    private void End()
    {
        EndParts();
        Shutdown();
    }

    /// <summary>The window first, because closing it later would look like a click of the user.</summary>
    private void EndParts()
    {
        if (_isEnded)
        {
            return;
        }

        _isEnded = true;
        _controller?.Dispose();
        _view?.Dispose();
        _host?.StopAsync(TimeSpan.FromSeconds(3)).ContinueWith(_ => { }, TaskScheduler.Default).Wait(TimeSpan.FromSeconds(4));
        _host?.Dispose();
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // There is no host yet when the start itself failed.
        var logger = _isEnded ? null : _host?.Services.GetRequiredService<ILogger<App>>();
        logger?.LogCritical("Unhandled exception: {Reason}", e.ExceptionObject is Exception exception ? UnexpectedErrors.Describe(exception) : "unknown");
    }
}
