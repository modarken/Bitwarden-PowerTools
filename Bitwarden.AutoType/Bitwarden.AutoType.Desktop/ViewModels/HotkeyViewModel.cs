using System;
using System.Collections.Generic;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <summary>The hotkey, whether it works, and the way to another one.</summary>
public sealed partial class HotkeyViewModel(AppState state, Action<AppAction> run, IHotkeyChoice hotkey) : PageViewModel(state, run)
{
    private string? _problem;

    /// <summary>The next keys are the new hotkey.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsResting), nameof(Keys), nameof(Advice), nameof(AltGrText))]
    private bool _isRecording;

    /// <summary>The keys that are held down while recording, or those of the hotkey.</summary>
    public IReadOnlyList<string> Keys { get; private set; } = Read(hotkey);

    public bool IsResting => !IsRecording;

    public bool IsTaken => State.Situation.IsHotkeyTaken;

    public RuleAdvice Advice => (IsRecording, IsTaken, State.Situation.IsOn) switch
    {
        (true, _, _) when _problem is not null => new RuleAdvice(Tone.Amber, IconKind.Attention, _problem),
        (true, _, _) => new RuleAdvice(Tone.Quiet, IconKind.Info, "Auto-type waits until you have chosen."),
        (_, _, false) => new RuleAdvice(Tone.Quiet, IconKind.Pause, "Auto-type is off, so the hotkey does nothing."),
        (_, true, _) => new RuleAdvice(Tone.Red, IconKind.Attention, $"Choose a different one, or close the other program. {AppName.Visible} tries again every few seconds.", "Another program uses this hotkey. "),
        _ => new RuleAdvice(Tone.Good, IconKind.Check, "The hotkey works."),
    };

    /// <summary>On many keyboards Ctrl and Alt together are the key AltGr. Null when this hotkey has nothing to do with it.</summary>
    public string? AltGrText => IsResting && hotkey.Current is { KeyModifiers: (RegisterHotKeyModifiers.Ctrl | RegisterHotKeyModifiers.Alt) } current
        ? $"On a keyboard with the key AltGr, {HotkeyText.Say(current)} is the same as AltGr + {HotkeyText.GetKeys(current.Key, RegisterHotKeyModifiers.None)[0]}. If you type a character that way, choose another hotkey."
        : null;

    public override void Refresh()
    {
        if (!IsRecording)
        {
            Keys = Read(hotkey);
        }

        base.Refresh();
    }

    /// <summary>The keyboard must not stay deaf when the user goes away.</summary>
    public override void Leave() => Cancel();

    /// <summary>Ctrl, Alt, Shift or the Windows key went down or up.</summary>
    public void Hold(RegisterHotKeyModifiers held)
    {
        if (IsRecording)
        {
            Keys = HotkeyText.GetHeld(held);
            OnPropertyChanged(nameof(Keys));
        }
    }

    /// <summary>Another key was pressed, so the hotkey is complete.</summary>
    public void Press(VirtualKeys key, RegisterHotKeyModifiers held)
    {
        if (!IsRecording)
        {
            return;
        }

        if (key == VirtualKeys.Escape && held == RegisterHotKeyModifiers.None)
        {
            Cancel();
            return;
        }

        var pressed = new WindowsHotKey(key, held);
        if ((held & (RegisterHotKeyModifiers.Ctrl | RegisterHotKeyModifiers.Alt | RegisterHotKeyModifiers.Win)) == RegisterHotKeyModifiers.None)
        {
            _problem = $"{HotkeyText.Say(pressed)} needs Ctrl, Alt or the Windows key too. Otherwise you could not use that key for anything else.";
        }
        else if (!hotkey.TryUse(pressed))
        {
            _problem = $"Another program uses {HotkeyText.Say(pressed)}. Choose a different one.";
        }
        else
        {
            Cancel();
            return;
        }

        OnPropertyChanged(nameof(Advice));
    }

    private static IReadOnlyList<string> Read(IHotkeyChoice hotkey)
    {
        return hotkey.Current is { } current ? HotkeyText.GetKeys(current.Key, current.KeyModifiers) : [];
    }

    [RelayCommand]
    private void Change()
    {
        hotkey.Pause();
        _problem = null;
        Keys = [];
        IsRecording = true;
    }

    /// <summary>Goes back to the hotkey that is saved now, the old one or the new one.</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (IsRecording)
        {
            _problem = null;
            IsRecording = false;
            hotkey.Resume();
            Refresh();
        }
    }
}
