using Bitwarden.AutoType.Desktop.Services;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class SyncRetryPolicyTests
{
    [Fact]
    public void PausesDoubleUpToTheNormalSyncInterval()
    {
        var seconds = Enumerable.Range(1, 10).Select(n => SyncRetryPolicy.GetDelay(n).TotalSeconds);

        Assert.Equal([5, 10, 20, 40, 80, 160, 320, 640, 900, 900], seconds);
        Assert.Equal(TimeSpan.FromMinutes(15), SyncRetryPolicy.GetDelay(int.MaxValue));
    }

    [Theory]
    [InlineData(1, 120, 120)]
    [InlineData(1, 2, 5)]
    [InlineData(20, 3600, 3600)]
    [InlineData(1, 864000, 21600)]
    public void ALongerWaitThatTheServerAskedForWinsWithinReason(int failures, int retryAfter, int expected)
    {
        Assert.Equal(TimeSpan.FromSeconds(expected), SyncRetryPolicy.GetDelay(failures, TimeSpan.FromSeconds(retryAfter)));
    }
}