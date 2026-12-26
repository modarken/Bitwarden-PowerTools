using System;
using System.Text.Json.Serialization;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>
/// What an older version saved about its backups. Nothing makes them any more. The values stay in the file, so that
/// nothing is lost for somebody who installs the older version again.
/// </summary>
public class BackupSettings
{
    /// <summary>Null or empty for the usual folder.</summary>
    public string? ConfiguredBackupFolder { get; set; }

    public bool ScheduledBackupEnabled { get; set; }

    public string CronSchedule { get; set; } = "0 0 * * *";

    [JsonConverter(typeof(ProtectedDataConverter))]
    public string? ScheduledBackupPassword { get; set; }

    public int RetentionCount { get; set; } = 10;

    public int RetentionDays { get; set; } = 30;

    public bool ShowBackupNotifications { get; set; } = true;

    public DateTime? LastBackupTime { get; set; }
}
