using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Threading;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.Utilities;

namespace Bitwarden.AutoType.Desktop.Services;

public interface ISettingsFile
{
    /// <summary>What the user has to know about the last <see cref="SettingsFile{T}.Load"/>, or null.</summary>
    string? Problem { get; }

    /// <summary>Whether there are files that <see cref="SettingsFile{T}.Load"/> could not read and kept.</summary>
    bool HasUnreadableFiles { get; }

    /// <summary>
    /// Whether an older version is still on the disk, because another program uses that file. It is never used again, and
    /// the next save or start replaces it.
    /// </summary>
    bool HasOldVersion { get; }

    /// <summary>Deletes the unreadable files and nothing else. False when one is left, because Windows does not let it go.</summary>
    bool DeleteUnreadableFiles();

    /// <summary>
    /// When the file was in use at the start, its copy was taken. This looks whether the file is free now, and takes
    /// over what is newer in it.
    /// </summary>
    /// <param name="isLastTime">What comes next replaces everything, so nothing of the file may come back later.</param>
    void CatchUp(bool isLastTime = false);
}

/// <summary>
/// One file with settings, and a copy of it for the case that it is damaged, missing or in use. Each version is written
/// beside its place and then moved there, so a file is always complete. A version has the time of its saving, and the
/// newest one counts, wherever it is. When one of the two files cannot be replaced, the version waits in a third.
/// </summary>
/// <param name="contents">Completes "The file with your ...".</param>
/// <param name="partProblem">What to say when only encrypted values cannot be read. The others are kept.</param>
/// <param name="patience">How long to wait at the start for a file in use when there is no copy to take.</param>
public sealed class SettingsFile<T>(string path, string contents, string? partProblem = null, TimeSpan? patience = null) : ISettingsFile
    where T : class, new()
{
    private const int Attempts = 10;
    private const string SavedAt = "SavedAt";
    private readonly Lock _lock = new();
    private readonly string _copy = path + ".bak";
    private readonly string _waiting = path + ".next";

    private T? _settings;
    private T? _settingsAtStart;
    private long _savedAt;
    private bool _isFileUnread;

    private enum State
    {
        Missing,
        InUse,
        Damaged,

        /// <summary>Only encrypted values cannot be read, for example because they are from another Windows account.</summary>
        Partial,
        Good,
    }

    private sealed record Version(string File, State State, T? Settings = null, long SavedAt = 0);

    public string? Problem { get; private set; }

    public bool HasOldVersion { get; private set; }

    public bool HasUnreadableFiles => FindUnreadableFiles().Length > 0;

    /// <summary>Never fails because of what is in the files. One that cannot be read is kept under another name.</summary>
    /// <exception cref="IOException">There are settings, but Windows does not hand them out.</exception>
    public T Load()
    {
        lock (_lock)
        {
            Problem = null;
            var versions = ReadAll();
            var file = versions[0];

            // The first of the newest ones
            var best = versions.Where(version => version.State == State.Good).MaxBy(version => version.SavedAt);
            if (best is null && versions.FirstOrDefault(version => version.State == State.InUse) is { } inUse)
            {
                throw new IOException($"{Path.GetFileName(inUse.File)} is in use.");
            }

            if (best is not null)
            {
                if (file.State is State.Damaged or State.Partial)
                {
                    KeepUnreadable(file.File);
                    Problem = $"The file with your {contents} could not be read. {AppName.Visible} uses the last copy of it.";
                }
                else if (file.State == State.Missing)
                {
                    Problem = $"The file with your {contents} was missing. {AppName.Visible} uses the last copy of it.";
                }

                _settings = best.Settings!;
                _settingsAtStart = Parse(Serialize(_settings, best.SavedAt)).Settings;
                _savedAt = best.SavedAt;
                _isFileUnread = file.State == State.InUse;
                Repair(versions, best);
                return _settings;
            }

            var part = versions.Where(version => version.State == State.Partial).MaxBy(version => version.SavedAt);
            if (versions.Any(version => version.State != State.Missing))
            {
                var kept = versions.Where(version => version.State != State.Missing).Select(version => KeepUnreadable(version.File)).ToArray();
                Problem = part is not null && partProblem is not null
                    ? partProblem
                    : $"The file with your {contents} could not be read. {AppName.Visible} starts without it and keeps the file as {Path.GetFileName(kept[0])}.";
            }

            _settings = part?.Settings ?? new T();
            Save(_settings);
            return _settings;
        }
    }

    /// <summary>The settings are safe when this returns, even if one of the files is in use.</summary>
    /// <exception cref="IOException">Nothing could be written.</exception>
    public void Save(T settings)
    {
        lock (_lock)
        {
            TakeOverNewerValues(settings);
            var savedAt = Math.Max(_savedAt + 1, DateTime.UtcNow.Ticks);
            var text = Serialize(settings, savedAt);

            // The copy first: it must never be the older one when the file cannot be read.
            var isCopied = TryWrite(_copy, text);
            var isWritten = TryWrite(path, text);
            var isSafe = Finish(isCopied && isWritten, text);
            if (!isCopied && !isWritten && !isSafe)
            {
                throw new IOException("The settings could not be written.");
            }

            _savedAt = savedAt;
            _isFileUnread = false;
        }
    }

    public void CatchUp(bool isLastTime = false)
    {
        lock (_lock)
        {
            if (_settings is not null)
            {
                TakeOverNewerValues(_settings);
            }

            _isFileUnread &= !isLastTime;
        }
    }

    public bool DeleteUnreadableFiles()
    {
        lock (_lock)
        {
            foreach (var file in FindUnreadableFiles())
            {
                TryDelete(file);
            }

            return !HasUnreadableFiles;
        }
    }

    /// <summary>Only names that <see cref="KeepUnreadable"/> gives. Whatever else is in the folder belongs to the user.</summary>
    private string[] FindUnreadableFiles()
    {
        var name = Path.GetFileName(path);
        var pattern = $@"^{Regex.Escape(name)}(\.bak|\.next)?\.unreadable-[0-9]{{8}}-[0-9]{{6}}(-[0-9]+)?\z";
        return [.. Directory.EnumerateFiles(Path.GetDirectoryName(path)!, name + "*").Where(file => Regex.IsMatch(Path.GetFileName(file), pattern))];
    }

    /// <summary>The file, its copy and the version that waits. Changes nothing on the disk.</summary>
    private Version[] ReadAll()
    {
        var start = TimeProvider.System.GetTimestamp();
        while (true)
        {
            Version[] versions = [Read(path), Read(_copy), Read(_waiting)];
            if (versions.Any(version => version.State == State.Good)
                || versions.All(version => version.State != State.InUse)
                || TimeProvider.System.GetElapsedTime(start) >= (patience ?? TimeSpan.FromSeconds(10)))
            {
                return versions;
            }
        }
    }

    private static Version Read(string file)
    {
        if (!File.Exists(file))
        {
            return new Version(file, State.Missing);
        }

        var text = string.Empty;
        var savedAt = 0L;
        if (!Try(() =>
            {
                text = File.ReadAllText(file, Encoding.UTF8);
                savedAt = File.GetLastWriteTimeUtc(file).Ticks;
            }))
        {
            return new Version(file, State.InUse);
        }

        try
        {
            var (settings, savedAtInText, isPartial) = Parse(text);
            return settings is null
                ? new Version(file, State.Damaged)
                : new Version(file, isPartial ? State.Partial : State.Good, settings, savedAtInText ?? savedAt);
        }
        catch (Exception)
        {
            // Empty or cut off
            return new Version(file, State.Damaged);
        }
    }

    private static string Serialize(T settings, long savedAt)
    {
        var json = JsonSerializer.SerializeToNode(settings, HostBuilderExtensions.SerializerOptions)!.AsObject();
        json[SavedAt] = savedAt;
        return json.ToJsonString(HostBuilderExtensions.SerializerOptions);
    }

    /// <summary>Versions up to 1.4.1 did not write down when they saved.</summary>
    private static (T? Settings, long? SavedAt, bool IsPartial) Parse(string text)
    {
        var converter = new LenientConverter();
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(type =>
        {
            foreach (var property in type.Properties)
            {
                if (property.AttributeProvider?.GetCustomAttributes(typeof(JsonConverterAttribute), false) is [JsonConverterAttribute { ConverterType: { } kind }, ..]
                    && kind == typeof(ProtectedDataConverter))
                {
                    property.CustomConverter = converter;
                }
            }
        });
        var settings = JsonSerializer.Deserialize<T>(text, new JsonSerializerOptions(HostBuilderExtensions.SerializerOptions) { TypeInfoResolver = resolver });
        return (settings, (long?)JsonNode.Parse(text)?[SavedAt], converter.HasFailed);
    }

    /// <summary>Leaves an encrypted value empty that cannot be read.</summary>
    private sealed class LenientConverter : ProtectedDataConverter
    {
        public bool HasFailed { get; private set; }

        public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            try
            {
                return base.Read(ref reader, typeToConvert, options);
            }
            catch (Exception e) when (e is FormatException or CryptographicException)
            {
                HasFailed = true;
                return null;
            }
        }
    }

    /// <summary>Brings the newest version to all places. A file that is in use stays as it is.</summary>
    private void Repair(Version[] versions, Version best)
    {
        var text = Serialize(best.Settings!, best.SavedAt);
        bool Bring(Version version) => version.State != State.InUse
            && ((version.State == State.Good && version.SavedAt == best.SavedAt) || TryWrite(version.File, text));

        var isCopied = Bring(versions[1]);
        var isWritten = Bring(versions[0]);
        if (versions[2].State == State.InUse)
        {
            // It may be the newest one. The next start looks again.
            HasOldVersion = true;
            return;
        }

        _ = Finish(isCopied && isWritten, text);
    }

    /// <summary>Lets the newest version wait when one of the two files does not have it.</summary>
    /// <returns>Whether it waits there.</returns>
    private bool Finish(bool isEverywhere, string text)
    {
        var isWaiting = !isEverywhere && TryWrite(_waiting, text);
        string[] rest = isWaiting ? [] : [_waiting];
        rest = [.. rest, .. new[] { path, _copy, _waiting }.Select(file => file + ".tmp")];
        var isClean = rest.Count(file => !TryDelete(file)) == 0;
        HasOldVersion = !isEverywhere || !isClean;
        return isWaiting;
    }

    /// <summary>
    /// The copy that was taken at the start can be older than the file. Then the values of the file count, except where
    /// something was changed since the start.
    /// </summary>
    private void TakeOverNewerValues(T settings)
    {
        if (!_isFileUnread || Read(path) is not { State: not State.InUse } file)
        {
            return;
        }

        _isFileUnread = false;
        if (file.State is State.Damaged or State.Partial)
        {
            KeepUnreadable(path);
        }

        if (file is not { State: State.Good, Settings: { } newer } || file.SavedAt <= _savedAt)
        {
            return;
        }

        _savedAt = file.SavedAt;
        foreach (var property in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(property => property is { CanRead: true, CanWrite: true }))
        {
            string ToText(T from) => JsonSerializer.Serialize(property.GetValue(from), property.PropertyType, HostBuilderExtensions.SerializerOptions);
            if (ToText(settings) == ToText(_settingsAtStart!))
            {
                property.SetValue(settings, property.GetValue(newer));
            }
        }
    }

    /// <summary>A copy, so that there is no moment without the file.</summary>
    private static string KeepUnreadable(string file)
    {
        var name = $"{file}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
        var target = name;
        for (var i = 2; File.Exists(target); i++)
        {
            target = $"{name}-{i}";
        }

        return Try(() => File.Copy(file, target)) ? target : throw new IOException($"{Path.GetFileName(file)} could not be kept.");
    }

    private static bool TryWrite(string file, string text)
    {
        var next = file + ".tmp";
        return Try(() =>
        {
            using var stream = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None);
            stream.Write(Encoding.UTF8.GetBytes(text));
            stream.Flush(flushToDisk: true);
        }) && Try(() => File.Move(next, file, overwrite: true));
    }

    private static bool TryDelete(string file) => !File.Exists(file) || Try(() => File.Delete(file));

    /// <summary>A virus scanner or a backup program can hold a file for a moment.</summary>
    private static bool Try(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (attempt == Attempts)
                {
                    return false;
                }

                Thread.Sleep(50);
            }
        }
    }
}
