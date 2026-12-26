using System;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using Bitwarden.AutoType.Desktop.Services;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The first page: how AutoType is doing.</summary>
public partial class HomePage : UserControl
{
    public HomePage() => InitializeComponent();

    public static string KeepsRunning { get; } = $"You can close this window. {AppName.Visible} keeps running, and you find it at the clock.";

    public static string NoBackups { get; } = $"{AppName.Visible} makes no backups any more";

    public static string GetOldVersion { get; } = $"Get version {Constants.LastVersionWithBackups}";
}

/// <summary>What happens to the backups in a folder.</summary>
public sealed class BackupTextConverter : IValueConverter
{
    public static readonly BackupTextConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return $"Your files stay in {value}. {AppName.Visible} deletes none of them, now or later. Version {Constants.LastVersionWithBackups} is the last one that can open them.";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}