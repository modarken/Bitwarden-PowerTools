using System;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>
/// One AutoType for each folder of settings, and with that for each Windows user. A second start asks the first one to
/// open its window. A copy with administrator rights and one without belong to the same user and see each other.
/// </summary>
public sealed class SingleCopy : IDisposable
{
    private readonly Mutex _isRunning;
    private readonly EventWaitHandle _open;
    private RegisteredWaitHandle? _wait;

    private SingleCopy(Mutex isRunning, EventWaitHandle open) => (_isRunning, _open) = (isRunning, open);

    /// <summary>Somebody started AutoType once more. Comes on any thread.</summary>
    public event EventHandler? OpenAsked;

    /// <summary>
    /// Null when another one is running. It was then asked to open its window. Call it on the thread that lives as long
    /// as the program.
    /// </summary>
    /// <param name="wait">How long the other one may take to end. After a restart it is still there for a moment.</param>
    public static SingleCopy? TryStart(string folder, TimeSpan wait)
    {
        // The names stay for good, whatever the program is called: another version has to find this one.
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..32];
        var user = WindowsIdentity.GetCurrent().User!;
        var mutexRights = new MutexSecurity();
        mutexRights.AddAccessRule(new MutexAccessRule(user, MutexRights.FullControl, AccessControlType.Allow));
        var eventRights = new EventWaitHandleSecurity();
        eventRights.AddAccessRule(new EventWaitHandleAccessRule(user, EventWaitHandleRights.FullControl, AccessControlType.Allow));

        var isRunning = MutexAcl.Create(false, $@"Global\Bitwarden.AutoType.{id}.Running", out _, mutexRights);
        var open = EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, $@"Global\Bitwarden.AutoType.{id}.Open", out _, eventRights);
        if (TakeOver(isRunning, wait))
        {
            var copy = new SingleCopy(isRunning, open);
            copy._wait = ThreadPool.RegisterWaitForSingleObject(open, (_, _) => copy.OpenAsked?.Invoke(copy, EventArgs.Empty), null, Timeout.Infinite, executeOnlyOnce: false);
            return copy;
        }

        // Windows lets only the program in front bring another one there.
        WindowsDLLs.AllowSetForegroundWindow(WindowsConstants.ASFW_ANY);
        open.Set();
        open.Dispose();
        isRunning.Dispose();
        return null;
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _isRunning.ReleaseMutex();
        _isRunning.Dispose();
        _open.Dispose();
    }

    private static bool TakeOver(Mutex isRunning, TimeSpan wait)
    {
        try
        {
            return isRunning.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // The last one ended without letting go, and now it belongs to this one.
            return true;
        }
    }
}