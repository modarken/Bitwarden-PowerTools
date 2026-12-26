using System;
using System.Runtime.InteropServices;
using System.Windows;

namespace Bitwarden.AutoType.Desktop.Windows.Native;

public static class WindowsConstants
{
    public const int WM_HOTKEY = 0x0312;

    public const int KEYEVENTF_EXTENDEDKEY = 0x0001;
    public const int KEYEVENTF_KEYUP = 0x0002;
    public const int KEYEVENTF_UNICODE = 0x0004;
    public const uint INPUT_KEYBOARD = 1;
    public const uint MAPVK_VK_TO_CHAR = 2;
    public const uint MAPVK_VK_TO_VSC_EX = 4;
    public const uint TOUNICODE_KEEP_KEYBOARD_STATE = 4;

    public const int WM_MOUSEACTIVATE = 0x0021;
    public const int MA_NOACTIVATE = 3;

    public static readonly IntPtr HWND_TOPMOST = -1;
    public const uint SWP_NOSIZE = 0x0001;
    public const int ASFW_ANY = -1;
    public const uint SWP_NOZORDER = 0x0004;
    public const uint SWP_NOACTIVATE = 0x0010;
    public const int GWL_EXSTYLE = -20;
    public const int WS_EX_TOOLWINDOW = 0x0080;
    public const uint GA_ROOT = 2;
    public const uint MONITOR_DEFAULTTOPRIMARY = 1;
    public const uint MONITOR_DEFAULTTONEAREST = 2;
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    public const int DWMWCP_ROUND = 2;
    public const int WTS_CURRENT_SESSION = -1;
    public const int WTSUserName = 5;
    public const int WTSDomainName = 7;
    public const int WTSSessionInfo = 24;

    public const int ERROR_ACCESS_DENIED = 5;

    /// <summary>The user said No to the question of Windows for administrator rights.</summary>
    public const int ERROR_CANCELLED = 1223;

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly Int32Rect ToInt32Rect() => new(Left, Top, Math.Max(0, Right - Left), Math.Max(0, Bottom - Top));
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int Size;
        public RECT Screen;
        public RECT WorkArea;
        public uint Flags;
    }

    // Process access rights
    public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    // Token access rights
    public const uint TOKEN_QUERY = 0x0008;

    // Token information classes
    public enum TOKEN_INFORMATION_CLASS
    {
        TokenIntegrityLevel = 25
    }

    // Integrity levels
    public const int SECURITY_MANDATORY_UNTRUSTED_RID = 0x0000;
    public const int SECURITY_MANDATORY_LOW_RID = 0x1000;
    public const int SECURITY_MANDATORY_MEDIUM_RID = 0x2000;
    public const int SECURITY_MANDATORY_MEDIUM_PLUS_RID = 0x2100;
    public const int SECURITY_MANDATORY_HIGH_RID = 0x3000;
    public const int SECURITY_MANDATORY_SYSTEM_RID = 0x4000;

    // Structures for token integrity level
    [StructLayout(LayoutKind.Sequential)]
    public struct SID_AND_ATTRIBUTES
    {
        public IntPtr Sid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_MANDATORY_LABEL
    {
        public SID_AND_ATTRIBUTES Label;
    }
}