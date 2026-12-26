using System.Diagnostics;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.Utilities;
using Xunit;

namespace Bitwarden.AutoType.Desktop.Tests;

/// <summary>The copy that tests may start beside an installed AutoType.</summary>
public sealed class TestCopyTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("autotype-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void TakesOnlyAnExistingFolderOfItsOwn()
    {
        var installed = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), BitwardenConstants.RegularDataFolderName);

        Assert.Equal(_folder, TestCopy.FindFolder(["--other", TestCopy.Switch, _folder + "/"]));
        Assert.Null(TestCopy.FindFolder([TestCopy.Switch]));
        Assert.Null(TestCopy.FindFolder([TestCopy.Switch, "relative"]));
        Assert.Null(TestCopy.FindFolder([TestCopy.Switch, Path.Combine(_folder, "missing")]));
        Assert.Null(TestCopy.FindFolder([TestCopy.Switch, installed]));
        Assert.Null(TestCopy.FindFolder([TestCopy.Switch, Path.Combine(installed.ToUpperInvariant(), ".")]));
    }

    [Fact]
    public async Task DoesNotStartWithoutAFolder()
    {
        using var program = Start(Path.Combine(_folder, "missing"));
        await program.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(2, program.ExitCode);
    }

    /// <summary>The whole program starts and runs. It shows no window, and nothing is signed in.</summary>
    [Fact]
    public async Task ProgramStartsWithItsOwnSettings()
    {
        using var program = Start(_folder);
        try
        {
            var settings = Path.Combine(_folder, "autotype.settings.json");
            for (var i = 0; i < 300 && !File.Exists(settings) && !program.HasExited; i++)
            {
                await Task.Delay(100);
            }

            await Task.Delay(3000);
            Assert.False(program.HasExited);
            Assert.True(File.Exists(settings));
            Assert.True(File.Exists(Path.Combine(_folder, "client.settings.json")));
            Assert.Equal(0, program.MainWindowHandle);
        }
        finally
        {
            program.Kill();
            await program.WaitForExitAsync();
        }
    }

    private static Process Start(string folder)
    {
        return Process.Start(new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "Bitwarden.AutoType.Desktop.exe")) { ArgumentList = { TestCopy.Switch, folder } })!;
    }
}
