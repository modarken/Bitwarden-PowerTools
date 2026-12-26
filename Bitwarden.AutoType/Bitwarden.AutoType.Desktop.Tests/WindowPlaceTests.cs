using System.Windows;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public class WindowPlaceTests
{
    [Theory]
    [InlineData(1.0)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public void SmallWindowStaysOnTheScreenOfItsTarget(double scale)
    {
        // The second screen lies to the left of the first one, and its taskbar is at the top.
        var workArea = new Int32Rect(-2560, 48, 2560, 1392);
        var (width, height) = ((int)(620 * scale), (int)(400 * scale));

        Assert.Equal((-1500 - (width / 2), 700 - (height / 2)), Screens.PlaceOver(new Screen(workArea, new Int32Rect(-2000, 400, 1000, 600), scale), width, height));
        Assert.Equal((-width, 1440 - height), Screens.PlaceOver(new Screen(workArea, new Int32Rect(-100, 1400, 300, 300), scale), width, height));
        Assert.Equal((-2560, 48), Screens.PlaceOver(new Screen(workArea, new Int32Rect(-32000, -32000, 160, 28), scale), width, height));
        Assert.Equal((-width - (int)(12 * scale), 1440 - height - (int)(12 * scale)), Screens.PlaceAtClock(new Screen(workArea, workArea, scale), width, height));
    }

    [Fact]
    public void TooLargeWindowShowsItsBeginning()
    {
        var small = new Int32Rect(0, 0, 500, 300);
        Assert.Equal((0, 0), Screens.PlaceOver(new Screen(small, small, 1), 620, 400));
    }

    [Theory]
    [InlineData(0x3000, 0x2000, ElevationNeed.Yes)]
    [InlineData(0x2000, 0x2000, ElevationNeed.No)]
    [InlineData(0x2000, 0x3000, ElevationNeed.No)]
    [InlineData(null, 0x2000, ElevationNeed.Unknown)]
    [InlineData(0x2000, null, ElevationNeed.Unknown)]
    public void AdministratorRightsHaveThreeAnswers(int? target, int? own, ElevationNeed expected)
    {
        Assert.Equal(expected, ElevationHelper.Compare(target, own));
    }

    [Fact]
    public void AdministratorRightsOfRealPrograms()
    {
        Assert.Equal(ElevationNeed.No, ElevationHelper.CheckProcess((uint)Environment.ProcessId));
        Assert.Equal(ElevationNeed.Yes, ElevationHelper.CheckProcess(4)); // Windows itself
        Assert.Equal(ElevationNeed.Unknown, ElevationHelper.CheckProcess(uint.MaxValue)); // there is none
        Assert.False(ElevationHelper.IsAnotherUser());
    }
}
