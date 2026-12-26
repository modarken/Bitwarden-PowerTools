using System;
using System.IO;
using System.Linq;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>
/// Started with <c>--test-folder</c> and an existing folder, the program is a separate copy for trying something out
/// beside an installed AutoType: it keeps its settings in that folder, takes no hotkey, has no icon at the clock and
/// looks for no update.
/// </summary>
public static class TestCopy
{
    public const string Switch = "--test-folder";

    public static bool IsActive { get; private set; }

    /// <summary>Has to run before anything reads a setting. False when the folder cannot be used, and then nothing may start.</summary>
    public static bool TryApply(string[] args)
    {
        if (!args.Contains(Switch))
        {
            return true;
        }

        if (FindFolder(args) is not { } folder)
        {
            return false;
        }

        BitwardenConstants.DefaultDataFolderName = folder;
        IsActive = true;
        return true;
    }

    /// <summary>The wanted folder, or null when it is missing, not a full path, or that of the installed AutoType.</summary>
    public static string? FindFolder(string[] args)
    {
        var folder = args.SkipWhile(argument => argument != Switch).Skip(1).FirstOrDefault();
        if (!Path.IsPathFullyQualified(folder ?? "") || !Directory.Exists(folder))
        {
            return null;
        }

        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), BitwardenConstants.RegularDataFolderName);
        return (folder + Path.DirectorySeparatorChar).StartsWith(installed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? null : folder;
    }
}
