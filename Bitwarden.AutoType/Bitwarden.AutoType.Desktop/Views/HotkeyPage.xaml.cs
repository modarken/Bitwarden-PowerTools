using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Views;

/// <summary>The hotkey, and the field that listens for a new one.</summary>
public partial class HotkeyPage : UserControl
{
    public HotkeyPage()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is HotkeyViewModel model)
            {
                model.PropertyChanged += (_, change) =>
                {
                    if (change.PropertyName == nameof(HotkeyViewModel.IsRecording))
                    {
                        // The button that was clicked is hidden first, and would give the keyboard to something else.
                        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => (model.IsRecording ? (System.Windows.UIElement)Recorder : ChangeButton).Focus());
                    }
                };
            }
        };
    }

    private HotkeyViewModel Model => (HotkeyViewModel)DataContext;

    private static RegisterHotKeyModifiers Held => (Keyboard.Modifiers.HasFlag(ModifierKeys.Control) ? RegisterHotKeyModifiers.Ctrl : 0)
        | (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt) ? RegisterHotKeyModifiers.Alt : 0)
        | (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? RegisterHotKeyModifiers.Shift : 0)
        | (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin) ? RegisterHotKeyModifiers.Win : 0);

    private void Recorder_KeyDown(object sender, KeyEventArgs e)
    {
        if (!Model.IsRecording)
        {
            return;
        }

        // Tab and Enter count as keys here too, and must not move on.
        e.Handled = true;
        var key = e.Key switch { Key.System => e.SystemKey, Key.ImeProcessed => e.ImeProcessedKey, Key.DeadCharProcessed => e.DeadCharProcessedKey, var other => other };
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            Model.Hold(Held);
        }
        else if (KeyInterop.VirtualKeyFromKey(key) is > 0 and var code)
        {
            Model.Press((VirtualKeys)code, Held);
        }
    }

    private void Recorder_KeyUp(object sender, KeyEventArgs e)
    {
        if (Model.IsRecording)
        {
            e.Handled = true;
            Model.Hold(Held);
        }
    }
}
