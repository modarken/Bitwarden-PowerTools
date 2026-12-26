using Bitwarden.AutoType.Desktop.Helpers;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public sealed class StartEntryTests
{
    private readonly Dictionary<string, byte[]> _notes = [];

    private void Keep() => StartEntry.KeepChoice(_notes.GetValueOrDefault, (name, note) => _notes[name] = note);

    [Fact]
    public void ChoiceForTheOldNameCountsForTheNewOne()
    {
        _notes["Bitwarden.AutoType.lnk"] = [3, 0, 7];
        Keep();
        Assert.Equal([3, 0, 7], _notes["VaultHand.lnk"]);
    }

    [Fact]
    public void LaterChoiceStays()
    {
        _notes["Bitwarden.AutoType.lnk"] = [3];
        _notes["VaultHand.lnk"] = [2];
        Keep();
        Assert.Equal([2], _notes["VaultHand.lnk"]);
    }

    [Fact]
    public void WithoutAChoiceNothingIsWritten()
    {
        Keep();
        Assert.Empty(_notes);
    }
}
