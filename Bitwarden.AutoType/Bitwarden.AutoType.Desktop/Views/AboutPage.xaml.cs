using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The version, updates and where the program comes from.</summary>
public partial class AboutPage : UserControl
{
    public AboutPage() => InitializeComponent();

    public static string Origin { get; } = $"Works with Bitwarden and Vaultwarden. {AppName.Visible} is not made or supported by Bitwarden, Inc. MIT license.";
}
