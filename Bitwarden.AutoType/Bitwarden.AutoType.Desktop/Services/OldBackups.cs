using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>A paragraph about the old backups.</summary>
/// <param name="Path">The whole path of the folder it is about, when the text has only its name.</param>
public sealed record BackupLine(string Text, string? Path = null);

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
    public static IReadOnlyList<BackupLine> Describe(BackupCopyResult result, string folder, string documents)
    {
        var isInProgram = BackupCopies.IsInProgramFolder(folder);
        var isSafe = result is { AreAllThere: true, HasFailed: false, HasCopies: true, Readable: 0, ReadableOriginals: 0, Lost.Count: 0 } && isInProgram;
        var lines = new List<BackupLine>();
        if (result.HasFailed)
        {
            Add($"Not every backup file could be copied to a safe place. Please copy the files in {(isInProgram ? folder : BackupCopies.UsualFolder)} to another folder yourself: running an installer or removing {AppName.Visible} deletes them there. {AppName.Visible} tries again at the next start.");
        }

        if (result.Lost.Count > 0)
        {
            Add($"An installer deletes the old folder of the program, and {AppName.Visible} could not copy {(result.Lost.Count == 1 ? "this backup file" : $"these {result.Lost.Count} backup files")} before: {SayNames(result.Lost)}. If you have no other copy, it is lost.");
        }

        if (result.HasCopies)
        {
            const string Place = $"in “{BackupCopies.CopiesName}” in your documents.";
            Add(isSafe ? $"Your old encrypted backup files are safe. Copies are {Place}" : $"Copies of your encrypted backup files are {Place}", documents);
            Add("Your documents may be in a cloud. If the password of the backups was short, move them.");
        }

        if (DescribeReadable(result) is { } readable)
        {
            Add(readable);
        }

        if (!isInProgram)
        {
            Add($"The files in {folder} stay as they are.");
        }

        if (result is { Originals: > 0, HasFailed: false })
        {
            Add(isSafe ? $"The old backup folder inside the program is deleted when you run an installer or remove {AppName.Visible}." : DescribeOriginals(result), isInProgram ? folder : BackupCopies.UsualFolder);
        }
        else if (lines.Count == 0)
        {
            Add($"There are no backup files in {folder}. Files in other folders stay as they are.");
        }

        Add($"Only version {Constants.LastVersionWithBackups} can open the {(isSafe ? "" : "encrypted ")}files. Do not install it here. Use another PC or Windows account.");
        return lines;

        void Add(string text, string? path = null) => lines.Add(new BackupLine(text, path));
    }

    /// <summary>A few are enough to know which ones it is about.</summary>
    private static string SayNames(IReadOnlyList<string> names)
    {
        const int Most = 5;
        return string.Join(", ", names.Take(Most)) + (names.Count > Most ? $" and {names.Count - Most} more" : "");
    }

    private static string DescribeOriginals(BackupCopyResult result)
    {
        var where = $"in the old backup folder inside the program. It is deleted when you run an installer or remove {AppName.Visible}.";
        var files = result.Originals == 1 ? $"1 old file is still {where}" : $"{result.Originals} old files are still {where}";
        return result.ReadableOriginals switch
        {
            0 => files,
            var count when count == result.Originals => $"{files} Anybody who gets at this Windows account can read {(count == 1 ? "it" : "them")}.",
            1 => $"{files} 1 of them has no encryption, so anybody who gets at this Windows account can read it.",
            var count => $"{files} {count} of them have no encryption, so anybody who gets at this Windows account can read them.",
        };
    }

    /// <summary>Null when there are none.</summary>
    public static string? DescribeReadable(BackupCopyResult result) => result.Readable switch
    {
        0 => null,
        1 => $"A copy of 1 file without encryption is in {result.ReadableFolder}. Anybody who gets at this Windows account can read it. Move or delete it.",
        var count => $"Copies of {count} files without encryption are in {result.ReadableFolder}. Anybody who gets at this Windows account can read them. Move or delete them.",
    };
}