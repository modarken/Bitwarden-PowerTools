using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The box for the master password over the window that will be typed into.</summary>
public sealed class MasterPasswordWindow : PopupWindow
{
    private readonly MasterPasswordView _view;
    private readonly TaskCompletionSource<MasterPasswordAnswer?> _answer = new();

    public MasterPasswordWindow(MasterPasswordViewModel model)
    {
        _view = new MasterPasswordView(model);
        Content = _view;
        Title = model.Heading;
        model.Finished += (_, answer) =>
        {
            _answer.TrySetResult(answer);
            CloseOnce();
        };
    }

    public Task<MasterPasswordAnswer?> Answer => _answer.Task;

    public void ShowAt(ScreenPlace place)
    {
        MoveTo(place);
        Show();
        BringToFront();
    }

    public void BringToFront()
    {
        Activate();
        _view.TakeKeyboard();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _answer.TrySetResult(null);
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        KeepOnScreen();
    }
}

/// <summary>Windows puts its question over the window that it belongs to. The list is closed by then, so this one stands in.</summary>
public sealed class ConsentOwnerWindow : PopupWindow
{
    public ConsentOwnerWindow()
    {
        Content = new Border { Width = 420, Height = 200 };
        AllowsTransparency = true;
        Opacity = 0;
        IsHitTestVisible = false;
    }

    public IntPtr ShowAt(ScreenPlace place)
    {
        MoveTo(place);
        Show();
        Activate();
        return Handle;
    }
}

/// <summary>The questions on the real screen.</summary>
public sealed class ProofScreen : IProofScreen
{
    private MasterPasswordWindow? _open;

    public async Task<MasterPasswordAnswer?> AskMasterPasswordAsync(MasterPasswordQuestion question, TargetWindow target)
    {
        var window = new MasterPasswordWindow(new MasterPasswordViewModel(question));
        _open = window;
        try
        {
            window.ShowAt(new ScreenPlace(target.Handle));
            return await window.Answer;
        }
        finally
        {
            _open = null;
        }
    }

    public async Task<T> WithOwnerAsync<T>(TargetWindow target, Func<IntPtr, Task<T>> ask)
    {
        var window = new ConsentOwnerWindow();
        try
        {
            return await ask(window.ShowAt(new ScreenPlace(target.Handle)));
        }
        finally
        {
            window.Close();
        }
    }

    public void BringToFront() => _open?.BringToFront();
}
