using Bitwarden.AutoType.Desktop.Services;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>What happens to the backups of older versions. The files are made up and lie in a folder of their own.</summary>
public sealed class OldBackupsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("autotype-test-").FullName;
    private readonly AutoTypeSettings _settings = new();
    private int _saves;
    private int _backupSaves;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void TurnOff(BackupSettings backups) => OldBackups.TurnOff(backups, _ => _backupSaves++, _settings, _ => _saves++);

    [Fact]
    public void ThePlanEndsAndNothingElseChanges()
    {
        var file = Path.Combine(_folder, "backup-2020-01-01_00-00-00.bwbackup");
        File.WriteAllText(file, "made up");
        File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)); // older than any limit
        var backups = new BackupSettings
        {
            ConfiguredBackupFolder = _folder, ScheduledBackupEnabled = true, ScheduledBackupPassword = "made up", CronSchedule = "0 6 * * *",
            RetentionCount = 1, RetentionDays = 1, ShowBackupNotifications = false, LastBackupTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        var before = Describe(backups);

        TurnOff(backups);
        Assert.False(backups.ScheduledBackupEnabled);
        Assert.Equal((1, 1, true), (_saves, _backupSaves, _settings.HadBackups));
        Assert.Equal((file, "made up"), (Assert.Single(Directory.GetFiles(_folder)), File.ReadAllText(file)));

        TurnOff(backups);
        Assert.Equal((1, 1), (_saves, _backupSaves));

        // An older version finds everything else as it left it.
        backups.ScheduledBackupEnabled = true;
        Assert.Equal(before, Describe(backups));

        // The password is locked in another way each time it is written.
        static string Describe(BackupSettings backups) =>
            string.Join(';', typeof(BackupSettings).GetProperties().Select(property => $"{property.Name}={property.GetValue(backups)}"));
    }

    [Fact]
    public void AFolderOrAFileIsEnoughToTellAboutIt()
    {
        Assert.False(OldBackups.WereUsed(new BackupSettings(), _folder));
        File.WriteAllText(Path.Combine(_folder, "backup-1.bwbackup"), "");
        Assert.True(OldBackups.WereUsed(new BackupSettings(), _folder));

        var folder = Path.Combine(_folder, "not there");
        var backups = new BackupSettings { ConfiguredBackupFolder = folder };
        Assert.Equal(folder, OldBackups.GetFolder(backups));
        TurnOff(backups);
        Assert.True(_settings.HadBackups); // somebody chose a folder
        Assert.False(Directory.Exists(folder));
        Assert.Equal(0, _backupSaves);
    }
}
