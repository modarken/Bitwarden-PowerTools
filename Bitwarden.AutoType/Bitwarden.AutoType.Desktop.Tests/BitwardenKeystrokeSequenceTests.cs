using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Bitwarden.Core.Crypto;
using Bitwarden.Core.Models;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>From the sequence of a rule and a made-up login to what is typed.</summary>
public class BitwardenKeystrokeSequenceTests
{
    [Theory]
    [InlineData("{LEFTSHIFT}", VirtualKeys.LeftShift)]
    [InlineData("{RIGHTSHIFT}", VirtualKeys.RightShift)]
    [InlineData("{PRINTSCREEN}", VirtualKeys.Snapshot)]
    [InlineData("{pgdown}", VirtualKeys.Next)]
    [InlineData("{VK54}", VirtualKeys.N6)]
    public void NamesStandForTheirKey(string sequence, VirtualKeys key)
    {
        Assert.Equal((byte)key, Assert.Single(Provide(sequence)).VirtualKey);
    }

    /// <summary>In the first run in a program no press of the hotkey ends with Enter.</summary>
    [Theory]
    [InlineData("{USERNAME}{TAB}{PASSWORD}{ENTER}", "{USERNAME}{TAB}{PASSWORD}")]
    [InlineData("{USERNAME}{ENTER}{NEXT}{PASSWORD}{ENTER}", "{USERNAME}{NEXT}{PASSWORD}")]
    [InlineData("{PASSWORD}{ENTER}{DELAY=500}", "{PASSWORD}")]
    [InlineData("{PASSWORD}{ ENTER }", "{PASSWORD}")]
    [InlineData("{PASSWORD}{VK13}", "{PASSWORD}")]
    [InlineData("{PASSWORD}{ENTER} ", "{PASSWORD}")]
    [InlineData("{PASSWORD}{500}{enter:100} {ENTER}{SPACE}{DELAY=5}", "{PASSWORD}{500}")]
    [InlineData("{PASSWORD}{ENTER:DOWN}{500}{ENTER:UP}", "{PASSWORD}")]
    [InlineData("{PASSWORD}{CONTROL:DOWN}{ENTER}{CONTROL:UP}", "{PASSWORD}{CONTROL:DOWN}{CONTROL:UP}")]
    [InlineData("{PASSWORD}\r\n", "{PASSWORD}")]
    [InlineData("{ENTER} abc \n ", "{ENTER} abc ")]
    [InlineData("{USERNAME}{ENTER}{DELAY=900}{PASSWORD}{ENTER}", "{USERNAME}{ENTER}{DELAY=900}{PASSWORD}")]
    [InlineData("{PASSWORD}{ENTER}{CLEARFIELD}", "{PASSWORD}{ENTER}{CLEARFIELD}")]
    [InlineData("{PASSWORD} {500}", "{PASSWORD} {500}")]
    [InlineData("{ENTER}", "")]
    [InlineData("", "")]
    public void TheEnterAtTheEndOfAPressCanBeLeftOut(string sequence, string expected)
    {
        Assert.Equal(expected, SequenceParser.WithoutEnter(sequence));
        Assert.Equal(expected.Contains("{ENTER}", StringComparison.Ordinal), SequenceParser.HasEnter(expected));
    }

    [Theory]
    [InlineData("{500}", 500)]
    [InlineData("{6}", 6)]
    [InlineData("{DELAY=0}", 0)]
    [InlineData("{DELAY=1}", 1)]
    [InlineData("{DELAY=1000}", 1000)]
    [InlineData("{delay=5}", 5)]
    public void NumbersArePausesAndNeverAValueOfTheLogin(string sequence, int milliseconds)
    {
        var item = Assert.Single(Provide(sequence, Login));

        Assert.Equal(new EmulatedKeystroke { Delay = TimeSpan.FromMilliseconds(milliseconds) }, item);
    }

    [Theory]
    [InlineData("{ENTER:100}", EmulatedKeystrokeTypes.Press, 100)]
    [InlineData("{enter:press}", EmulatedKeystrokeTypes.Press, null)]
    [InlineData("{ENTER:Down}", EmulatedKeystrokeTypes.Down, null)]
    [InlineData("{ENTER:UP}", EmulatedKeystrokeTypes.Up, null)]
    public void KeysCanBeHeld(string sequence, EmulatedKeystrokeTypes type, int? milliseconds)
    {
        var item = Assert.Single(Provide(sequence));

        Assert.Equal((byte)VirtualKeys.Return, item.VirtualKey);
        Assert.Equal((type, milliseconds), (item.DirectionType, (int?)item.PressTime?.TotalMilliseconds));
    }

