using System;
using System.Collections.Generic;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.Core.API;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>What AutoType needs, all in one word. When several fit, the first one that <see cref="AppStatus.Create"/> finds counts.</summary>
public enum AppCondition
{
    Ready,
    Busy,
    Off,
    NotSignedIn,
    QuestionWaits,
    Refused,
    SignInCleared,
    TooOld,
    AddressNeedsChange,
    AsksForTooLittle,
    PointsElsewhere,
    OtherCertificate,
    NotReached,
    HotkeyTaken,
    NoLogins,
}

/// <summary>What a button of a state does.</summary>
public enum AppAction
{
    TurnOn,
    SignIn,
    ShowQuestion,
    LookForUpdate,
    OpenAccount,
    GetLogins,
    ChooseHotkey,
    ShowRules,
    ShowUpdate,
    MakeRule,

    /// <summary>Which logins the search after the hotkey covers.</summary>
    ChangeSearch,
}

/// <summary>The sign on the icon at the clock.</summary>
public enum TrayMark
{
    None,
    Off,
    Waiting,
    Attention,
}

public sealed record StatusButton(string Text, AppAction Action, bool IsMain = false);

/// <summary>One of the things that auto-type needs.</summary>
public sealed record StatusRow(Tone Tone, IconKind Icon, string Text, StatusButton? Button = null);

/// <summary>Everything the state depends on, as it is at one moment.</summary>
public sealed record AppSituation
{
    public required SyncStatus Sync { get; init; }

    /// <summary>The sign-in was removed, because the account was changed.</summary>
    public bool WasSignInCleared { get; init; }

    public bool IsOn { get; init; } = true;

    /// <summary>Windows gave the hotkey to another program.</summary>
    public bool IsHotkeyTaken { get; init; }

    /// <summary>For example "Ctrl + Alt + A".</summary>
    public string Hotkey { get; init; } = "";

    /// <summary>How many logins can be typed. Null while there are none on this PC.</summary>
    public int? Logins { get; init; }

    public int OrganizationLogins { get; init; }

    /// <summary>What of the vault could not be used.</summary>
    public string? VaultNotice { get; init; }

    /// <summary>When the server last answered as it should, also before this start.</summary>
    public DateTimeOffset? LastSuccess { get; init; }
}

/// <summary>The state of AutoType with its words, for Home and for the clock.</summary>
public sealed record AppStatus
{
    public required AppCondition Condition { get; init; }

    public required Tone Tone { get; init; }

    public required IconKind Icon { get; init; }

    public required string Headline { get; init; }

    public required string Text { get; init; }

    /// <summary>The same in a few words, for the menu at the clock.</summary>
    public required string Short { get; init; }

    public IReadOnlyList<StatusButton> Buttons { get; init; } = [];

    public required StatusRow SignIn { get; init; }

    public required StatusRow Logins { get; init; }

    public required StatusRow Hotkey { get; init; }

    public TrayMark Mark => Condition switch
    {
        AppCondition.Off => TrayMark.Off,
        AppCondition.QuestionWaits or AppCondition.NotReached or AppCondition.OtherCertificate or AppCondition.PointsElsewhere => TrayMark.Waiting,
        AppCondition.Ready or AppCondition.Busy or AppCondition.NoLogins => TrayMark.None,
        _ => TrayMark.Attention,
    };

    public static AppStatus Create(AppSituation situation, DateTimeOffset now) => StatusText.Describe(Find(situation), situation, now);

    private static AppCondition Find(AppSituation situation)
    {
        var sync = situation.Sync;
        if (sync.State == SyncState.NotConfigured)
        {
            return situation.WasSignInCleared ? AppCondition.SignInCleared : AppCondition.NotSignedIn;
        }

        if (sync.Question is not null)
        {
            return AppCondition.QuestionWaits;
        }

        if (sync.State == SyncState.Stopped)
        {
            return FindStopped(sync.Reason);
        }

        if (!situation.IsOn)
        {
            return AppCondition.Off;
        }

        if (situation.IsHotkeyTaken)
        {
            return AppCondition.HotkeyTaken;
        }

        if (sync is { State: SyncState.Retrying, NeedsAttention: true })
        {
            return sync.Reason switch
            {
                BitwardenFailureKind.CertificateNoLongerTrusted => AppCondition.OtherCertificate,
                BitwardenFailureKind.RedirectedToAnotherAddress => AppCondition.PointsElsewhere,
                _ => AppCondition.NotReached,
            };
        }

        return situation.Logins switch
        {
            null => AppCondition.Busy,
            0 => AppCondition.NoLogins,
            _ => AppCondition.Ready,
        };
    }

    /// <summary>Only a new sign-in helps.</summary>
    public static bool NeedsNewSignIn(SyncStatus sync)
    {
        return sync is { State: SyncState.Stopped, Question: null } && FindStopped(sync.Reason) is AppCondition.Refused or AppCondition.SignInCleared;
    }

    /// <summary>A reason that is not named here is shown as a refusal with its own sentence.</summary>
    private static AppCondition FindStopped(BitwardenFailureKind? reason) => reason switch
    {
        BitwardenFailureKind.AddressNotValid or BitwardenFailureKind.AddressNeedsHttps => AppCondition.AddressNeedsChange,
        BitwardenFailureKind.SignInForAnotherServer => AppCondition.SignInCleared,
        BitwardenFailureKind.KeyDerivationTooWeak => AppCondition.AsksForTooLittle,
        BitwardenFailureKind.ClientVersionMissing or BitwardenFailureKind.UnsupportedEncryption or BitwardenFailureKind.UnsupportedKeyDerivation => AppCondition.TooOld,
        _ => AppCondition.Refused,
    };
}