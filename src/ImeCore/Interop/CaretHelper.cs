using System;
using System.Runtime.InteropServices;

namespace ImeCore.Interop;

/// <summary>
/// Get the caret position (screen coordinates) of the currently focused window.
/// </summary>
public static class CaretHelper
{
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    /// <summary>
    /// Get the caret's screen coordinates. Returns null on failure.
    /// </summary>
    public static (int X, int Y)? GetCaretScreenPosition()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;

        uint threadId = GetWindowThreadProcessId(hwnd, out _);
        if (threadId == 0) return null;

        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (!GetGUIThreadInfo(threadId, ref info)) return null;

        if (info.hwndCaret == IntPtr.Zero) return null;

        // rcCaret is client-area coordinates relative to hwndCaret; convert it to screen coordinates
        var pt = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
        ClientToScreen(info.hwndCaret, ref pt);

        return (pt.X, pt.Y);
    }
}