using System.Globalization;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.Core.API;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The state on Home and at the clock, the messages of Windows about it, and the daily look for a new version.</summary>
public sealed class AppStatusTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 3, 9, 50, 0, DateTimeKind.Local));
    private static readonly DateTimeOffset Tuesday = new(new DateTime(2026, 12, 1, 9, 14, 0, DateTimeKind.Local));

    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;
    private readonly FakeTimeProvider _clock = new(Now);
    private readonly RecordingNotifier _notifier = new();
    private readonly List<AppAction> _run = [];
    private readonly StatusNotifier _service;

    public AppStatusTests()
    {
        CultureInfo.CurrentCulture = new CultureInfo("en-GB");
        _service = new StatusNotifier(_notifier, _clock, _run.Add, action => action());
    }

    public void Dispose()
    {
        _service.Dispose();
        CultureInfo.CurrentCulture = _culture;
    }

    internal static AppSituation Good { get; } = new()
    {
        Sync = new SyncStatus(SyncState.Connected),
        Hotkey = "Ctrl + Alt + A",
        Logins = 214,
        LastSuccess = Tuesday,
    };

    internal static AppSituation Stopped(BitwardenFailureKind reason, int? logins = 214) => Good with
    {
        Sync = new SyncStatus(SyncState.Stopped, reason, SyncFailureText.Describe(reason), ConsecutiveFailures: 1),
        Logins = logins,
    };

    internal static AppSituation Retrying(BitwardenFailureKind reason, int failures = 3, int? logins = 214) => Good with
    {
        Sync = new SyncStatus(SyncState.Retrying, reason, SyncFailureText.Describe(reason), Now + TimeSpan.FromMinutes(8), ConsecutiveFailures: failures),
        Logins = logins,
    };

    private static AppSituation Asking { get; } = Good with
    {
        Sync = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.HttpNotConfirmed, "Reason.", Question: new PlainHttpQuestion("vault.example.com")),
    };

    [Fact]
    public void EachReasonHasAStateAndASentence()
    {
        foreach (var reason in Enum.GetValues<BitwardenFailureKind>())
        {
            foreach (var logins in new int?[] { null, 214 })
            {
                foreach (var situation in new[] { Stopped(reason, logins), Retrying(reason, logins: logins) })
                {
                    var status = AppStatus.Create(situation, Now);
                    Assert.NotEqual(AppCondition.Ready, status.Condition);
                    Assert.All([status.Headline, status.Text, status.Short, status.SignIn.Text, status.Logins.Text], text => Assert.NotEmpty(text));
                    Assert.NotEqual(TrayMark.None, status.Mark);
                    Assert.NotEmpty(status.Buttons);
                    Assert.DoesNotContain("  ", status.Text);
                }
            }
        }
    }

    [Theory]
    [InlineData(BitwardenFailureKind.PasswordRejected, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.ApiKeyRejected, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.SavedSignInRejected, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.AccessTokenRejected, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.TwoFactorRequired, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.SignInNotAllowed, AppCondition.Refused)]
    [InlineData(BitwardenFailureKind.ClientVersionMissing, AppCondition.TooOld)]
    [InlineData(BitwardenFailureKind.UnsupportedEncryption, AppCondition.TooOld)]
    [InlineData(BitwardenFailureKind.UnsupportedKeyDerivation, AppCondition.TooOld)]
    [InlineData(BitwardenFailureKind.AddressNotValid, AppCondition.AddressNeedsChange)]
    [InlineData(BitwardenFailureKind.AddressNeedsHttps, AppCondition.AddressNeedsChange)]
    [InlineData(BitwardenFailureKind.SignInForAnotherServer, AppCondition.SignInCleared)]
    [InlineData(BitwardenFailureKind.KeyDerivationTooWeak, AppCondition.AsksForTooLittle)]
    public void LastingReasons(BitwardenFailureKind reason, AppCondition condition)
    {
        var status = AppStatus.Create(Stopped(reason) with { IsOn = false, IsHotkeyTaken = true }, Now);
        Assert.Equal((condition, TrayMark.Attention), (status.Condition, status.Mark));
    }

    [Theory]
    [InlineData(BitwardenFailureKind.NetworkUnavailable, AppCondition.NotReached, "The server cannot be reached")]
    [InlineData(BitwardenFailureKind.ServerUnavailable, AppCondition.NotReached, "The server cannot be reached")]
    [InlineData(BitwardenFailureKind.CertificateExpired, AppCondition.NotReached, "The logins cannot be updated")]
    [InlineData(BitwardenFailureKind.UnexpectedResponse, AppCondition.NotReached, "The logins cannot be updated")]
    [InlineData(BitwardenFailureKind.RedirectedToAnotherAddress, AppCondition.PointsElsewhere, "Your server points to another address")]
    [InlineData(BitwardenFailureKind.CertificateNoLongerTrusted, AppCondition.OtherCertificate, "This is not the certificate your server had")]
    public void PassingReasonsWaitForTheThirdFailure(BitwardenFailureKind reason, AppCondition condition, string headline)
    {
        Assert.Equal(AppCondition.Ready, AppStatus.Create(Retrying(reason, failures: 2), Now).Condition);
        var status = AppStatus.Create(Retrying(reason), Now);
        Assert.Equal((condition, headline, TrayMark.Waiting), (status.Condition, status.Headline, status.Mark));
    }

    [Fact]
    public void WorstComesFirst()
    {
        var all = Good with { IsOn = false, IsHotkeyTaken = true, Logins = 0 };
        Assert.Equal(AppCondition.NotSignedIn, AppStatus.Create(all with { Sync = new SyncStatus(SyncState.NotConfigured) }, Now).Condition);
        Assert.Equal(AppCondition.SignInCleared, AppStatus.Create(all with { Sync = new SyncStatus(SyncState.NotConfigured), WasSignInCleared = true }, Now).Condition);
        Assert.Equal(AppCondition.QuestionWaits, AppStatus.Create(Asking with { IsOn = false, IsHotkeyTaken = true }, Now).Condition);
        Assert.Equal(AppCondition.Off, AppStatus.Create(all, Now).Condition);
        Assert.Equal(AppCondition.HotkeyTaken, AppStatus.Create(all with { IsOn = true }, Now).Condition);
        Assert.Equal(AppCondition.HotkeyTaken, AppStatus.Create(Retrying(BitwardenFailureKind.NetworkUnavailable) with { IsHotkeyTaken = true }, Now).Condition);
        Assert.Equal(AppCondition.NoLogins, AppStatus.Create(Good with { Logins = 0 }, Now).Condition);
        Assert.Equal(AppCondition.Busy, AppStatus.Create(Good with { Sync = new SyncStatus(SyncState.Connecting), Logins = null }, Now).Condition);
        Assert.Equal(AppCondition.Ready, AppStatus.Create(Good, Now).Condition);
    }

    [Fact]
    public void RowsStillShowTheProblemsBehindTheHeadline()
    {
        var status = AppStatus.Create(Stopped(BitwardenFailureKind.ApiKeyRejected) with { IsHotkeyTaken = true }, Now);
        Assert.Equal("The server did not accept the API key. Last worked on Tuesday, 09:14. Sign in again to get your logins up to date.", status.Text);
        Assert.Equal((Tone.Red, Tone.Amber, Tone.Red), (status.SignIn.Tone, status.Logins.Tone, status.Hotkey.Tone));
        Assert.Equal("From Tuesday, 09:14. Newer changes are missing. After a restart there are none.", status.Logins.Text);
        Assert.Equal("Another program uses Ctrl + Alt + A.", status.Hotkey.Text);
    }

    /// <summary>The way out that helps, and no word more about safety than what the program does.</summary>
    [Fact]
    public void RareReasonsSayWhatHelps()
    {
        AppStatus Get(AppSituation situation) => AppStatus.Create(situation, Now);
        string[] Buttons(AppStatus status) => [.. status.Buttons.Select(button => button.Text)];

        var moved = Get(Stopped(BitwardenFailureKind.SignInForAnotherServer));
        Assert.Equal(("Please sign in again", "Stopped before anything was sent. Last worked on Tuesday, 09:14."), (moved.Headline, moved.SignIn.Text));
        Assert.Equal(["Sign in again"], Buttons(moved));

        var weak = Get(Stopped(BitwardenFailureKind.KeyDerivationTooWeak));
        Assert.Equal(["Try once more"], Buttons(weak));
        Assert.Contains("did not use your password. Ask the person who runs the server.", weak.Text);
        Assert.StartsWith("Stopped before your password was used.", weak.SignIn.Text);

        var elsewhere = Get(Retrying(BitwardenFailureKind.RedirectedToAnotherAddress));
        Assert.DoesNotContain("points to another address", elsewhere.Text); // the headline says it
        Assert.Contains("If your server has moved, save the new address on the page Account.", elsewhere.Text);
        Assert.StartsWith("Nothing was sent to the other address.", elsewhere.SignIn.Text);

        Assert.Equal("No answer since Tuesday, 09:14.", Get(Retrying(BitwardenFailureKind.NetworkUnavailable)).SignIn.Text);
    }

    [Theory]
    [InlineData(0, "today, 09:50")]
    [InlineData(-1, "yesterday, 09:50")]
    [InlineData(-6, "on Friday, 09:50")]
    [InlineData(-7, "on 26 November, 09:50")]
    [InlineData(-400, "on 29 October 2025, 09:50")]
    public void TimesAreSaidAsPeopleDo(int days, string text)
    {
        var time = new DateTimeOffset(Now.LocalDateTime.AddDays(days));
        Assert.Equal(text, TimeText.SayWithOn(time, Now));
        Assert.Equal(text.Replace("on ", ""), TimeText.Say(time, Now));
    }

    private void Tell(AppSituation situation) => _service.Update(AppStatus.Create(situation, _clock.GetUtcNow()), situation);

    [Fact]
    public void RefusalIsSaidAtOnceThenDailyAndOnceWhenItIsOver()
    {
        var refused = Stopped(BitwardenFailureKind.ApiKeyRejected);
        Tell(Good);
        Assert.Empty(_notifier.Messages);

        Tell(refused);
        Tell(refused with { Sync = refused.Sync with { ConsecutiveFailures = 2 } });
        Assert.Equal("Please sign in again", Assert.Single(_notifier.Messages).Title);
        _notifier.Messages[0].OnClick();
        Assert.Equal([AppAction.SignIn], _run);

        _clock.Advance(TimeSpan.FromHours(23));
        Assert.Single(_notifier.Messages);
        _clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal("Still not signed in", _notifier.Messages[1].Title);

        // Signing in again fails in the same way: nothing new to say.
        Tell(refused with { Sync = new SyncStatus(SyncState.Connecting) });
        Tell(refused);
        Assert.Equal(2, _notifier.Messages.Count);

        Tell(Good);
        Tell(Good);
        Assert.Equal(["Please sign in again", "Still not signed in", "VaultHand works again"], _notifier.Messages.Select(message => message.Title));
    }

    [Fact]
    public void ANewStartSaysItAgain()
    {
        Tell(Stopped(BitwardenFailureKind.UnsupportedEncryption, logins: null));
        Assert.Equal("VaultHand needs an update", Assert.Single(_notifier.Messages).Title);
        Assert.Contains("Nothing can be typed.", _notifier.Messages[0].Text);
    }

    [Fact]
    public void AServerThatDoesNotAnswerHasAQuarterOfAnHour()
    {
        Tell(Retrying(BitwardenFailureKind.NetworkUnavailable));
        _clock.Advance(TimeSpan.FromMinutes(14));
        Tell(Retrying(BitwardenFailureKind.NetworkUnavailable, failures: 9));
        Assert.Empty(_notifier.Messages);

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal("The server cannot be reached", Assert.Single(_notifier.Messages).Title);

        // Another reason of the same kind, days later, and the end: all quiet.
        Tell(Retrying(BitwardenFailureKind.CertificateNoLongerTrusted));
        _clock.Advance(TimeSpan.FromDays(3));
        Tell(Good);
        Assert.Single(_notifier.Messages);

        Tell(Retrying(BitwardenFailureKind.NetworkUnavailable));
        _clock.Advance(TimeSpan.FromMinutes(15));
        Assert.Equal(2, _notifier.Messages.Count);
    }

    [Fact]
    public void WithoutLoginsItIsSaidAtOnce()
    {
        Tell(Retrying(BitwardenFailureKind.NetworkUnavailable, logins: null));
        Assert.Contains("Nothing can be typed", Assert.Single(_notifier.Messages).Text);
    }

    [Fact]
    public void AQuestionAndATakenHotkeyAreSaidAndSigningOutIsNot()
    {
        Tell(Asking);
        Tell(Good with { IsHotkeyTaken = true });
        Tell(Good);
        Tell(Good with { Sync = new SyncStatus(SyncState.NotConfigured), Logins = null });
        Tell(Good with { IsOn = false });

        Assert.Equal(["VaultHand needs your answer", "The hotkey is taken", "VaultHand works again"], _notifier.Messages.Select(message => message.Title));
    }

    [Fact]
    public void SigningOutEndsAProblemWithoutAWord()
    {
        Tell(Stopped(BitwardenFailureKind.ApiKeyRejected));
        Tell(Good with { Sync = new SyncStatus(SyncState.NotConfigured), Logins = null });
        Tell(Good);
        Assert.Single(_notifier.Messages);
    }

    internal sealed class Releases : IUpdateSource
    {
        public bool IsInstalled { get; set; } = true;
        public string? Newest { get; set; }
        public Exception? Fault { get; set; }
        public Task Wait { get; set; } = Task.CompletedTask;
        public int Looks { get; private set; }
        public int Loads { get; private set; }
        public int Installs { get; private set; }

        public Task<string?> FindAsync()
        {
            Looks++;
            return Fault is null ? Task.FromResult(Newest) : Task.FromException<string?>(Fault);
        }

        public Task LoadAsync(Action<int> progress)
        {
            Loads++;
            progress(62);
            return Fault is null ? Wait : Task.FromException(Fault);
        }

        public void InstallAfterExit() => Installs++;
    }

    private UpdateService CreateUpdates(Releases releases, AutoTypeSettings settings, List<string> told)
    {
        var updates = new UpdateService(settings, _ => { }, NullLogger<UpdateService>.Instance, releases, _clock);
        updates.NewVersionFound += (_, version) => told.Add(version);
        return updates;
    }

    [Fact]
    public void LooksOnceADayAndTellsEachVersionOnce()
    {
        var (releases, settings, told) = (new Releases(), new AutoTypeSettings(), new List<string>());
        using (var updates = CreateUpdates(releases, settings, told))
        {
            _clock.Advance(TimeSpan.FromMinutes(9));
            Assert.Equal(0, releases.Looks);
            _clock.Advance(TimeSpan.FromMinutes(1));
            Assert.Equal((1, UpdateState.UpToDate), (releases.Looks, updates.Status.State));
            releases.Newest = "1.6.0";
            _clock.Advance(TimeSpan.FromHours(23));
            Assert.Equal(1, releases.Looks);
            _clock.Advance(TimeSpan.FromHours(2));
            Assert.Equal((2, UpdateState.Available), (releases.Looks, updates.Status.State));
        }

        // The time of the last look holds over a start, and so does what was told.
        using (var updates = CreateUpdates(releases, settings, told))
        {
            _clock.Advance(TimeSpan.FromHours(20));
            Assert.Equal(2, releases.Looks);
            _clock.Advance(TimeSpan.FromHours(6));
            Assert.Equal((3, UpdateState.Available), (releases.Looks, updates.Status.State));
            Assert.Equal(["1.6.0"], told);
            releases.Newest = "1.7.0";
            _clock.Advance(TimeSpan.FromDays(1) + TimeSpan.FromMinutes(10));
        }

        Assert.Equal(["1.6.0", "1.7.0"], told);
        Assert.Equal((0, 0), (releases.Loads, releases.Installs));
    }

    [Fact]
    public async Task ASwitchTurnsTheLooksOffButNotTheClick()
    {
        var (releases, settings, told) = (new Releases { Newest = "1.6.0" }, new AutoTypeSettings(), new List<string>());
        using var updates = CreateUpdates(releases, settings, told);
        updates.LooksDaily = false;
        _clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(0, releases.Looks);

        await updates.LookAsync();
        Assert.Equal((1, UpdateState.Available), (releases.Looks, updates.Status.State));
        Assert.Empty(told); // the user sees it on the page
        Assert.False(updates.TryInstall());

        await updates.LoadAsync();
        Assert.Equal((UpdateState.Loaded, true, 1), (updates.Status.State, updates.TryInstall(), releases.Installs));
    }

    [Fact]
    public async Task AFailedLookIsSilentUnlessTheUserAsked()
    {
        var (releases, settings, told) = (new Releases { Fault = new HttpRequestException() }, new AutoTypeSettings(), new List<string>());
        using var updates = CreateUpdates(releases, settings, told);
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal((1, UpdateState.Unknown), (releases.Looks, updates.Status.State));
        Assert.Null(updates.LastLook);

        await updates.LookAsync();
        Assert.Equal(UpdateState.LookFailed, updates.Status.State);

        (releases.Fault, releases.Newest) = (null, "1.6.0");
        await updates.LookAsync();
        releases.Fault = new HttpRequestException();
        await updates.LoadAsync();
        Assert.Equal(new UpdateStatus(UpdateState.LoadFailed, "1.6.0"), updates.Status);
    }

    [Fact]
    public async Task ACopyWithoutAnInstallerNeverLooks()
    {
        var releases = new Releases { IsInstalled = false };
        using var updates = CreateUpdates(releases, new AutoTypeSettings(), []);
        _clock.Advance(TimeSpan.FromDays(2));
        await updates.LookAsync();
        Assert.Equal(0, releases.Looks);
    }
}