using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using global::Windows.Win32;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.HiDpi;
using global::Windows.Win32.UI.Input.KeyboardAndMouse;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Broiler.Writer.Windows.Tests;

/// <summary>The keyboard, the mouse and the windows of the desktop, as Windows has them.</summary>
internal static unsafe class WindowsInput
{
    /// <summary>Without this, Windows would tell these checks what pixels there were if nothing was enlarged.</summary>
    [ModuleInitializer]
    internal static void SeeRealPixels() => PInvoke.SetProcessDpiAwarenessContext((DPI_AWARENESS_CONTEXT)(nint)(-4)); // PER_MONITOR_AWARE_V2

    private static readonly Dictionary<string, VIRTUAL_KEY> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = VIRTUAL_KEY.VK_CONTROL, ["Shift"] = VIRTUAL_KEY.VK_SHIFT, ["Alt"] = VIRTUAL_KEY.VK_MENU,
        ["Enter"] = VIRTUAL_KEY.VK_RETURN, ["Tab"] = VIRTUAL_KEY.VK_TAB, ["Escape"] = VIRTUAL_KEY.VK_ESCAPE, ["Space"] = VIRTUAL_KEY.VK_SPACE,
        ["Left"] = VIRTUAL_KEY.VK_LEFT, ["Up"] = VIRTUAL_KEY.VK_UP, ["Right"] = VIRTUAL_KEY.VK_RIGHT, ["Down"] = VIRTUAL_KEY.VK_DOWN,
        ["Home"] = VIRTUAL_KEY.VK_HOME, ["End"] = VIRTUAL_KEY.VK_END, ["Delete"] = VIRTUAL_KEY.VK_DELETE, ["Backspace"] = VIRTUAL_KEY.VK_BACK,
        ["Insert"] = VIRTUAL_KEY.VK_INSERT, ["Plus"] = VIRTUAL_KEY.VK_OEM_PLUS, ["Minus"] = VIRTUAL_KEY.VK_OEM_MINUS,
    };

    /// <summary>Presses keys together, such as "Ctrl+Shift+F3".</summary>
    public static void Press(string keys)
    {
        VIRTUAL_KEY[] codes = [.. keys.Split('+').Select(Code)];
        Send([.. codes.Select(code => Key(code, isUp: false)), .. codes.Reverse().Select(code => Key(code, isUp: true))]);
    }

    /// <summary>Types text with the keys that the layout of this machine has it on.</summary>
    public static void Type(string text)
    {
        foreach (char letter in text)
        {
            short key = PInvoke.VkKeyScan(letter);
            if (key == -1)
                throw new InvalidOperationException($"This keyboard has no '{letter}'.");
            var code = (VIRTUAL_KEY)(key & 0xFF);
            var held = new List<VIRTUAL_KEY>();
            if ((key & 0x100) != 0)
                held.Add(VIRTUAL_KEY.VK_SHIFT);
            if ((key & 0x200) != 0)
                held.Add(VIRTUAL_KEY.VK_CONTROL);
            if ((key & 0x400) != 0)
                held.Add(VIRTUAL_KEY.VK_MENU);
            Send([.. held.Select(one => Key(one, isUp: false)), Key(code, isUp: false), Key(code, isUp: true), .. held.Select(one => Key(one, isUp: true))]);
        }
    }

    /// <summary>Takes the mouse somewhere and leaves it there.</summary>
    public static void Move(int x, int y) => Send([To(x, y)]);

    public static void Click(int x, int y)
    {
        Send([To(x, y), Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN), Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP)]);
    }

    /// <summary>Draws something from one place to another, by way of some between them, as a hand does.</summary>
    public static void Drag(Point from, Point to)
    {
        const int steps = 8;
        Send([To(from.X, from.Y)]);
        Thread.Sleep(50);
        Send([Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTDOWN)]);
        for (int step = 1; step <= steps; step++)
        {
            Thread.Sleep(30);
            Send([To(from.X + ((to.X - from.X) * step / steps), from.Y + ((to.Y - from.Y) * step / steps))]);
        }

        Thread.Sleep(50);
        Send([Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_LEFTUP)]);
    }

    /// <summary>The visible windows of a process with their titles, the front one first.</summary>
    public static IReadOnlyList<(HWND Handle, string Title)> WindowsOf(int process)
    {
        var found = new List<(HWND, string)>();
        PInvoke.EnumWindows((handle, _) =>
        {
            if (ProcessOf(handle) == process && PInvoke.IsWindowVisible(handle))
                found.Add((handle, TitleOf(handle)));
            return true;
        }, default);
        return found;
    }

    public static string TitleOf(HWND window)
    {
        Span<char> title = stackalloc char[512];
        int length;
        fixed (char* start = title)
            length = PInvoke.GetWindowText(window, start, title.Length);
        return new string(title[..length]);
    }

    public static (HWND Window, int Process) Foreground()
    {
        HWND window = PInvoke.GetForegroundWindow();
        return (window, ProcessOf(window));
    }

    /// <summary>What lies on what on the desktop, the top first, with a star at the window that has the keyboard.</summary>
    public static string Stack()
    {
        var found = new List<string>();
        HWND front = PInvoke.GetForegroundWindow();
        PInvoke.EnumWindows((handle, _) =>
        {
            if (PInvoke.IsWindowVisible(handle) && TitleOf(handle) is { Length: > 0 } title)
                found.Add((handle == front ? "*" : "") + "'" + title + "' of " + Process.GetProcessById(ProcessOf(handle)).ProcessName);
            return found.Count < 6;
        }, default);
        return string.Join(" on ", found);
    }

    /// <summary>Brings a window to the front. Windows lets a program do that which has had the last key.</summary>
    public static void BringToFront(HWND window)
    {
        Send([Key(VIRTUAL_KEY.VK_MENU, isUp: false), Key(VIRTUAL_KEY.VK_MENU, isUp: true)]);
        PInvoke.SetForegroundWindow(window);
    }

    public static void Place(HWND window, int width, int height) =>
        PInvoke.SetWindowPos(window, default, 0, 0, width, height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    /// <summary>How large Windows makes a window: 96 dots per inch at 100%.</summary>
    public static uint DotsOf(HWND window) => PInvoke.GetDpiForWindow(window);

    public static void Maximize(HWND window) => PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_MAXIMIZE);

    public static Rectangle PlaceOf(HWND window) => PInvoke.GetWindowRect(window, out RECT place) ? place : throw new Win32Exception();

    private static int ProcessOf(HWND window)
    {
        uint process = 0;
        _ = PInvoke.GetWindowThreadProcessId(window, &process);
        return (int)process;
    }

    private static VIRTUAL_KEY Code(string name) =>
        Keys.TryGetValue(name, out VIRTUAL_KEY code) ? code
            : name.Length == 1 ? (VIRTUAL_KEY)char.ToUpperInvariant(name[0])
            : name[0] is 'F' or 'f' && int.TryParse(name.AsSpan(1), out int number) ? (VIRTUAL_KEY)((int)VIRTUAL_KEY.VK_F1 + number - 1)
            : throw new ArgumentException("No key is called " + name + ".", nameof(name));

    private static INPUT Key(VIRTUAL_KEY code, bool isUp)
    {
        KEYBD_EVENT_FLAGS flags = isUp ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0;

        // The arrows and their neighbors, which the number block has too.
        if (code is >= VIRTUAL_KEY.VK_PRIOR and <= VIRTUAL_KEY.VK_DELETE)
            flags |= KEYBD_EVENT_FLAGS.KEYEVENTF_EXTENDEDKEY;
        var input = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        input.Anonymous.ki = new KEYBDINPUT { wVk = code, wScan = (ushort)PInvoke.MapVirtualKey((uint)code, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC), dwFlags = flags };
        return input;
    }

    /// <summary>A movement to a pixel, which Windows wants as a part of 65,536 of the screen.</summary>
    private static INPUT To(int x, int y)
    {
        Rectangle screen = WindowsDesktop.Screen;
        INPUT input = Mouse(MOUSE_EVENT_FLAGS.MOUSEEVENTF_MOVE | MOUSE_EVENT_FLAGS.MOUSEEVENTF_ABSOLUTE);
        input.Anonymous.mi.dx = (int)(((x * 65536L) + (screen.Width / 2)) / screen.Width);
        input.Anonymous.mi.dy = (int)(((y * 65536L) + (screen.Height / 2)) / screen.Height);
        return input;
    }

    private static INPUT Mouse(MOUSE_EVENT_FLAGS flags)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        input.Anonymous.mi = new MOUSEINPUT { dwFlags = flags };
        return input;
    }

    private static void Send(INPUT[] inputs)
    {
        if (PInvoke.SendInput(inputs, sizeof(INPUT)) != inputs.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows took none of the input. Is there a desktop, and is it unlocked?");
    }
}
