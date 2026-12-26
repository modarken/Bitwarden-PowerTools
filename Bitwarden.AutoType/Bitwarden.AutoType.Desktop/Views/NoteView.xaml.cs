using System;
using System.Windows;
using System.Windows.Controls;

namespace Bitwarden.AutoType.Desktop.Views;

public partial class NoteView : UserControl
{
    public NoteView(Note note)
    {
        DataContext = note;
        InitializeComponent();
    }

    /// <summary>The button that was clicked, or null for the cross.</summary>
    public event EventHandler<NoteButton?>? Answered;

    private void Button_Click(object sender, RoutedEventArgs e) => Answered?.Invoke(this, (NoteButton)((FrameworkElement)sender).DataContext);

    private void Close_Click(object sender, RoutedEventArgs e) => Answered?.Invoke(this, null);
}
