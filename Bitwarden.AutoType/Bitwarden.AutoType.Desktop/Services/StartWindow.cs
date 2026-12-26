using System;
using System.Runtime.InteropServices;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Services;

/// <summary>Whether the window opens when the program starts.</summary>
public static class StartWindow
{
    /// <summary>Within this time after the sign-in to Windows a start counts as one that Windows made by itself.</summary>
    public static readonly TimeSpan AfterSignIn = TimeSpan.FromMinutes(3);

    /// <summary>Somebody who starts the program from the start menu expects its window.</summary>
    /// <param name="isFirstStart">The very first one on this PC.</param>
    /// <param name="isSignedIn">To the vault.</param>
    /// <param name="isRestart">By an update or as administrator. The user goes on with something else then.</param>
    /// <param name="sinceSignIn">Since the sign-in to Windows. Null when Windows does not say.</param>
    public static bool Opens(bool isFirstStart, bool isSignedIn, bool isRestart, TimeSpan? sinceSignIn)
    {
        if (isFirstStart && !isSignedIn)
        {
            return true;
        }

        // Less than nothing: somebody has set the clock back.
        return !isRestart && !(sinceSignIn >= TimeSpan.Zero && sinceSignIn < AfterSignIn);
    }

    /// <summary>How long ago the user signed in to Windows. Unlocking the screen does not count. Null when Windows does not say.</summary>
    public static TimeSpan? GetTimeSinceSignIn()
    {
        if (!WindowsDLLs.WTSQuerySessionInformation(IntPtr.Zero, WindowsConstants.WTS_CURRENT_SESSION, WindowsConstants.WTSSessionInfo, out var buffer, out var size))
        {
            return null;
        }

        try
        {
            if (size < Marshal.SizeOf<WindowsDLLs.WTSINFO>())
            {
                return null;
            }

            var session = Marshal.PtrToStructure<WindowsDLLs.WTSINFO>(buffer);
            return session.LogonTime > 0 ? TimeSpan.FromTicks(session.CurrentTime - session.LogonTime) : null;
        }
        finally
        {
            WindowsDLLs.WTSFreeMemory(buffer);
        }
    }
}