using System;
using System.IO;
using System.Linq;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// What is left of the backups that older versions made. This version makes none, and it never touches the files. It only
/// turns the plan off: an older version that is installed again would go on with it and delete old files.
/// </summary>
public static class OldBackups
{
    /// <summary>
    /// Runs at each start. A failure to save is no reason not to start: the next start does it again.
    /// </summary>
    public static void TurnOff(BackupSettings backups, Action<BackupSettings> saveBackups, AutoTypeSettings settings, Action<AutoTypeSettings> save)
    {
        if (!settings.HadBackups && WereUsed(backups, GetFolder(backups)))
        {
            settings.HadBackups = true;
            TrySave(() => save(settings));
        }

        if (backups.ScheduledBackupEnabled)
        {
            backups.ScheduledBackupEnabled = false;
            TrySave(() => saveBackups(backups));
        }
    }

    private static void TrySave(Action save)
    {
        try
        {
            save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program uses the file at this moment.
        }
    }

    /// <summary>Where the files are. The folder does not have to exist.</summary>
    public static string GetFolder(BackupSettings backups)
    {
        return !string.IsNullOrWhiteSpace(backups.ConfiguredBackupFolder) ? backups.ConfiguredBackupFolder
            : TestCopy.IsActive ? Path.Combine(BitwardenConstants.DefaultDataFolderName, "Backups")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bitwarden.AutoType", "Backups");
    }

    public static bool WereUsed(BackupSettings backups, string folder)
    {
        return backups.ScheduledBackupEnabled || backups.LastBackupTime is not null || !string.IsNullOrWhiteSpace(backups.ConfiguredBackupFolder) || HasFiles(folder);
    }

    private static bool HasFiles(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFiles(folder, "backup-*").Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
