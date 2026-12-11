using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace BetterBTD.Services.ChildSession;

internal static class ChildSessionNativeMethods
{
    private const uint NoChildSessionId = uint.MaxValue;
    private const int ErrorNotFound = 1168;

    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSEnableChildSessions([MarshalAs(UnmanagedType.Bool)] bool enable);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSIsChildSessionsEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSGetChildSessionId(out uint sessionId);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSLogoffSession(
        nint serverHandle,
        uint sessionId,
        [MarshalAs(UnmanagedType.Bool)] bool wait);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(nint hWndParent, EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(nint hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnableWindow(nint hWnd, [MarshalAs(UnmanagedType.Bool)] bool bEnable);

    public static bool IsChildSessionApiAvailable()
    {
        if (!NativeLibrary.TryLoad("wtsapi32.dll", out var handle))
        {
            return false;
        }

        try
        {
            return NativeLibrary.TryGetExport(handle, "WTSEnableChildSessions", out _);
        }
        finally
        {
            NativeLibrary.Free(handle);
        }
    }

    public static void EnableChildSessions()
    {
        if (!WTSEnableChildSessions(true))
        {
            throw CreateLastWin32Exception("Unable to enable Windows Child Sessions.");
        }
    }

    public static bool IsChildSessionsEnabled()
    {
        if (!WTSIsChildSessionsEnabled(out var enabled))
        {
            throw CreateLastWin32Exception("Unable to query Windows Child Session support.");
        }

        return enabled;
    }

    public static uint? TryGetChildSessionId()
    {
        return WTSGetChildSessionId(out var sessionId) && sessionId != NoChildSessionId
            ? sessionId
            : null;
    }

    public static uint GetCurrentSessionId()
    {
        if (!ProcessIdToSessionId((uint)Environment.ProcessId, out var sessionId))
        {
            throw CreateLastWin32Exception("Unable to query the current Windows session.");
        }

        return sessionId;
    }

    public static uint? LogoffChildSession(bool wait = true)
    {
        if (!WTSGetChildSessionId(out var sessionId))
        {
            var error = Marshal.GetLastPInvokeError();
            if (error == ErrorNotFound)
            {
                return null;
            }

            throw new Win32Exception(error, "Unable to query the Windows Child Session.");
        }

        if (sessionId == NoChildSessionId)
        {
            return null;
        }

        if (!WTSLogoffSession(0, sessionId, wait))
        {
            throw CreateLastWin32Exception($"Unable to log off Child Session {sessionId}.");
        }

        return sessionId;
    }

    public static void SetRdpInputWindowEnabled(nint hostHandle, bool enabled)
    {
        if (hostHandle == nint.Zero)
        {
            return;
        }

        var matchedInputWindow = false;
        var classNameBuffer = new StringBuilder(128);
        EnumChildWindows(
            hostHandle,
            (childHwnd, _) =>
            {
                classNameBuffer.Clear();
                if (GetClassName(childHwnd, classNameBuffer, classNameBuffer.Capacity) > 0)
                {
                    var className = classNameBuffer.ToString();
                    if (string.Equals(className, "IHWindowClass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(className, "OPWindowClass", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(className, "UIMainClass", StringComparison.OrdinalIgnoreCase))
                    {
                        EnableWindow(childHwnd, enabled);
                        matchedInputWindow = true;
                    }
                }

                return true;
            },
            nint.Zero);

        if (!matchedInputWindow)
        {
            EnableWindow(hostHandle, enabled);
        }
    }

    private static Win32Exception CreateLastWin32Exception(string message)
    {
        return new Win32Exception(Marshal.GetLastPInvokeError(), message);
    }
}
