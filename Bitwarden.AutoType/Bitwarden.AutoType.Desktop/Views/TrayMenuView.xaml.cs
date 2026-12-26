using System.Windows.Controls;
using System.Windows.Input;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>What opens with a right click on the icon at the clock.</summary>
public partial class TrayMenuView : UserControl
{
    public TrayMenuView(TrayMenuViewModel model)
    {
        DataContext = model;
        InitializeComponent();
        Loaded += (_, _) => MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}

/// <summary>The menu on the screen, above the clock. It goes when something else gets the keyboard.</summary>
public sealed class TrayMenuWindow : PopupWindow
{
    private bool _isClosing;

    public TrayMenuWindow(TrayMenuViewModel model)
    {
        Content = new TrayMenuView(model);
        model.Chosen += (_, _) => CloseOnce();
    }

    public void ShowAtClock()
    {
        MoveTo(new Windows.ScreenPlace(System.IntPtr.Zero, IsAtClock: true));
        Show();
        Activate();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            CloseOnce();
        }
    }

    protected override void OnDeactivated(System.EventArgs e)
    {
        base.OnDeactivated(e);
        CloseOnce();
    }

    private void CloseOnce()
    {
        if (!_isClosing)
        {
            _isClosing = true;
            Close();
        }
    }
}