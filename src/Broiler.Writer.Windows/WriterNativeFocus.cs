using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Broiler.Native.Windows;

namespace Broiler.Writer;

/// <summary>Passes the keyboard from a window's frame on to the child its frames are drawn in.</summary>
/// <remarks>
/// Activating a window gives the focus to its frame, and only the child answers keys. Without this
/// a window that opens ignores the keyboard until it has been clicked, which is what every dialog
/// did: Ctrl+S opened the picker, and the name typed into it went nowhere.
/// </remarks>
[SupportedOSPlatform("windows7.0")]
internal static class WriterNativeFocus
{
    private const uint WmActivate = 0x0006;
    private const uint WmSetFocus = 0x0007;

    /// <summary>Looks at a message a window of the Writer's was sent, to its frame or to the child.</summary>
    /// <param name="frame">The window itself.</param>
    /// <param name="renderChild">The child its frames are drawn in, or zero before there is one.</param>
    public static void OnMessage(IntPtr frame, IntPtr renderChild, IntPtr hwnd, uint message, IntPtr wParam)
    {
        if (hwnd != frame || renderChild == IntPtr.Zero)
            return;

        // The low half says whether the window became active; the high half only that it is minimized.
        bool activated = message == WmActivate && (wParam.ToInt64() & 0xFFFF) != 0;
        if (activated || message == WmSetFocus)
            _ = WindowNative.SetFocus(renderChild);
    }

    /// <summary>Gives the foreground to the window under a dialog that is about to go, if the dialog has it to give.</summary>
    /// <remarks>
    /// Otherwise Windows chooses. After a dialog that had opened from the answer to another, such as the question
    /// before a file is replaced, it chose another program, and the Writer was behind it.
    /// </remarks>
    public static void GiveBack(IntPtr dialog, IntPtr under)
    {
        if (dialog != IntPtr.Zero && under != IntPtr.Zero && GetForegroundWindow() == dialog)
            _ = WindowNative.SetForegroundWindow(under);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetForegroundWindow();
}
