using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows.Native;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>Where a login was picked, and how that is kept. All paths, titles and ids are made up.</summary>
public sealed class PlaceTests : IDisposable
{
    private static readonly (string, string)[] Folders =
    [
        (@"C:\Users\jane", "%USERPROFILE%"), (@"C:\Users\jane\AppData\Local", "%LOCALAPPDATA%"), (@"C:\Users\jane\AppData\Roaming", "%APPDATA%"),
    ];

    private readonly string _folder = Directory.CreateTempSubdirectory("autotype-places-").FullName;
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    // The first six are the cases of Bitwarden's own tests, so that the marks of its app fit.
    [Theory]
    [InlineData(@"C:\Users\Jane\AppData\Roaming\App\config.json", @"%APPDATA%\App\config.json")]
    [InlineData(@"C:\Users\Jane\AppData\Local\Temp\x.tmp", @"%LOCALAPPDATA%\Temp\x.tmp")]
    [InlineData(@"C:\Users\Jane\Desktop\notes.txt", @"%USERPROFILE%\Desktop\notes.txt")]
    [InlineData(@"C:\Users\JaneDoe\file.txt", @"C:\Users\JaneDoe\file.txt")]
    [InlineData(@"C:/Users/Jane/AppData/Local/App/app.exe", @"%LOCALAPPDATA%\App\app.exe")]
    [InlineData(@"D:\Games\thing.exe", @"D:\Games\thing.exe")]
    [InlineData(@"C:\Users\Jane\AppData\Local\app-1.2.3\a.exe", @"%LOCALAPPDATA%\app-1.2.3\a.exe")]
    public void PathHasTheFormOfBitwarden(string path, string expected)
    {
        Assert.Equal(expected, ProgramPath.Normalize(path, Folders));
    }

    [Theory]
    [InlineData(@"C:\Apps\chat\app-1.2.3\chat.exe", @"C:\Apps\chat\app-10.0.41\chat.exe", true)]
    [InlineData(@"C:\Apps\Ledger_8.1.0.0_x64__abc\ledger.exe", @"C:\Apps\Ledger_8.2.0.0_x64__abc\ledger.exe", true)]
    [InlineData(@"C:\Apps\8.1\ledger.exe", @"c:\apps\8.2\LEDGER.exe", true)]
    [InlineData(@"C:\Apps\ledger.exe", @"C:\Users\Public\ledger.exe", false)]
    [InlineData(@"C:\Apps\ledger 8\ledger.exe", @"C:\Apps\ledger 9\ledger.exe", false)]
    [InlineData(@"C:\Apps\ledger-8.1.exe", @"C:\Apps\ledger-8.2.exe", false)]
    [InlineData(@"\\192.0.2.1\apps\ledger.exe", @"\\192.0.2.2\apps\ledger.exe", false)]
    public void AnUpdateIsTheSamePlaceButACopyIsNot(string first, string second, bool isSame)
    {
        Assert.Equal(isSame, Place.Create(first, "Main")!.Equals(Place.Create(second, "Main")));
        Assert.NotEqual(Place.Create(first, "Main"), Place.Create(first, "Other"));
    }

    [Theory]
    [InlineData("HwndWrapper[Ledger.exe;;0c3f6a7e-1111-2222-3333-444455556666]", "HwndWrapper[Ledger.exe")]
    [InlineData("WindowsForms10.Window.8.app.0.141b42a_r6_ad1", "WindowsForms10.Window.8")]
    [InlineData("Afx:00400000:b:00010003:00000006:0001", "Afx")]
    [InlineData("AfxFrameOrView140u", "AfxFrameOrView140u")]
    [InlineData("#32770", "#32770")]
    public void ClassLosesWhatDiffersInEachStart(string windowClass, string expected)
    {
        Assert.Equal(expected, Place.Create(@"C:\Apps\ledger.exe", windowClass)!.Class);
    }

    [Fact]
    public void WindowsTellsThePathOfAProgram()
    {
        Assert.Equal(Environment.ProcessPath, WindowsAPI.GetProgramPath((uint)Environment.ProcessId), ignoreCase: true);
        Assert.Null(WindowsAPI.GetProgramPath(uint.MaxValue));
    }

    [Fact]
    public void WithoutAPathThereIsNoPlace()
    {
        Assert.Null(Place.Create(null, "Main"));
        Assert.Empty(new PlaceMemory().Find(null));
    }

    [Fact]
    public void KeepsTheNewestLoginsAndTitles()
    {
        var memory = new PlaceMemory(_clock);
        var place = Place.Create(@"C:\Apps\ledger.exe", "Main")!;
        for (var i = 1; i <= PlaceMemory.MostLogins + 3; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            memory.Remember(place, $"login{i}", "title", wasAll: true);
        }

        Assert.Equal(PlaceMemory.MostLogins, memory.Find(place).Count);
        Assert.Equal("login23", memory.Find(place)[0].Id);
        Assert.DoesNotContain(memory.Find(place), login => login.Id is "login1" or "login2" or "login3");

        for (var i = 1; i <= PlaceMemory.MostTitles + 1; i++)
        {
            memory.Remember(place, "login10", $"title {i}", wasAll: true);
        }

        memory.Remember(place, "login10", "title 3", wasAll: true);
        memory.Remember(place, "login10", "only a piece", wasAll: false);
        memory.Remember(place, "login10", "", wasAll: true);
        Assert.Equal(["title 3", "title 6", "title 5", "title 4", "title 2"], memory.Find(place)[0].Titles);
        Assert.Equal(_clock.GetUtcNow(), memory.GetLastUse(place, "login10"));
    }

