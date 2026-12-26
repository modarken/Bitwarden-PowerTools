using System;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.Core.API;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>The words for each state. What the server or the certificate is about comes from <see cref="SyncFailureText"/>.</summary>
public static class StatusText
{
    public const string OtherCertificate = "This is not the certificate your server had";
    public const string PointsElsewhere = "Your server points to another address";

    private static readonly StatusButton TryNow = new("Try now", AppAction.GetLogins);
    private static readonly StatusButton TryAgain = new("Try once more", AppAction.GetLogins);
    private static readonly StatusButton SignInAgain = new("Sign in again", AppAction.SignIn, IsMain: true);
    private static readonly StatusButton OpenAccount = new("Open Account", AppAction.OpenAccount, IsMain: true);

    public static AppStatus Describe(AppCondition condition, AppSituation situation, DateTimeOffset now)
    {
        var sync = situation.Sync;
        var hasLogins = situation.Logins is > 0;
        var message = sync.Message ?? "";
        var lastAnswer = situation.LastSuccess is { } last ? $"Last worked {TimeText.SayWithOn(last, now)}." : "";
        var from = situation.LastSuccess is { } success ? TimeText.Say(success, now) : null;
        var since = from is null ? "" : $"Since {from}. ";
        var stillWork = hasLogins && from is not null ? $"Logins from {from}, still work." : hasLogins ? "Your logins still work." : "Nothing can be typed until it answers.";
        var nextTry = sync.NextAttempt is { } next ? $"{AppName.Visible} tries again by itself, next at {next.LocalDateTime:t}." : "";
        var mayBeOld = hasLogins ? $"{since}Logins may be out of date." : $"{since}Nothing can be typed.";

        var status = new AppStatus
        {
            Condition = condition,
            Tone = Tone.Red,
            Icon = IconKind.Exclamation,
            Headline = "",
            Text = "",
            Short = "",
            SignIn = DescribeSignIn(situation, now),
            Logins = DescribeLogins(situation, now),
            Hotkey = DescribeHotkey(situation),
        };

        return condition switch
        {
            AppCondition.Ready => status with
            {
                Tone = Tone.Good,
                Icon = IconKind.Check,
                Headline = "Ready",
                Text = "Click into the user name field of a sign-in window and press the hotkey.",
                Short = from is null ? "" : $"Logins from {from}",
            },
            AppCondition.Busy => status with
            {
                Tone = Tone.Quiet,
                Icon = IconKind.Sync,
                Headline = "Getting your logins",
                Text = "This takes a few seconds. The hotkey works as soon as they are here.",
                Short = "This takes a few seconds.",
            },
            AppCondition.Off => status with
            {
                Tone = Tone.Quiet,
                Icon = IconKind.Pause,
                Headline = "Auto-type is off",
                Text = "The hotkey does nothing until you turn it on. Your logins are still kept up to date.",
                Short = "The hotkey does nothing.",
                Buttons = [new StatusButton("Turn on", AppAction.TurnOn, IsMain: true)],
            },
            AppCondition.NotSignedIn => status with
            {
                Tone = Tone.Quiet,
                Icon = IconKind.User,
                Headline = "Sign in to begin",
                Text = $"{AppName.Visible} types your logins into other programs when you press a hotkey.",
                Short = "You are not signed in.",
                Buttons = [new StatusButton("Sign in", AppAction.SignIn, IsMain: true)],
            },
            AppCondition.QuestionWaits => status with
            {
                Tone = Tone.Amber,
                Icon = IconKind.Lock,
                Headline = $"{AppName.Visible} needs your answer",
                Text = message,
                Short = "It is about your server.",
                Buttons = [new StatusButton("Show the question", AppAction.ShowQuestion, IsMain: true)],
            },
            AppCondition.Refused => status with
            {
                Headline = "The server refuses the sign-in",
                Text = Join(message, lastAnswer, hasLogins ? "Sign in again to get your logins up to date." : "Nothing can be typed until you sign in again."),
                Short = mayBeOld,
                Buttons = [SignInAgain, TryAgain],
            },
            AppCondition.SignInCleared when sync.Reason == BitwardenFailureKind.SignInForAnotherServer => status with
            {
                Icon = IconKind.User,
                Headline = "Please sign in again",
                Text = $"The saved sign-in belongs to another server address. {AppName.Visible} does not send it to the new one.",
                Short = mayBeOld,
                Buttons = [SignInAgain],
            },
            AppCondition.SignInCleared => status with
            {
                Icon = IconKind.User,
                Headline = "Please sign in again",
                Text = $"The server address, the account or its security settings were changed. {AppName.Visible} then forgets its sign-in. This is meant to protect you.",
                Short = "Nothing can be typed until then.",
                Buttons = [SignInAgain],
            },
            AppCondition.TooOld => status with
            {
                Icon = IconKind.Update,
                Headline = $"{AppName.Visible} needs an update",
                Text = Join(message, "Signing in again does not help."),
                Short = mayBeOld,
                Buttons = [new StatusButton("Look for an update", AppAction.LookForUpdate, IsMain: true), TryAgain],
            },
            AppCondition.AddressNeedsChange => status with
            {
                Headline = "The server address needs a change",
                Text = Join(message, lastAnswer),
                Short = mayBeOld,
                Buttons = [OpenAccount],
            },
            AppCondition.AsksForTooLittle => status with
            {
                Icon = IconKind.Lock,
                Headline = "The server asks for something unsafe",
                Text = Join(message, lastAnswer),
                Short = mayBeOld,
                Buttons = [TryAgain],
            },
            AppCondition.PointsElsewhere => status with
            {
                Tone = Tone.Amber,
                Icon = IconKind.Lock,
                Headline = PointsElsewhere,
                Text = SyncFailureText.GetRest(message),
                Short = stillWork,
                Buttons = [OpenAccount, TryNow],
            },
            AppCondition.OtherCertificate => status with
            {
                Tone = Tone.Amber,
                Icon = IconKind.Lock,
                Headline = OtherCertificate,
                Text = $"You may be in a network that asks for a sign-in first, or somebody pretends to be your server. {AppName.Visible} sends nothing and tries again by itself.",
                Short = stillWork,
                Buttons = [TryNow],
            },
            AppCondition.NotReached => status with
            {
                Tone = Tone.Amber,
                Icon = IconKind.CloudOff,
                Headline = IsSilent(sync) ? "The server cannot be reached" : "The logins cannot be updated",
                Text = Join(IsSilent(sync) ? "" : nextTry.Length > 0 ? WithoutNextTry(message) : message, hasLogins ? "Your logins still work." : "Nothing can be typed until it answers.", nextTry,
                    IsSilent(sync) && !hasLogins ? "Check the network, or open your web vault to see whether it works there." : ""),
                Short = stillWork,
                Buttons = [TryNow],
            },
            AppCondition.HotkeyTaken => status with
            {
                Icon = IconKind.Key,
                Headline = "The hotkey is taken",
                Text = $"Another program uses it, so {AppName.Visible} does not notice when you press it.",
                Short = $"Another program uses {situation.Hotkey}.",
                Buttons = [new StatusButton("Choose a hotkey", AppAction.ChooseHotkey, IsMain: true)],
            },
            AppCondition.NoLogins => status with
            {
                Tone = Tone.Quiet,
                Icon = IconKind.List,
                Headline = "There are no logins to type",
                Text = $"{AppName.Visible} found none that it can read." + (situation.OrganizationLogins > 0 ? " It cannot read logins of an organization yet." : ""),
                Short = "Your vault has none for you.",
                Buttons = [new StatusButton("Get logins now", AppAction.GetLogins)],
            },
            _ => throw new ArgumentOutOfRangeException(nameof(condition)),
        };
    }

