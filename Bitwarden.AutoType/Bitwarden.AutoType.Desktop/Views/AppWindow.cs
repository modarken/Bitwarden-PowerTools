using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>What all windows of AutoType have in common.</summary>
public class AppWindow : Window
{
    public AppWindow()
    {
        Title = AppName.Visible;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        FontSize = 14;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        SetResourceReference(ForegroundProperty, "Brush.Text");
        SetResourceReference(BackgroundProperty, "Brush.Background");
    }

    protected IntPtr Handle => new WindowInteropHelper(this).EnsureHandle();
}

/// <summary>A small window over another program: always on top, without a title bar and not in the taskbar.</summary>
public class PopupWindow : AppWindow
{
    private bool _isClosing;

    public PopupWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.WidthAndHeight;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowsDLLs.SetWindowLongPtr(Handle, WindowsConstants.GWL_EXSTYLE, WindowsDLLs.GetWindowLongPtr(Handle, WindowsConstants.GWL_EXSTYLE) | WindowsConstants.WS_EX_TOOLWINDOW);

        // Windows 11 rounds the corners. Windows 10 does not know the wish and leaves them square.
        var round = WindowsConstants.DWMWCP_ROUND;
        _ = WindowsDLLs.DwmSetWindowAttribute(Handle, WindowsConstants.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        _isClosing = true;
        base.OnClosing(e);
        _isClosing = !e.Cancel;
    }

    /// <summary>
    /// A window that closes also loses the keyboard, for example after Alt + F4 or at the end of the program. WPF does not
    /// allow to close it a second time then.
    /// </summary>
    protected void CloseOnce()
    {
        if (!_isClosing)
        {
            Close();
        }
    }

    /// <summary>
    /// Moves the window to its place without showing it or giving it the keyboard. It goes to the screen first, because
    /// its size depends on the scale there.
    /// </summary>
    protected void MoveTo(ScreenPlace place)
    {
        var screen = Screens.Find(place.Window);
        SetPosition(screen.WorkArea.X, screen.WorkArea.Y);

        var content = (FrameworkElement)Content;
        content.MaxHeight = screen.WorkArea.Height / screen.Scale;
        content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var width = (int)Math.Ceiling(content.DesiredSize.Width * screen.Scale);
        var height = (int)Math.Ceiling(content.DesiredSize.Height * screen.Scale);
        var corner = place.IsAtClock
            ? Screens.PlaceAtClock(screen, width, height)
            : Screens.PlaceOver(screen, width, height);
        SetPosition(corner.X, corner.Y);
    }

    /// <summary>Moves the window up or to the left when it has grown over the edge of its screen.</summary>
    protected void KeepOnScreen()
    {
        if (IsVisible && WindowsDLLs.GetWindowRect(Handle, out var bounds))
        {
            var now = bounds.ToInt32Rect();
            var corner = Screens.KeepInside(Screens.Find(Handle).WorkArea, now);
            if (corner != (now.X, now.Y))
            {
                SetPosition(corner.X, corner.Y);
            }
        }
    }

    private void SetPosition(int x, int y)
    {
        WindowsDLLs.SetWindowPos(Handle, WindowsConstants.HWND_TOPMOST, x, y, 0, 0, WindowsConstants.SWP_NOSIZE | WindowsConstants.SWP_NOACTIVATE);
    }
}
