using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Everything in the window, its own title bar too.</summary>
public partial class ShellView : UserControl
{
    private const double NarrowBelow = 860;

    private IInputElement? _before;

    public ShellView(ShellViewModel model)
    {
        DataContext = model;
        InitializeComponent();
        SizeChanged += (_, e) => model.IsNarrow = e.NewSize.Width < NarrowBelow;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(Window.GetWindow(this));

    private void Maximize_Click(object sender, RoutedEventArgs e)
    {
        var window = Window.GetWindow(this);
        if (window.WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(window);
        }
        else
        {
            SystemCommands.MaximizeWindow(window);
        }
    }

    /// <summary>The careful answer gets the keyboard, and the button from before gets it back.</summary>
    private void Cover_Changed(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (Cover.IsVisible)
        {
            _before = Keyboard.FocusedElement;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => No.Focus());
        }
        else
        {
            var before = _before;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => before?.Focus());
        }
    }

    private void Cover_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ((ShellViewModel)DataContext).CancelQuestionCommand.Execute(null);
        }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Window.GetWindow(this).Close();
}