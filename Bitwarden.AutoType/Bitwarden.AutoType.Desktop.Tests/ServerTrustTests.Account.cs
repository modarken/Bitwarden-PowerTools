using System.Windows.Controls;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Views;
using Bitwarden.Core.API;
using Bitwarden.Utilities;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The page Account: what the user sees of all this, and that a click does only what it says.</summary>
public sealed partial class ServerTrustTests
{
    private const string Vault = "https://vault.example.com";
    private const string Sha = "3F9A11C2D47E5B6088A1F0E2C3947D5B6E1200FFA9B8C7D6E5F40312AB44CD77";

    private readonly List<ConfirmQuestion> _asked = [];
    private readonly List<AppAction> _run = [];

    private AccountViewModel CreateAccount(BitwardenClientConfiguration configuration, BitwardenService? service = null, SyncStatus? sync = null)
    {
        service ??= CreateService(configuration);
        var settings = CreateSettings(configuration, service);
        settings.SyncStatus = sync ?? settings.SyncStatus;
        var now = new DateTimeOffset(new DateTime(2026, 12, 3, 9, 50, 0, DateTimeKind.Local));
        var state = new AppState(new FakeTimeProvider(now), AppStatusTests.Good with { Sync = settings.SyncStatus, LastSuccess = now.AddMinutes(-8) });
        return new AccountViewModel(state, _run.Add, settings, _asked.Add);
    }

    private ShellView CreateShell(AccountViewModel account)
    {
        var shell = ShellTests.CreateShell(account.State, null, (PageKind.Account, account));
        shell.Go(PageKind.Account);
        shell.Question = _asked.LastOrDefault();
        return new ShellView(shell);
    }

    private static CertificateQuestion AskAbout(bool isAnother = false) => new(new ServerCertificate(
        "vault.example.com:443", "vault.example.com", "Example Home CA", new DateTimeOffset(2026, 11, 15, 12, 0, 0, TimeSpan.Zero), new DateTimeOffset(2028, 11, 24, 12, 0, 0, TimeSpan.Zero), Sha, IsForAnotherName: false, isAnother));

    [Theory]
    [InlineData("signed-in")]
    [InlineData("accepted")]
    [InlineData("certificate")]
    [InlineData("certificate-changed")]
    [InlineData("certificate-wrong")]
    [InlineData("http")]
    [InlineData("weaker")]
    [InlineData("refused")]
    [InlineData("long")]
    [InlineData("first")]
    [InlineData("password")]
    [InlineData("busy")]
    [InlineData("failed")]
    [InlineData("sign-out")]
    [InlineData("small")]
    public void AccountShowsEachState(string name)
    {
        var isSmall = name == "small";
        Ui.Draw($"account-{name}", () =>
        {
            _asked.Clear();
            var configuration = CreateConfiguration(name == "http" ? "http://vault.example.com" : Vault);
            (configuration.refresh_token, configuration.client_id, configuration.client_secret) = (null, "user.00000000-example", "made up");
            configuration.windows_trusted_server = "vault.example.com:443";
            var connected = new SyncStatus(SyncState.Connected);
            var sync = name switch
            {
                "certificate" => Ask(BitwardenFailureKind.CertificateNotTrusted, AskAbout()),
                "certificate-changed" => Ask(BitwardenFailureKind.CertificateNotTrusted, AskAbout(isAnother: true)),
                "certificate-wrong" => new SyncStatus(SyncState.Retrying, BitwardenFailureKind.CertificateNoLongerTrusted, SyncFailureText.Describe(BitwardenFailureKind.CertificateNoLongerTrusted), ConsecutiveFailures: 3),
                "http" => Ask(BitwardenFailureKind.HttpNotConfirmed, new PlainHttpQuestion("vault.example.com:80")),
                "weaker" => Ask(BitwardenFailureKind.KeyDerivationWeakened, new WeakerKeyQuestion(600_000, 100_000)),
                "refused" => new SyncStatus(SyncState.Stopped, BitwardenFailureKind.ApiKeyRejected, SyncFailureText.Describe(BitwardenFailureKind.ApiKeyRejected)),
                _ => connected,
            };
            switch (name)
            {
                case "accepted" or "certificate" or "certificate-changed":
                    configuration.windows_trusted_server = null;
                    if (name == "accepted")
                    {
                        (configuration.trusted_certificate_server, configuration.trusted_certificate_sha256) = ("vault.example.com:443", Sha);
                    }

                    break;
                case "long":
                    configuration.base_address = "https://passwords.regional-planning-committee.intranet.subdomain.example.com:8443/vault";
                    configuration.email = "external.reviewer.planning-committee@subdomain.example.com";
                    break;
                case "first" or "small":
                    configuration = new BitwardenClientConfiguration();
                    sync = new SyncStatus(SyncState.NotConfigured);
                    break;
            }

            var account = CreateAccount(configuration, sync: sync);
            switch (name)
            {
                case "password":
                    account.OpenSignIn();
                    account.UsesPassword = true;
                    account.Account.MasterPassword = "made up";
                    break;
                case "busy":
                    account.OpenSignIn();
                    account.IsBusy = true;
                    break;
                case "failed":
                    account.OpenSignIn();
                    account.Account.MasterPassword = "";
                    account.SignInCommand.Execute(null);
                    Assert.Equal("Fill in all the fields.", account.Failure);
                    break;
                case "sign-out":
                    account.AskSignOutCommand.Execute(null);
                    break;
            }

            return CreateShell(account);
        }, isSmall ? 760 : 960, isSmall ? 448 : 612);

        static SyncStatus Ask(BitwardenFailureKind reason, ServerQuestion question) => new(SyncState.Stopped, reason, SyncFailureText.Describe(reason), Question: question);
    }

