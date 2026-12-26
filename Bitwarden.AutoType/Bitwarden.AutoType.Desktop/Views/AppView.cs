using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The real window and the real icon at the clock. Belongs to the thread of the windows.</summary>
public sealed class AppView : IAppView, IDisposable
{
    private readonly AutoTypeSettings _settings;
    private readonly Action<AutoTypeSettings> _save;
    private readonly ILogger _logger;
    private readonly Action<Action> _runLater;
    private readonly Forms.NotifyIcon _icon = new();
    private ShellWindow? _window;
    private Action? _onMessageClick;
    private TrayMark _mark;
    private (TrayMark Mark, int Size, bool IsDark)? _drawn;
    private bool _wasInFront;

    public AppView(AutoTypeSettings settings, Action<AutoTypeSettings> save, ILogger<AppView> logger, Action<Action> runLater)
    {
        (_settings, _save, _logger, _runLater) = (settings, save, logger, runLater);

        // The click itself takes the keyboard from the window, so this is asked before.
        _icon.MouseDown += (_, _) => _wasInFront = _window?.IsInFront == true;
        _icon.MouseClick += OnClick;
        _icon.BalloonTipClicked += (_, _) => _onMessageClick?.Invoke();
        SystemEvents.UserPreferenceChanged += OnLookChanged;
        SystemEvents.DisplaySettingsChanged += OnLookChanged;
    }

    public event EventHandler? WindowClosed;

    public event EventHandler<bool>? IconClicked;

    public event EventHandler? MenuAsked;

    public void Use(ShellViewModel shell)
    {
        _window = new ShellWindow(shell, _settings, _save);
        _window.Hidden += (_, _) => WindowClosed?.Invoke(this, EventArgs.Empty);
    }

    public void OpenWindow(PageKind? page) => _window!.Open(page);

    public void CloseWindow() => _window!.Close();

    public void ShowMark(TrayMark mark, string text)
    {
        _mark = mark;
        _icon.Text = text;
        DrawIcon();

        // A copy for tests stands beside the real one and has no icon.
        _icon.Visible = !TestCopy.IsActive;
    }

    public void ShowMenu(TrayMenuViewModel menu) => new TrayMenuWindow(menu).ShowAtClock();

    public void Notify(string title, string text, Action onClick)
    {
        _onMessageClick = onClick;
        _icon.BalloonTipTitle = title;
        _icon.BalloonTipText = text;
        _icon.ShowBalloonTip(3000);
    }

    public void OpenAddress(string address)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo { FileName = address, UseShellExecute = true });
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger.LogWarning("Windows could not open an address: {Reason}", e.GetType().Name);
        }
    }

    public bool Copy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException e)
        {
            // Another program holds the clipboard.
            _logger.LogWarning("Nothing was copied: {Reason}", e.GetType().Name);
            return false;
        }
    }

    public PickedWindow? FindWindow() => WindowFinder.FindUnderPointer();

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnLookChanged;
        SystemEvents.DisplaySettingsChanged -= OnLookChanged;
        _window?.End();
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
    }

    private void OnClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            IconClicked?.Invoke(this, _wasInFront);
        }
        else if (e.Button == Forms.MouseButtons.Right)
        {
            MenuAsked?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnLookChanged(object? sender, EventArgs e) => _runLater(DrawIcon);

    /// <summary>In the size that the taskbar has now, and dark or light like it.</summary>
    private void DrawIcon()
    {
        var wanted = (_mark, Forms.SystemInformation.SmallIconSize.Width, ThemeService.IsTaskbarDark);
        if (wanted == _drawn)
        {
            return;
        }

        _drawn = wanted;
        var before = _icon.Icon;
        _icon.Icon = TrayDrawing.CreateIcon(wanted._mark, wanted.Width, wanted.IsTaskbarDark);
        before?.Dispose();
    }
}