    /// <summary>The words for a message of Windows. A click on it does what the first button of the state does.</summary>
    /// <param name="isReminder">The same was said a day ago.</param>
    public static (string Title, string Text) DescribeNotification(AppStatus status, AppSituation situation, bool isReminder, DateTimeOffset now)
    {
        var message = situation.Sync.Message ?? "";
        var effect = situation.Logins is > 0 ? "Your logins may be out of date." : "Nothing can be typed.";
        var last = situation.LastSuccess is { } success ? $"Last worked {TimeText.SayWithOn(success, now)}." : "";
        return status.Condition switch
        {
            AppCondition.Refused when isReminder => ("Still not signed in", Join(last, effect, "Click here to sign in.")),
            AppCondition.Refused => ("Please sign in again", Join(message, effect, "Click here to sign in.")),
            AppCondition.SignInCleared when situation.Sync.State == SyncState.Stopped => (status.Headline, Join(status.Text, effect, "Click here.")),
            AppCondition.SignInCleared => (status.Headline, "The settings of your account were changed. Nothing can be typed until you sign in. Click here."),
            AppCondition.QuestionWaits => (status.Headline, Join(message, "Click here.")),
            AppCondition.HotkeyTaken => (status.Headline, $"Another program uses {situation.Hotkey}. Click here to choose a different one."),
            AppCondition.NotReached => (status.Headline, Join(status.Short, $"{AppName.Visible} keeps trying.")),
            AppCondition.OtherCertificate or AppCondition.PointsElsewhere => (status.Headline, Join(status.Short, $"{AppName.Visible} sends nothing and keeps trying.")),
            _ => (status.Headline, Join(message, effect, "Click here.")),
        };
    }

    /// <summary>The time of the next try follows, and that sentence says it better.</summary>
    private static string WithoutNextTry(string message) => message.Replace(" and tries again.", ".", StringComparison.Ordinal).Replace(" before it tries again.", ".", StringComparison.Ordinal);

    /// <summary>The server gave no answer at all. Any other fault has a sentence that says more.</summary>
    private static bool IsSilent(SyncStatus sync) => sync.Reason is BitwardenFailureKind.NetworkUnavailable or BitwardenFailureKind.ServerUnavailable;

