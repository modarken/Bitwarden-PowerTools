using System;
using System.Linq;
using System.Windows.Interop;
using System.Windows.Media;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Services;
using Velopack;

namespace Bitwarden.AutoType.Desktop;

public static class Program
{
    /// <summary>After a restart as administrator the old one needs a moment to end.</summary>
    private static readonly TimeSpan WaitAfterRestart = TimeSpan.FromSeconds(15);

    [STAThread]
    public static int Main(string[] args)
    {
        // Has to come before everything else. During an installation or an update it may end the program here.
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => StartEntry.KeepChoice())
            .OnAfterUpdateFastCallback(_ => StartEntry.KeepChoice())
            .Run();

        if (!TestCopy.TryApply(args))
        {
            return 2;
        }

        if (TestCopy.IsActive)
        {
            // It may run beside other tests that need the graphics card.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        using var copy = SingleCopy.TryStart(App.GetSettingsFolder(), args.Contains(AdminRestart.Switch) ? WaitAfterRestart : TimeSpan.Zero);
        if (copy is null)
        {
            // The one that runs opens its window.
            return 0;
        }

        var app = new App(copy);
        app.InitializeComponent();
        ThemeService.Follow(app);
        return app.Run();
    }
}
