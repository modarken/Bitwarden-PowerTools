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
    public void EveryReasonIsMadeOfPlainSentences()
    {
        var texts = Enum.GetValues<BitwardenFailureKind>().Select(kind => SyncFailureText.Describe(kind)).ToList();

        Assert.Equal(texts.Count, texts.Distinct().Count());
        Assert.All(texts, text => Assert.Matches(@"^[A-Z][^.!?]*(\.\d[^.!?]*)*\.( [A-Z][^.!?]*\.)*$", text));
    }

    [Fact]
    public void SettingsShowTheReasonInsteadOfAuthorized()
    {
        var status = new SyncStatus(SyncState.Stopped, BitwardenFailureKind.UnsupportedEncryption, "The reason.");

        Assert.Equal("The reason.", AuthorizationStateHelper.GetDetail(Authorized, status));
    }

    [Theory]
    [InlineData(SyncState.Connected, 0)]
    [InlineData(SyncState.Connecting, 0)]
    [InlineData(SyncState.Retrying, 2)]
    public void SettingsStayAsTheyWereWithoutALastingProblem(SyncState state, int failures)
    {
        var detail = AuthorizationStateHelper.GetDetail(Authorized, new SyncStatus(state, Message: "x", ConsecutiveFailures: failures));

        Assert.Equal("Stored authorization is available for sync and auto-type.", detail);
    }
}
