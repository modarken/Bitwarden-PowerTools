using System.Security.Cryptography;
using System.Text.Json;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Models;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.Utilities;
using Microsoft.Extensions.Logging.Abstractions;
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

    [Fact]
    public void ClearingDeletesTheUnreadableFilesOfTheSignInAndNothingElse()
    {
        File.WriteAllText(_path, "{");
        File.WriteAllText(_path + ".bak", "{");
        const string name = "client.settings.json.unreadable-20260102-030405";
        string[] others =
        [
            name + ".txt", "my " + name, "client.settings.json.unreadable-notes", "backup.settings.json.unreadable-20260102-030405",
            "autotype.settings.json.unreadable-20260102-030405", "vault_backup_20260102_030405.json",
        ];
        Array.ForEach([.. others, name, name + "-2"], other => File.WriteAllText(Path.Combine(_folder, other), "text"));
        var file = Create();
        var configuration = file.Load();
        Assert.Equal(4, Directory.GetFiles(_folder, "client.settings.json*").Count(path => path.Contains(".unreadable-2") && !path.EndsWith(".txt")));
        var (service, settings) = CreateSettings(file, configuration);
        using (service)
        {
            // Nothing else is stored, but such a file can hold a sign-in.
            Assert.False(configuration.Validate());
            Assert.True(settings.CanClearStoredAuthorization);

            settings.ClearStoredAuthorization();

            Assert.False(settings.CanClearStoredAuthorization);
            Assert.Equal([.. others.Append("client.settings.json").Append("client.settings.json.bak").Order()], Directory.GetFiles(_folder).Select(path => Path.GetFileName(path)!).Order());
        }
    }

    [Fact]
    public void UnreadableFileThatCannotBeDeletedIsNamed()
    {
        File.WriteAllText(_path, "{");
        var file = Create();
        var (service, settings) = CreateSettings(file, file.Load());
        using (service)
        {
            using (File.OpenRead(Directory.GetFiles(_folder, "*.unreadable-*").Single()))
            {
                settings.ClearStoredAuthorization();
                Assert.Contains("could not be deleted", settings.AuthorizationDetailText);
                Assert.True(settings.CanClearStoredAuthorization);
            }

            settings.ClearStoredAuthorization();
            Assert.DoesNotContain("could not be deleted", settings.AuthorizationDetailText);
            Assert.False(settings.CanClearStoredAuthorization);
        }
    }

    private static (BitwardenService Service, SettingsControlViewModel Settings) CreateSettings(SettingsFile<BitwardenClientConfiguration> file, BitwardenClientConfiguration configuration)
    {
        var state = new StateController<AutoTypeConfigurationStates>();
        var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, file.Save, state, settingsFile: file);
        return (service, new SettingsControlViewModel(NullLogger<SettingsControlViewModel>.Instance, configuration, file.Save, service, state));
    }

    private SettingsFile<BitwardenClientConfiguration> Create() => new(_path, "sign-in");
}