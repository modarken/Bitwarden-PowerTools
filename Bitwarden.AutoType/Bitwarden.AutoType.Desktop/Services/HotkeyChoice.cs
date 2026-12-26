using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What the page Hotkey does with the hotkey. Tests put a stand-in there.</summary>
public interface IHotkeyChoice
{
    WindowsHotKey? Current { get; }

    /// <summary>While the user presses a new one, the old one must do nothing.</summary>
    void Pause();

    void Resume();

    /// <summary>False when another program has it. Then the old one stays.</summary>
    bool TryUse(WindowsHotKey hotkey);
}

public sealed class HotkeyChoice(HotkeyService service) : IHotkeyChoice
{
    private bool _isPaused;

    public WindowsHotKey? Current => service.GetHotkey();

    public void Pause()
    {
        // While auto-type is off, nothing is registered.
        if (service.IsEnabled)
        {
            _isPaused = true;
            service.Disable();
        }
    }

    public void Resume()
    {
        if (_isPaused)
        {
            _isPaused = false;
            service.Enable();
        }
    }

    public bool TryUse(WindowsHotKey hotkey)
    {
        var isFree = hotkey.RegisterHotKey();
        hotkey.Dispose();
        if (isFree)
        {
            service.SetHotKey(hotkey);
        }

        return isFree;
    }
}
