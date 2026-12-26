using System;
using System.Buffers.Text;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>An address of a login with which Bitwarden's own app names a desktop program. One of the two is set.</summary>
/// <param name="Title">A part of the title of the window.</param>
/// <param name="Path">The path of the program in the form of <see cref="Helpers.ProgramPath.Normalize"/>.</param>
public sealed record MarkedProgram(string? Title, string? Path)
{
    /// <summary>Capitals do not matter, as in Bitwarden.</summary>
    /// <param name="normalizedPath">Null when Windows does not tell the path.</param>
    public bool Fits(string title, string? normalizedPath)
    {
        return Path is null
            ? title.Contains(Title!, StringComparison.OrdinalIgnoreCase)
            : string.Equals(Path, normalizedPath, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Reads the two addresses that Bitwarden's desktop app uses. It may still change them, so everything about them is here.
/// </summary>
/// <remarks>
/// Written after libs/common/src/desktop-native/models/desktop-autotype-pairing-uri.ts and autotype-pairing-data.ts in
/// bitwarden/clients at desktop-v2026.11.2. All versions 1.x of the form can be read, another one is never guessed at.
/// </remarks>
public static partial class BitwardenMarks
{
    private const string TitleStart = "apptitle://";
    private const string AppStart = "desktopapp://";
    private const string PairingStart = "desktopapp://autotype?";

    /// <summary>False when the address is meant for a desktop program but cannot be used. True with null: it is an ordinary address.</summary>
    public static bool TryRead(string address, out MarkedProgram? program)
    {
        program = null;
        address = address.Trim();
        if (address.StartsWith(TitleStart, StringComparison.OrdinalIgnoreCase))
        {
            // An empty one would fit every window.
            var title = address[TitleStart.Length..].Trim();
            program = title.Length > 0 ? new MarkedProgram(title, null) : null;
            return program is not null;
        }

        if (!address.StartsWith(AppStart, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        program = ReadPath(address) is { } path ? new MarkedProgram(null, path) : null;
        return program is not null;
    }

    private static string? ReadPath(string address)
    {
        if (!address.StartsWith(PairingStart, StringComparison.Ordinal) || address.Contains('#'))
        {
            return null;
        }

        var parts = HttpUtility.ParseQueryString(address[PairingStart.Length..]);
        if (parts.GetValues("version") is not [var version, ..] || !SupportedVersion.IsMatch(version) || parts.GetValues("data") is not [var data, ..])
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(data)));
            var root = document.RootElement;
            var schema = root.GetProperty("metadata").GetProperty("schemaVersion");
            return schema.GetProperty("major").GetInt32() == 1
                && schema.GetProperty("minor").GetInt32() >= 0
                && schema.GetProperty("patch").GetInt32() >= 0
                && root.GetProperty("appData").GetProperty("normalizedPath").GetString() is { Length: > 0 } path
                    ? path
                    : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^1\.[0-9]+\.[0-9]+\z")]
    private static partial Regex SupportedVersion { get; }
}
