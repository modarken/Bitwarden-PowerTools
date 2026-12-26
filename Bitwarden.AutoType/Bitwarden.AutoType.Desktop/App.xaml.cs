using System;
using System.Threading.Tasks;
using System.Windows;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Utilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace Bitwarden.AutoType.Desktop;

// Example Template for WPFBackgroundService
//
//      public class TestService : WPFBackgroundService
//      {
//          protected async override Task ExecuteAsync(CancellationToken stoppingToken)
//          {
//              await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
//          }

//          public override void Dispose()
//          {
//              base.Dispose();
//          }
//      }
//
//      services.AddHostedService<TestService>();
//      var testService = _host.Services.GetRequiredService<TestService>();

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    public IHost Host => _host;
    private readonly IHost _host;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += UnhandledException;
        SystemEvents.SessionEnding += OnSessionEnding;
#pragma warning disable CS8622 // Nullability of reference types in type of parameter doesn't match the target delegate (possibly because of nullability attributes).
        Console.CancelKeyPress += Console_CancelKeyPress; // Add this line
#pragma warning restore CS8622 // Nullability of reference types in type of parameter doesn't match the target delegate (possibly because of nullability attributes).

        _host = Microsoft.Extensions.Hosting.Host.CreateDefaultBuilder()
        .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "client.settings.json", "sign-in",
            out BitwardenClientConfiguration clientSettings, out Action<BitwardenClientConfiguration> saveClientSettingsToFile,
            partProblem: "A part of your sign-in could not be read. Check the address and the email in Settings, and authorize this device again.")
        .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "autotype.settings.json", "hotkey",
            out AutoTypeSettings autoTypeSettings, out Action<AutoTypeSettings> autoTypeSaveSettingsToFile)
        .ConfigureUserLocalAppDataJsonFile(BitwardenConstants.DefaultDataFolderName, "backup.settings.json", "backup settings",
            out BackupSettings backupSettings, out Action<BackupSettings> saveBackupSettingsToFile,
            partProblem: "The password for scheduled backups could not be read. Enter it again.")
        .ConfigureServices((hostContext, services) => // configuration
        {
            // verify all configuration is set or set state to not configured
            var state = new StateController<AutoTypeConfigurationStates>();
            state.SetState(clientSettings.Validate() ? AutoTypeConfigurationStates.Configured: AutoTypeConfigurationStates.NotConfigured);
            services.AddSingleton(state);
            services.AddSingleton(autoTypeSettings!);
            services.AddSingleton(backupSettings!);
            services.AddSingleton(saveBackupSettingsToFile!);
            RegisterRegularServices(services);
            RegisterHostedServices(services, state, clientSettings, saveClientSettingsToFile, backupSettings);
        })

        .Build();
    }

    private void RegisterRegularServices(IServiceCollection services)
    {
        services.AddSingleton<HotkeyService>();
        services.AddSingleton<ITypingDesktop, WindowsTypingDesktop>();
        services.AddSingleton<AutoTyper>();
        services.AddSingleton<AutoTypeViewModel>();
        services.AddSingleton<SettingsControlViewModel>();
        services.AddSingleton<MainWindow>();
        services.AddSingleton<System.Windows.Forms.NotifyIcon>();
        services.AddSingleton<NotifyIconService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<UnexpectedErrors>();
        services.AddSingleton(this);
    }

    private void RegisterHostedServices(IServiceCollection services,
        StateController<AutoTypeConfigurationStates> state,
        BitwardenClientConfiguration clientSettings,
        Action<BitwardenClientConfiguration> saveClientSettingsToFile,
        BackupSettings backupSettings)
    {
        var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILogger<BitwardenService>>();
        var settingsFile = provider.GetRequiredService<SettingsFile<BitwardenClientConfiguration>>();
        var bitwardenService = new BitwardenService(logger, clientSettings, saveClientSettingsToFile, state, settingsFile: settingsFile);
        services.AddSingleton(bitwardenService);
        services.AddHostedService((sp) => bitwardenService);
        
        // Register backup scheduler if enabled
        if (backupSettings.ScheduledBackupEnabled)
        {
            services.AddHostedService<BackupSchedulerService>();
        }
    }

    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        await _host.StartAsync();
        var window = _host.Services.GetRequiredService<MainWindow>();

        //window.PositionWindow();
        //window.Show();

        var iconService = _host.Services.GetRequiredService<NotifyIconService>();
        iconService.Configure(window);

        // Not earlier: an app that failed to start would go on without an icon.
        var errors = _host.Services.GetRequiredService<UnexpectedErrors>();
        errors.Occurred += (_, message) => iconService.ShowProblem(message);
        DispatcherUnhandledException += (_, args) =>
        {
            errors.Handle(args.Exception);
            args.Handled = true;
        };
    }

    private async void Application_Exit(object sender, ExitEventArgs e)
    {
        await CleanupAsync();
    }

    private void UnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        // There is no host yet when the start itself failed.
        var logger = _host?.Services.GetRequiredService<ILogger<App>>();
        logger?.LogCritical("Unhandled exception: {Reason}", e.ExceptionObject is Exception exception ? UnexpectedErrors.Describe(exception) : "unknown");
    }

    private async void OnSessionEnding(object sender, SessionEndingEventArgs e)
    {
        await CleanupAsync();
    }

    private async void Console_CancelKeyPress(object sender, ConsoleCancelEventArgs e)
    {
        e.Cancel = true; // Prevent the process from being terminated immediately

        await App.Current.Dispatcher.InvokeAsync(() =>
        {
            App.Current.Shutdown();
        });
    }

    private async Task CleanupAsync()
    {
        using var host = _host;

        try
        {
            await host.StopAsync();
        }
        catch
        {
            // Handle exceptions, if necessary.
        }
        finally
        {
            // Perform any additional cleanup operations here.
        }
    }
}