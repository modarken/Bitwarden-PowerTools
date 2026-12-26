using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Shell;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Where the window was when it was last closed, in pixels of the screen.</summary>
public sealed record WindowPlace(int X, int Y, int Width, int Height, bool IsMaximized);

/// <summary>The window of AutoType. Closing only hides it.</summary>
public sealed class ShellWindow : AppWindow
{
    private const int UsualWidth = 960;
    private const int UsualHeight = 612;

    private readonly ShellViewModel _model;
    private readonly AutoTypeSettings _settings;
    private readonly Action<AutoTypeSettings> _save;
    private bool _isPlaced;
    private bool _isEnding;

    public ShellWindow(ShellViewModel model, AutoTypeSettings settings, Action<AutoTypeSettings> save)
    {
        (_model, _settings, _save) = (model, settings, save);
        Content = new ShellView(model);
        WindowStyle = WindowStyle.SingleBorderWindow;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Width, Height, MinWidth, MinHeight) = (UsualWidth, UsualHeight, 600, 400);
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 36, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 1, 0, 0), UseAeroCaptionButtons = false, CornerRadius = default });
    }

    /// <summary>The user closed the window. AutoType goes on.</summary>
    public event EventHandler? Hidden;

    /// <summary>The window is on the screen and nothing covers it completely.</summary>
    public bool IsInFront => IsVisible && WindowState != WindowState.Minimized && IsActive;

    public void Open(PageKind? page = null)
    {
        if (page is { } kind)
        {
            _model.Go(kind);
        }

        if (!_isPlaced)
        {
            _isPlaced = true;
            PutInPlace();
        }

        Show();
        if (WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(this);
        }

        Activate();
    }

    /// <summary>For the end of the program. Any other way to close it only hides it.</summary>
    public void End()
    {
        KeepPlace();
        _isEnding = true;
        Close();
    }

    private void KeepPlace()
    {
        if (!_isPlaced || WindowState == WindowState.Minimized || !WindowsDLLs.GetWindowRect(Handle, out var bounds))
        {
            return;
        }

        var now = bounds.ToInt32Rect();
        var place = WindowState == WindowState.Maximized && _settings.WindowPlace is { } last
            ? last with { IsMaximized = true }
            : new WindowPlace(now.X, now.Y, now.Width, now.Height, WindowState == WindowState.Maximized);
        if (place != _settings.WindowPlace)
        {
            _settings.WindowPlace = place;
            _save(_settings);
        }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _model.Page.Content.Refresh(); // the hotkey may have been used since then
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_isEnding)
        {
            return;
        }

        e.Cancel = true;
        KeepPlace();
        _model.Page.Content.Leave();
        Hide();
        Hidden?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);

        // Windows makes a maximized window larger than the screen by the width of its frame.
        var edge = WindowState == WindowState.Maximized ? SystemParameters.WindowResizeBorderThickness.Left + 4 : 0;
        ((FrameworkElement)Content).Margin = new Thickness(edge);
    }

    /// <summary>Where it was last. A screen that is gone since then does not hide it.</summary>
    private void PutInPlace()
    {
        var last = _settings.WindowPlace;
        var screen = last is null ? Screens.Find(IntPtr.Zero) : Screens.FindAt(new Int32Rect(last.X, last.Y, last.Width, last.Height));
        var place = Screens.PlaceWindow(screen, last, UsualWidth, UsualHeight);

        // Twice, because the move to a screen with another scale changes the size.
        for (var i = 0; i < 2; i++)
        {
            WindowsDLLs.SetWindowPos(Handle, IntPtr.Zero, place.X, place.Y, place.Width, place.Height, WindowsConstants.SWP_NOZORDER | WindowsConstants.SWP_NOACTIVATE);
        }

        if (last is { IsMaximized: true })
        {
            WindowState = WindowState.Maximized;
        }
    }
}