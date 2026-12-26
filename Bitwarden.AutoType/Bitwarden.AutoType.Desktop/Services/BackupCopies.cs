using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Bitwarden.AutoType.Desktop.Helpers;

namespace Bitwarden.AutoType.Desktop.Services;

/// <param name="Copied">The names of the files that got a copy now, or whose copy was found.</param>
/// <param name="HasFailed">At least one file is still only where an installer deletes it.</param>
/// <param name="HasCopies">There are copies of encrypted files among the documents, from now or from before.</param>
public sealed record BackupCopyResult(IReadOnlyList<string> Copied, bool HasFailed, bool HasCopies)
{
    /// <summary>How many copies without encryption there are. They stay on this PC.</summary>
    public int Readable { get; init; }

    /// <summary>Where they are.</summary>
    public string ReadableFolder { get; init; } = "";

    public static BackupCopyResult Nothing { get; } = new([], HasFailed: false, HasCopies: false);
}

/// <summary>
/// Version 1.4.1 put its backups into the folder of the program when nobody chose another one. Every installer, also that
/// of an older version, replaces this folder and deletes the old one, and the removal empties it. So the files get a copy
/// outside of it: the encrypted ones among the documents of the user, and the others in a folder that stays on this PC,
/// because the documents may be on a server of somebody else. The originals stay as they are.
/// </summary>
public static partial class BackupCopies
{
    private const string Encrypted = "*.bwbackup";
    private const string Usual = "backup-*";
    private const string FolderName = "Backups";
    private const string CopiesName = AppName.Visible + " old backups";

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    /// <summary>The installer makes it from the package id, which never changes.</summary>
    public static string ProgramFolder => Path.Combine(LocalAppData, "Bitwarden.AutoType");

    public static string UsualFolder => Path.Combine(ProgramFolder, FolderName);

    public static string CopiesFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), CopiesName);

    /// <summary>For files without encryption. It is on this PC and under the same protection as the folder of the program.</summary>
    public static string ReadableFolder => Path.Combine(LocalAppData, CopiesName);

    public static bool IsInProgramFolder(string folder)
    {
        try
        {
            return Path.GetFullPath(folder + Path.DirectorySeparatorChar).StartsWith(ProgramFolder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Runs at each start, because a file may have been in use the last time.</summary>
    /// <param name="chosen">The folder that the user chose, or the usual one.</param>
    /// <param name="known">The files that have a copy already. The user may have deleted it since then.</param>
    public static BackupCopyResult Create(string chosen, IReadOnlyCollection<string> known) =>
        Create([UsualFolder], IsInProgramFolder(chosen) ? chosen : null, CopiesFolder, ReadableFolder, known);

    /// <summary>
    /// For the end of an installation over an older version. Its folder has a name made by chance at that moment and is
    /// deleted right afterwards, before the program starts for the first time.
    /// </summary>
    public static void SaveFromOldInstallation() => SaveFromOldInstallation(LocalAppData, CopiesFolder, ReadableFolder);

    public static void SaveFromOldInstallation(string localAppData, string documents, string onThisPc)
    {
        try
        {
            string[] folders = [.. Directory.GetDirectories(localAppData, "Bitwarden.*").Where(folder => FolderBeforeDeletion().IsMatch(Path.GetFileName(folder)))
                .Select(folder => Path.Combine(folder, FolderName))];
            if (Create(folders, null, documents, onThisPc, []).HasFailed)
            {
                // The documents cannot be used at this moment. The next start copies from here to there.
                Copy(folders.SelectMany(folder => List(folder, Encrypted)), onThisPc, [], []);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The installation must not fail because of it.
        }
    }

    /// <param name="folders">They hold only backups.</param>
    /// <param name="mixed">A folder that can hold parts of the program too.</param>
    /// <param name="documents">For the encrypted files.</param>
    /// <param name="onThisPc">For the others.</param>
    /// <param name="known">The names of files that need no copy any more.</param>
    public static BackupCopyResult Create(string[] folders, string? mixed, string documents, string onThisPc, IReadOnlyCollection<string> known)
    {
        var copied = new List<string>();
        var isWhole = true;
        string?[] sources = [.. folders, mixed, onThisPc];
        foreach (var folder in sources.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var encrypted = List(folder, Encrypted);
                isWhole &= Copy(encrypted, documents, known, copied);
                if (folder != onThisPc)
                {
                    isWhole &= Copy(List(folder, folders.Contains(folder) ? "*" : Usual).Except(encrypted), onThisPc, known, copied);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                isWhole = false;
            }
        }

        return new BackupCopyResult(copied, HasFailed: !isWhole, HasCopies: Count(documents, isEncrypted: true) > 0) { Readable = Count(onThisPc, isEncrypted: false), ReadableFolder = onThisPc };
    }

    private static string[] List(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

    private static int Count(string folder, bool isEncrypted)
    {
        try
        {
            var encrypted = List(folder, Encrypted);
            return isEncrypted ? encrypted.Length : List(folder, "*").Except(encrypted).Count();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    /// <summary>False when a file got no copy.</summary>
    private static bool Copy(IEnumerable<string> files, string to, IReadOnlyCollection<string> known, List<string> copied)
    {
        var isWhole = true;
        foreach (var file in files.Where(file => !known.Contains(Path.GetFileName(file), StringComparer.OrdinalIgnoreCase)))
        {
            if (TryCopy(file, to))
            {
                copied.Add(Path.GetFileName(file));
            }
            else
            {
                isWhole = false;
            }
        }

        return isWhole;
    }

    public static bool HasFiles(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFiles(folder, Usual).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when there is a file with the same content afterwards. Another file with the same name stays as it is.</summary>
    private static bool TryCopy(string file, string to)
    {
        var part = "";
        try
        {
            // Without a folder for documents.
            if (!Path.IsPathFullyQualified(to))
            {
                return false;
            }

            Directory.CreateDirectory(to);
            var content = GetContent(file);
            var target = Path.Combine(to, Path.GetFileName(file));
            for (var i = 2; File.Exists(target); i++)
            {
                if (GetContent(target) == content)
                {
                    return true;
                }

                target = Path.Combine(to, $"{Path.GetFileNameWithoutExtension(file)} ({i}){Path.GetExtension(file)}");
            }

            // It gets its name only when it is whole.
            part = $"{target}.{Guid.NewGuid():N}.part";
            File.Copy(file, part);
            if (GetContent(part) != content)
            {
                return false;
            }

            File.Move(part, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            TryDelete(part);
        }
    }

    /// <summary>Only for the unfinished copy that was made here.</summary>
    private static void TryDelete(string part)
    {
        try
        {
            if (File.Exists(part))
            {
                File.Delete(part);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It has a name of its own and is in nobody's way.
        }
    }

    private static (long Size, string Hash) GetContent(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        return (stream.Length, Convert.ToHexString(SHA256.HashData(stream)));
    }

    [GeneratedRegex("^Bitwarden\\.[A-Za-z0-9]{16}$")]
    private static partial Regex FolderBeforeDeletion();
}