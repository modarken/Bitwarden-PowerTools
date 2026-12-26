using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using Bitwarden.AutoType.Desktop.Helpers;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Services;

public enum AdminRestartResult
{
    /// <summary>The new AutoType runs, and this one ends.</summary>
    Started,

    /// <summary>The user said No to the question of Windows.</summary>
    Refused,

    Failed,
}

/// <summary>
/// Starts AutoType again with administrator rights, after the question of Windows. The new one learns nothing but that it
/// was started this way: no window, no title and no login.
/// </summary>
/// <param name="start">Starts a program. False when Windows started nothing.</param>
/// <param name="exit">Ends this AutoType. Runs only after the new one was started.</param>
public sealed class AdminRestart(Func<ProcessStartInfo, bool> start, Action exit)
{
    public const string Switch = "--after-admin-restart";

    public static bool StartWithWindows(ProcessStartInfo program)
    {
        // A copy for tests must never show the question of Windows.
        if (TestCopy.IsActive)
        {
            return false;
        }

        using var process = Process.Start(program);
        return process is not null;
    }

    public async Task<AdminRestartResult> RunAsync()
    {
        var program = new ProcessStartInfo
        {
            FileName = Environment.ProcessPath!,
            ArgumentList = { Switch },
            UseShellExecute = true,
            Verb = "runas",
        };

        try
        {
            // It returns only after the user has answered.
            if (!await Task.Run(() => start(program)))
            {
                return AdminRestartResult.Failed;
            }
        }
        catch (Win32Exception e)
        {
            return e.NativeErrorCode == WindowsConstants.ERROR_CANCELLED ? AdminRestartResult.Refused : AdminRestartResult.Failed;
        }

        exit();
        return AdminRestartResult.Started;
    }
}
