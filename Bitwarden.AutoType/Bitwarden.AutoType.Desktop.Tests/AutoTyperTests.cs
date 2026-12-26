using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Models;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>Types into a recorder. No key leaves the test.</summary>
public class AutoTyperTests
{
    private const byte Shift = (byte)VirtualKeys.Shift;
    private const byte Control = (byte)VirtualKeys.Control;
    private const byte LeftButton = (byte)VirtualKeys.LeftButton;

    private static readonly TargetWindow Wanted = new(1, 10, 100);
    private static readonly TargetWindow Other = new(2, 20, 200);
    private static readonly TargetWindow DialogOfTheSameProgram = new(3, 10, 100);

    // The keys "aB" and Tab, Shift held by the rule around "c", a pause, "d", and a character
    private static readonly EmulatedKeystroke[] Sequence =
    [
        new() { VirtualKey = 0x41 },
        new() { VirtualKey = 0x42, WithShift = true },
        new() { VirtualKey = 0x09 },
        new() { VirtualKey = Shift, DirectionType = EmulatedKeystrokeTypes.Down },
        new() { VirtualKey = 0x43 },
        new() { VirtualKey = Shift, DirectionType = EmulatedKeystrokeTypes.Up },
        new() { Delay = TimeSpan.FromSeconds(1) },
        new() { VirtualKey = 0x44 },
        new() { Character = "ß" },
    ];

    private const int AllDowns = 8;

    private readonly RecordingDesktop _desktop = new(Wanted);
    private readonly AutoTyper _typer;

    public AutoTyperTests() => _typer = new AutoTyper(_desktop);

    [Fact]
    public async Task EverythingIsTypedIntoTheWantedWindow()
    {
        var result = await TypeAsync();

        Assert.Equal(new TypingResult(TypingEnd.Typed, true), result);
        Assert.Null(result.Message);
        Assert.Equal("+41 -41 +10 +42 -42 -10 +09 -09 +10 +43 -43 -10 +44 -44 ß", _desktop.Log);
        AssertOnlyWantedWindowGotKeysAndNoneIsHeld();
    }

    [Fact]
    public async Task ChangeOfWindowBeforeAnyKeyStopsForGood()
    {
        for (var key = 0; key < AllDowns; key++)
        {
            foreach (var window in new[] { Other, DialogOfTheSameProgram, Wanted with { ProcessId = 11 }, default })
            {
                var desktop = new RecordingDesktop(Wanted);
                // The change comes in the pause before the key.
                desktop.OnDelay = () =>
                {
                    if (desktop.Downs.Count >= key)
                    {
                        desktop.Front = window;
                    }
                };

                var result = await new AutoTyper(desktop).TypeAsync(Wanted, "title", new Keystrokes(Sequence));

                Assert.Equal(TypingEnd.OtherWindow, result.End);
                Assert.All(desktop.Downs, down => Assert.Equal(Wanted, down.Window));
                Assert.InRange(desktop.Downs.Count, key, key + 1);
                Assert.Empty(desktop.Held);
            }
        }
    }

    [Fact]
    public async Task RefusedWindowGetsNothingAndNoOtherOneEither()
    {
        _desktop.Front = Other;
        _desktop.AllowsBringingToFront = false;

        var result = await TypeAsync();

        Assert.Equal(new TypingResult(TypingEnd.NotBroughtToFront, false), result);
        Assert.Equal("Nothing was typed, because Windows did not bring the wanted window to the front.", result.Message);
        Assert.Empty(_desktop.Downs);
    }

    [Fact]
    public async Task YesOfWindowsAloneIsNotEnough()
    {
        _desktop.Front = Other;
        _desktop.ReallyBringsToFront = false;

        Assert.Equal(TypingEnd.NotBroughtToFront, (await TypeAsync()).End);
        Assert.Empty(_desktop.Downs);
    }

