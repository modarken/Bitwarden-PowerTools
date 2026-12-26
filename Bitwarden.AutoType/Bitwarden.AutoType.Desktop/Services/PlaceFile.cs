using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Bitwarden.AutoType.Desktop.Services;

public enum PlaceFileState
{
    Good,

    /// <summary>What it says cannot be used. The next place that is remembered replaces it.</summary>
    Damaged,

    /// <summary>Windows did not let us read it. It may be good, so nothing is written over it.</summary>
    NotReadable,
}

/// <summary>
/// Keeps the places in a file of their own, so that an older version cannot destroy them. The whole content is protected
/// for this Windows user. The converter of the other stored values cannot be used, because it loses every letter that is
/// not ASCII.
/// </summary>
public sealed class PlaceFile
{
    public const string FileName = "places.json";

    /// <summary>In front of the protected part, for a later version with another form.</summary>
    private const string Start = "{\"version\":1,\"protected\":\"";
    private const string End = "\"}";

    private readonly string _path;
    private readonly PlaceMemory _memory;
    private readonly ILogger _logger;
    private readonly System.Threading.Lock _lock = new();

    /// <summary>Reads the file into the memory, and from now on saves each change.</summary>
    public PlaceFile(string folder, PlaceMemory memory, ILogger logger)
    {
        _path = Path.Combine(folder, FileName);
        _memory = memory;
        _logger = logger;
        State = Read();
        if (State != PlaceFileState.NotReadable)
        {
            memory.Changed += (_, _) => Save();
        }
    }

    public PlaceFileState State { get; }

    /// <summary>One sentence for the page Logins, or null when nothing is wrong.</summary>
    public static string? Describe(PlaceFileState state) => state switch
    {
        PlaceFileState.Damaged => $"The list of remembered programs was damaged, so {AppName.Visible} starts a new one.",
        PlaceFileState.NotReadable => $"The list of remembered programs is in use by another program. {AppName.Visible} does not know them until you start it again, and what you pick until then is not kept.",
        _ => null,
    };

    private PlaceFileState Read()
    {
        try
        {
            var text = File.ReadAllText(_path).Trim();
            if (text.StartsWith(Start, StringComparison.Ordinal) && text.EndsWith(End, StringComparison.Ordinal))
            {
                var data = ProtectedData.Unprotect(Convert.FromBase64String(text[Start.Length..^End.Length]), null, DataProtectionScope.CurrentUser);
                if (_memory.TryLoad(Encoding.UTF8.GetString(data)))
                {
                    return PlaceFileState.Good;
                }
            }
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return PlaceFileState.Good;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The remembered places cannot be read: {Reason}", e.GetType().Name);
            return PlaceFileState.NotReadable;
        }
        catch (Exception e) when (e is CryptographicException or FormatException or ArgumentException)
        {
            // The same as a text that cannot be used.
        }

        _logger.LogWarning("The file with the remembered places is damaged.");
        return PlaceFileState.Damaged;
    }

    private void Save()
    {
        // Two changes at nearly the same time: the later one writes what is newest.
        lock (_lock)
        {
            try
            {
                var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(_memory.Serialize()), null, DataProtectionScope.CurrentUser);
                var temporary = $"{_path}.new";
                File.WriteAllText(temporary, Start + Convert.ToBase64String(data) + End);
                File.Move(temporary, _path, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
            {
                _logger.LogWarning("The remembered places cannot be saved: {Reason}", e.GetType().Name);
            }
        }
    }
}