    [Theory]
    [InlineData("{ USERNAME }", "{USERNAME}")]
    [InlineData("{PASSWORD }", "{PASSWORD}")]
    [InlineData("{ TAB }", "{TAB}")]
    [InlineData("{TAB: 500}", "{TAB:500}")]
    [InlineData("{TAB:500 }", "{TAB:500}")]
    [InlineData("{TAB:+50}", "{TAB:50}")]
    [InlineData("{SHIFT: down}", "{SHIFT:DOWN}")]
    [InlineData("{VK 13}", "{VK13}")]
    [InlineData("{ENTER:}", "{ENTER}")]
    [InlineData("{ 500 }", "{500}")]
    [InlineData("{+500}", "{500}")]
    [InlineData("{ DELAY= 500}", "{DELAY=500}")]
    public void HarmlessSpellingsMeanTheSame(string sequence, string clean)
    {
        Assert.Equal(Provide(clean, Login), Provide(sequence, Login));
        Assert.True(AutoTypeAuthoringValidator.ValidateSequence(sequence).IsValid);
    }

    [Fact]
    public void SpacesInTheNameOfAFieldCount()
    {
        var cipher = new Cipher { Fields = [new() { Name = "pin", Value = "1" }, new() { Name = " pin", Value = "2" }] };

        Assert.Equal("2", Assert.Single(Provide("{FIELD: pin}", cipher)).Character);
    }

    [Theory]
    [InlineData("{0}", "NAME", 0)]
    [InlineData("{1}", "USERNAME", 1)]
    [InlineData("{2}", "PASSWORD", 2)]
    [InlineData("{3}", "URL", 3)]
    [InlineData("{4}", "NOTES", 4)]
    [InlineData("{5}", "TOTP", 5)]
    [InlineData("{ 1 }", "USERNAME", 1)]
    [InlineData("{+1}", "USERNAME", 1)]
    public void NumberThatWasAValueTypesNothingAndSaysWhatToWrite(string token, string name, int number)
    {
        var problem = $"the rule has {token}, which stood for {{{name}}} in older versions; write that, or {{DELAY={number}}} for a pause";

        Assert.Equal(problem, Assert.Throws<SequenceException>(() => Provide(token + "{TAB}{PASSWORD}{ENTER}", Login)).Message);
        Assert.Equal($"Nothing would be typed, because {problem}.", AutoTypeAuthoringValidator.ValidateSequence(token).Summary);
    }

    [Theory]
    [InlineData("{CTRL}")]
    [InlineData("{PASSWRD}")]
    [InlineData("{}")]
    [InlineData("{-5}")]
    [InlineData("{DELAY=}")]
    [InlineData("{DELAY=1s}")]
    [InlineData("{99999999999}")]
    [InlineData("{ENTER:long}")]
    [InlineData("{ENTER:1:2}")]
    [InlineData("{FIELD:}")]
    [InlineData("{VK0}")]
    [InlineData("{VK256}")]
    public void UnknownPlaceholderTypesNothingAndIsNamed(string token)
    {
        var failure = Assert.Throws<SequenceException>(() => Provide($"a{token}b", Login));

        Assert.Equal($"the rule has {token}, which VaultHand does not know", failure.Message);
        Assert.False(AutoTypeAuthoringValidator.ValidateSequence(token).IsValid);
    }

    [Fact]
    public void LineBreaksAndTabsAreKeys()
    {
        var items = Provide("{NOTES}", new Cipher { Notes = "a\r\nb\nc\td" });

        Assert.Equal(["a", null, "b", null, "c", null, "d"], items.Select(item => item.Character));
        Assert.Equal([0x0D, 0x0D, 0x09], items.Where(item => item.Character is null).Select(item => (int)item.VirtualKey!));
    }

    [Theory]
    [InlineData("{USERNAME}{TAB}{PASSWORD}", "the login has no username")]
    [InlineData("{PASSWORD}", "the login has no password")]
    [InlineData("{URL}", "the login has no address")]
    [InlineData("{TOTP}", "the login has no one-time code")]
    [InlineData("{FIELD:pin}", "the login has no field \"pin\"")]
    [InlineData("{CUSTOM:empty}", "the login has no field \"empty\"")]
    [InlineData("{CUSTOM:broken}", "the field \"broken\" of the login could not be read")]
    public void MissingValueTypesNothingAndIsNamed(string sequence, string reason)
    {
        var cipher = new Cipher { Fields = [new() { Name = "empty" }, new() { Name = "broken", Value = "?" }] };

        Assert.Equal(reason, Assert.Throws<SequenceException>(() => Provide(sequence, cipher)).Message);
    }

    [Fact]
    public void ReasonOfAOneTimeCodeIsPassedOn()
    {
        var cipher = new Cipher { Login = new() { Totp = "steam://x" } };

        Assert.Contains("Steam", Assert.Throws<SequenceException>(() => Provide("{TOTP}", cipher)).Message);
    }

