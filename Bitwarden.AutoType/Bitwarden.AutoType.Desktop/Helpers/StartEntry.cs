using System;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>
/// The entry that starts the program with Windows has the visible name, so it got another one after version 1.4.1.
/// Windows notes under that name whether the user switched the entry off. The note goes along here, or an update would
/// switch it on again.
/// </summary>
public static class StartEntry
{
    public const string OldName = "Bitwarden.AutoType.lnk";
    public const string Name = AppName.Visible + ".lnk";
    private const string Notes = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";

    public static void KeepChoice()
    {
        try
        {
            using var notes = Registry.CurrentUser.OpenSubKey(Notes, writable: true);
            if (notes is not null)
            {
                KeepChoice(name => notes.GetValue(name) as byte[], (name, note) => notes.SetValue(name, note, RegistryValueKind.Binary));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            // The update must not fail because of it. The user finds the switch on the page About.
        }
    }

    public static void KeepChoice(Func<string, byte[]?> read, Action<string, byte[]> write)
    {
        if (read(Name) is null && read(OldName) is { } note)
        {
            write(Name, note);
        }
    }
}
