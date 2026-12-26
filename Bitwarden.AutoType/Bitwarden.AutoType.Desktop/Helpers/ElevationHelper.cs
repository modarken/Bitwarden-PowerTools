using System;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Bitwarden.AutoType.Desktop.Windows.Native;

namespace Bitwarden.AutoType.Desktop.Helpers;

/// <summary>Whether a program can only be typed into with administrator rights that AutoType does not have.</summary>
public enum ElevationNeed
{
    No,
    Yes,

    /// <summary>Windows did not say. The user hears about it all the same, because typing may silently do nothing.</summary>
    Unknown,
}

public static class ElevationHelper
{
    public static ElevationNeed CheckProcess(uint processId)
    {
        var process = WindowsDLLs.OpenProcess(WindowsConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == IntPtr.Zero)
        {
            return FromLastError();
        }

        try
        {
            if (!WindowsDLLs.OpenProcessToken(process, WindowsConstants.TOKEN_QUERY, out var token))
            {
                return FromLastError();
            }

            try
            {
                using var own = WindowsIdentity.GetCurrent();
                return Compare(GetIntegrityLevel(token), GetIntegrityLevel(own.Token));
            }
            finally
            {
                WindowsDLLs.CloseHandle(token);
            }
        }
        finally
        {
            WindowsDLLs.CloseHandle(process);
        }
    }

    /// <summary>Windows lets no program send keys to one with a higher level.</summary>
    public static ElevationNeed Compare(int? target, int? own)
    {
        return target is null || own is null ? ElevationNeed.Unknown
            : target > own ? ElevationNeed.Yes
            : ElevationNeed.No;
    }

    /// <summary>
    /// True when this process runs as somebody else than the user who signed in to Windows. That happens when an account
    /// without administrator rights starts it as administrator with the password of another one.
    /// </summary>
    public static bool IsAnotherUser()
    {
        using var own = WindowsIdentity.GetCurrent();
        return GetSessionText(WindowsConstants.WTSUserName) is { Length: > 0 } name
            && GetSessionText(WindowsConstants.WTSDomainName) is { Length: > 0 } domain
            && !string.Equals($@"{domain}\{name}", own.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static ElevationNeed FromLastError()
    {
        return Marshal.GetLastPInvokeError() == WindowsConstants.ERROR_ACCESS_DENIED ? ElevationNeed.Yes : ElevationNeed.Unknown;
    }

    private static string? GetSessionText(int information)
    {
        if (!WindowsDLLs.WTSQuerySessionInformation(IntPtr.Zero, WindowsConstants.WTS_CURRENT_SESSION, information, out var text, out _))
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(text);
        }
        finally
        {
            WindowsDLLs.WTSFreeMemory(text);
        }
    }

    /// <summary>Null when Windows does not say.</summary>
    private static int? GetIntegrityLevel(IntPtr token)
    {
        const WindowsConstants.TOKEN_INFORMATION_CLASS Level = WindowsConstants.TOKEN_INFORMATION_CLASS.TokenIntegrityLevel;
        WindowsDLLs.GetTokenInformation(token, Level, IntPtr.Zero, 0, out var length);
        if (length == 0)
        {
            return null;
        }

        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!WindowsDLLs.GetTokenInformation(token, Level, buffer, length, out _))
            {
                return null;
            }

            var sid = Marshal.PtrToStructure<WindowsConstants.TOKEN_MANDATORY_LABEL>(buffer).Label.Sid;
            var count = Marshal.ReadByte(sid, 1);
            return Marshal.ReadInt32(sid, 8 + ((count - 1) * 4));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
