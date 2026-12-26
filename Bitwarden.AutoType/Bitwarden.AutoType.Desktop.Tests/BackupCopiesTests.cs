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
        Assert.Equal((4, false, true, 2), Say(Create()));
        Assert.Equal((2, 2), (Read(_to).Length, Read(_here).Length));

        // A copy that the user deleted does not come back.
        File.Delete(Path.Combine(_to, "backup-1.bwbackup"));
        Directory.Delete(_here, recursive: true);
        Assert.Equal((0, false, true, 0), Say(Create("BACKUP-1.bwbackup", "backup-2.bwbackup", "backup-1.json", "notes.txt")));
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

    [Fact]
    public void AFileInUseIsAFailureAndTheNextTimeItWorks()
    {
        Write(_from, "backup-1.bwbackup", "one");
        var used = Write(_from, "backup-2.bwbackup", "two");
        using (File.Open(used, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = Create();
            Assert.Equal(("backup-1.bwbackup", true), (Assert.Single(result.Copied), result.HasFailed));
        }

        Assert.Equal(["backup-1.bwbackup: one"], Read(_to)); // and nothing half
        var next = Create("backup-1.bwbackup");
        Assert.Equal(("backup-2.bwbackup", false), (Assert.Single(next.Copied), next.HasFailed));

        // The place for the copies is taken by a file, or there are no documents.
        var taken = Write(_folder, "taken", "");
        Assert.Equal((0, true, false, 0), Say(BackupCopies.Create([_from], null, taken, _here, [])));
        Assert.True(BackupCopies.Create([_from], null, "copies", _here, []).HasFailed);
        Assert.False(Directory.Exists("copies"));
    }

    /// <summary>The installer gives the old folder a name made by chance and deletes it after the new program ran once.</summary>
    [Fact]
    public void AnInstallationOverAnOldVersionLosesNothing()
    {
        var old = Path.Combine(_folder, "Bitwarden.AbCdEfGh12345678", "Backups");
        Write(old, "backup-1.bwbackup", "one");
        Write(old, "backup-1.json", "readable");
        Write(Path.Combine(_folder, "Bitwarden.Another", "Backups"), "backup-2.bwbackup", "of another program");
        BackupCopies.SaveFromOldInstallation(_folder, _to, _here);
        Assert.Equal(["backup-1.bwbackup: one"], Read(_to));
        Assert.Equal(["backup-1.json: readable"], Read(_here));
        Directory.Delete(_to, recursive: true);

        // Without documents the encrypted files wait on this PC, and the first start brings them to the documents.
        BackupCopies.SaveFromOldInstallation(_folder, Write(_folder, "taken", ""), _here);
        Assert.Equal(["backup-1.bwbackup: one", "backup-1.json: readable"], Read(_here));
        Directory.Delete(old, recursive: true);
        Assert.Equal((1, false, true, 1), Say(Create()));
        Assert.Equal(["backup-1.bwbackup: one"], Read(_to));

        BackupCopies.SaveFromOldInstallation(Path.Combine(_folder, "not there"), _to, _here);
    }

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

        var text = OldBackups.Describe(done, usual, Copies);
        Assert.StartsWith($"Copies of your encrypted backup files are in {Copies}.", text);
        Assert.EndsWith("Do not install it here, but on another PC or under another Windows account.", text);
        Assert.Contains($"Running an installer or removing VaultHand deletes the folder {usual}.", text);
        Assert.Contains($"The files in {Chosen} stay as they are.", OldBackups.Describe(done, Chosen, Copies));
        Assert.StartsWith($"The files in {Chosen} stay as they are.", OldBackups.Describe(BackupCopyResult.Nothing, Chosen, Copies));
        Assert.StartsWith($"There are no backup files in {usual}.", OldBackups.Describe(BackupCopyResult.Nothing, usual, Copies));
        Assert.Contains($"copy the files in {usual} to another folder yourself", OldBackups.Describe(done with { HasFailed = true }, usual, Copies));
        Assert.Contains($"copy the files in {usual} to another folder yourself", OldBackups.Describe(done with { HasFailed = true }, Chosen, Copies));

        // Files that anybody can read are named wherever the others are.
        var some = done with { Readable = 2, ReadableFolder = Here };
        var readable = $"Copies of 2 files without encryption are in {Here}. Anybody who gets at this Windows account can read them. Move or delete them.";
        Assert.All([some, some with { HasFailed = true }, some with { HasCopies = false }], result => Assert.Contains(readable, OldBackups.Describe(result, usual, Copies)));
        Assert.StartsWith($"A copy of 1 file without encryption is in {Here}.", OldBackups.DescribeReadable(some with { Readable = 1 }));
    }
}