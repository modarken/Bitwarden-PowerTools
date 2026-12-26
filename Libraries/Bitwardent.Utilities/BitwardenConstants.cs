namespace Bitwarden.Utilities;

public static class BitwardenConstants
{
    public const string RegularDataFolderName = "Bitwarden-PowerTools";

    /// <summary>A folder below the local data of the user, or a full path in a copy for tests.</summary>
    public static string DefaultDataFolderName { get; set; } = RegularDataFolderName;
}
