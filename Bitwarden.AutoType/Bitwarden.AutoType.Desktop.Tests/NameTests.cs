using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The name that people see stands in <see cref="AppName"/> and nowhere else.</summary>
public sealed partial class NameTests
{
    /// <summary>These are no texts for people: another program or an older version looks for exactly this.</summary>
    private static readonly string[] Fixed = ["AppName.cs", "\"AutoType\" in LoginIndex.cs"];

    [Fact]
    public void NoTextSpellsTheNameOut()
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetThisFile())!, "..", "Bitwarden.AutoType.Desktop"));
        var files = Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories)
            .Where(file => Path.GetExtension(file) is ".cs" or ".xaml" && !file[folder.Length..].Split('\\', '/').Intersect(["bin", "obj"]).Any())
            .ToList();
        Assert.True(files.Count > 50, folder);

        var found = files.SelectMany(file => FindTexts(file).Where(text => Name().IsMatch(text)).Select(text => (File: Path.GetFileName(file), Text: text)))
            .Where(text => !Fixed.Contains(text.File) && !Fixed.Contains($"{text.Text} in {text.File}"));
        Assert.Empty(found);
    }

    [Theory]
    [InlineData("var a = \"AutoType types\"; // AutoType", 1)]
    [InlineData("var a = $\"Exit {AppName.Short} {parts.AutoType.Places}\"; /* \"AutoType\" */", 0)]
    [InlineData("var a = \"https://example.com\"; var b = \"\"\"\nBitwarden AutoType\n\"\"\";", 1)]
    [InlineData("const string Field = \"AutoType:Custom\"; const string Folder = \"Bitwarden.AutoType\"; Run(AutoType);", 0)]
    [InlineData("var a = $\"\"\"{x} \"AutoType\" \"\"\";", 1)]
    public void FindsItInTextsOnly(string code, int count)
    {
        Assert.Equal(count, FindStrings(code).Count(text => Name().IsMatch(text)));
    }

    private static string GetThisFile([CallerFilePath] string file = "") => file;

    private static IEnumerable<string> FindTexts(string file)
    {
        var text = File.ReadAllText(file);
        return Path.GetExtension(file) == ".cs" ? FindStrings(text) : XamlComment().Replace(text, "").Split('\n').Where(line => !line.Contains("x:Class") && !line.Contains("clr-namespace"));
    }

    private static IEnumerable<string> FindStrings(string code) => CodeParts().Matches(code).Where(match => match.Groups["text"].Success).Select(match => match.Value.TrimStart('$', '@'));

    /// <summary>As a word of its own, not as a part of the name of a file, a field or a type.</summary>
    [GeneratedRegex(@"(?<![\w.:/])AutoType(?![\w:/]|\.\w)")]
    private static partial Regex Name();

    /// <summary>Comments are matched too, so that a quote in one does not start a text.</summary>
    [GeneratedRegex("""
        //[^\n]*|/\*[\s\S]*?\*/|'(?:[^'\\\n]|\\.)+'|(?<text>\$*(?<q>"{3,})[\s\S]*?\k<q>|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*")
        """)]
    private static partial Regex CodeParts();

    [GeneratedRegex("<!--[\\s\\S]*?-->")]
    private static partial Regex XamlComment();
}
