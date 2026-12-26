using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>Paths of programs in a form that can be compared later.</summary>
public static partial class ProgramPath
{
    private static readonly (string Folder, string Token)[] UserFolders =
    [
        (Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "%USERPROFILE%"),
        (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "%LOCALAPPDATA%"),
        (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "%APPDATA%"),
    ];

    /// <summary>
    /// Puts a token in place of the folder of the user. This is the form in which Bitwarden's desktop app writes a path into
    /// the vault: apps/desktop/desktop_native/autotype/src/app_data/path/normalizer.rs in bitwarden/clients.
    /// </summary>
    public static string Normalize(string path, IEnumerable<(string Folder, string Token)>? folders = null)
    {
        path = path.Replace('/', '\\');
        foreach (var (folder, token) in (folders ?? UserFolders).Where(f => f.Folder.Length > 0).OrderByDescending(f => f.Folder.Length))
        {
            if (path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (path.Length == folder.Length || path[folder.Length] == '\\'))
            {
                return token + path[folder.Length..];
            }
        }

        return path;
    }

    /// <summary>
    /// The same without version numbers in the names of folders, because many programs are in a new folder after each
    /// update: "app-1.2.3", or "Name_1.2.3.0_x64__id" from the store. The name of the file stays as it is, and so does a
    /// path on another computer, whose address looks like a version number.
    /// </summary>
    public static string NormalizeForPlace(string path, IEnumerable<(string Folder, string Token)>? folders = null)
    {
        path = Normalize(path, folders);
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? path : VersionInFolder.Replace(path, "*");
    }

    [GeneratedRegex(@"(?<![\d.])\d+(\.\d+)+(?=[^\\]*\\)")]
    private static partial Regex VersionInFolder { get; }
}
