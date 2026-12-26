using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Windows;

/// <summary>Why a run ended.</summary>
public enum TypingEnd
{
    Typed,
    NotBroughtToFront,
    WindowClosed,
    OtherWindow,
    TitleChanged,
    KeyStillHeld,
    UserInput,
    RuleNotUsable,
    NoKeyForCharacter,
}

/// <param name="HasTyped">True when at least one key was sent.</param>
/// <param name="RuleProblem">What is wrong with the rule. It can name a placeholder, so it may be shown but not logged.</param>
public readonly record struct TypingResult(TypingEnd End, bool HasTyped, string? RuleProblem = null)
{
    /// <summary>One sentence for the user, or null when everything was typed.</summary>
    public string? Message
    {
        get
        {
            var reason = End switch
            {
                TypingEnd.Typed => null,
                TypingEnd.NotBroughtToFront => "Windows did not bring the wanted window to the front",
                TypingEnd.WindowClosed => "the wanted window was closed",
                TypingEnd.OtherWindow => "another window came to the front",
                TypingEnd.TitleChanged => "the title of the window changed",
                TypingEnd.KeyStillHeld => "a key or mouse button was still held down",
                TypingEnd.UserInput => "you pressed a key or a mouse button",
                TypingEnd.NoKeyForCharacter => "the keyboard of the window has no single key for a character that the rule presses with Ctrl, Alt, Shift or Windows",
                TypingEnd.RuleNotUsable => RuleProblem ?? "the rule cannot be used",
                _ => throw new InvalidOperationException(),
            };

            return reason is null ? null
                : HasTyped ? $"Only a part was typed, because {reason}."
                : $"Nothing was typed, because {reason}.";
        }
    }
}

