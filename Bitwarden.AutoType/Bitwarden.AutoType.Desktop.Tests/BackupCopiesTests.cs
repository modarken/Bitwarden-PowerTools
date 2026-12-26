using Bitwarden.AutoType.Desktop.Services;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>Files in the folder of the program would be lost with the next installer. All folders here are made up.</summary>
public sealed class BackupCopiesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("autotype-test-").FullName;
    private readonly string _from;
    private readonly string _to;
    private readonly string _here;

    public BackupCopiesTests()
    {
        _from = Path.Combine(_folder, "Bitwarden.AutoType", "Backups");
        _to = Path.Combine(_folder, "Documents", "copies");
        _here = Path.Combine(_folder, "VaultHand old backups");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Write(string folder, string name, string text)
    {
        var file = Path.Combine(Directory.CreateDirectory(folder).FullName, name);
        File.WriteAllText(file, text);
        return file;
    }

    private static string[] Read(string folder) =>
        Directory.Exists(folder) ? [.. Directory.GetFiles(folder).Select(file => $"{Path.GetFileName(file)}: {File.ReadAllText(file)}").Order(StringComparer.Ordinal)] : [];

    private BackupCopyResult Create(params string[] known) => BackupCopies.Create([_from], null, _to, _here, known);

    private static (int Copied, bool HasFailed, bool HasCopies, int Readable) Say(BackupCopyResult result) => (result.Copied.Count, result.HasFailed, result.HasCopies, result.Readable);

    /// <summary>What is not encrypted never goes to the documents, because they can be in a cloud.</summary>
    [Fact]
    public void EachFileGetsACopyAndTheOriginalStays()
    {
        Assert.Equal((0, false, false, 0), Say(Create()));
        Assert.False(Directory.Exists(_to) || Directory.Exists(_here)); // no empty folder for people who had no backups

        Write(_from, "backup-1.bwbackup", "one");
        Write(_from, "backup-2.bwbackup", "two");
        Write(_from, "backup-1.json", "readable");
        Write(_from, "notes.txt", "of the user");
        var before = Read(_from);
        Assert.Equal((4, false, true, 2), Say(Create()));
        Assert.Equal(["backup-1.bwbackup: one", "backup-2.bwbackup: two"], Read(_to));
        Assert.Equal(["backup-1.json: readable", "notes.txt: of the user"], Read(_here));
        Assert.Equal(before, Read(_from));

        // Once more: the same files are recognized, and there is no second copy.
        var again = Create();
        Assert.Equal((4, false, true, 2), Say(again));
        Assert.Equal((2, 2), (Read(_to).Length, Read(_here).Length));

        // A copy that the user deleted does not come back.
        File.Delete(Path.Combine(_to, "backup-1.bwbackup"));
        Directory.Delete(_here, recursive: true);
        Assert.Equal((0, false, true, 0), Say(Create([.. again.Copied.Select(file => file.ToUpperInvariant())])));
        Assert.Equal(["backup-2.bwbackup: two"], Read(_to));
        Assert.False(Directory.Exists(_here));
    }

    /// <summary>Somebody can have chosen a folder that holds the program too.</summary>
    [Fact]
    public void PartsOfTheProgramAreNoBackups()
    {
        var mixed = Path.Combine(_folder, "Bitwarden.AutoType");
        Write(mixed, "Update.exe", "program");
        Write(mixed, "backup-1.bwbackup", "one");
        Write(mixed, "backup-1.json", "readable");
        BackupCopies.Create([_from], mixed, _to, _here, []);
        Assert.Equal(["backup-1.bwbackup: one"], Read(_to));
        Assert.Equal(["backup-1.json: readable"], Read(_here));
    }

    [Fact]
    public void AnotherFileWithTheSameNameStays()
    {
        Write(_from, "backup-1.bwbackup", "one");
        Write(_to, "backup-1.bwbackup", "two"); // the same size
        Write(_to, "backup-1 (2).bwbackup", "three");
        Assert.False(Create().HasFailed);
        Assert.Equal(["backup-1 (2).bwbackup: three", "backup-1 (3).bwbackup: one", "backup-1.bwbackup: two"], Read(_to));
    }

    /// <summary>An older version that is installed again can make a file with the name of one that was copied before.</summary>
    [Theory]
    [InlineData("backup-1.bwbackup", "backup-1 (2).bwbackup")]
    [InlineData("backup-1.json", "backup-1 (2).json")]
    public void AKnownNameWithOtherContentGetsACopyOfItsOwn(string name, string numbered)
    {
        var to = name.EndsWith(".json", StringComparison.Ordinal) ? _here : _to;
        var file = Write(_from, name, "one");
        string[] known = [.. Create().Copied];
        Write(_from, name, "two"); // the same size
        var result = Create(known);
        Assert.False(result.HasFailed);
        Assert.Equal(new[] { $"{numbered}: two", $"{name}: one" }.Order(StringComparer.Ordinal), Read(to));
        Assert.Equal([$"{name}: two"], Read(_from));

        // Both are known now, and a copy that the user deleted does not come back.
        known = [.. known, Assert.Single(result.Copied)];
        File.Delete(Path.Combine(to, numbered));
        Assert.Empty(Create(known).Copied);
        Assert.Equal([$"{name}: one"], Read(to));

        // Nobody can say what is in it now.
        using (File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(Create(known).HasFailed);
        }
    }

    [Fact]
    public void AFileInUseIsAFailureAndTheNextTimeItWorks()
    {
        Write(_from, "backup-1.bwbackup", "one");
        var used = Write(_from, "backup-2.bwbackup", "two");
        string[] known;
        using (File.Open(used, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = Create();
            known = [.. result.Copied];
            Assert.StartsWith("backup-1.bwbackup|", Assert.Single(known));
            Assert.True(result.HasFailed);
        }

        Assert.Equal(["backup-1.bwbackup: one"], Read(_to)); // and nothing half
        var next = Create(known);
        Assert.StartsWith("backup-2.bwbackup|", Assert.Single(next.Copied));
        Assert.False(next.HasFailed);

        // The place for the copies is taken by a file, or there are no documents.
        var taken = Write(_folder, "taken", "");
        Assert.Equal((0, true, false, 0), Say(BackupCopies.Create([_from], null, taken, _here, [])));
        Assert.True(BackupCopies.Create([_from], null, "copies", _here, []).HasFailed);
        Assert.False(Directory.Exists("copies"));
    }

    /// <summary>
    /// The installer gives the old folder a name made by chance and deletes it after the new program ran once. There is half
    /// a minute, so everything goes to a folder on this PC, and the first start brings the encrypted files to the documents.
    /// </summary>
    [Fact]
    public void AnInstallationOverAnOldVersionLosesNothing()
    {
        var old = Path.Combine(_folder, "Bitwarden.AbCdEfGh12345678");
        Write(Path.Combine(old, "Backups"), "backup-1.bwbackup", "one");
        Write(Path.Combine(old, "Backups"), "notes.txt", "of the user");
        Write(Path.Combine(old, "my own", "vault"), "renamed.bwbackup", "three");
        Write(Path.Combine(old, "my own", "vault"), "backup-3.json", "readable");
        Write(Path.Combine(old, "current"), "program.dll", "program");
        Write(Path.Combine(_folder, "Bitwarden.Another", "Backups"), "backup-2.bwbackup", "of another program");
        Save();
        Assert.Equal(["backup-1.bwbackup: one", "backup-3.json: readable", "notes.txt: of the user", "renamed.bwbackup: three"], Read(_here));
        Assert.False(Directory.Exists(_to));
        Save();
        Assert.Equal(4, Read(_here).Length);

        Directory.Delete(old, recursive: true);
        var result = Create();
        Assert.Equal((2, false, true, 2), Say(result));
        Assert.Equal((true, 0), (result.AreAllThere, result.Lost.Count));
        Assert.Equal(["backup-1.bwbackup: one", "renamed.bwbackup: three"], Read(_to));

        BackupCopies.SaveFromOldInstallation(Path.Combine(_folder, "not there"), _here, TimeSpan.Zero);
    }

    private void Save() => BackupCopies.SaveFromOldInstallation(_folder, _here, TimeSpan.Zero);

    [Fact]
    public void AFileThatTheInstallerDeletesWithoutACopyIsNamed()
    {
        var old = Path.Combine(_folder, "Bitwarden.AbCdEfGh12345678");
        Write(Path.Combine(old, "Backups"), "backup-1.bwbackup", "one");
        var used = Write(Path.Combine(old, "Backups"), "backup-2.bwbackup", "two");
        var other = Write(Path.Combine(old, "my own"), "backup-3.json", "readable");
        var note = Path.Combine(_here, "not-copied.txt");
        using (File.Open(used, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        using (File.Open(other, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Save();
            Assert.Equal([@"Backups\backup-2.bwbackup", @"my own\backup-3.json"], File.ReadAllLines(note));

            // The installer can end the program in the middle, so the names are there before the first copy.
            Assert.True(File.GetCreationTimeUtc(note) <= File.GetCreationTimeUtc(Path.Combine(_here, "backup-1.bwbackup")));
        }

        // One of them can be read now, and then the installer deletes the folder.
        File.Delete(other);
        Save();
        Directory.Delete(old, recursive: true);
        Save();
        var result = Create();
        Assert.Equal([@"my own\backup-3.json"], result.Lost);
        Assert.Equal((2, false, true, 0), Say(result)); // the note is no file of the user
        Assert.False(result.AreAllThere);
        var text = Join(OldBackups.Describe(result, BackupCopies.UsualFolder, @"D:\Copies"));
        Assert.StartsWith(@"An installer deletes the old folder of the program, and VaultHand could not copy this backup file before: my own\backup-3.json. If you have no other copy, it is lost.", text);
        Assert.DoesNotContain("safe", text);

        string[] many = [.. Enumerable.Range(1, 7).Select(i => $"backup-{i}.json")];
        Assert.Contains("these 7 backup files before: backup-1.json, backup-2.json, backup-3.json, backup-4.json, backup-5.json and 2 more.", Join(OldBackups.Describe(result with { Lost = many }, BackupCopies.UsualFolder, @"D:\Copies")));
    }

    /// <summary>The word "safe" stands only where every encrypted file has a copy at this moment.</summary>
    [Fact]
    public void AllAreThereOnlyWhenEachCopyWasCompared()
    {
        Assert.False(Create().AreAllThere); // none
        Write(_from, "backup-1.bwbackup", "one");
        var first = Create();
        string[] known = [.. first.Copied];
        Assert.True(first.AreAllThere);
        Assert.True(Check().AreAllThere);
        Assert.False(Create(known).AreAllThere); // known, but its copy was not compared

        Write(_to, "backup-1.bwbackup", "two");
        Assert.False(Check().AreAllThere);
        File.Delete(Path.Combine(_to, "backup-1.bwbackup"));
        Write(_to, "backup-9.bwbackup", "nine");
        Assert.False(Check().AreAllThere);

        BackupCopyResult Check() => BackupCopies.Create([_from], null, _to, _here, known, checksKnown: true);
    }

    [Fact]
    public void OriginalsAreCountedAlsoWhenTheirCopiesAreGone()
    {
        Write(_from, "backup-1.json", "readable");
        Write(_from, "backup-1.bwbackup", "one");
        string[] known = [.. Create().Copied];
        Directory.Delete(_here, recursive: true);
        Directory.Delete(_to, recursive: true);
        var result = Create(known);
        Assert.Equal((2, 1, 0, false), (result.Originals, result.ReadableOriginals, result.Readable, result.HasCopies));

        // The rest of a copy that was stopped is no file of the user.
        Write(_here, "backup-1.json.0123.part", "read");
        Assert.Equal(0, Create(known).Readable);
    }

    private static string Join(IReadOnlyList<BackupLine> lines) => string.Join("\n", lines.Select(line => line.Text));

    /// <summary>An installer deletes everything in the folder of the program.</summary>
    [Fact]
    public void NothingOfTheUserIsKeptInTheFolderOfTheProgram()
    {
        Assert.False(BackupCopies.IsInProgramFolder(BackupCopies.CopiesFolder));
        Assert.False(BackupCopies.IsInProgramFolder(BackupCopies.ReadableFolder));
        Assert.False(BackupCopies.IsInProgramFolder(App.GetSettingsFolder()));
        Assert.False(BackupCopies.IsInProgramFolder(BackupCopies.ProgramFolder + "-other"));
        Assert.False(BackupCopies.IsInProgramFolder("a\0b"));
        Assert.True(BackupCopies.IsInProgramFolder(BackupCopies.UsualFolder.ToUpperInvariant()));
        Assert.True(BackupCopies.IsInProgramFolder(BackupCopies.ProgramFolder));

        // Nobody else looks for a folder of the user, so there is no other place where something could be kept.
        var root = Path.GetFullPath(Path.Combine(GetFolder(), "..", ".."));
        string[] known = ["App.xaml.cs", "BackupCopies.cs", "HostBuilderExtensions.cs", "ProgramPath.cs", "TestCopy.cs"];
        var found = Directory.GetFiles(Path.Combine(root, "Bitwarden.AutoType", "Bitwarden.AutoType.Desktop"), "*.cs", SearchOption.AllDirectories)
            .Where(file => File.ReadAllText(file) is var text && (text.Contains("SpecialFolder.") || text.Contains("AppContext.BaseDirectory") || text.Contains("Environment.CurrentDirectory")))
            .Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal);
        Assert.Equal(known, found);

        // The name of that folder comes from the package id.
        Assert.Contains($"\"{Path.GetFileName(BackupCopies.ProgramFolder)}\"", File.ReadAllText(Path.Combine(root, "scripts", "Build-Release.ps1")));

        static string GetFolder([System.Runtime.CompilerServices.CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;
    }

    [Fact]
    public void TheTextSaysWhereTheFilesAreAndHowToOpenThem()
    {
        const string Copies = @"D:\Copies";
        const string Chosen = @"E:\Vault";
        const string Here = @"C:\Here";
        var done = new BackupCopyResult(["backup-1.bwbackup"], HasFailed: false, HasCopies: true);
        var usual = BackupCopies.UsualFolder;

        string Describe(BackupCopyResult result, string folder) => Join(OldBackups.Describe(result, folder, Copies));
        const string Deleted = "It is deleted when you run an installer or remove VaultHand.";

        var text = Describe(done with { Originals = 2 }, usual);
        Assert.StartsWith("Copies of your encrypted backup files are in “VaultHand old backups” in your documents.\nYour documents may be in a cloud.", text);
        Assert.EndsWith("can open the encrypted files. Do not install it here. Use another PC or Windows account.", text);
        Assert.Contains($"2 old files are still in the old backup folder inside the program. {Deleted}", text);
        Assert.Equal([Copies, usual], OldBackups.Describe(done with { Originals = 2 }, usual, Copies).Select(line => line.Path).OfType<string>());

        // "Safe" needs all of it.
        var all = done with { AreAllThere = true, Originals = 1 };
        Assert.StartsWith("Your old encrypted backup files are safe.", Describe(all, usual));
        Assert.All([all with { AreAllThere = false }, all with { HasFailed = true }, all with { Readable = 1 }, all with { ReadableOriginals = 1 }, all with { Lost = ["x"] }], result => Assert.DoesNotContain("are safe", Describe(result, usual)));
        Assert.DoesNotContain("are safe", Describe(all, Chosen));

        Assert.Contains($"The files in {Chosen} stay as they are.", Describe(done, Chosen));
        Assert.StartsWith($"The files in {Chosen} stay as they are.", Describe(BackupCopyResult.Nothing, Chosen));
        Assert.StartsWith($"There are no backup files in {usual}.", Describe(BackupCopyResult.Nothing, usual));
        Assert.Contains($"copy the files in {usual} to another folder yourself", Describe(done with { HasFailed = true }, usual));
        Assert.Contains($"copy the files in {usual} to another folder yourself", Describe(done with { HasFailed = true }, Chosen));

        // The copies are gone, and the originals are not.
        var left = BackupCopyResult.Nothing with { Originals = 3, ReadableOriginals = 1 };
        Assert.StartsWith($"3 old files are still in the old backup folder inside the program. {Deleted} 1 of them has no encryption, so anybody", Describe(left, usual));
        Assert.StartsWith($"1 old file is still in the old backup folder inside the program. {Deleted} Anybody who gets at this Windows account can read it.", Describe(left with { Originals = 1 }, usual));
        Assert.Contains("3 old files are still in", Describe(left, Chosen));
        Assert.DoesNotContain("There are no backup files", Describe(left, usual));

        // Files that anybody can read are named wherever the others are.
        var some = done with { Readable = 2, ReadableFolder = Here };
        var readable = $"Copies of 2 files without encryption are in {Here}. Anybody who gets at this Windows account can read them. Move or delete them.";
        Assert.All([some, some with { HasFailed = true }, some with { HasCopies = false }], result => Assert.Contains(readable, Describe(result, usual)));
        Assert.StartsWith($"A copy of 1 file without encryption is in {Here}.", OldBackups.DescribeReadable(some with { Readable = 1 }));
    }
}