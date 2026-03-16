using System.Runtime.InteropServices;

namespace WeixinMultiManager.Native;

internal static class Win32Methods
{
    internal const int GwlStyle = -16;
    internal const int GwlExStyle = -20;

    internal const long WsChild = 0x40000000L;
    internal const long WsVisible = 0x10000000L;
    internal const long WsPopup = 0x80000000L;
    internal const long WsCaption = 0x00C00000L;
    internal const long WsThickFrame = 0x00040000L;
    internal const long WsBorder = 0x00800000L;

    internal const long WsExClientEdge = 0x00000200L;
    internal const long WsExWindowEdge = 0x00000100L;
    internal const long WsExDlgModalFrame = 0x00000001L;
    internal const long WsExStaticEdge = 0x00020000L;

    internal const uint SwpNoZOrder = 0x0004;
    internal const uint SwpNoActivate = 0x0010;
    internal const uint SwpFrameChanged = 0x0020;
    internal const uint SwpShowWindow = 0x0040;

    internal const int SwHide = 0;
    internal const int SwRestore = 9;
    internal const int SwShow = 5;

    internal const uint EventSystemForeground = 0x0003;
    internal const uint EventObjectCreate = 0x8000;
    internal const uint EventObjectShow = 0x8002;
    internal const uint WineventOutofcontext = 0x0000;

    internal delegate void WinEventProc(
        IntPtr hWinEventHook, uint eventType,
        IntPtr hwnd, int idObject, int idChild,
        uint dwEventThread, uint dwmsEventTime);

    [DllImport("user32.dll")]
    internal static extern IntPtr SetWinEventHook(
        uint eventMin, uint eventMax,
        IntPtr hmodWinEventProc, WinEventProc lpfnWinEventProc,
        uint idProcess, uint idThread, uint dwFlags);

    [DllImport("user32.dll")]
    internal static extern bool UnhookWinEvent(IntPtr hWinEventHook);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetParent(IntPtr childWindow, IntPtr newParent);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool MoveWindow(IntPtr windowHandle, int x, int y, int width, int height, bool repaint);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool GetClientRect(IntPtr windowHandle, out Rect rectangle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool GetWindowRect(IntPtr windowHandle, out Rect rectangle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr GetWindow(IntPtr windowHandle, uint command);

    internal const uint GwOwner = 4;

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool SetWindowPos(
        IntPtr windowHandle,
        IntPtr insertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint flags);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool ShowWindow(IntPtr windowHandle, int command);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool IsWindow(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool IsWindowVisible(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool IsIconic(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetFocus(IntPtr windowHandle);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr GetWindowLongPtr(IntPtr windowHandle, int index);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowLongPtr(IntPtr windowHandle, int index, IntPtr newLong);

    internal delegate bool EnumWindowsProc(IntPtr windowHandle, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern bool EnumWindows(EnumWindowsProc enumFunc, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint GetWindowThreadProcessId(IntPtr windowHandle, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    internal static extern int GetWindowTextLength(IntPtr windowHandle);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    internal static extern int GetWindowText(IntPtr windowHandle, System.Text.StringBuilder buffer, int maxCount);

    [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    internal static extern int GetClassName(IntPtr windowHandle, System.Text.StringBuilder className, int maxCount);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    internal static List<IntPtr> GetVisibleWindowsForProcess(int processId)
    {
        var windows = new List<IntPtr>();
        var targetPid = (uint)processId;

        EnumWindows((hwnd, _) =>
        {
            GetWindowThreadProcessId(hwnd, out var windowPid);
            if (windowPid == targetPid && IsWindow(hwnd) && IsWindowVisible(hwnd))
            {
                var style = GetWindowLongPtr(hwnd, GwlStyle).ToInt64();
                var isChild = (style & WsChild) != 0;
                if (!isChild)
                {
                    windows.Add(hwnd);
                }
            }
            return true;
        }, IntPtr.Zero);

        return windows;
    }

    internal static string GetWindowTitle(IntPtr hwnd)
    {
        var length = GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new System.Text.StringBuilder(length + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    internal static string GetWindowClassName(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(256);
        var length = GetClassName(hwnd, sb, sb.Capacity);
        return length <= 0 ? string.Empty : sb.ToString();
    }

    internal static IntPtr GetOwner(IntPtr hwnd)
    {
        return GetWindow(hwnd, GwOwner);
    }

    internal static bool HasVisibleOwnedWindows(IntPtr ownerHwnd, HashSet<int>? weChatPids = null)
    {
        var found = false;
        EnumWindows((hwnd, _) =>
        {
            if (hwnd == ownerHwnd) return true;
            if (!IsWindow(hwnd) || !IsWindowVisible(hwnd)) return true;

            if (weChatPids is not null)
            {
                GetWindowThreadProcessId(hwnd, out var pid);
                if (!weChatPids.Contains((int)pid)) return true;
            }

            var owner = GetOwner(hwnd);
            if (owner == ownerHwnd)
            {
                found = true;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }
}
