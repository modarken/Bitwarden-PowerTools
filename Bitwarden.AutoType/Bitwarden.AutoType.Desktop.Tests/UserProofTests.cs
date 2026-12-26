using System.Security.Cryptography;
using System.Windows.Controls;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.AutoType.Desktop.Windows;
using Bitwarden.Core.Crypto;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Windows.Security.Credentials.UI;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>
/// The two questions before typing. No question of Windows is ever shown here: every answer comes from a stand-in. All
/// passwords are made up.
/// </summary>
public class UserProofTests
{
    private const string Password = "Käse & Brot 1";
    private static readonly byte[] Key = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];
    private static readonly ProofRequest New = new("Harbour VPN", "harbourvpn", "Harbour VPN", IsMarked: false);
    private static readonly ProofRequest Marked = new("Warehouse stock, manager", "stockctl", "Stock Control 12", IsMarked: true);

    private readonly FakeTimeProvider _clock = new();
    private readonly LogRecorder _log = new();
    private readonly Calls _calls = new();
    private readonly Screen _screen = new();
    private readonly UserProof _proof;
    private MasterPasswordFacts? _facts = Facts();

    public UserProofTests() => _proof = new UserProof(new WindowsConsent(_calls, _clock, _log), _screen, () => _facts, _clock);

    [Theory]
    [InlineData(2)]
    [InlineData(0)] // the form of very old accounts, without a check of its own
    public void OnlyTheRightPasswordIsRight(int type)
    {
        var facts = Facts(type);
        Assert.Equal(MasterPasswordAnswer.Right, MasterPasswordCheck.Check(Password, facts));
        Assert.All(new[] { "", " ", "Kase & Brot 1", "K?se & Brot 1", Password + " ", Password.ToUpperInvariant() },
            wrong => Assert.Equal(MasterPasswordAnswer.Wrong, MasterPasswordCheck.Check(wrong, facts)));

        // Another number of rounds or another address gives another key.
        Assert.Equal(MasterPasswordAnswer.Wrong, MasterPasswordCheck.Check(Password, facts with { Iterations = 1001 }));
        Assert.Equal(MasterPasswordAnswer.Wrong, MasterPasswordCheck.Check(Password, facts with { Email = "other@example.com" }));
        Assert.Equal(MasterPasswordAnswer.Right, MasterPasswordCheck.Check(Password, facts with { Email = " User@Example.com " }));

        // It opens, but it is not the key that is in use.
        Assert.Equal(MasterPasswordAnswer.Wrong, MasterPasswordCheck.Check(Password, facts with { Key = new byte[64] }));
    }

    [Fact]
    public void WithoutAllPartsThereIsNoCheck()
    {
        var facts = Facts();
        Assert.All(new[]
        {
            null, facts with { ProtectedKey = "" }, facts with { ProtectedKey = "2." }, facts with { ProtectedKey = "2.AAAA|AAAA" }, facts with { ProtectedKey = "2.?|?|?" },
            facts with { ProtectedKey = "4" + facts.ProtectedKey[1..] }, facts with { Key = [] }, facts with { Iterations = 0 }, facts with { Email = "" },
        }, broken =>
        {
            Assert.False(MasterPasswordCheck.CanCheck(broken));
            Assert.Equal(MasterPasswordAnswer.CannotCheck, MasterPasswordCheck.Check(Password, broken));
        });
    }

    [Theory]
    [InlineData(UserConsentVerificationResult.Verified, Proof.Given)]
    [InlineData(UserConsentVerificationResult.Canceled, Proof.Refused)]
    [InlineData(UserConsentVerificationResult.RetriesExhausted, Proof.Refused)]
    public async Task WindowsAnswers(UserConsentVerificationResult answer, Proof expected)
    {
        _calls.Request = _ => Task.FromResult(answer);
        Assert.Equal(expected, await _proof.AskAsync(New, default));
        Assert.Empty(_screen.Questions);
        Assert.Equal("VaultHand wants to type “Harbour VPN” into the program harbourvpn for the first time.", _calls.Message);
        Assert.Equal(Screen.Owner, _calls.Owner);
    }

    [Theory]
    [InlineData(UserConsentVerificationResult.DeviceNotPresent, true)]
    [InlineData(UserConsentVerificationResult.NotConfiguredForUser, true)]
    [InlineData(UserConsentVerificationResult.DisabledByPolicy, true)]
    [InlineData(UserConsentVerificationResult.DeviceBusy, false)]
    [InlineData((UserConsentVerificationResult)99, false)]
    public async Task WhereWindowsCannotAskTheMasterPasswordCounts(UserConsentVerificationResult answer, bool isNotSetUp)
    {
        _calls.Request = _ => Task.FromResult(answer);
        await AssertMasterPasswordIsAsked(isNotSetUp);
    }

    [Theory]
    [InlineData(UserConsentVerifierAvailability.DeviceNotPresent, true)]
    [InlineData(UserConsentVerifierAvailability.NotConfiguredForUser, true)]
    [InlineData(UserConsentVerifierAvailability.DisabledByPolicy, true)]
    [InlineData(UserConsentVerifierAvailability.DeviceBusy, false)]
    [InlineData((UserConsentVerifierAvailability)99, false)]
    public async Task WindowsIsNotAskedWhenItCannot(UserConsentVerifierAvailability available, bool isNotSetUp)
    {
        _calls.Check = _ => Task.FromResult(available);
        _calls.Request = _ => throw new InvalidOperationException("must not be asked");
        await AssertMasterPasswordIsAsked(isNotSetUp);
    }

    [Fact]
    public async Task ErrorOfWindowsIsNoYes()
    {
        _calls.Request = _ => throw new System.Runtime.InteropServices.COMException("no interface");
        await AssertMasterPasswordIsAsked(isNotSetUp: false);

        _calls.Check = _ => throw new TypeLoadException();
        await AssertMasterPasswordIsAsked(isNotSetUp: false);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SilenceOfWindowsEndsAndALateYesCountsForNothing(bool inCheck)
    {
        var check = new TaskCompletionSource<UserConsentVerifierAvailability>();
        var request = new TaskCompletionSource<UserConsentVerificationResult>();
        CancellationToken token = default;
        if (inCheck)
        {
            _calls.Check = t => { token = t; return check.Task; };
        }
        else
        {
            _calls.Request = t => { token = t; return request.Task; };
        }

        _screen.Answer = _ => Task.FromResult<MasterPasswordAnswer?>(null);
        var asked = _proof.AskAsync(New, default);
        var longest = inCheck ? WindowsConsent.LongestCheck : WindowsConsent.LongestQuestion;
        _clock.Advance(longest - TimeSpan.FromMilliseconds(1));
        Assert.False(asked.IsCompleted);
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        Assert.Equal(Proof.Refused, await asked.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.True(token.IsCancellationRequested); // the question leaves the screen
        Assert.Single(_screen.Questions);
        request.TrySetResult(UserConsentVerificationResult.Verified);
        check.TrySetResult(UserConsentVerifierAvailability.Available);
        Assert.Single(_screen.Questions);
    }

    [Fact]
    public async Task MarkedLoginAsksOnlyForTheMasterPassword()
    {
        _calls.Check = _ => throw new InvalidOperationException("must not be asked");
        _screen.Answer = async question => await question.Check(Password);
        Assert.Equal(Proof.Given, await _proof.AskAsync(Marked, default));
        Assert.Equal("You marked “Warehouse stock, manager” in Bitwarden, so that it asks each time. It goes into “Stock Control 12”.", Assert.Single(_screen.Questions).Text);
        Assert.Empty(_log.Lines);
    }

    [Fact]
    public async Task ThreeWrongAnswersCloseTheBoxForThirtySeconds()
    {
        _screen.Answer = async question =>
        {
            for (var i = 1; i <= UserProof.MostWrongAnswers; i++)
            {
                Assert.True(question.MayTryAgain());
                Assert.Equal(MasterPasswordAnswer.Wrong, await question.Check("wrong"));
            }

            Assert.False(question.MayTryAgain());
            return MasterPasswordAnswer.Wrong;
        };
        Assert.Equal(Proof.MustWait, await _proof.AskAsync(Marked, default));
        Assert.Equal(UserProof.WaitAfterWrongAnswers, _proof.Wait);

        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Equal(Proof.MustWait, await _proof.AskAsync(Marked, default));
        Assert.Single(_screen.Questions);

        _clock.Advance(TimeSpan.FromSeconds(1));
        _screen.Answer = async question => await question.Check(Password);
        Assert.Equal(Proof.Given, await _proof.AskAsync(Marked, default));
        Assert.DoesNotContain(_log.Lines, line => line.Contains("wrong") || line.Contains(Password));
    }

    [Fact]
    public async Task WithoutTheKeyNobodyIsAskedAndNothingIsTyped()
    {
        _facts = null;
        Assert.Equal(Proof.CannotCheck, await _proof.AskAsync(Marked, default));
        _calls.Request = _ => Task.FromResult(UserConsentVerificationResult.DeviceBusy);
        Assert.Equal(Proof.CannotCheck, await _proof.AskAsync(New, default));
        Assert.Empty(_screen.Questions);
    }

    [Fact]
    public async Task BoxStaysOpenUntilTheAnswerIsRightOrTheTriesAreOver()
    {
        var wrong = 0;
        var model = new MasterPasswordViewModel(new MasterPasswordQuestion("Heading", "Text",
            password => Task.FromResult(password == Password ? MasterPasswordAnswer.Right : MasterPasswordAnswer.Wrong), () => ++wrong < 3));
        var answers = new List<MasterPasswordAnswer?>();
        model.Finished += (_, answer) => answers.Add(answer);

        await model.TryAsync("wrong");
        Assert.True(model.WasWrong);
        Assert.Empty(answers);
        await model.TryAsync(Password);
        Assert.False(model.WasWrong);
        model.Cancel();
        Assert.Equal([MasterPasswordAnswer.Right], answers);

        model = new MasterPasswordViewModel(new MasterPasswordQuestion("", "", _ => throw new InvalidOperationException(), () => true));
        model.Finished += (_, answer) => answers.Add(answer);
        await model.TryAsync("x");
        Assert.Equal(MasterPasswordAnswer.CannotCheck, answers[^1]);
    }

    [Fact]
    public void Pictures()
    {
        void Draw(string name, MasterPasswordQuestion question, bool isWrong = false) => Ui.Draw($"ask-{name}", () =>
        {
            var model = new MasterPasswordViewModel(question) { WasWrong = isWrong };
            var view = new MasterPasswordView(model);
            if (!isWrong)
            {
                ((PasswordBox)view.FindName("Password")).Password = "made up";
            }

            return view;
        });

        _calls.Request = _ => Task.FromResult(UserConsentVerificationResult.NotConfiguredForUser);
        _ = _proof.AskAsync(New, default);
        _ = _proof.AskAsync(Marked, default);
        Draw("master-new", _screen.Questions[0]);
        Draw("master", _screen.Questions[1]);
        Draw("wrong", _screen.Questions[1], isWrong: true);
        Draw("long", new MasterPasswordQuestion("Type your master password", $"You marked “{new string('W', 90)}” in Bitwarden, so that it asks each time.", _screen.Questions[0].Check, () => true));
    }

    private async Task AssertMasterPasswordIsAsked(bool isNotSetUp)
    {
        _screen.Questions.Clear();
        _screen.Answer = async question => await question.Check(Password);
        Assert.Equal(Proof.Given, await _proof.AskAsync(New, default));
        var question = Assert.Single(_screen.Questions);
        Assert.Equal("Is it you?", question.Heading);
        Assert.Equal(isNotSetUp, question.Text.Contains("Your Windows has no PIN or fingerprint set up"));

        _screen.Answer = _ => Task.FromResult<MasterPasswordAnswer?>(null);
        Assert.Equal(Proof.Refused, await _proof.AskAsync(New, default));
    }

    private static MasterPasswordFacts Facts(int type = 2)
    {
        const string Email = "user@example.com";
        const int Iterations = 1000;
        var masterKey = BitwardenCrypto.DeriveMasterKey(Password, Email, Iterations);
        var stretched = BitwardenCrypto.StretchKey(masterKey);
        var iv = new byte[16];
        using var aes = Aes.Create();
        aes.Key = type == 0 ? masterKey : stretched[..32];
        var data = aes.EncryptCbc(Key, iv);
        var parts = $"{type}.{Convert.ToBase64String(iv)}|{Convert.ToBase64String(data)}";
        return new MasterPasswordFacts(Email, Iterations,
            type == 0 ? parts : $"{parts}|{Convert.ToBase64String(HMACSHA256.HashData(stretched[32..], (byte[])[.. iv, .. data]))}", Key);
    }

    private sealed class Calls : IConsentCalls
    {
        public Func<CancellationToken, Task<UserConsentVerifierAvailability>> Check { get; set; } = _ => Task.FromResult(UserConsentVerifierAvailability.Available);

        public Func<CancellationToken, Task<UserConsentVerificationResult>> Request { get; set; } = _ => Task.FromResult(UserConsentVerificationResult.Verified);

        public string? Message { get; private set; }

        public IntPtr Owner { get; private set; }

        public Task<UserConsentVerifierAvailability> CheckAsync(CancellationToken cancellation) => Check(cancellation);

        public Task<UserConsentVerificationResult> RequestAsync(IntPtr owner, string message, CancellationToken cancellation)
        {
            (Owner, Message) = (owner, message);
            return Request(cancellation);
        }
    }

    private sealed class Screen : IProofScreen
    {
        public static readonly IntPtr Owner = 77;

        public List<MasterPasswordQuestion> Questions { get; } = [];

        public Func<MasterPasswordQuestion, Task<MasterPasswordAnswer?>> Answer { get; set; } = _ => Task.FromResult<MasterPasswordAnswer?>(null);

        public Task<MasterPasswordAnswer?> AskMasterPasswordAsync(MasterPasswordQuestion question, TargetWindow target)
        {
            Questions.Add(question);
            return Answer(question);
        }

        public Task<T> WithOwnerAsync<T>(TargetWindow target, Func<IntPtr, Task<T>> ask) => ask(Owner);

        public void BringToFront()
        {
        }
    }

    private sealed class LogRecorder : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add($"{formatter(state, exception)} {exception}");
    }
}