    private static StatusRow DescribeSignIn(AppSituation situation, DateTimeOffset now)
    {
        var sync = situation.Sync;
        var last = situation.LastSuccess is { } success ? TimeText.Say(success, now) : null;
        var lastAnswer = situation.LastSuccess is { } good ? $"Last worked {TimeText.SayWithOn(good, now)}." : "";
        return sync switch
        {
            { State: SyncState.NotConfigured } => Bad("Needed once."),
            { Question: not null } => Wait("Waits for your answer on the page Account."),
            { State: SyncState.Stopped } => IsTooOld(sync.Reason) ? Bad(Join("Not possible with this version.", lastAnswer))
                : sync.Reason switch
                {
                    BitwardenFailureKind.AddressNotValid or BitwardenFailureKind.AddressNeedsHttps => Bad(Join("Stopped until the address is right.", lastAnswer)),
                    BitwardenFailureKind.SignInForAnotherServer => Bad(Join("Stopped before anything was sent.", lastAnswer)),
                    BitwardenFailureKind.KeyDerivationTooWeak => Bad(Join("Stopped before your password was used.", lastAnswer)),
                    _ => Bad($"Refused. {AppName.Visible} does not try again by itself."),
                },
            { State: SyncState.Retrying, NeedsAttention: true } => sync.Reason switch
            {
                BitwardenFailureKind.CertificateNoLongerTrusted or BitwardenFailureKind.CertificateExpired => Wait(Join("Stopped before anything was sent.", lastAnswer)),
                BitwardenFailureKind.RedirectedToAnotherAddress => Wait(Join("Nothing was sent to the other address.", lastAnswer)),
                _ when IsSilent(sync) => Wait($"No answer since {last ?? $"{AppName.Visible} started"}."),
                _ => Wait(last is null ? $"It has not worked since {AppName.Visible} started." : lastAnswer),
            },
            _ when last is not null && sync.State != SyncState.Connecting => new StatusRow(Tone.Good, IconKind.Check, $"The server answered {last}."),
            _ => new StatusRow(Tone.Quiet, IconKind.Sync, "Waiting for the server."),
        };
    }

    private static StatusRow DescribeLogins(AppSituation situation, DateTimeOffset now)
    {
        var sync = situation.Sync;
        var getNow = new StatusButton("Get logins now", AppAction.GetLogins);
        if (situation.Logins is null)
        {
            return sync switch
            {
                { State: SyncState.NotConfigured } => Bad("There are no logins on this PC until you sign in."),
                { Question: not null } => Bad("There are no logins on this PC until you answer."),
                { State: SyncState.Stopped } => Bad("There are no logins on this PC until the sign-in works."),
                { State: SyncState.Retrying, NeedsAttention: true } => Bad("There are no logins on this PC until the server answers."),
                _ => new StatusRow(Tone.Quiet, IconKind.Sync, "Not here yet."),
            };
        }

        if (situation.Logins == 0)
        {
            return Wait(situation.OrganizationLogins switch
            {
                0 => "None.",
                1 => "None. 1 belongs to an organization.",
                var count => $"None. {count} belong to an organization.",
            });
        }

        var from = situation.LastSuccess is { } success ? $"From {TimeText.Say(success, now)}." : "From an earlier answer.";
        return sync switch
        {
            { State: SyncState.Stopped } or { Question: not null } => Wait($"{from} Newer changes are missing. After a restart there are none."),
            { State: SyncState.Retrying, NeedsAttention: true } => new StatusRow(Tone.Good, IconKind.Check, $"{from} They still work."),
            _ when situation.VaultNotice is { } notice => Wait($"Up to date. {notice.Replace('\n', ' ')}", new StatusButton("Show", AppAction.ShowRules)),
            _ => new StatusRow(Tone.Good, IconKind.Check, "Up to date with your vault.", getNow),
        };
    }

    private static StatusRow DescribeHotkey(AppSituation situation) => situation switch
    {
        { IsOn: false } => new StatusRow(Tone.Quiet, IconKind.Pause, situation.Hotkey),
        { IsHotkeyTaken: true } => Bad($"Another program uses {situation.Hotkey}.", new StatusButton("Choose a hotkey", AppAction.ChooseHotkey)),
        _ => new StatusRow(Tone.Good, IconKind.Check, situation.Hotkey),
    };

    private static bool IsTooOld(BitwardenFailureKind? reason) =>
        reason is BitwardenFailureKind.ClientVersionMissing or BitwardenFailureKind.UnsupportedEncryption or BitwardenFailureKind.UnsupportedKeyDerivation;

    private static StatusRow Bad(string text, StatusButton? button = null) => new(Tone.Red, IconKind.Exclamation, text, button);

    private static StatusRow Wait(string text, StatusButton? button = null) => new(Tone.Amber, IconKind.Attention, text, button);

    private static string Join(params string[] sentences) => string.Join(' ', Array.FindAll(sentences, sentence => sentence.Length > 0));
}