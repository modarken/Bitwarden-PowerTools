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
}