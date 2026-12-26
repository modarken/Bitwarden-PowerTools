using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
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

    /// <summary>The whole program, on a desktop that nobody sees. Nothing is signed in.</summary>
    [Fact]
    public async Task FirstStartOpensTheWindow()
    {
        using var program = Start(_folder);
        try
        {
            await WaitFor(() => FindWindows(program).Contains(AppName.Visible), program);
            Assert.True(File.Exists(Path.Combine(_folder, "client.settings.json")));
            await WaitFor(() => File.ReadAllText(Path.Combine(_folder, "autotype.settings.json")).Contains("\"WasStartedOnce\": true"), program);
        }
        finally
        {
            await End(program);
        }
    }

    [Fact]
    public async Task SecondStartOpensTheWindowOfTheFirst()
    {
        File.WriteAllText(Path.Combine(_folder, "autotype.settings.json"), """{"WasStartedOnce":true}""");
        using var program = StartAsAfterAnUpdate(_folder);
        try
        {
            await WaitFor(() => File.Exists(Path.Combine(_folder, "client.settings.json")), program);
            await Task.Delay(3000);
            Assert.False(program.HasExited);
            Assert.Empty(FindWindows(program));

            using var second = Start(_folder);
            await second.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(0, second.ExitCode);
            await WaitFor(() => FindWindows(program).Contains(AppName.Visible), program);
        }
        finally
        {
            await End(program);
        }
    }

    [Fact]
    public async Task SettingsThatCannotBeReadAreSaid()
    {
        var settings = Path.Combine(_folder, "client.settings.json");
        File.WriteAllText(settings, "{}");
        using var inUse = new FileStream(settings, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        using var program = Start(_folder);
        try
        {
            await WaitFor(() => FindWindows(program).Contains($"{AppName.Visible} could not start"), program);
        }
        finally
        {
            await End(program);
        }
    }

    /// <summary>The updater tells the new program this way that nobody asked for its window.</summary>
    private static Process StartAsAfterAnUpdate(string folder)
    {
        const string Sign = "VELOPACK_RESTART";
        Environment.SetEnvironmentVariable(Sign, "true");
        try
        {
            return Start(folder);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Sign, null);
        }
    }

    private static async Task WaitFor(Func<bool> isDone, Process program)
    {
        for (var i = 0; i < 300; i++)
        {
            Assert.False(program.HasExited);
            try
            {
                if (isDone())
                {
                    return;
                }
            }
            catch (IOException)
            {
                // The program writes the file at this moment.
            }

            await Task.Delay(100);
        }

        Assert.Fail($"Not within 30 seconds. Windows: {string.Join(", ", FindWindows(program))}");
    }

    private static async Task End(Process program)
    {
        program.Kill();
        await program.WaitForExitAsync();
    }

    /// <summary>The titles of the windows that this program shows.</summary>
    private static List<string> FindWindows(Process program) => Ui.Run(() =>
    {
        var titles = new List<string>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var id);
            if (id == program.Id && IsWindowVisible(window))
            {
                var title = new char[200];
                titles.Add(new string(title, 0, GetWindowText(window, title, title.Length)));
            }

            return true;
        }, 0);
        return titles;
    });

    private static Process Start(string folder)
    {
        var start = new StartInfo { Size = Marshal.SizeOf<StartInfo>(), Desktop = Ui.GetDesktop() };
        var command = new StringBuilder($"\"{Path.Combine(AppContext.BaseDirectory, "Bitwarden.AutoType.Desktop.exe")}\" {TestCopy.Switch} \"{folder}\"");
        if (!CreateProcess(null, command, 0, 0, false, 0, 0, null, ref start, out var program))
        {
            throw new System.ComponentModel.Win32Exception();
        }

        // The handle of the program is still open here, so its number cannot belong to another one yet.
        var process = Process.GetProcessById(program.Id);
        _ = process.SafeHandle;
        CloseHandle(program.Thread);
        CloseHandle(program.Process);
        return process;
    }

    private delegate bool OnWindow(nint window, nint argument);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartInfo
    {
        public int Size;
        public string? Reserved;
        public string? Desktop;
        public string? Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, ReservedSize;
        public nint ReservedData, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartedProgram
    {
        public nint Process, Thread;
        public int Id, ThreadId;
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcess(string? file, StringBuilder command, nint processRights, nint threadRights, [MarshalAs(UnmanagedType.Bool)] bool inherits, uint flags, nint environment, string? folder, ref StartInfo start, out StartedProgram program);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(OnWindow onWindow, nint argument);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint window, [Out] char[] text, int size);
}