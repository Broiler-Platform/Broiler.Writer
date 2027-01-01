using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Broiler.Writer.Windows.Tests;

/// <summary>The keyboard, the mouse and the windows of the desktop, as Windows has them.</summary>
internal static class WindowsInput
{
    private const uint KeyUp = 0x0002, Extended = 0x0001, Scancode = 0x0008;

    private static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = 0x11, ["Shift"] = 0x10, ["Alt"] = 0x12, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Escape"] = 0x1B, ["Space"] = 0x20,
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Home"] = 0x24, ["End"] = 0x23, ["Delete"] = 0x2E,
        ["Backspace"] = 0x08, ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Plus"] = 0xBB, ["Minus"] = 0xBD,
    };

    /// <summary>Presses keys together, such as "Ctrl+Shift+F3".</summary>
    public static void Press(string keys)
    {
        ushort[] codes = [.. keys.Split('+').Select(Code)];
        Send([.. codes.Select(code => Key(code, isUp: false)), .. codes.Reverse().Select(code => Key(code, isUp: true))]);
    }

    /// <summary>Types text with the keys that the layout of this machine has it on.</summary>
    public static void Type(string text)
    {
        foreach (char letter in text)
        {
            short key = VkKeyScanW(letter);
            if (key == -1)
                throw new InvalidOperationException($"This keyboard has no '{letter}'.");
            ushort code = (ushort)(key & 0xFF);
            ushort[] held = [.. new (int Bit, ushort Code)[] { (1, 0x10), (2, 0x11), (4, 0x12) }.Where(one => (key >> 8 & one.Bit) != 0).Select(one => one.Code)];
            Send([.. held.Select(one => Key(one, isUp: false)), Key(code, isUp: false), Key(code, isUp: true), .. held.Reverse().Select(one => Key(one, isUp: true))]);
        }
    }

    public static void Click(double x, double y)
    {
        if (!SetCursorPos((int)x, (int)y))
            throw new Win32Exception();
        Send([Mouse(0x0002), Mouse(0x0004)]);
    }

    /// <summary>The visible windows of a process with their titles, the front one first.</summary>
    public static IReadOnlyList<(IntPtr Handle, string Title)> WindowsOf(int process)
    {
        var found = new List<(IntPtr, string)>();
        EnumWindows((handle, _) =>
        {
            GetWindowThreadProcessId(handle, out int owner);
            if (owner == process && IsWindowVisible(handle))
                found.Add((handle, TitleOf(handle)));
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static string TitleOf(IntPtr window)
    {
        var title = new StringBuilder(512);
        _ = GetWindowTextW(window, title, title.Capacity);
        return title.ToString();
    }

    public static (IntPtr Window, int Process) Foreground()
    {
        IntPtr window = GetForegroundWindow();
        GetWindowThreadProcessId(window, out int process);
        return (window, process);
    }

    /// <summary>Brings a window to the front. Windows lets a program do that which has had the last key.</summary>
    public static void BringToFront(IntPtr window)
    {
        Send([Key(0x12, isUp: false), Key(0x12, isUp: true)]);
        _ = SetForegroundWindow(window);
    }

    public static void Place(IntPtr window, int x, int y, int width, int height) =>
        _ = SetWindowPos(window, IntPtr.Zero, x, y, width, height, 0x0004 | 0x0010);

    private static ushort Code(string name) =>
        Keys.TryGetValue(name, out ushort code) ? code
            : name.Length == 1 ? (ushort)char.ToUpperInvariant(name[0])
            : name[0] is 'F' or 'f' && int.TryParse(name.AsSpan(1), out int number) ? (ushort)(0x6F + number)
            : throw new ArgumentException("No key is called " + name + ".", nameof(name));

    private static Input Key(ushort code, bool isUp)
    {
        uint flags = (isUp ? KeyUp : 0) | (code is >= 0x21 and <= 0x2E ? Extended : 0);
        return new Input { Kind = 1, Data = new InputData { Key = new KeyInput { Code = code, Scan = (ushort)MapVirtualKeyW(code, 0), Flags = flags & ~Scancode } } };
    }

    private static Input Mouse(uint flags) => new() { Kind = 0, Data = new InputData { Mouse = new MouseInput { Flags = flags } } };

    private static void Send(Input[] inputs)
    {
        if (SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) != inputs.Length)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows took none of the input. Is there a desktop, and is it unlocked?");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Kind;
        public InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyInput Key;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X, Y;
        public uint Data, Flags, Time;
        public IntPtr Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyInput
    {
        public ushort Code, Scan;
        public uint Flags, Time;
        public IntPtr Extra;
    }

    private delegate bool EachWindow(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint kind);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern short VkKeyScanW(char letter);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EachWindow each, IntPtr parameter);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int length);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
}