    [Theory]
    [InlineData(BitwardenFailureKind.CertificateNotTrusted, 2)]
    [InlineData(BitwardenFailureKind.HttpNotConfirmed, 2)]
    [InlineData(BitwardenFailureKind.KeyDerivationWeakened, 2)]
    [InlineData(BitwardenFailureKind.CertificateNoLongerTrusted, 0)]
    public void NoComesFirstAndYesNeverHasTheKeyboard(BitwardenFailureKind reason, int answers)
    {
        Ui.Run(() =>
        {
            ServerQuestion? question = reason switch
            {
                BitwardenFailureKind.CertificateNotTrusted => AskAbout(),
                BitwardenFailureKind.HttpNotConfirmed => new PlainHttpQuestion("vault.example.com:80"),
                BitwardenFailureKind.KeyDerivationWeakened => new WeakerKeyQuestion(600_000, 100_000),
                _ => null,
            };
            var account = CreateAccount(CreateConfiguration(Vault), sync: new SyncStatus(SyncState.Stopped, reason, SyncFailureText.Describe(reason), Question: question));
            using var shown = new ShellTests.Shown(CreateShell(account), 960, 612);
            var box = Ui.Find<Border>(shown.View).Single(border => border.Name == "Question");
            var buttons = Ui.Find<Button>(box).Where(button => button.IsVisible).ToList();
            Assert.Equal(answers, buttons.Count);
            if (answers > 0)
            {
                Assert.Equal("No", buttons[0].Content);
                Assert.StartsWith("Yes", (string)buttons[1].Content);
                Assert.False(buttons[1].IsFocused || buttons[1].IsDefault);
                Assert.Equal(account.Account.Question!.Text, Ui.Texts(box).ElementAt(1));
            }
            else
            {
                Assert.DoesNotContain(Ui.Find<Button>(shown.View), button => button.IsVisible && button.Content is string text && text.StartsWith("Yes", StringComparison.Ordinal));
                Assert.Contains(Ui.Texts(shown.View), text => text.EndsWith(SyncFailureText.GetAdvice(reason, isAboveSignOut: true)!, StringComparison.Ordinal));
            }
        });
    }

    [Fact]
    public void TheCertificateIsSaidAsItIs()
    {
        var configuration = CreateConfiguration(Vault);
        configuration.windows_trusted_server = "vault.example.com:443";
        var account = CreateAccount(configuration);
        Assert.Equal((true, "Windows trusts it.", null), (account.IsCertificateTrusted, account.TrustText, account.Fingerprint));

        // Another one came, and then Windows trusted only the one before.
        var other = CreateAccount(configuration, sync: new SyncStatus(SyncState.Retrying, BitwardenFailureKind.CertificateNoLongerTrusted, "Reason.", ConsecutiveFailures: 3));
        Assert.Equal(("Windows trusted the one before.", StatusText.OtherCertificate), (other.TrustText, other.Problem));
        Assert.StartsWith("Reason. ", other.ProblemAdvice);
        Assert.Contains("choose Sign out below", other.ProblemAdvice);

        // Without encryption there is no certificate.
        configuration = CreateConfiguration("http://vault.example.com");
        configuration.windows_trusted_server = "vault.example.com:80";
        Assert.False(CreateAccount(configuration).IsCertificateTrusted);
    }

    [Fact]
    public void EmptyFieldsAreMarkedOnlyAfterATry()
    {
        var account = CreateAccount(new BitwardenClientConfiguration());
        Assert.False(account.IsSomethingMissing);
        account.SignInCommand.Execute(null);
        Assert.True(account.IsSomethingMissing);
    }

    [Fact]
    public async Task SignInAsksAboutTheCertificateAndGoesOnAfterTheYes()
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var configuration = new BitwardenClientConfiguration();
        var account = CreateAccount(configuration);
        Assert.Equal(("Sign in to begin", true, false), (account.Headline, account.ShowsForm, account.CanCancel));

