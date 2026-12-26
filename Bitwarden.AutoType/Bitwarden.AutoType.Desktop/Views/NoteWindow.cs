using System;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>Shows one note over a window. It never takes the keyboard by itself.</summary>
public sealed class NoteWindow : PopupWindow
{
    private readonly Note _note;

    public NoteWindow(Note note)
    {
        _note = note;
        ShowActivated = false;
        Focusable = true;
        FocusVisualStyle = null;
        Title = note.Title;
        var view = new NoteView(note);
        view.Answered += (_, button) => Answer(button);
        Content = view;
    }

    /// <summary>The button that was clicked, or null when the user only closed the note.</summary>
    public event EventHandler<NoteButton?>? Answered;

    public void ShowAt(ScreenPlace place)
    {
        MoveTo(place);
        Show();
        (UIElementAutomationPeer.FromElement(this) ?? UIElementAutomationPeer.CreatePeerForElement(this))?.RaiseNotificationEvent(
            AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent, _note.Spoken, "AutoTypeNote");
    }

    /// <summary>
    /// No button gets the focus, so that a key that was meant for the other program does nothing. The first Tab goes to
    /// the first button.
    /// </summary>
    public void TakeKeyboard()
    {
        Topmost = false;
        Topmost = true;
        Activate();
        Focus();
    }

    /// <summary>False when another window covers the middle of the note.</summary>
    public bool IsOnTop
    {
        get
        {
            if (!WindowsDLLs.GetWindowRect(Handle, out var bounds))
            {
                return false;
            }

            var middle = new WindowsConstants.POINT { X = (bounds.Left + bounds.Right) / 2, Y = (bounds.Top + bounds.Bottom) / 2 };
            return WindowsDLLs.GetAncestor(WindowsDLLs.WindowFromPoint(middle), WindowsConstants.GA_ROOT) == Handle;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(Handle).AddHook(OnMessage);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Answer(null);
        }
    }

    /// <summary>A click on a normal note leaves the keyboard where it is.</summary>
    private IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != WindowsConstants.WM_MOUSEACTIVATE || _note.IsStrong)
        {
            return IntPtr.Zero;
        }

        handled = true;
        return WindowsConstants.MA_NOACTIVATE;
    }

    private void Answer(NoteButton? button)
    {
        Close();
        Answered?.Invoke(this, button);
    }
}

/// <summary>The notes on the real screen.</summary>
public sealed class NoteScreen : INoteScreen
{
    private NoteWindow? _window;

    public event EventHandler<NoteButton?>? Answered;

    public bool IsOnTop => _window?.IsOnTop == true;

    public bool IsInUse => _window is { } window && (window.IsActive || window.IsMouseOver);

    public void Show(Note note, ScreenPlace place)
    {
        Close();
        _window = new NoteWindow(note);
        _window.Answered += OnAnswered;
        _window.ShowAt(place);
    }

    public void TakeKeyboard() => _window?.TakeKeyboard();

    public void Close()
    {
        if (_window is { } window)
        {
            _window = null;
            window.Answered -= OnAnswered;
            window.Close();
        }
    }

    private void OnAnswered(object? sender, NoteButton? button)
    {
        _window = null;
        Answered?.Invoke(this, button);
    }
}
