using System.Security.Cryptography;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Utilities;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("autotype-test").FullName;
    private readonly string _path;

    public SettingsFileTests() => _path = Path.Combine(_folder, "client.settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>What a damaged disk, a stopped PC or another Windows account leaves behind.</summary>
    public static TheoryData<string> Unreadable =>
    [
        "",
        "null",
        new string('\0', 200),
        """{"base_address":"https://vault.exam""",
        $$"""{"refresh_token":"<Protected>{{Convert.ToBase64String(RandomNumberGenerator.GetBytes(230))}}"}""",
    ];

    [Fact]
    public void SettingsComeBack()
    {
        var file = Create();
        var settings = file.Load();
        Assert.Null(settings.refresh_token);
        settings.refresh_token = "REFRESH";
        file.Save(settings);

        file = Create();
        Assert.Equal("REFRESH", file.Load().refresh_token);
        Assert.Null(file.Problem);
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void LastCopyTakesThePlaceOfAnUnreadableFile(string text)
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        File.WriteAllText(_path, text);

        var file = Create();
        Assert.Equal("REFRESH", file.Load().refresh_token);

        Assert.Equal("The file with your sign-in could not be read. AutoType uses the last copy of it.", file.Problem);
        Assert.Equal(text, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.unreadable-*"))));
        Assert.Equal("REFRESH", Create().Load().refresh_token);
    }

    [Theory]
    [MemberData(nameof(Unreadable))]
    public void WithoutAGoodCopyTheAppStartsAsNew(string text)
    {
        File.WriteAllText(_path, text);
        File.WriteAllText(_path + ".bak", text);

        var file = Create();
        Assert.False(file.Load().Validate());

        Assert.StartsWith("The file with your sign-in could not be read. AutoType starts without it and keeps the file as client.settings.json.unreadable-", file.Problem);
        Assert.Equal(2, Directory.GetFiles(_folder, "*.unreadable-*").Length);
        file = Create();
        Assert.False(file.Load().Validate());
        Assert.Null(file.Problem);
    }

    [Fact]
    public void InterruptedWriteLeavesTheOldFile()
    {
        var file = Create();
        file.Save(new() { refresh_token = "OLD" });
        Directory.CreateDirectory(_path + ".tmp"); // so nothing can be written there

        Assert.ThrowsAny<Exception>(() => file.Save(new() { refresh_token = "NEW" }));

        Assert.Equal("OLD", Create().Load().refresh_token);
    }

    [Fact]
    public void RestOfAnInterruptedWriteDoesNoHarm()
    {
        Create().Save(new() { refresh_token = "OLD" });
        File.WriteAllText(_path + ".tmp", "{");

        var file = Create();
        Assert.Equal("OLD", file.Load().refresh_token);
        file.Save(new() { refresh_token = "NEW" });
        Assert.Equal("NEW", Create().Load().refresh_token);
    }

    [Fact]
    public void ClearedSignInIsInNoCopy()
    {
        var file = Create();
        file.Save(new() { refresh_token = "REFRESH" });
        file.Save(new());

        Assert.All(Directory.GetFiles(_folder), path => Assert.Null(JsonSerializer.Deserialize<BitwardenClientConfiguration>(File.ReadAllText(path))!.refresh_token));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void FileInUseIsNotTakenForAnUnreadableOne()
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        using (File.Open(_path, FileMode.Open, FileAccess.Read, FileShare.Delete)) // it could be renamed, but not read
        {
            Assert.Throws<IOException>(() => Create().Load());
        }

        Assert.Equal("REFRESH", Create().Load().refresh_token);
        Assert.Empty(Directory.GetFiles(_folder, "*.unreadable-*"));
    }

    private SettingsFile<BitwardenClientConfiguration> Create() => new(_path, "sign-in");
}