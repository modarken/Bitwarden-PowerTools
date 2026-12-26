namespace Bitwarden.AutoType.Desktop;

/// <summary>
/// The name that people see. Folders, files, the stored sign-in, the package of the updater, the entry that starts with
/// Windows and the check for a second copy have names of their own, which stay the same for good.
/// </summary>
public static class AppName
{
    /// <summary>Within a sentence.</summary>
    public const string Short = "AutoType";

    /// <summary>For titles.</summary>
    public const string Full = $"Bitwarden {Short}";
}