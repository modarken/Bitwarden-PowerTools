using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Where a rule is made: pick the window, say what to type, copy it for the vault.</summary>
public partial class RuleMakerView : UserControl
{
    public RuleMakerView() => InitializeComponent();

    private RuleMakerViewModel Model => (RuleMakerViewModel)DataContext;

    private void Finder_Down(object sender, MouseButtonEventArgs e) => Finder.CaptureMouse();

    private void Finder_Move(object sender, MouseEventArgs e)
    {
        if (Finder.IsMouseCaptured)
        {
            Model.Shown = Model.FindWindow() ?? Model.Picked;
        }
    }

    private void Finder_Up(object sender, MouseButtonEventArgs e)
    {
        if (Finder.IsMouseCaptured)
        {
            Model.Pick(Model.FindWindow());
            Finder.ReleaseMouseCapture();
        }
    }

    /// <summary>Something else took the mouse, for example another window that came up. Then nothing was picked.</summary>
    private void Finder_Lost(object sender, MouseEventArgs e) => Model.Shown = Model.Picked;

    /// <summary>The word goes where the caret is, and typing goes on behind it.</summary>
    private void Word_Click(object sender, RoutedEventArgs e)
    {
        var word = (string)((Button)sender).Tag;
        var start = Sequence.SelectionStart;
        Sequence.SelectedText = word;
        Sequence.Select(start + word.Length, 0);
        Sequence.Focus();
    }
}