        account.UsesPassword = true;
        (account.Account.BaseAddress, account.Account.Email, account.Account.MasterPassword) = (server.Address, Email, Password);
        await account.SignInCommand.ExecuteAsync(null);
        Assert.Empty(server.Requests);
        Assert.True(account.HasQuestion);
        Assert.Equal((null, false), (account.Failure, account.ShowsForm));
        Assert.True(account.Facts[^1].IsCode);

        await account.AcceptCommand.ExecuteAsync(null);
        Assert.Equal((false, null, true, false), (account.HasQuestion, account.Failure, account.IsSignedIn, account.ShowsForm));
        Assert.Equal(("Account", "Master password", true), (account.Headline, account.Method, account.IsCertificateAccepted));
        Assert.Null(account.Account.MasterPassword);
    }

    [Fact]
    public async Task ANoSendsNothingAndTheFieldsComeBack()
    {
        var server = StartServer(LoopbackServer.CreateCertificate());
        var account = CreateAccount(new BitwardenClientConfiguration());
        account.UsesPassword = true;
        (account.Account.BaseAddress, account.Account.Email, account.Account.MasterPassword) = (server.Address, Email, Password);
        await account.SignInCommand.ExecuteAsync(null);
        account.DeclineCommand.Execute(null);

        Assert.Empty(server.Requests);
        Assert.Equal((false, true, null), (account.HasQuestion, account.ShowsForm, account.Account.MasterPassword));
    }

    [Theory]
    [InlineData("""{"error":"invalid_grant","error_description":"invalid_username_or_password"}""", "The email address or master password is not correct.")]
    [InlineData("{}", null)]
    public async Task ARefusedSignInSaysWhyAndKeepsTheAddress(string body, string? text)
    {
        var server = StartServer();
        var good = server.Answer;
        server.Answer = request => request.Path == Token ? new Reply(400, body) : good(request);
        var account = CreateAccount(new BitwardenClientConfiguration());
        account.UsesPassword = true;
        (account.Account.BaseAddress, account.Account.Email, account.Account.MasterPassword) = (server.Address, Email, "wrong");
        await account.SignInCommand.ExecuteAsync(null);

        Assert.NotNull(account.Failure);
        Assert.Equal(text ?? account.Failure, account.Failure);
        Assert.Equal((true, false, server.Address, null), (account.ShowsForm, account.IsBusy, account.Account.BaseAddress, account.Account.MasterPassword));
    }

    [Fact]
    public async Task AnAddressThatIsBeingEditedIsNotUsed()
    {
        var (server, other) = (StartServer(), StartServer());
        var configuration = CreateConfiguration(server);
        var service = CreateService(configuration);
        var account = CreateAccount(configuration, service);
        account.OpenSignIn();
        account.Account.BaseAddress = other.Address;
        await service.SyncNowAsync();
        Assert.NotEmpty(server.Requests);
        Assert.Empty(other.Requests);

        // Going away forgets what stands in the fields.
        account.Account.MasterPassword = Password;
        account.Leave();
        Assert.Equal((server.Address, null, true), (account.Account.BaseAddress, account.Account.MasterPassword, account.ShowsAccount));
        Assert.True(account.IsSignedIn);
    }

    [Fact]
    public void SigningOutAndForgettingTheCertificateAskFirst()
    {
        var configuration = CreateConfiguration(Vault);
        configuration.windows_trusted_server = "vault.example.com:443";
        var account = CreateAccount(configuration);
        Assert.True(account.IsCertificateTrusted);
        account.AskForgetCertificateCommand.Execute(null);
        account.AskSignOutCommand.Execute(null);
        Assert.Equal(["Forget and sign out", "Sign out"], _asked.Select(question => question.Yes));
        Assert.True(account.IsSignedIn);
        Assert.DoesNotContain("could not read", _asked[1].Text); // there are no such files

        _asked[0].Run();
        Assert.Equal((false, true, true), (account.IsSignedIn, account.ShowsForm, configuration.asks_about_certificate_again));
        Assert.Equal((Vault, Email), (account.Account.BaseAddress, account.Account.Email));
        Assert.Equal("Sign in", account.Headline);
    }

    [Fact]
    public void ARefusedKeyIsNotFilledInAgain()
    {
        var configuration = CreateConfiguration(Vault);
        (configuration.refresh_token, configuration.client_id, configuration.client_secret) = (null, "user.example", "made up");
        var account = CreateAccount(configuration);
        account.OpenSignIn();
        Assert.Equal(("user.example", "made up", true), (account.Account.AuthorizationClientId, account.Account.AuthorizationClientSecret, account.UsesApiKey));

        account = CreateAccount(configuration, sync: new SyncStatus(SyncState.Stopped, BitwardenFailureKind.ApiKeyRejected, "x"));
        Assert.Equal(("x", "Try once more"), (account.Problem, account.RetryText));
        account.OpenSignIn();
        Assert.Equal((null, null, "Sign in again"), (account.Account.AuthorizationClientId, account.Account.AuthorizationClientSecret, account.Headline));
        account.CancelCommand.Execute(null);
        Assert.True(account.ShowsAccount);
    }
}
