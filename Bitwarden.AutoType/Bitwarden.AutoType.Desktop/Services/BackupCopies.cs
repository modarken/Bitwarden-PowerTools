using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using Bitwarden.AutoType.Desktop.Helpers;

namespace Bitwarden.AutoType.Desktop.Services;

/// <param name="Copied">The files that got a copy now, or whose copy was found: the name of each one and the hash of its content.</param>
/// <param name="HasFailed">At least one file is still only where an installer deletes it.</param>
/// <param name="HasCopies">There are copies of encrypted files among the documents, from now or from before.</param>
public sealed record BackupCopyResult(IReadOnlyList<string> Copied, bool HasFailed, bool HasCopies)
{
    /// <summary>
    /// There are encrypted files, each one has a copy among the documents with the same content, compared just now, and no
    /// installer deleted one before.
    /// </summary>
    public bool AreAllThere { get; init; }

    /// <summary>How many copies without encryption there are. They stay on this PC.</summary>
    public int Readable { get; init; }

    /// <summary>Where they are.</summary>
    public string ReadableFolder { get; init; } = "";

    /// <summary>How many old files are in the folder of the program, where an installer deletes them.</summary>
    public int Originals { get; init; }

    /// <summary>How many of those have no encryption.</summary>
    public int ReadableOriginals { get; init; }

    /// <summary>The user chose a folder outside of the program, and there are backups in it.</summary>
    public bool HasOthers { get; init; }

    /// <summary>The names of files that had no copy when the installer deleted their folder.</summary>
    public IReadOnlyList<string> Lost { get; init; } = [];

    public static BackupCopyResult Nothing { get; } = new([], HasFailed: false, HasCopies: false);
}

/// <summary>
/// Version 1.4.1 put its backups into the folder of the program when nobody chose another one. Every installer, also that
/// of an older version, replaces this folder and deletes the old one, and the removal empties it. So the files get a copy
/// outside of it: the encrypted ones among the documents of the user, and the others in a folder that stays on this PC,
/// because the documents may be on a server of somebody else. The originals stay as they are.
/// An installer gives this program half a minute and then deletes the old folder, whatever came of the copies. So it
/// copies everything to the folder on this PC, and the first start goes on from there.
/// </summary>
public static partial class BackupCopies
{
    private const string Encrypted = "*.bwbackup";
    private const string Usual = "backup-*";
    private const string FolderName = "Backups";

    /// <summary>The names of files that an installer has not copied yet. It is there before the first copy, because the installer can end this program at any moment.</summary>
    private const string NoteName = "not-copied.txt";
    private const string PartEnding = ".part";
    public const string CopiesName = AppName.Visible + " old backups";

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
    /// <param name="known">What <see cref="BackupCopyResult.Copied"/> said before. The user may have deleted a copy since then.</param>
    /// <param name="checksKnown">Compares those again too. It takes time, so only while somebody reads the result.</param>
    public static BackupCopyResult Create(string chosen, IReadOnlyCollection<string> known, bool checksKnown)
    {
        if (ReadNote(ReadableFolder).Length > 0)
        {
            // A file that another program had open can still be there.
            SaveFromOldInstallation();
        }

        var isInside = IsInProgramFolder(chosen);
        return Create([UsualFolder], isInside ? chosen : null, CopiesFolder, ReadableFolder, known, checksKnown) with { HasOthers = !isInside && HasFiles(chosen) };
    }

    /// <summary>
    /// For the end of an installation over an older version. Its folder has a name made by chance at that moment and is
    /// deleted right afterwards. The documents can be on a slow server, so nothing goes there yet.
    /// </summary>
    public static void SaveFromOldInstallation() => SaveFromOldInstallation(LocalAppData, ReadableFolder, TimeSpan.FromSeconds(2));

