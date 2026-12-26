using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The first page: how AutoType is doing.</summary>
public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    public static string KeepsRunning { get; } = $"You can close this window. {AppName.Visible} keeps running, and you find it at the clock.";

    public static string NoBackups { get; } = $"{AppName.Visible} makes no backups any more";
}
