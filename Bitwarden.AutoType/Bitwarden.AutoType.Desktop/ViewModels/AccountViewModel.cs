using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Bitwarden.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bitwarden.AutoType.Desktop;

/// <param name="IsCode">Letters and digits that are compared one by one.</param>
public sealed record QuestionFact(string Name, string Value, bool IsCode);

/// <summary>
/// The account, the sign-in and the questions about the server. <see cref="SettingsControlViewModel"/> does the work;
/// this says it in the way of the window.
/// </summary>
public sealed partial class AccountViewModel : PageViewModel
{
    private readonly Action<ConfirmQuestion> _ask;

    /// <summary>The sign-in stopped at a question, so a yes goes on with it.</summary>
    private bool _waitsForAnswer;

    /// <summary>The last thing the user did here was to sign out.</summary>
    private bool _isSigningOut;

    /// <summary>The user asked for the fields although there is a sign-in.</summary>
    [ObservableProperty]
    private bool _isChanging;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private bool _usesPassword;

    /// <param name="ask">Puts a question over the window.</param>
    public AccountViewModel(AppState state, Action<AppAction> run, SettingsControlViewModel account, Action<ConfirmQuestion> ask)
        : base(state, run)
    {
        (Account, _ask) = (account, ask);
        _usesPassword = AuthorizationStateHelper.GetStoredAuthorizationMethod(Saved) == AuthorizationMethodKinds.Password;
        account.PropertyChanged += (_, _) => base.Refresh();
    }

    /// <summary>Holds what stands in the fields.</summary>
    public SettingsControlViewModel Account { get; }

    private BitwardenClientConfiguration? Saved => Account.BitwardenClientConfiguration;

    private SyncStatus Sync => Account.SyncStatus;

    public bool IsSignedIn => Saved?.HasUsableAuthorization() == true;

    public bool HasQuestion => Account.Question is not null;

    public bool ShowsForm => !HasQuestion && (IsChanging || !IsSignedIn);

    public bool ShowsAccount => !ShowsForm;

    /// <summary>The way back from the fields to the account.</summary>
    public bool CanCancel => IsSignedIn && !IsBusy;

    public bool IsFree => !IsBusy;

    public bool UsesApiKey
    {
        get => !UsesPassword;
        set => UsesPassword = !value;
    }

    public string Headline => ShowsAccount ? "Account"
        : IsSignedIn || Saved?.authorization_invalidated == true ? "Sign in again"
        : Saved?.HasSavedSettings() == true ? "Sign in" : "Sign in to begin";

    public string Server => Saved?.base_address ?? "";

    public string Email => Saved?.email ?? "";

    public string WaitText => $"Waiting for {(Uri.TryCreate(Server, UriKind.Absolute, out var address) ? address.Host : "the server")}";

    public string Method => AuthorizationStateHelper.GetStoredAuthorizationMethod(Saved) == AuthorizationMethodKinds.Password ? "Master password" : "Personal API key";

    /// <summary>What to compare before the answer.</summary>
    public IReadOnlyList<QuestionFact> Facts => Account.Question is not { Facts: { Length: > 0 } facts } ? []
        : [.. facts.Split('\n').Select(line => line.Split(": ", 2)).Select(pair => new QuestionFact(pair[0], pair[^1], pair[0].Contains("fingerprint", StringComparison.Ordinal)))];

    /// <summary>Why the last sign-in did not work. While a question waits, the question says it.</summary>
    public string? Failure => HasQuestion ? null : Account.Failure?.Split("\n\n", 2)[0];

    public string? FailureAdvice => Failure is null ? null : Account.Failure!.Split("\n\n", 2).ElementAtOrDefault(1);

    /// <summary>The last try missed something, so the empty fields are marked.</summary>
    public bool IsSomethingMissing => Failure == SettingsControlViewModel.FillIn;

    /// <summary>The sign-out left something behind, because a file was in use.</summary>
    public bool CanSignOutAgain => Failure is not null && !IsSignedIn && _isSigningOut;

    /// <summary>What the server has said since then, when there is something to do about it.</summary>
    public string? Problem => !(ShowsAccount && !HasQuestion && Failure is null && Sync.NeedsAttention) ? null : Sync.Reason switch
    {
        // The same headlines as on Home.
        BitwardenFailureKind.CertificateNoLongerTrusted => StatusText.OtherCertificate,
        BitwardenFailureKind.RedirectedToAnotherAddress => StatusText.PointsElsewhere,
        _ => Sync.Message,
    };

    public string? ProblemAdvice => Problem is null ? null : Sync.Reason switch
    {
        BitwardenFailureKind.CertificateNoLongerTrusted => $"{Sync.Message} {SyncFailureText.GetAdvice(Sync.Reason, isAboveSignOut: true)}",
        BitwardenFailureKind.RedirectedToAnotherAddress => SyncFailureText.GetRest(Sync.Message ?? ""),
        _ => SyncFailureText.GetAdvice(Sync.Reason, isAboveSignOut: true),
    };

