using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>What AutoType knows about programs, and what the search covers.</summary>
public partial class LoginsPage : UserControl
{
    public LoginsPage() => InitializeComponent();

    public static string SearchHint { get; } = $"Search logins that {AppName.Visible} knows a program for";

    public static string OnlyKnown { get; } = $"This page lists only logins that {AppName.Visible} knows a program for. The search after the hotkey covers more.";

    public static string NothingKnown { get; } = $"{AppName.Visible} knows no program yet";
}