    [Fact]
    public async Task WindowBehindTheListIsBroughtBack()
    {
        _desktop.Front = Other;

        Assert.Equal(TypingEnd.Typed, (await TypeAsync()).End);
        AssertOnlyWantedWindowGotKeysAndNoneIsHeld();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public async Task ClosedWindowStops(int afterKeys)
    {
        _desktop.OnDelay = () =>
        {
            if (_desktop.Downs.Count >= afterKeys)
            {
                (_desktop.Closed, _desktop.Front) = (true, Other);
            }
        };

        var result = await TypeAsync();

        Assert.Equal(TypingEnd.WindowClosed, result.End);
        Assert.Contains("was closed", result.Message);
        AssertOnlyWantedWindowGotKeysAndNoneIsHeld();
    }

    [Fact]
    public async Task ClosedWindowIsNoticedBeforeAnything()
    {
        (_desktop.Closed, _desktop.Front) = (true, Other);

        Assert.Equal(new TypingResult(TypingEnd.WindowClosed, false), await TypeAsync());
        Assert.Equal(Other, _desktop.Front);
    }

    [Theory]
    [InlineData(LeftButton)]
    [InlineData((byte)0x1B)]
    [InlineData((byte)VirtualKeys.CapsLock)]
    [InlineData((byte)0x58)]
    [InlineData(Control)]
    public async Task UserInputStopsEvenWhenItIsOverAlready(byte key)
    {
        for (var afterKeys = 1; afterKeys < AllDowns; afterKeys++)
        {
            foreach (var staysDown in new[] { true, false })
            {
                var desktop = new RecordingDesktop(Wanted);
                var isOver = false;
                desktop.OnDelay = () =>
                {
                    if (desktop.Downs.Count >= afterKeys && !isOver)
                    {
                        isOver = true;
                        desktop.UserPresses(key, staysDown);
                    }
                };

                var result = await new AutoTyper(desktop).TypeAsync(Wanted, "title", new Keystrokes(Sequence));

                Assert.Equal(TypingEnd.UserInput, result.End);
                Assert.Equal("Only a part was typed, because you pressed a key or a mouse button.", result.Message);
                Assert.InRange(desktop.Downs.Count, afterKeys, afterKeys + 1);
                Assert.Empty(desktop.Held);
            }
        }
    }

    [Fact]
    public async Task HeldHotkeyIsWaitedFor()
    {
        _desktop.UserPresses(Control, staysDown: true);
        _desktop.OnDelay = () =>
        {
            if (_desktop.Waited >= TimeSpan.FromSeconds(1.5))
            {
                _desktop.UserReleases(Control);
            }
        };

        Assert.Equal(TypingEnd.Typed, (await TypeAsync()).End);
    }

    [Fact]
    public async Task KeyHeldForMoreThanTwoSecondsStops()
    {
        _desktop.UserPresses(Control, staysDown: true);

        var result = await TypeAsync();

        Assert.Equal(new TypingResult(TypingEnd.KeyStillHeld, false), result);
        Assert.Equal(TimeSpan.FromSeconds(2), _desktop.Waited);
        Assert.Empty(_desktop.Downs);
    }

    [Fact]
    public async Task TitleIsComparedBeforeTheFirstKeyOnly()
    {
        _desktop.OnDelay = () => _desktop.Title = _desktop.Downs.Count > 0 ? "changed" : "title";
        Assert.Equal(TypingEnd.Typed, (await TypeAsync()).End);

        var desktop = new RecordingDesktop(Wanted) { Title = "another tab" };
        var result = await new AutoTyper(desktop).TypeAsync(Wanted, "title", new Keystrokes(Sequence));
        Assert.Equal(new TypingResult(TypingEnd.TitleChanged, false), result);
        Assert.Empty(desktop.Downs);
    }

    [Fact]
    public async Task KeysAreReleasedWhenSomethingBreaks()
    {
        _desktop.OnDelay = () =>
        {
            if (_desktop.Held.Contains(Shift))
            {
                throw new IOException();
            }
        };

        await Assert.ThrowsAsync<IOException>(() => TypeAsync());
        Assert.Empty(_desktop.Held);
    }

    [Fact]
    public async Task KeyThatTheRuleNeverReleasesIsReleasedAtTheEnd()
    {
        await _typer.TypeAsync(Wanted, "title", new Keystrokes([Sequence[3], Sequence[4]]));

        Assert.Empty(_desktop.Held);
    }

    [Fact]
    public async Task CharactersOfTheLayoutOfTheWindowAreOrdinaryKeys()
    {
        _desktop.Layout["x"] = new(0x58, false, true);
        _desktop.Layout["P"] = new(0x50, true, true);
        _desktop.Layout["0"] = new(0x30, false, true);

        var result = await TypeRuleAsync("x{PASSWORD}{ENTER}", "P0");

        Assert.Equal(TypingEnd.Typed, result.End);
        Assert.Equal("+58 -58 +10 +50 -50 -10 +30 -30 +0D -0D", _desktop.Log);
    }

    [Fact]
    public async Task OtherCharactersAreSentAsTheyAreInTheRightPlace()
    {
        _desktop.Layout["a"] = new(0x41, false, true);
        _desktop.Layout["^"] = new(0xDC, false, false); // a dead key

        await TypeRuleAsync("{PASSWORD}", "aß^a€a😀Яa");

        Assert.Equal("+41 -41 ß ^ +41 -41 € +41 -41 😀 Я +41 -41", _desktop.Log);
    }

    [Fact]
    public async Task LettersAreSentAsTheyAreWhileCapsLockIsOn()
    {
        _desktop.Layout["a"] = new(0x41, false, true);
        _desktop.Layout["B"] = new(0x42, true, true);
        _desktop.Layout["1"] = new(0x31, false, true);
        _desktop.UserPresses(Control, staysDown: true);
        _desktop.OnDelay = () =>
        {
            // The user presses Caps Lock while the run waits for the hotkey.
            _desktop.CapsLock = true;
            _desktop.UserReleases(Control);
        };

        Assert.Equal(TypingEnd.Typed, (await TypeRuleAsync("a{PASSWORD}", "aB1")).End);
        Assert.Equal("a a B +31 -31", _desktop.Log);
    }

    [Fact]
    public async Task CapsLockIsAskedAgainInEveryRun()
    {
        _desktop.Layout["a"] = new(0x41, false, true);

        await TypeRuleAsync("a");
        _desktop.CapsLock = true;
        await TypeRuleAsync("a");
        _desktop.CapsLock = false;
        await TypeRuleAsync("a");

        Assert.Equal("+41 -41 a +41 -41", _desktop.Log);
    }

    [Fact]
    public async Task ChangeOfCapsLockInAPauseStops()
    {
        _desktop.Layout["a"] = new(0x41, false, true);
        _desktop.OnDelay = () => _desktop.CapsLock = _desktop.Waited >= TimeSpan.FromSeconds(5);

        var result = await TypeRuleAsync("a{5000}{PASSWORD}", "a");

        Assert.Equal((TypingEnd.UserInput, "+41 -41"), (result.End, _desktop.Log));
    }

    [Theory]
    [InlineData("{CAPSLOCK}{PASSWORD}{CAPSLOCK}", "+14 -14 +41 -41 +14 -14")]
    [InlineData("{SHIFT:DOWN}{PASSWORD}{SHIFT:UP}", "+10 +41 -41 -10")]
    public async Task KeysThatTheRuleItselfPressesWorkOnValues(string sequence, string log)
    {
        _desktop.Layout["a"] = new(0x41, false, true);
        _desktop.CapsLock = sequence.Contains("CAPSLOCK");

        await TypeRuleAsync(sequence, "a");

        Assert.Equal(log, _desktop.Log);
    }

    [Fact]
    public async Task OneTimeCodeIsCalculatedWhenItIsItsTurn()
    {
        const string Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // of the examples in RFC 6238
        var clock = new TestClock(DateTimeOffset.FromUnixTimeSeconds(1111111079));
        _desktop.OnDelay = () => clock.SetWallClock(_desktop.Items.Count >= 1 && clock.GetUtcNow().ToUnixTimeSeconds() == 1111111079 ? TimeSpan.FromSeconds(30) : TimeSpan.Zero);
        var early = TotpHelper.GenerateTotpCode(Secret, DateTimeOffset.FromUnixTimeSeconds(1111111079).UtcDateTime);
        var late = TotpHelper.GenerateTotpCode(Secret, DateTimeOffset.FromUnixTimeSeconds(1111111109).UtcDateTime);
        Assert.NotEqual(early, late);

        await _typer.TypeAsync(Wanted, "title", new BitwardenKeystrokeSequence("a{TOTP}", null, new Cipher { Login = new() { Totp = Secret } }, value => value, clock));

        Assert.Equal("a" + late, string.Concat(_desktop.Items));
    }

    [Theory]
    [InlineData(2.0, true)]
    [InlineData(3.0, false)]
    public async Task CodeThatEndsInAMomentWaitsForTheNext(double secondsLeft, bool waits)
    {
        const string Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ"; // of the examples in RFC 6238
        var newPeriod = DateTimeOffset.FromUnixTimeSeconds(1111111080);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(newPeriod.AddSeconds(-secondsLeft));
        _desktop.OnDelay = () => clock.Advance(_desktop.Waited > TimeSpan.FromMilliseconds(250) ? TimeSpan.FromMilliseconds(25) : TimeSpan.Zero);
        var waited = new List<TimeSpan>();
        var sequence = new BitwardenKeystrokeSequence("{TOTP}", null, new Cipher { Login = new() { Totp = Secret } }, value => value, clock);

        var result = await _typer.TypeAsync(Wanted, "title", sequence, waited.Add);

        Assert.Equal(TypingEnd.Typed, result.End);
        Assert.Equal(waits ? [TimeSpan.FromSeconds(secondsLeft)] : [], waited);
        Assert.Equal(TotpHelper.GenerateTotpCode(Secret, (waits ? newPeriod : newPeriod.AddSeconds(-1)).UtcDateTime), string.Concat(_desktop.Items));
    }

    [Fact]
    public async Task UserStopsTheWaitForACode()
    {
        var item = new EmulatedKeystroke { CreateText = () => "1", GetWait = () => TimeSpan.FromSeconds(2) };
        var result = await _typer.TypeAsync(Wanted, "title", new Items(item), _ => _desktop.OnDelay = () => _desktop.UserPresses((byte)VirtualKeys.Escape, staysDown: false));
        Assert.Equal((TypingEnd.UserInput, false), (result.End, result.HasTyped));

        // A clock that stands still does not hold the run for ever.
        _desktop.OnDelay = null;
        Assert.Equal(TypingEnd.Typed, (await _typer.TypeAsync(Wanted, "title", new Items(item))).End);
    }

    private sealed class Items(params EmulatedKeystroke[] items) : IKeystrokeProvider
    {
        public IKeystrokeConfiguration Configuration { get; } = new DefaultKeystrokeConfiguration();

        public IEnumerable<EmulatedKeystroke> Provide() => items;
    }

    [Theory]
    [InlineData(10, 9)]
    [InlineData(2, 1)]
    [InlineData(2, 0)]
    public void CodeWithAVeryShortPeriodNeverWaitsForEver(int period, int second)
    {
        const string Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var address = $"otpauth://totp/x?secret={Secret}&period={period}";
        var wait = TotpHelper.GetWait(address, DateTime.UnixEpoch.AddSeconds(second));
        Assert.Equal(TimeSpan.FromSeconds(second == 9 ? 1 : 0), wait);
        Assert.Equal(TimeSpan.FromSeconds(period - second), TotpHelper.GetTimeLeft(address, DateTime.UnixEpoch.AddSeconds(second)));
    }

    [Fact]
    public async Task CharactersThatTheRulePressesWithCtrlAreKeysOfTheLayoutOfTheWindow()
    {
        _desktop.CapsLock = true;
        _desktop.Layout["a"] = new(0x51, false, true);
        _desktop.Layout["{"] = new(0x37, true, false);

        await TypeRuleAsync("a{CONTROL:DOWN}a{LEFTCURLYBRACE}{PASSWORD}{CONTROL:UP}a");

        Assert.Equal("a +11 +51 -51 +10 +37 -37 -10 p -11 a", _desktop.Log);
    }

    [Fact]
    public async Task CharacterWithoutAKeyStopsBeforeTheFirstKey()
    {
        var result = await TypeRuleAsync("a{CONTROL:DOWN}€{CONTROL:UP}");

        Assert.Equal(new TypingResult(TypingEnd.NoKeyForCharacter, false), result);
        Assert.Equal("", _desktop.Log);
    }

    [Fact]
    public async Task CtrlThatWindowsAddsToTheRightAltIsNotTheUser()
    {
        _desktop.Layout["q"] = new(0x51, false, true);

        Assert.Equal(TypingEnd.Typed, (await TypeRuleAsync("{RIGHTALT:DOWN}qq{RIGHTALT:UP}a{RIGHTALT}a")).End);
        Assert.Empty(_desktop.Held);
    }

    [Fact]
    public async Task RuleThatCannotBeUsedTypesNothingAndSaysWhy()
    {
        var sequence = new BitwardenKeystrokeSequence("ab{PASSWORD}", null, new Cipher(), value => value);

        var result = await _typer.TypeAsync(Wanted, "title", sequence);

        Assert.Equal((TypingEnd.RuleNotUsable, false), (result.End, result.HasTyped));
        Assert.Equal("Nothing was typed, because the login has no password.", result.Message);
        Assert.Empty(_desktop.Downs);
    }

    [Fact]
    public async Task LongTextHasNoTimeLimit()
    {
        var result = await _typer.TypeAsync(Wanted, "title", new Keystrokes([.. Enumerable.Repeat(Sequence[0], 1000)]));

        Assert.Equal(TypingEnd.Typed, result.End);
        Assert.Equal(1000, _desktop.Downs.Count);
    }

    [Fact]
    public void OnlyOneRunAtATime()
    {
        var run = _typer.TryStartRun();
        Assert.NotNull(run);
        Assert.Null(_typer.TryStartRun());

        run.Dispose();
        using var next = _typer.TryStartRun();
        Assert.NotNull(next);
    }

    [Fact]
    public void EveryEndHasOneSentence()
    {
        var texts = Enum.GetValues<TypingEnd>().Where(end => end != TypingEnd.Typed)
            .SelectMany(end => new[] { new TypingResult(end, true).Message, new TypingResult(end, false).Message }).ToList();

        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.All(texts, text => Assert.Matches(@"^[A-Z][^.!?]*\.$", text));
    }

    private Task<TypingResult> TypeRuleAsync(string sequence, string password = "p")
    {
        var cipher = new Cipher { Login = new() { Password = password } };
        return _typer.TypeAsync(Wanted, "title", new BitwardenKeystrokeSequence(sequence, null, cipher, value => value));
    }

    private Task<TypingResult> TypeAsync() => _typer.TypeAsync(Wanted, "title", new Keystrokes(Sequence));

    private void AssertOnlyWantedWindowGotKeysAndNoneIsHeld()
    {
        Assert.All(_desktop.Downs, down => Assert.Equal(Wanted, down.Window));
        Assert.Empty(_desktop.Held);
    }

    private sealed class Keystrokes(EmulatedKeystroke[] items) : IKeystrokeProvider
    {
        public IKeystrokeConfiguration Configuration { get; } = new DefaultKeystrokeConfiguration();

        public IEnumerable<EmulatedKeystroke> Provide() => items;
    }

    private sealed class RecordingDesktop(TargetWindow front) : ITypingDesktop
    {
        private readonly HashSet<byte> _down = [];
        private readonly HashSet<byte> _pressedSinceLastCall = [];
        private readonly List<string> _log = [];

        public TargetWindow Front { get; set; } = front;
        public string Title { get; set; } = "title";
        public bool Closed { get; set; }
        public bool AllowsBringingToFront { get; set; } = true;
        public bool ReallyBringsToFront { get; set; } = true;
        public Action? OnDelay { get; set; }
        public TimeSpan Waited { get; private set; }
        public List<(byte Key, TargetWindow Window)> Downs { get; } = [];
        public HashSet<byte> Held { get; } = [];
        public IReadOnlyList<string> Items => _log;
        public string Log => string.Join(' ', _log);
        public Dictionary<string, CharacterKey> Layout { get; } = [];
        public bool CapsLock { get; set; }

        public TargetWindow GetForeground() => Front;

        public string GetTitle(TargetWindow window) => Title;

        public bool Exists(TargetWindow window) => !(Closed && window == Wanted);

        public bool BringToFront(TargetWindow window)
        {
            if (AllowsBringingToFront && ReallyBringsToFront)
            {
                Front = window;
            }

            return AllowsBringingToFront;
        }

        public (bool IsDown, bool WasPressed) GetKey(byte virtualKey)
        {
            return (_down.Contains(virtualKey), _pressedSinceLastCall.Remove(virtualKey));
        }

        public void KeyDown(byte virtualKey)
        {
            _log.Add($"+{virtualKey:X2}");
            Downs.Add((virtualKey, Front));
            Held.Add(virtualKey);
            SetDown(virtualKey);
            if (virtualKey == Shift)
            {
                SetDown(0xA0); // Windows reports the left key too
            }

            if (virtualKey == (byte)VirtualKeys.RightMenu)
            {
                // AltGr
                SetDown((byte)VirtualKeys.Menu);
                SetDown(Control);
                SetDown((byte)VirtualKeys.LeftControl);
            }
        }

        public void TypeCharacter(string character)
        {
            _log.Add(character);
            Downs.Add(((byte)VirtualKeys.Packet, Front));
        }

        public bool IsCapsLockOn() => CapsLock;

        public CharacterKey? FindKey(string character, TargetWindow window, bool isCapsLockOn)
        {
            return window == Wanted && Layout.TryGetValue(character, out var key)
                ? key with { GivesCharacter = key.GivesCharacter && !(isCapsLockOn && char.IsLetter(character[0])) }
                : null;
        }

        public void KeyUp(byte virtualKey)
        {
            _log.Add($"-{virtualKey:X2}");
            Held.Remove(virtualKey);
            _down.Remove(virtualKey);
            if (virtualKey == Shift)
            {
                _down.Remove(0xA0);
            }

            if (virtualKey == (byte)VirtualKeys.RightMenu)
            {
                _down.ExceptWith([(byte)VirtualKeys.Menu, Control, (byte)VirtualKeys.LeftControl]);
            }
        }

        public void UserPresses(byte key, bool staysDown)
        {
            SetDown(key);
            if (!staysDown)
            {
                _down.Remove(key);
            }
        }

        public void UserReleases(byte key) => _down.Remove(key);

        public Task Delay(TimeSpan time)
        {
            Waited += time;
            OnDelay?.Invoke();
            return Task.CompletedTask;
        }

        private void SetDown(byte key)
        {
            _down.Add(key);
            _pressedSinceLastCall.Add(key);
        }
    }
}
