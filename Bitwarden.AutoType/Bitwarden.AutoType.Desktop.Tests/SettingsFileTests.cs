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
    ];

    /// <summary>A value that another Windows account protected.</summary>
    private static string Foreign => "<Protected>" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(230));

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

        Assert.Equal("The file with your sign-in could not be read. VaultHand uses the last copy of it.", file.Problem);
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

        Assert.StartsWith("The file with your sign-in could not be read. VaultHand starts without it and keeps the file as client.settings.json.unreadable-", file.Problem);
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
        Array.ForEach([".tmp", ".bak.tmp", ".next.tmp"], end => Directory.CreateDirectory(_path + end)); // so nothing can be written there

        Assert.Throws<IOException>(() => file.Save(new() { refresh_token = "NEW" }));

        Assert.Equal("OLD", Create().Load().refresh_token);
    }

    [Fact]
    public void RestOfAnInterruptedWriteDoesNoHarm()
    {
        Create().Save(new() { refresh_token = "OLD" });
        Array.ForEach([".tmp", ".bak.tmp", ".next.tmp"], end => File.WriteAllText(_path + end, "{"));

        var file = Create();
        Assert.Equal("OLD", file.Load().refresh_token);
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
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
        File.Delete(_path + ".bak");
        using (Lock(_path))
        {
            Assert.Throws<IOException>(() => Create(TimeSpan.Zero).Load());
        }

        Assert.Single(Directory.GetFiles(_folder));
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
        var account = new AccountViewModel(new AppState(TimeProvider.System, AppStatusTests.Good), _ => { }, settings, _ => { });
        using (service)
        {
            using (File.OpenRead(Directory.GetFiles(_folder, "*.unreadable-*").Single()))
            {
                account.SignOutCommand.Execute(null);
                Assert.Contains("could not be deleted", settings.AuthorizationDetailText);
                Assert.True(settings.CanClearStoredAuthorization);

                // There is no button to sign out any more, so the message has one.
                Assert.Equal((settings.AuthorizationDetailText, true, true), (account.Failure, account.CanSignOutAgain, account.ShowsForm));
            }

            account.SignOutCommand.Execute(null);
            Assert.Equal((null, false), (account.Failure, account.CanSignOutAgain));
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

    private SettingsFile<BitwardenClientConfiguration> Create(TimeSpan? patience = null) => new(_path, "sign-in", patience: patience);

    /// <summary>Another program reads the file. It could be renamed, but not read or replaced.</summary>
    private static FileStream Lock(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Delete);

    /// <summary>Another program reads the file, and others may read it too.</summary>
    private static FileStream Hold(string path) => File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public void CopyTakesThePlaceOfAMissingFile()
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        File.Delete(_path);

        var file = Create();

        Assert.Equal("REFRESH", file.Load().refresh_token);
        Assert.Equal("The file with your sign-in was missing. VaultHand uses the last copy of it.", file.Problem);
        File.Delete(_path + ".bak");
        Assert.Equal("REFRESH", Create().Load().refresh_token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CopyInUseIsNotOverwritten(bool isMissing)
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        File.WriteAllText(_path, "{");
        if (isMissing)
        {
            File.Delete(_path);
        }

        var before = Directory.GetFiles(_folder);
        using (Lock(_path + ".bak"))
        {
            Assert.Throws<IOException>(() => Create(TimeSpan.Zero).Load());
        }

        Assert.Equal(before, Directory.GetFiles(_folder));
        Assert.Equal("REFRESH", Create().Load().refresh_token);
    }

    [Fact]
    public void FirstStartAfterTheUpdateMakesACopy()
    {
        File.WriteAllText(_path, """{"refresh_token":"REFRESH"}"""); // without the time of saving, as in 1.4.1
        Assert.Equal("REFRESH", Create().Load().refresh_token);
        Assert.Equal("""{"refresh_token":"REFRESH"}""", File.ReadAllText(_path));

        File.WriteAllText(_path, "{");

        Assert.Equal("REFRESH", Create().Load().refresh_token);
    }

    [Fact]
    public void FileInUseIsLeftAloneAndTheCopyIsTaken()
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        var before = File.ReadAllText(_path);
        var file = Create();
        using (Lock(_path))
        {
            Assert.Equal("REFRESH", file.Load().refresh_token);
        }

        Assert.Null(file.Problem);
        Assert.Equal(before, File.ReadAllText(_path));
    }

    [Fact]
    public async Task WithoutACopyTheStartWaitsForTheFile()
    {
        Create().Save(new() { refresh_token = "REFRESH" });
        File.Delete(_path + ".bak");
        var inUse = Lock(_path);
        var start = Task.Run(() => Create().Load());
        await Task.Delay(1500);
        Assert.False(start.IsCompleted);

        inUse.Dispose();

        Assert.Equal("REFRESH", (await start).refresh_token);
    }

    [Theory]
    [InlineData("")]
    [InlineData(".bak")]
    public void VersionWaitsWhileOneFileIsInUse(string inUse)
    {
        var file = Create();
        file.Save(new() { refresh_token = "OLD" });
        using (Hold(_path + inUse))
        {
            file.Save(new() { refresh_token = "NEW" });
            Assert.True(file.HasOldVersion);
            Assert.Equal("NEW", Create().Load().refresh_token);
        }

        // The file that was free then is the one that is in use now.
        using (Lock(_path + (inUse == "" ? ".bak" : "")))
        {
            Assert.Equal("NEW", Create().Load().refresh_token);
        }

        file = Create();
        Assert.Equal("NEW", file.Load().refresh_token);
        Assert.False(file.HasOldVersion);
        Assert.Equal(["client.settings.json", "client.settings.json.bak"], Directory.GetFiles(_folder).Select(path => Path.GetFileName(path)!).Order());
        Assert.All([_path, _path + ".bak"], path => Assert.Equal("NEW", JsonSerializer.Deserialize<BitwardenClientConfiguration>(File.ReadAllText(path))!.refresh_token));
    }

    [Fact]
    public async Task FileThatIsInUseForAMomentIsStillReplaced()
    {
        var file = Create();
        file.Save(new() { refresh_token = "OLD" });
        var inUse = Hold(_path);
        var free = Task.Run(async () =>
        {
            await Task.Delay(100);
            inUse.Dispose();
        });

        file.Save(new() { refresh_token = "NEW" });

        await free;
        Assert.False(file.HasOldVersion);
    }

    [Fact]
    public void VersionWaitsWhileBothFilesAreInUse()
    {
        var file = Create();
        file.Save(new() { refresh_token = "OLD" });
        using (Hold(_path))
        using (Hold(_path + ".bak"))
        {
            file.Save(new() { refresh_token = "NEW" });
        }

        Assert.Equal("NEW", Create().Load().refresh_token);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OlderCopyDoesNotReplaceANewerFile(bool catchesUp)
    {
        Create().Save(new() { refresh_token = "OLD", trusted_certificate_server = "s", trusted_certificate_sha256 = "f", device_name = "old" });
        var copy = File.ReadAllText(_path + ".bak");
        Create().Save(new() { refresh_token = "NEW", device_name = "old" }); // renewed, and the certificate was taken back
        File.WriteAllText(_path + ".bak", copy);
        var file = Create();
        BitwardenClientConfiguration settings;
        using (Lock(_path))
        {
            settings = file.Load();
            Assert.Equal("OLD", settings.refresh_token);
        }

        if (catchesUp)
        {
            file.CatchUp();
            Assert.Equal(("NEW", null), (settings.refresh_token, settings.trusted_certificate_sha256));
        }

        settings.device_name = "changed";
        file.Save(settings);

        foreach (var end in new[] { "", ".bak" })
        {
            var saved = JsonSerializer.Deserialize<BitwardenClientConfiguration>(File.ReadAllText(_path + end))!;
            Assert.Equal(("NEW", null, null, "changed"), (saved.refresh_token, saved.trusted_certificate_server, saved.trusted_certificate_sha256, saved.device_name));
        }

        Assert.Equal(("NEW", null), (settings.refresh_token, settings.trusted_certificate_sha256));
    }

    /// <summary>Here Windows lets the waiting version be deleted, but not read.</summary>
    [Fact]
    public void WaitingVersionThatCannotBeReadIsKept()
    {
        var file = Create();
        var settings = file.Load();
        settings.refresh_token = "REFRESH";
        file.Save(settings);
        using (Hold(_path))
        using (Hold(_path + ".bak"))
        {
            settings.refresh_token = null;
            file.Save(settings);
        }

        using (Lock(_path + ".next"))
        {
            file = Create();
            Assert.Equal("REFRESH", file.Load().refresh_token);
            Assert.True(file.HasOldVersion);
        }

        file = Create();
        Assert.Null(file.Load().refresh_token);
        Assert.False(file.HasOldVersion);
    }

    [Fact]
    public void ClockThatWasSetBackDoesNotMakeANewVersionOlder()
    {
        File.WriteAllText(_path, $$"""{"refresh_token":"OLD","SavedAt":{{DateTime.UtcNow.AddYears(1).Ticks}}}""");
        var file = Create();
        file.Load();
        using (Hold(_path))
        {
            file.Save(new() { refresh_token = "NEW" });
        }

        Assert.Equal("NEW", Create().Load().refresh_token);
    }

    [Fact]
    public void OneUnreadablePasswordDoesNotTakeTheBackupSettingsWithIt()
    {
        var path = Path.Combine(_folder, "backup.settings.json");
        var text = $$"""{"ConfiguredBackupFolder":"D:\\made up","ScheduledBackupEnabled":true,"CronSchedule":"0 6 * * *","ScheduledBackupPassword":"{{Foreign}}","RetentionCount":3,"RetentionDays":4}""";
        File.WriteAllText(path, text);
        var file = new SettingsFile<BackupSettings>(path, "backup settings", "The password for scheduled backups could not be read. Enter it again.");

        foreach (var settings in new[] { file.Load(), new SettingsFile<BackupSettings>(path, "backup settings").Load() })
        {
            Assert.Equal(("D:\\made up", true, "0 6 * * *", null, 3, 4), (settings.ConfiguredBackupFolder, settings.ScheduledBackupEnabled, settings.CronSchedule, settings.ScheduledBackupPassword, settings.RetentionCount, settings.RetentionDays));
        }

        Assert.Equal("The password for scheduled backups could not be read. Enter it again.", file.Problem);
        Assert.Equal(text, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder, "*.unreadable-*"))));
    }

    [Fact]
    public void CopyIsBetterThanAFileWithAnUnreadableValue()
    {
        Create().Save(new() { refresh_token = "REFRESH", device_name = "name" });
        File.WriteAllText(_path, $$"""{"refresh_token":"{{Foreign}}","device_name":"name"}""");

        Assert.Equal("REFRESH", Create().Load().refresh_token);

        File.WriteAllText(_path, $$"""{"refresh_token":"{{Foreign}}","device_name":"name"}""");
        File.Delete(_path + ".bak");
        var settings = Create().Load();
        Assert.Equal((null, "name"), (settings.refresh_token, settings.device_name));
    }

    [Theory]
    [InlineData("")]
    [InlineData(".bak")]
    public void SignInThatWasClearedWhileAFileWasInUseDoesNotComeBack(string inUse)
    {
        var file = Create();
        file.Save(new() { base_address = "http://127.0.0.1:1", email = "user@example.com", encryption_key = "key", refresh_token = "REFRESH", device_name = "name", device_identifier = "device" });
        var (service, settings) = CreateSettings(file, file.Load());
        using (service)
        {
            using (Hold(_path + inUse))
            {
                settings.ClearStoredAuthorization();
                Assert.Contains("was not cleared from every file, because another program uses one of them", settings.AuthorizationDetailText);
                Assert.True(settings.CanClearStoredAuthorization);
                Assert.Null(Create().Load().refresh_token);
            }

            // The next start finishes it.
            var next = Create();
            var configuration = next.Load();
            Assert.Equal((null, null, "user@example.com"), (configuration.refresh_token, configuration.encryption_key, configuration.email));
            Assert.All(Directory.GetFiles(_folder), path => Assert.Null(JsonSerializer.Deserialize<BitwardenClientConfiguration>(File.ReadAllText(path))!.refresh_token));

            settings.ClearStoredAuthorization();
            Assert.DoesNotContain("not cleared", settings.AuthorizationDetailText);
            Assert.False(settings.CanClearStoredAuthorization);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ClearingAfterAStartWithTheCopyClearsTheNewerSignInToo(bool isStillInUse)
    {
        Create().Save(new() { email = "user@example.com", encryption_key = "old", refresh_token = "OLD" });
        var copy = File.ReadAllText(_path + ".bak");
        Create().Save(new() { email = "user@example.com", encryption_key = "new", client_id = "id", client_secret = "SECRET" });
        File.WriteAllText(_path + ".bak", copy);
        var file = Create();
        var inUse = Lock(_path);
        var (service, settings) = CreateSettings(file, file.Load());
        using (service)
        {
            if (isStillInUse)
            {
                settings.ClearStoredAuthorization();
            }

            inUse.Dispose();
            settings.ClearStoredAuthorization();
        }

        var saved = Create().Load();
        Assert.Equal((null, null, null, null, "user@example.com"), (saved.encryption_key, saved.refresh_token, saved.client_id, saved.client_secret, saved.email));
    }

    [Fact]
    public async Task SyncUsesTheNewerSignInOfAFileThatWasInUse()
    {
        using var server = new LoopbackServer(r => new Reply(200, r.Path switch
        {
            "/identity/connect/token" => """{"access_token":"a.b.c","expires_in":3600}""",
            "/api/accounts/revision-date" => "1767268800000",
            _ => """{"ciphers":[]}""",
        }));
        BitwardenClientConfiguration CreateSignedIn(string token) => new() { base_address = server.Address, email = "user@example.com", encryption_key = "key", refresh_token = token, device_name = "name", device_identifier = "device", authorization_address = server.Address };
        Create().Save(CreateSignedIn("OLD"));
        var copy = File.ReadAllText(_path + ".bak");
        Create().Save(CreateSignedIn("NEW"));
        File.WriteAllText(_path + ".bak", copy);
        var file = Create();
        BitwardenClientConfiguration configuration;
        using (Lock(_path))
        {
            configuration = file.Load();
        }

        var state = new StateController<AutoTypeConfigurationStates>();
        state.SetState(AutoTypeConfigurationStates.Configured);
        using var service = new BitwardenService(NullLogger<BitwardenService>.Instance, configuration, file.Save, state, settingsFile: file);
        await service.SyncNowAsync();

        Assert.Contains("NEW", server.Requests.Single(r => r.Path == "/identity/connect/token").Body);
        Assert.Equal("NEW", Create().Load().refresh_token);
    }

    [Fact]
    public void ClearingThatCannotBeWrittenIsSaid()
    {
        var file = Create();
        file.Save(new() { encryption_key = "key", refresh_token = "REFRESH" });
        var (service, settings) = CreateSettings(file, file.Load());
        Array.ForEach([".tmp", ".bak.tmp", ".next.tmp"], end => Directory.CreateDirectory(_path + end));
        using (service)
        {
            settings.ClearStoredAuthorization();
        }

        Assert.Contains("The sign-in was not cleared, because Windows does not let VaultHand write its settings", settings.AuthorizationDetailText);
        Assert.True(settings.CanClearStoredAuthorization);
    }
}