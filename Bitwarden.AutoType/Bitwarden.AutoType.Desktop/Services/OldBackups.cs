using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// What is left of the backups that older versions made. This version makes none, and it never changes the files. It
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
            : BackupCopies.UsualFolder;
    }

    public static bool WereUsed(BackupSettings backups, string folder)
    {
        return backups.ScheduledBackupEnabled || backups.LastBackupTime is not null || !string.IsNullOrWhiteSpace(backups.ConfiguredBackupFolder) || BackupCopies.HasFiles(folder);
    }

    /// <summary>Where the files are, and what the user has to know about them.</summary>
    /// <param name="folder">That of the originals.</param>
    /// <param name="documents">That of the encrypted copies.</param>
    public static string Describe(BackupCopyResult result, string folder, string documents)
    {
        var isInProgram = BackupCopies.IsInProgramFolder(folder);
        var texts = new List<string>();
        if (result.HasFailed)
        {
            texts.Add($"Not every backup file could be copied to a safe place. Please copy the files in {(isInProgram ? folder : BackupCopies.UsualFolder)} to another folder yourself: running an installer or removing {AppName.Visible} deletes them there. {AppName.Visible} tries again at the next start.");
        }

        if (result.HasCopies)
        {
            texts.Add($"Copies of your encrypted backup files are in {documents}.");
        }

        if (DescribeReadable(result) is { } readable)
        {
            texts.Add($"{readable} If the originals are still in {BackupCopies.UsualFolder}, the same goes for them.");
        }

        if (!isInProgram)
        {
            texts.Add($"The files in {folder} stay as they are.");
        }
        else if (texts.Count == 0)
        {
            texts.Add($"There are no backup files in {folder}. Files in other folders stay as they are.");
        }
        else if (!result.HasFailed)
        {
            texts.Add($"Running an installer or removing {AppName.Visible} deletes the folder {folder}.");
        }

        texts.Add($"Only version {Constants.LastVersionWithBackups} can open encrypted backup files. Do not install it here, but on another PC or under another Windows account.");
        return string.Join(" ", texts);
    }

    /// <summary>Null when there are none.</summary>
    public static string? DescribeReadable(BackupCopyResult result) => result.Readable switch
    {
        0 => null,
        1 => $"A copy of 1 file without encryption is in {result.ReadableFolder}. Anybody who gets at this Windows account can read it. Move or delete it.",
        var count => $"Copies of {count} files without encryption are in {result.ReadableFolder}. Anybody who gets at this Windows account can read them. Move or delete them.",
    };
}