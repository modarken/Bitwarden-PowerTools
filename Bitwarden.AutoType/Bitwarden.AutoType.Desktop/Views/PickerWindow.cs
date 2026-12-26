using System;
using System.Threading.Tasks;
using System.Windows;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The list over the window that will be typed into. It closes when it loses the keyboard, and then nothing is typed.</summary>
public sealed class PickerWindow : PopupWindow
{
    private readonly PickerView _view;
    private readonly TaskCompletionSource<PickerChoice?> _choice = new();
    private readonly PickerViewModel _model;

    public PickerWindow(PickerViewModel model)
    {
        _model = model;
        _view = new PickerView(model);
        Content = _view;
        Title = "Pick a login";
        model.Finished += (_, choice) =>
        {
            // The result is known before the window closes, because closing also takes the keyboard away.
            _choice.TrySetResult(choice);
            CloseOnce();
        };
    }

    public Task<PickerChoice?> Choice => _choice.Task;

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

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        _model.Leave();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        _model.Leave();
    }

    /// <summary>The search can make it taller.</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        KeepOnScreen();
    }
}

/// <summary>The list on the real screen.</summary>
public sealed class ScreenPicker : IPicker
{
    private PickerWindow? _open;

    public async Task<PickerChoice?> ChooseAsync(PickerRequest request, TargetWindow target)
    {
        var window = new PickerWindow(new PickerViewModel(request, TimeProvider.System));
        _open = window;
        try
        {
            window.ShowAt(new ScreenPlace(target.Handle));
            return await window.Choice;
        }
        finally
        {
            _open = null;
        }
    }

    public void BringToFront() => _open?.BringToFront();
}
