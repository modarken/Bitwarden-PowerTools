using System;
using Bitwarden.AutoType.Desktop.Helpers;
using System.IO;
using System.Windows;
using Velopack;

namespace Bitwarden.AutoType.Desktop;

/// <summary>
/// Application entry point with Velopack integration.
/// </summary>
public static class Program
{
    /// <summary>
    /// Application entry point.
    /// </summary>
    /// <remarks>
    /// Velopack MUST be initialized before any other code runs.
    /// This handles install, uninstall, and update hooks.
    /// </remarks>
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack initialization - MUST be first!
        // This handles:
        // - First-run after install (creating shortcuts, etc.)
        // - Uninstall cleanup
        // - Update application (applying updates)
        // If running in a Velopack context, this may exit the app early
        VelopackApp.Build()
            .OnFirstRun(v => OnFirstRun(v))
            .Run();

        if (!TestCopy.TryApply(args))
        {
            return 2;
        }

        // Normal WPF startup
        App app;
        try
        {
            app = new App();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"AutoType could not start, because Windows did not let it read or write its settings ({e.GetType().Name}). Start it again in a moment.", "Bitwarden AutoType");
            return 0;
        }

        app.InitializeComponent();
        ThemeService.Follow(app);
        return app.Run();
    }

    /// <summary>
    /// Called on first run after installation.
    /// </summary>
    private static void OnFirstRun(SemanticVersion version)
    {
        // Optional: Show welcome message, open documentation, etc.
        // For now, we just let the app start normally
        System.Diagnostics.Debug.WriteLine($"First run after install: v{version}");
    }
}
