using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.API;
using Bitwarden.Utilities;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class SyncStatusTextTests
{
    private static readonly BitwardenClientConfiguration Authorized = new()
    {
        base_address = "https://example.com",
        email = "user@example.com",
        encryption_key = "key",
        client_id = "id",
        client_secret = "secret",
        device_name = "name",
        device_identifier = "device",
    };

    [Fact]
    public void EveryReasonIsOnePlainSentence()
    {
        var texts = Enum.GetValues<BitwardenFailureKind>().Select(kind => SyncFailureText.Describe(kind)).ToList();

        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.All(texts, text => Assert.Matches(@"^[A-Z][^.!?]*(\.\d[^.!?]*)*\.$", text));
    }

    [Fact]
    public void SettingsShowTheReasonInsteadOfAuthorized()
    {
        var status = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.UnsupportedEncryption, "The reason.");

        var snapshot = AuthorizationStateHelper.GetSnapshot(Authorized, status);

        Assert.Equal(("Status: Sign-in stopped", "The reason."), (snapshot.StatusText, snapshot.DetailText));
    }

    [Theory]
    [InlineData(SyncState.Connected, 0)]
    [InlineData(SyncState.Connecting, 0)]
    [InlineData(SyncState.Retrying, 2)]
    public void SettingsStayAsTheyWereWithoutALastingProblem(SyncState state, int failures)
    {
        var snapshot = AuthorizationStateHelper.GetSnapshot(Authorized, new SyncStatus(state, Message: "x", ConsecutiveFailures: failures));

        Assert.Equal("Status: Authorized", snapshot.StatusText);
    }

    [Fact]
    public void FailedManualSyncExplainsTheReason()
    {
        var failure = OperationFailureFormatter.Format("Sync failed", new BitwardenRequestException(BitwardenFailureKind.ServerUnavailable));

        Assert.Equal(("Sync failed", "The server has a problem at the moment."), (failure.Summary, failure.Detail));
    }
}