/// <summary>
/// Types into one window and no other. Directly before every key it looks whether that window is still in front and
/// whether the user did something. If not all is well it stops for good and lets go of every key.
/// </summary>
/// <remarks>
/// Windows has no way to send a key to a window only if it is in front. A change in the moment between the look and the
/// key can therefore still take one key along, but not a second one. A dialog of the same program is another window. A
/// change of the field inside the window cannot be seen, so a click or key press of the user ends the run.
/// </remarks>
public sealed class AutoTyper(ITypingDesktop desktop)
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(25);
    private static readonly TimeSpan LongestWaitForWindow = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan LongestWaitForKeys = TimeSpan.FromSeconds(2);

    /// <summary>The window needs a moment before it takes keys.</summary>
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(250);

    /// <summary>Mouse buttons and the keys of real keyboards. Others, such as those of game pads, can be "down" for good.</summary>
    private static readonly byte[] UserKeys =
    [
        .. Range(0x01, 0x02), .. Range(0x04, 0x06), .. Range(0x08, 0x09), .. Range(0x0C, 0x0D), .. Range(0x10, 0x14),
        0x1B, .. Range(0x20, 0x39), .. Range(0x41, 0x5A), .. Range(0x5B, 0x5D), .. Range(0x60, 0x87), .. Range(0x90, 0x91),
        .. Range(0xA0, 0xB7), .. Range(0xBA, 0xC0), .. Range(0xDB, 0xDF), 0xE2,
    ];

    private int _isRunning;

    public ITypingDesktop Desktop => desktop;

    /// <summary>Starts a run, or returns null while another one is under way. Dispose it when the run is over.</summary>
    public IDisposable? TryStartRun()
    {
        return Interlocked.CompareExchange(ref _isRunning, 1, 0) == 0 ? new Run(this) : null;
    }

    private sealed class Run(AutoTyper typer) : IDisposable
    {
        public void Dispose() => Volatile.Write(ref typer._isRunning, 0);
    }

    /// <param name="target">The window that was in front when the user pressed the hotkey.</param>
    /// <param name="title">Its title at that moment.</param>
    /// <param name="keystrokes">What to type.</param>
    /// <param name="onWait">Hears once how long a run waits for a fresh one-time code. A key or a click stops the run then too.</param>
    public async Task<TypingResult> TypeAsync(TargetWindow target, string title, IKeystrokeProvider keystrokes, Action<TimeSpan>? onWait = null)
    {
        // Everything is worked out before the first key.
        EmulatedKeystroke[] items;
        try
        {
            items = [.. keystrokes.Provide()];
        }
        catch (SequenceException e)
        {
            return new TypingResult(TypingEnd.RuleNotUsable, HasTyped: false, e.Message);
        }

        if (await PrepareAsync(target, title).ConfigureAwait(false) is { } problem)
        {
            return new TypingResult(problem, HasTyped: false);
        }

        // Not before the user let go of the keys, because one of them can be Caps Lock. A rule that presses it wants its effect.
        var rulePressesCapsLock = items.Any(item => item.VirtualKey == (byte)VirtualKeys.CapsLock);
        var isCapsLockOn = !rulePressesCapsLock && desktop.IsCapsLockOn();
        if (!TryChooseKeys(items, target, isCapsLockOn))
        {
            return new TypingResult(TypingEnd.NoKeyForCharacter, HasTyped: false);
        }

        var keys = new Keys(desktop, target);
        try
        {
            for (var i = 0; i < items.Length; i++)
            {
                var isLast = i == items.Length - 1;
                if (items[i].CreateText is { } createText)
                {
                    await WaitForFreshTextAsync(keys, items[i], onWait).ConfigureAwait(false);
                    EmulatedKeystroke[] text = [.. KeystrokeSequence.FromText(createText())];
                    _ = TryChooseKeys(text, target, isCapsLockOn);
                    for (var j = 0; j < text.Length; j++)
                    {
                        await TypeAsync(keys, text[j], isLast && j == text.Length - 1, keystrokes.Configuration).ConfigureAwait(false);
                    }
                }
                else
                {
                    await TypeAsync(keys, items[i], isLast, keystrokes.Configuration).ConfigureAwait(false);
                }

                // A short press in a long pause can be missed, and it would turn round every letter after it.
                if (items[i].Delay is not null && !rulePressesCapsLock && desktop.IsCapsLockOn() != isCapsLockOn)
                {
                    throw new StopException(TypingEnd.UserInput);
                }
            }

            return new TypingResult(TypingEnd.Typed, keys.HasTyped);
        }
        catch (StopException stop)
        {
            return new TypingResult(stop.End, keys.HasTyped);
        }
        finally
        {
            keys.ReleaseAll();
        }
    }

    private async Task WaitForFreshTextAsync(Keys keys, EmulatedKeystroke item, Action<TimeSpan>? onWait)
    {
        if (item.GetWait?.Invoke() is not { } wait || wait <= TimeSpan.Zero)
        {
            return;
        }

        onWait?.Invoke(wait);

        // The second limit is for a clock that is set back meanwhile.
        for (var waited = TimeSpan.Zero; item.GetWait() > TimeSpan.Zero && waited < wait + TimeSpan.FromSeconds(1); waited += Step)
        {
            await desktop.Delay(Step).ConfigureAwait(false);
            keys.StopUnlessAllIsWell();
        }
    }

    /// <summary>
    /// Decides how each character is sent. A key of the keyboard layout of the window comes first, because consoles and
    /// remote desktops may pass on keys only. Where the key would give something else, the character itself is sent.
    /// False when the rule needs a key and there is none.
    /// </summary>
    private bool TryChooseKeys(EmulatedKeystroke[] items, TargetWindow target, bool isCapsLockOn)
    {
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is not { Character: { } character, AsKey: var needsKey })
            {
                continue;
            }

            if (desktop.FindKey(character, target, isCapsLockOn) is { } key && (key.GivesCharacter || needsKey))
            {
                items[i] = new EmulatedKeystroke { VirtualKey = key.VirtualKey, WithShift = key.WithShift };
            }
            else if (needsKey)
            {
                return false;
            }
        }

        return true;
    }

    private async Task<TypingEnd?> PrepareAsync(TargetWindow target, string title)
    {
        if (!desktop.Exists(target))
        {
            return TypingEnd.WindowClosed;
        }

        if (desktop.GetForeground() != target)
        {
            var accepted = desktop.BringToFront(target);
            if (!await WaitUntilAsync(() => desktop.GetForeground() == target, accepted ? LongestWaitForWindow : TimeSpan.Zero).ConfigureAwait(false))
            {
                return desktop.Exists(target) ? TypingEnd.NotBroughtToFront : TypingEnd.WindowClosed;
            }
        }

        // The hotkey is often still down, and a held Ctrl would turn letters into commands.
        if (!await WaitUntilAsync(() => !UserKeys.Any(key => desktop.GetKey(key).IsDown), LongestWaitForKeys).ConfigureAwait(false))
        {
            return TypingEnd.KeyStillHeld;
        }

        await desktop.Delay(SettleTime).ConfigureAwait(false);

        // Later on many programs change their title while they are typed into.
        return desktop.GetForeground() == target && desktop.GetTitle(target) != title ? TypingEnd.TitleChanged : null;
    }

    private async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan longest)
    {
        for (var waited = TimeSpan.Zero; ; waited += Step)
        {
            if (condition())
            {
                return true;
            }

            if (waited >= longest)
            {
                return false;
            }

            await desktop.Delay(Step).ConfigureAwait(false);
        }
    }

    private async Task TypeAsync(Keys keys, EmulatedKeystroke item, bool isLast, IKeystrokeConfiguration configuration)
    {
        if (item.VirtualKey is byte key)
        {
            var addShift = item.WithShift && !keys.IsShiftHeld;
            if (addShift)
            {
                keys.Press((byte)VirtualKeys.Shift);
            }

            if (item.DirectionType == EmulatedKeystrokeTypes.Up)
            {
                keys.Release(key);
            }
            else
            {
                keys.Press(key);
            }

            if (item.DirectionType == EmulatedKeystrokeTypes.Press)
            {
                await desktop.Delay(item.PressTime ?? configuration.PressKeyTime).ConfigureAwait(false);
                keys.Release(key);
            }

            if (!isLast)
            {
                await desktop.Delay(configuration.DelayBetweenKeystrokes).ConfigureAwait(false);
            }

            if (addShift)
            {
                keys.Release((byte)VirtualKeys.Shift);
            }
        }
        else if (item.Character is { } character)
        {
            keys.Type(character);
            if (!isLast)
            {
                // As much time as a key takes, so that slow programs keep up.
                await desktop.Delay(configuration.PressKeyTime + configuration.DelayBetweenKeystrokes).ConfigureAwait(false);
            }
        }
        else if (item.Delay is TimeSpan delay)
        {
            await desktop.Delay(delay).ConfigureAwait(false);
        }
    }

    private static IEnumerable<byte> Range(byte first, byte last) => Enumerable.Range(first, last - first + 1).Select(key => (byte)key);

    private sealed class StopException(TypingEnd end) : Exception
    {
        public TypingEnd End { get; } = end;
    }

    /// <summary>The keys of one run. The only way to send one.</summary>
    private sealed class Keys(ITypingDesktop desktop, TargetWindow target)
    {
        private readonly List<byte> _held = [];

        /// <summary>Our own keys show up in the state of the keyboard too, once more after they were let go.</summary>
        private readonly HashSet<byte> _sentSinceLastLook = [];

        public bool HasTyped { get; private set; }

        public bool IsShiftHeld => _held.Any(key => HeldKeys.WithoutSide(key) == (byte)VirtualKeys.Shift);

        public void Press(byte key)
        {
            StopUnlessAllIsWell();
            _held.Add(key);
            _sentSinceLastLook.UnionWith(HeldKeys.PressedWith(key));
            HasTyped = true;
            desktop.KeyDown(key);
        }

        /// <summary>Windows does not count this as a key of the keyboard, so nothing is held.</summary>
        public void Type(string character)
        {
            StopUnlessAllIsWell();
            HasTyped = true;
            desktop.TypeCharacter(character);
        }

        /// <summary>Letting go is always right, whichever window is in front.</summary>
        public void Release(byte key)
        {
            desktop.KeyUp(key);
            _held.RemoveAll(held => held == key);
        }

        public void ReleaseAll()
        {
            for (var i = _held.Count - 1; i >= 0; i--)
            {
                desktop.KeyUp(_held[i]);
            }

            _held.Clear();
        }

        public void StopUnlessAllIsWell()
        {
            StopIfUserActed();

            // Last of all, so that as little time as possible lies between this and the key.
            if (desktop.GetForeground() != target)
            {
                throw new StopException(desktop.Exists(target) ? TypingEnd.OtherWindow : TypingEnd.WindowClosed);
            }
        }

        private void StopIfUserActed()
        {
            var acted = false;
            foreach (var key in UserKeys)
            {
                var (isDown, wasPressed) = desktop.GetKey(key);
                acted |= (isDown || wasPressed) && !_sentSinceLastLook.Contains(HeldKeys.WithoutSide(key));
            }

            _sentSinceLastLook.Clear();
            _sentSinceLastLook.UnionWith(_held.SelectMany(HeldKeys.PressedWith));

            if (acted)
            {
                throw new StopException(TypingEnd.UserInput);
            }
        }
    }
}
