using System.Buffers.Text;
using System.Text;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Core.Models;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The addresses with which Bitwarden's own app names a desktop program. All of them are made up.</summary>
public class BitwardenMarksTests
{
    private const string Good = """{"metadata":{"schemaVersion":{"major":1,"minor":0,"patch":0},"pairingTimestamp":1767225600},"appData":{"name":"Ledger","normalizedPath":"%LOCALAPPDATA%\\Ledger Büro\\ledger.exe"},"clientData":{"packagingType":"windows-exe"}}""";

    [Fact]
    public void ReadsThePathOfAPairing()
    {
        Assert.True(BitwardenMarks.TryRead(Address(Good), out var program));
        Assert.Equal(new MarkedProgram(null, @"%LOCALAPPDATA%\Ledger Büro\ledger.exe"), program);
        Assert.True(program!.Fits("any title", @"%localappdata%\ledger büro\LEDGER.EXE"));
        Assert.False(program.Fits(@"%LOCALAPPDATA%\Ledger Büro\ledger.exe", @"C:\ledger.exe"));
        Assert.False(program.Fits("any title", null));

        // A later 1.x may add things.
        Assert.True(BitwardenMarks.TryRead(Address(Good.Replace("\"minor\":0", "\"minor\":7,\"new\":[1]"), "1.7.3") + "&new=1", out program) && program?.Path is not null);
    }

    [Theory]
    [InlineData("1.0.0", "\"major\":1", "\"major\":2")]
    [InlineData("1.0.0", "\"major\":1", "\"major\":\"1\"")]
    [InlineData("1.0.0", "\"minor\":0", "\"minor\":-1")]
    [InlineData("1.0.0", "normalizedPath", "path")]
    [InlineData("1.0.0", "%LOCALAPPDATA%\\\\Ledger Büro\\\\ledger.exe", "")]
    [InlineData("1.0.0", "{\"metadata\"", "[\"metadata\"")]
    [InlineData("2.0.0", "", "")]
    [InlineData("1.0", "", "")]
    public void AnotherVersionOrDamagedDataIsNeverGuessedAt(string version, string old, string replacement)
    {
        Assert.False(BitwardenMarks.TryRead(Address(old.Length == 0 ? Good : Good.Replace(old, replacement), version), out var program));
        Assert.Null(program);
    }

    [Theory]
    [InlineData("desktopapp://autotype")]
    [InlineData("desktopapp://autotype?version=1.0.0")]
    [InlineData("desktopapp://autotype?data=e30")]
    [InlineData("desktopapp://autotype?version=1.0.0&data=e30")]
    [InlineData("desktopapp://autotype?version=1.0.0&data=%%%")]
    [InlineData("desktopapp://somethingelse?version=1.0.0&data=e30")]
    [InlineData("apptitle://")]
    [InlineData("apptitle://   ")]
    public void AddressOfAProgramThatCannotBeUsedIsCounted(string address)
    {
        Assert.False(BitwardenMarks.TryRead(address, out var program));
        Assert.Null(program);
    }

    [Fact]
    public void TitleFitsInsideAndCapitalsDoNotMatter()
    {
        Assert.True(BitwardenMarks.TryRead(" AppTitle://Ledger Büro ", out var program));
        Assert.True(program!.Fits("Welcome to ledger BÜRO 8", null));
        Assert.False(program.Fits("Ledger", null));
        Assert.True(BitwardenMarks.TryRead("https://ledger.example", out program));
        Assert.Null(program);
    }

    [Fact]
    public void IndexKnowsMarksAndOwnSequences()
    {
        var cipher = new Cipher
        {
            Id = "1", Name = "Work", Type = 1,
            Login = new Login { Username = "user", Password = "password", Uri = "apptitle://Ledger", Uris = [new() { Uri = "apptitle://Ledger" }, new() { Uri = "apptitle://" }, new() { Uri = "https://shop.example" }] },
            Fields = [new() { Name = "autotype", Value = "{PASSWORD}{ENTER}" }],
        };
        var index = LoginIndex.Create([cipher], _ => text => text);

        Assert.Equal(1, index.UnusableMarks);
        Assert.Equal(new BitwardenMark(index.Logins[0], IsForPath: false), Assert.Single(index.FindMarks("The Ledger", @"C:\ledger.exe")));
        Assert.Empty(index.FindMarks("Another", @"C:\ledger.exe"));
        Assert.Equal(["shop.example"], index.Logins[0].Hosts);
        Assert.Empty(index.Logins[0].FieldNames);
        Assert.Equal("{PASSWORD}{ENTER}", index.GetSequence(index.Logins[0]));

        // The mark names only the title, so the list comes first, without Enter.
        var decision = HotkeyDecision.Decide(new HotkeySituation { Index = index, Title = "The Ledger", Program = "x", Marks = index.FindMarks("The Ledger", null) });
        Assert.Equal((HotkeyStep.Choose, "{PASSWORD}"), (decision.Step, decision.Request!.Known[0].Sequence));
    }

    [Fact]
    public void SlowPatternDoesNotHoldUpTheHotkey()
    {
        var field = new AutoTypeCustomField { Title = "^(a+)+$" };
        Assert.True(AutoTypeRuleMatcher.TryCreateMatcher(field, out var matcher, out _));
        var start = System.Diagnostics.Stopwatch.StartNew();
        Assert.False(AutoTypeRuleMatcher.IsMatch(field, matcher!, new string('a', 60) + "!", "", ""));
        Assert.True(start.Elapsed < TimeSpan.FromSeconds(5), $"{start.Elapsed}");
    }

    [Fact]
    public void OldRulesHonourWhatTheyExclude()
    {
        var field = new AutoTypeCustomField { Target = "Ledger", ExcludeTitle = "Chat", ExcludeProcess = "browser" };
        Assert.True(AutoTypeRuleMatcher.TryCreateMatcher(field, out var matcher, out _));
        Assert.True(AutoTypeRuleMatcher.IsMatch(field, matcher!, "Ledger", "ledger", ""));
        Assert.False(AutoTypeRuleMatcher.IsMatch(field, matcher!, "Ledger Chat", "ledger", ""));
        Assert.False(AutoTypeRuleMatcher.IsMatch(field, matcher!, "Ledger", "browser", ""));
    }

    private static string Address(string data, string version = "1.0.0") => $"desktopapp://autotype?version={version}&data={Base64Url.EncodeToString(Encoding.UTF8.GetBytes(data))}";
}
