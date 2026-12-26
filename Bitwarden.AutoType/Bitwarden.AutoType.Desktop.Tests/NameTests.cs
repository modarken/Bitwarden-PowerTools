using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The name that people see stands in <see cref="AppName"/> and nowhere else.</summary>
public sealed partial class NameTests
{
    /// <summary>These are no texts for people: another program or an older version looks for exactly this.</summary>
    private static readonly string[] Fixed = ["AppName.cs", "\"AutoType\" in LoginIndex.cs"]; // the last one is a field in the vault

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

    /// <summary>Windows reads it from the file, for example when it asks for administrator rights.</summary>
    [Fact]
    public void FileHasTheSameName()
    {
        var file = System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(AppName).Assembly.Location);
        Assert.Equal(AppName.Visible, file.FileDescription);
    }

    /// <summary>It gives the name to the start menu, the list of installed apps and the entry that starts with Windows.</summary>
    [Fact]
    public void InstallerHasTheSameName()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(GetThisFile())!, "..", ".."));
        foreach (var script in new[] { "scripts/Build-Release.ps1" })
        {
            Assert.Contains($"\"--packTitle\", \"{AppName.Visible}\"", File.ReadAllText(Path.Combine(root, script)));
        }
    }

    /// <summary>The project of the MSI names each file by hand. With a wrong one the build of all projects fails, and with it the release.</summary>
    [Fact]
    public void TheListOfTheMsiHasTheLibrariesOfTheProgram()
    {
        var folder = Path.Combine(Path.GetDirectoryName(GetThisFile())!, "..", "Bitwarden.AutoType.Desktop.Setup");
        var listed = FileInMsi().Matches(File.ReadAllText(Path.Combine(folder, "Bitwarden.AutoType.Desktop.PublishComponents.wxs"))).Select(file => file.Groups[1].Value)
            .Where(file => file.EndsWith(".dll", StringComparison.Ordinal));
        using var needed = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Bitwarden.AutoType.Desktop.deps.json")));
        var libraries = needed.RootElement.GetProperty("targets").EnumerateObject().SelectMany(target => target.Value.EnumerateObject())
            .SelectMany(library => library.Value.TryGetProperty("runtime", out var files) ? files.EnumerateObject().Select(file => Path.GetFileName(file.Name)) : []);
        Assert.Equal(libraries.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }

    [GeneratedRegex(@"AutoTypeOutDir\)\\([^""]+)""")]
    private static partial Regex FileInMsi();

    [Theory]
    [InlineData("var a = \"VaultHand types\"; // VaultHand", 1)]
    [InlineData("var a = \"AutoType types\"; // AutoType", 1)]
    [InlineData("var a = $\"Exit {AppName.Visible} {parts.AutoType.Places}\"; /* \"AutoType\" */", 0)]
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

    /// <summary>The name, or the one of the versions before, as a word of its own and not as a part of the name of a file, a field or a type.</summary>
    [GeneratedRegex(@"(?<![\w.:/])(VaultHand|AutoType)(?![\w:/]|\.\w)")]
    private static partial Regex Name();

    /// <summary>Comments are matched too, so that a quote in one does not start a text.</summary>
    [GeneratedRegex("""
        //[^\n]*|/\*[\s\S]*?\*/|'(?:[^'\\\n]|\\.)+'|(?<text>\$*(?<q>"{3,})[\s\S]*?\k<q>|(?:\$@|@\$|@)"(?:[^"]|"")*"|\$?"(?:[^"\\\n]|\\.)*")
        """)]
    private static partial Regex CodeParts();

    [GeneratedRegex("<!--[\\s\\S]*?-->")]
    private static partial Regex XamlComment();
}
