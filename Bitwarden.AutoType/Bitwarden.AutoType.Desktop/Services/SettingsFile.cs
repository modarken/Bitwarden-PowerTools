using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using Bitwarden.AutoType.Desktop.Helpers;

namespace Bitwarden.AutoType.Desktop.Services;

public interface ISettingsFile
{
    /// <summary>What the user has to know about the last <see cref="SettingsFile{T}.Load"/>, or null.</summary>
    string? Problem { get; }

    /// <summary>Whether there are files that <see cref="SettingsFile{T}.Load"/> could not read and kept.</summary>
    bool HasUnreadableFiles { get; }

    /// <summary>Deletes them and nothing else. False when one is left, because Windows does not let it go.</summary>
    bool DeleteUnreadableFiles();
}

/// <summary>
/// One file with settings. It is always complete: a new version is written beside it and then takes its place. A copy
/// of the newest version is kept for the case that the file is damaged from outside.
/// </summary>
/// <remarks>The copy is never older than the file, because it can hold a sign-in that the user has cleared since.</remarks>
/// <param name="contents">Completes "The file with your ...".</param>
public sealed class SettingsFile<T>(string path, string contents) : ISettingsFile
    where T : class, new()
{
    private const int Attempts = 10;
    private readonly Lock _lock = new();

    public string? Problem { get; private set; }

    public bool HasUnreadableFiles => FindUnreadableFiles().Length > 0;

    private string CopyPath => path + ".bak";

    /// <summary>Never fails because of what is in the file. A file that cannot be read is kept under another name.</summary>
    /// <exception cref="IOException">The file is there, but Windows does not hand it out.</exception>
    public T Load()
    {
        lock (_lock)
        {
            Problem = null;
            if (!File.Exists(path))
            {
                return StartNew();
            }

            var text = ReadText(path);
            if (TryParse(text) is { } settings)
            {
                WriteCopy(text);
                return settings;
            }

            var keptAs = SetAside(path);
            if (File.Exists(CopyPath))
            {
                text = ReadText(CopyPath);
                if (TryParse(text) is { } copy)
                {
                    Write(path, text);
                    Problem = $"The file with your {contents} could not be read. AutoType uses the last copy of it.";
                    return copy;
                }

                SetAside(CopyPath);
            }

            Problem = $"The file with your {contents} could not be read. AutoType starts without it and keeps the file as {Path.GetFileName(keptAs)}.";
            return StartNew();
        }
    }

    public void Save(T settings)
    {
        lock (_lock)
        {
            var text = JsonSerializer.Serialize(settings, HostBuilderExtensions.SerializerOptions);
            Write(path, text);
            WriteCopy(text);
        }
    }

    public bool DeleteUnreadableFiles()
    {
        lock (_lock)
        {
            foreach (var file in FindUnreadableFiles())
            {
                try
                {
                    Retry(() => File.Delete(file));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // The others go all the same
                }
            }

            return !HasUnreadableFiles;
        }
    }

    /// <summary>Only names that <see cref="SetAside"/> gives. Whatever else is in the folder belongs to the user.</summary>
    private string[] FindUnreadableFiles()
    {
        var name = Path.GetFileName(path);
        var pattern = $@"^{Regex.Escape(name)}(\.bak)?\.unreadable-[0-9]{{8}}-[0-9]{{6}}(-[0-9]+)?\z";
        return [.. Directory.EnumerateFiles(Path.GetDirectoryName(path)!, name + "*").Where(file => Regex.IsMatch(Path.GetFileName(file), pattern))];
    }

    private T StartNew()
    {
        var settings = new T();
        Save(settings);
        return settings;
    }

    private static T? TryParse(string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, HostBuilderExtensions.SerializerOptions);
        }
        catch (Exception)
        {
            // Empty, cut off, or protected by another Windows account
            return null;
        }
    }

    private static string SetAside(string file)
    {
        var name = $"{file}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
        var target = name;
        for (var i = 2; File.Exists(target); i++)
        {
            target = $"{name}-{i}";
        }

        Retry(() => File.Move(file, target));
        return target;
    }

    private void WriteCopy(string text)
    {
        try
        {
            Write(CopyPath, text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file itself is good. Better no copy than an old one.
            try
            {
                File.Delete(CopyPath);
            }
            catch (Exception inner) when (inner is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private static string ReadText(string file)
    {
        var text = string.Empty;
        Retry(() => text = File.ReadAllText(file, Encoding.UTF8));
        return text;
    }

    private static void Write(string file, string text)
    {
        var next = file + ".tmp";
        using (var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }

        Retry(() => File.Move(next, file, overwrite: true));
    }

    /// <summary>A virus scanner or a backup program can hold a file for a moment.</summary>
    private static void Retry(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < Attempts)
            {
                Thread.Sleep(50);
            }
        }
    }
}