    [Fact]
    public void ForgetCanBeUndone()
    {
        var memory = new PlaceMemory(_clock);
        var place = Place.Create(@"C:\Apps\ledger.exe", "Main")!;
        foreach (var id in new[] { "1", "2", "3" })
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            memory.Remember(place, id, "title", wasAll: true);
        }

        var before = memory.Serialize();
        var forgotten = memory.Forget(place, "2");
        Assert.Equal(["3", "1"], memory.Find(place).Select(login => login.Id));
        Assert.Null(memory.Forget(place, "2"));

        memory.PutBack(place, forgotten!);
        Assert.Equal(before, memory.Serialize());

        foreach (var id in new[] { "1", "2", "3" })
        {
            memory.Forget(place, id);
        }

        Assert.Empty(memory.Places);
    }

    [Fact]
    public void EachChangeIsSavedAndComesBack()
    {
        var memory = new PlaceMemory(_clock);
        Assert.Equal(PlaceFileState.Good, new PlaceFile(_folder, memory, NullLogger.Instance).State);
        Assert.Empty(Directory.GetFiles(_folder));

        var place = Place.Create($@"C:\Bücher und Ähnliches\{new string('x', 300)}\Kässe 🧾.exe", "Main")!;
        memory.Remember(place, "login1", "Übersicht 🧾 – Anmeldung", wasAll: true);
        memory.PutBack(place, memory.Find(place)[0] with { PressesEnter = false, TypesAtOnce = false });

        var again = new PlaceMemory();
        Assert.Equal(PlaceFileState.Good, new PlaceFile(_folder, again, NullLogger.Instance).State);
        Assert.Equal(place, Assert.Single(again.Places).Place);
        Assert.Equal(memory.Serialize(), again.Serialize());
        var login = Assert.Single(again.Find(place));
        Assert.Equal((false, false, "Übersicht 🧾 – Anmeldung"), (login.PressesEnter, login.TypesAtOnce, login.Titles[0]));

        // Nothing of it can be read in the file, and no other file is left behind.
        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_folder)));
        Assert.DoesNotContain("login1", text);
        Assert.DoesNotContain("Main", text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"version":1,"protected":"AAAA"}""")]
    [InlineData("""{"version":1,"protected":"no base64"}""")]
    [InlineData("""{"version":2,"protected":"AAAA"}""")]
    public void DamagedFileMeansNoPlacesAndTheNextOneIsKept(string text)
    {
        var path = Path.Combine(_folder, PlaceFile.FileName);
        File.WriteAllText(path, text);
        var memory = new PlaceMemory();
        Assert.Equal(PlaceFileState.Damaged, new PlaceFile(_folder, memory, NullLogger.Instance).State);
        Assert.Empty(memory.Places);

        memory.Remember(Place.Create(@"C:\Apps\ledger.exe", "Main")!, "login1", "title", wasAll: true);
        var again = new PlaceMemory();
        Assert.Equal(PlaceFileState.Good, new PlaceFile(_folder, again, NullLogger.Instance).State);
        Assert.Single(again.Places);
    }

    [Theory]
    [InlineData("null", true)]
    [InlineData("[]", true)]
    [InlineData("[null]", false)]
    [InlineData("""[{"path":"C:\\a.exe","class":"Main"}]""", false)]
    [InlineData("""[{"path":"C:\\a.exe","class":"Main","logins":[{"titles":[]}]}]""", false)]
    [InlineData("""[{"path":"C:\\a.exe","class":"Main","logins":[{"id":"1","titles":null}]}]""", false)]
    public void OddTextIsNeverHalfRead(string text, bool isGood)
    {
        var memory = new PlaceMemory();
        Assert.Equal(isGood, memory.TryLoad(text));
        Assert.Empty(memory.Places);
    }

    [Fact]
    public void FileThatIsInUseIsNotOverwritten()
    {
        var path = Path.Combine(_folder, PlaceFile.FileName);
        var place = Place.Create(@"C:\Apps\ledger.exe", "Main")!;
        var memory = new PlaceMemory();
        _ = new PlaceFile(_folder, memory, NullLogger.Instance);
        memory.Remember(place, "login1", "title", wasAll: true);
        var before = File.ReadAllBytes(path);

        var other = new PlaceMemory();
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(PlaceFileState.NotReadable, new PlaceFile(_folder, other, NullLogger.Instance).State);
        }

        other.Remember(place, "login2", "title", wasAll: true);
        Assert.Equal(before, File.ReadAllBytes(path));
    }
}