    public bool IsProblemLasting => Problem is not null && Sync.State == SyncState.Stopped;

    public string RetryText => IsProblemLasting ? "Try once more" : "Try now";

    public string LastAnswer => State.Situation.LastSuccess is not { } last ? "There was none yet."
        : Sync.State == SyncState.Connected ? $"{Capital(TimeText.Say(last, State.Now))}. All is well." : $"{Capital(TimeText.Say(last, State.Now))}.";

    public bool IsCertificateAccepted => Fingerprint is not null;

    public string? Fingerprint => Account.TrustedFingerprint;

    public string TrustText => Sync.Reason == BitwardenFailureKind.CertificateNoLongerTrusted ? "Windows trusted the one before." : "Windows trusts it.";

    /// <summary>Windows trusted the certificate of this server, so nothing else is accepted. Without encryption there is none.</summary>
    public bool IsCertificateTrusted => !IsCertificateAccepted && IsSignedIn && !Server.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && Saved is { windows_trusted_server: { } server } && Saved.RefusesOtherCertificates(server);

    /// <summary>Opens the fields to sign in, also from another page.</summary>
    public void OpenSignIn()
    {
        if (ShowsAccount && !HasQuestion)
        {
            // What the server has just refused does not have to be sent again.
            var isRefused = Sync.Reason == BitwardenFailureKind.ApiKeyRejected;
            UsesPassword = Method == "Master password";
            Account.AuthorizationClientId = isRefused ? null : Saved?.client_id;
            Account.AuthorizationClientSecret = isRefused ? null : Saved?.client_secret;
        }

        IsChanging = true;
        base.Refresh();
    }

    /// <summary>A password must not stand in a window that nobody looks at.</summary>
    public override void Leave()
    {
        if (!IsBusy && !HasQuestion)
        {
            Close();
        }
    }

    [RelayCommand]
    private void Change() => OpenSignIn();

    [RelayCommand]
    private void Cancel() => Close();

    [RelayCommand]
    private async Task SignIn()
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        _isSigningOut = false;
        base.Refresh();
        try
        {
            if (Account.BaseAddress?.Trim() != Saved?.base_address || Account.Email?.Trim() != Saved?.email)
            {
                // Saving empties the fields, because they could belong to the account before. These are for the new one.
                var (id, secret, password, code) = (Account.AuthorizationClientId, Account.AuthorizationClientSecret, Account.MasterPassword, Account.Totp);
                Account.SaveSettings();
                (Account.AuthorizationClientId, Account.AuthorizationClientSecret, Account.MasterPassword, Account.Totp) = (id, secret, password, code);
            }

            Account.AuthorizationInputMode = UsesPassword ? AuthorizationInputMode.Password : AuthorizationInputMode.ApiKey;
            await Account.CompleteAuthorization();
        }
        finally
        {
            IsBusy = false;
        }

        _waitsForAnswer = HasQuestion;
        if (Account.Failure is null)
        {
            IsChanging = false;
        }

        base.Refresh();
    }

    [RelayCommand]
    private async Task Accept()
    {
        var goesOn = _waitsForAnswer;
        _waitsForAnswer = false;
        Account.AcceptQuestion();
        if (goesOn && !HasQuestion)
        {
            await SignIn();
        }
    }

    [RelayCommand]
    private void Decline()
    {
        _waitsForAnswer = false;
        Account.DeclineQuestion();
    }

    [RelayCommand]
    private void AskSignOut()
    {
        var files = Account.HasUnreadableFiles ? " It also deletes files with an old sign-in that it could not read." : "";
        _ask(new ConfirmQuestion("Sign out?", $"{AppName.Visible} forgets the sign-in and the vault key on this PC.{files} Your vault on the server stays as it is. To type again you have to sign in.", "Sign out", SignOut));
    }

    [RelayCommand]
    private void AskForgetCertificate()
    {
        _ask(new ConfirmQuestion("Forget the certificate and sign out?",
            $"Do this only when you gave your server a certificate of your own. {AppName.Visible} also forgets the sign-in and the vault key on this PC. When you sign in again, it shows you the new certificate and asks.", "Forget and sign out", SignOut));
    }

    [RelayCommand]
    private void SignOut()
    {
        _isSigningOut = true;
        Account.ClearStoredAuthorization();
        IsChanging = false;
        base.Refresh();
    }

    /// <summary>Back to what is saved. What was typed into the fields is gone.</summary>
    private void Close()
    {
        Account.CancelAuthorizationInput();
        (Account.BaseAddress, Account.Email) = (Saved?.base_address, Saved?.email);
        IsChanging = false;
        base.Refresh();
    }

    private static string Capital(string text) => char.ToUpperInvariant(text[0]) + text[1..];

    partial void OnUsesPasswordChanged(bool value) => OnPropertyChanged(nameof(UsesApiKey));
}
