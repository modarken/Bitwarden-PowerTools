using System;
using System.Text.Json.Serialization;
using Bitwarden.AutoType.Desktop.Services;
using Bitwarden.AutoType.Desktop.Windows;

namespace Bitwarden.AutoType.Desktop;

public class AutoTypeSettings
{
    public bool? AutoTypeOnOff { get; set; }
    public WindowsHotKey? WindowsHotKey { get; set; }

    /// <summary>What the search after the hotkey covers. Null means all logins, as after an update.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SearchCover? SearchCover { get; set; }

    public Views.WindowPlace? WindowPlace { get; set; }

    /// <summary>At the very first start the window opens when nobody is signed in.</summary>
    public bool WasStartedOnce { get; set; }

    /// <summary>The user was told that AutoType keeps running without its window.</summary>
    public bool WasClosedOnce { get; set; }

    /// <summary>
    /// There were backups before they left. Written down, because the planned ones are turned off at the first start.
    /// </summary>
    public bool HadBackups { get; set; }

    /// <summary>The old backup files that got a copy, by name and hash of the content. It is not made again when the user deletes it.</summary>
    public string[] CopiedBackups { get; set; } = [];

    /// <summary>A message of Windows has said that there are no backups any more.</summary>
    public bool WereBackupNewsTold { get; set; }

    /// <summary>The user has read what happens to the backups.</summary>
    public bool WereBackupNewsRead { get; set; }

    /// <summary>When the server last answered as it should, so that a new start can still say since when it does not.</summary>
    public DateTimeOffset? LastSuccess { get; set; }

    /// <summary>Null means yes.</summary>
    public bool? LooksForUpdates { get; set; }

    public DateTimeOffset? LastLookForUpdate { get; set; }

    /// <summary>The newest version that the user was told about.</summary>
    public string? LastToldVersion { get; set; }
}