    /// <param name="wait">How long another program has to let go of a file before the second try.</param>
    public static void SaveFromOldInstallation(string localAppData, string onThisPc, TimeSpan wait)
    {
        var missing = ReadNote(onThisPc);
        List<(string File, string Name)> files;
        try
        {
            files = [.. Directory.GetDirectories(localAppData, "Bitwarden.*").Where(folder => FolderBeforeDeletion().IsMatch(Path.GetFileName(folder)))
                .SelectMany(folder => ListEverywhere(folder).Select(file => (file, Path.GetRelativePath(folder, file))))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The installation must not fail because of it, but somebody has to look.
            TryWriteNote(onThisPc, [.. missing, FolderName]);
            return;
        }

        missing = [.. missing.Where(name => !files.Exists(file => file.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))];
        if (files.Count == 0)
        {
            return;
        }

        TryWriteNote(onThisPc, [.. missing, .. files.Select(file => file.Name)]);
        foreach (var isSecond in new[] { false, true })
        {
            if (isSecond && files.Count > 0)
            {
                Thread.Sleep(wait);
            }

            foreach (var file in files.ToList())
            {
                if (TryCopy(file.File, onThisPc) is not null)
                {
                    files.Remove(file);
                    TryWriteNote(onThisPc, [.. missing, .. files.Select(left => left.Name)]);
                }
            }
        }
    }

    /// <summary>The user has read which files are lost.</summary>
    public static void ForgetLost() => TryWriteNote(ReadableFolder, []);

    private static string[] ReadNote(string folder)
    {
        try
        {
            var note = Path.Combine(folder, NoteName);
            return File.Exists(note) ? [.. File.ReadAllLines(note).Where(line => line.Length > 0)] : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Without names there is no note.</summary>
    private static void TryWriteNote(string folder, string[] names)
    {
        try
        {
            var note = Path.Combine(folder, NoteName);
            if (names.Length > 0)
            {
                Directory.CreateDirectory(folder);
                File.WriteAllLines(note, names.Distinct(StringComparer.OrdinalIgnoreCase));
            }
            else if (File.Exists(note))
            {
                File.Delete(note);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The copies matter more.
        }
    }

    /// <summary>The usual folder, and what looks like a backup anywhere else in an old installation.</summary>
    private static IEnumerable<string> ListEverywhere(string installation)
    {
        var everywhere = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
        return List(Path.Combine(installation, FolderName), "*")
            .Union(Directory.GetFiles(installation, Encrypted, everywhere), StringComparer.OrdinalIgnoreCase)
            .Union(Directory.GetFiles(installation, Usual, everywhere), StringComparer.OrdinalIgnoreCase);
    }

    /// <param name="folders">They hold only backups.</param>
    /// <param name="mixed">A folder that can hold parts of the program too.</param>
    /// <param name="documents">For the encrypted files.</param>
    /// <param name="onThisPc">For the others.</param>
    /// <param name="known">The files that need no copy any more, by name and content. Another file can get the name of an old one.</param>
    public static BackupCopyResult Create(string[] folders, string? mixed, string documents, string onThisPc, IReadOnlyCollection<string> known, bool checksKnown = false)
    {
        var copied = new List<string>();
        var (isWhole, hasEncrypted, areKnownThere, originals, readable) = (true, false, true, 0, 0);
        string?[] sources = [.. folders, mixed, onThisPc];
        foreach (var folder in sources.OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var encrypted = List(folder, Encrypted);
                hasEncrypted |= encrypted.Length > 0;
                areKnownThere &= encrypted.Where(file => IsKnown(file, known)).All(file => checksKnown && HasCopy(file, documents));
                isWhole &= Copy(encrypted, documents, known, copied);
                if (folder != onThisPc)
                {
                    string[] others = [.. List(folder, folders.Contains(folder) ? "*" : Usual).Except(encrypted)];
                    (originals, readable) = (originals + encrypted.Length + others.Length, readable + others.Length);
                    isWhole &= Copy(others, onThisPc, known, copied);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                isWhole = false;
            }
        }

        var lost = ReadNote(onThisPc);
        return new BackupCopyResult(copied, HasFailed: !isWhole, HasCopies: Count(documents, isEncrypted: true) > 0)
        {
            AreAllThere = isWhole && hasEncrypted && areKnownThere && lost.Length == 0,
            Originals = originals,
            ReadableOriginals = readable,
            Lost = lost,
            Readable = Count(onThisPc, isEncrypted: false),
            ReadableFolder = onThisPc,
        };
    }

    /// <summary>A file that cannot be read is not known, because it can have other content now.</summary>
    private static bool IsKnown(string file, IReadOnlyCollection<string> known)
    {
        try
        {
            return known.Count > 0 && known.Contains(Identify(file, GetContent(file).Hash), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>No name of a file has this sign in it.</summary>
    private static string Identify(string file, string hash) => $"{Path.GetFileName(file)}|{hash}";

    private static bool HasCopy(string file, string folder)
    {
        try
        {
            var content = GetContent(file);
            return List(folder, Encrypted).Any(copy => new FileInfo(copy).Length == content.Size && GetContent(copy) == content);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string[] List(string folder, string pattern) => Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];

    private static int Count(string folder, bool isEncrypted)
    {
        try
        {
            var encrypted = List(folder, Encrypted);
            return isEncrypted ? encrypted.Length : List(folder, "*").Except(encrypted).Count(file => !file.EndsWith(PartEnding, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(file) != NoteName);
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
        foreach (var file in files.Where(file => !IsKnown(file, known)))
        {
            if (TryCopy(file, to) is { } hash)
            {
                copied.Add(Identify(file, hash));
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

    /// <summary>
    /// The hash of the content when there is a file with the same content afterwards, or null. Another file with the same
    /// name stays as it is, and the copy gets a number.
    /// </summary>
    private static string? TryCopy(string file, string to)
    {
        var part = "";
        try
        {
            // Without a folder for documents.
            if (!Path.IsPathFullyQualified(to))
            {
                return null;
            }

            Directory.CreateDirectory(to);
            var content = GetContent(file);
            var target = Path.Combine(to, Path.GetFileName(file));
            for (var i = 2; File.Exists(target); i++)
            {
                if (GetContent(target) == content)
                {
                    return content.Hash;
                }

                target = Path.Combine(to, $"{Path.GetFileNameWithoutExtension(file)} ({i}){Path.GetExtension(file)}");
            }

            // It gets its name only when it is whole.
            part = $"{target}.{Guid.NewGuid():N}{PartEnding}";
            File.Copy(file, part);
            if (GetContent(part) != content)
            {
                return null;
            }

            File.Move(part, target);
            return content.Hash;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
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