    [Fact]
    public void ComposerKnowsWhatTypingKnows()
    {
        Assert.All(new[] { "{NAME}{USERNAME}{PASSWORD}{URL}{NOTES}{TOTP}", "{FIELD:a b}", "{LEFTCURLYBRACE}{RIGHTCURLYBRACE}", "a}b{c", "{500}{DELAY=500}{F12}{VK54:10}" },
            sequence => Assert.True(AutoTypeAuthoringValidator.ValidateSequence(sequence).IsValid));
    }

    [Fact]
    public void ClearsTheFieldLikeAPersonWould()
    {
        Assert.Equal([(0x11, EmulatedKeystrokeTypes.Down), (0x41, EmulatedKeystrokeTypes.Press), (0x11, EmulatedKeystrokeTypes.Up), (0x2E, EmulatedKeystrokeTypes.Press)],
            Provide("{ClearField}").Select(item => ((int)item.VirtualKey!, item.DirectionType)));
        Assert.True(AutoTypeAuthoringValidator.ValidateSequence("{CLEARFIELD}{USERNAME}{NEXT}{PASSWORD}").IsValid);
    }

    [Theory]
    [InlineData("ab", "ab")]
    [InlineData("a{NEXT}b{next}c", "a|b|c")]
    [InlineData("{NEXT}a{NEXT}{NEXT}b{NEXT}", "a|b")]
    [InlineData("{NEXT}", "")]
    public void NextCutsTheSequence(string sequence, string expected)
    {
        var presses = SequenceParser.ParsePresses(sequence);
        Assert.Equal(expected, string.Join('|', presses.Select(press => string.Concat(press.Cast<SequencePart.Text>().Select(text => text.Value)))));
    }

    [Fact]
    public void PreviousPasswordIsTheNewestOldOne()
    {
        var cipher = new Cipher
        {
            PasswordHistory = [new() { Password = "older", LastUsedDate = new(2024, 1, 1) }, new() { Password = "x", LastUsedDate = new(2025, 1, 1) }, new() { LastUsedDate = new(2026, 1, 1) }],
        };
        SequencePart[] sequence = [new SequencePart.Login(LoginValue.PreviousPassword)];
        Assert.Equal("x", Assert.Single(new BitwardenKeystrokeSequence(sequence, null, cipher, text => text).Provide()).Character);
        Assert.Throws<SequenceException>(() => new BitwardenKeystrokeSequence(sequence, null, new Cipher(), text => text).Provide());
    }

    /// <summary>The first run in a program has no Enter, and a line break at the end of a password would be one.</summary>
    [Fact]
    public void ALineBreakAtTheEndOfAValueIsNotTyped()
    {
        var cipher = new Cipher { Login = new() { Username = "u\n", Password = "\r\n" }, Fields = [new() { Name = "pin", Value = "7\r\n" }] };
        Assert.Equal("u", Assert.Single(Provide("{USERNAME}", cipher)).Character);
        Assert.Equal("7", Assert.Single(Provide("{FIELD:pin}", cipher)).Character);
        Assert.Equal("the login has no password", Assert.Throws<SequenceException>(() => Provide("{PASSWORD}", cipher)).Message);
    }

    [Fact]
    public void DamagedFieldsDoNotHideTheOthers()
    {
        byte[] key = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];
        string Encrypt(string text) => VaultRulesTests.Encrypt(System.Text.Encoding.UTF8.GetBytes(text), key);
        var cipher = new Cipher
        {
            Login = new() { Password = "2.no base64|x|x" },
            Fields = [null!, new() { Value = "?" }, new() { Name = "" }, new() { Name = "?" }, new() { Name = "2.AAAA|AAAA" }, new() { Name = "2.no base64|x|x" }, new() { Name = Encrypt("pin"), Value = Encrypt("7") }],
        };

        IEnumerable<EmulatedKeystroke> Provide(string sequence) => new BitwardenKeystrokeSequence(sequence, null, cipher, s => BitwardenCrypto.DecryptEntry(s, key)).Provide();

        Assert.Equal("7", Assert.Single(Provide("{FIELD:pin}")).Character);
        Assert.Equal("the password of the login could not be read", Assert.Throws<SequenceException>(() => Provide("{PASSWORD}")).Message);
    }

    private static readonly Cipher Login = new() { Name = "n", Login = new() { Username = "u", Password = "p" } };

    private static EmulatedKeystroke[] Provide(string sequence, Cipher? cipher = null)
    {
        return [.. new BitwardenKeystrokeSequence(sequence, null, cipher ?? new Cipher(), value => value == "?" ? null : value).Provide()];
    }
}
