using System;
using System.Runtime.InteropServices;

namespace ImeCore.Interop;

public static class NativeHook
{
    public delegate int KeyCallback(int vkCode, int scanCode, int flags, int isDown);

    [DllImport("ImeHook.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern int Hook_Install(KeyCallback cb);

    [DllImport("ImeHook.dll", CallingConvention = CallingConvention.Cdecl)]
    private static extern void Hook_Uninstall();

    private static KeyCallback? _callback;

    /// <summary>
    /// Install the keyboard hook. The handler returns true to swallow the key, false to pass it through.
    /// isDown is true for key-down, false for key-up.
    /// </summary>
    public static bool Install(Func<int, int, int, bool, bool> handler)
    {
        _callback = (vk, sc, fl, down) => handler(vk, sc, fl, down != 0) ? 1 : 0;
        return Hook_Install(_callback) != 0;
    }

    public static void Uninstall()
    {
        Hook_Uninstall();
        _callback = null;
    }
}