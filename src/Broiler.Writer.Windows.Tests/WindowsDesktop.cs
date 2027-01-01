using System.ComponentModel;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using global::Windows.Win32;
using global::Windows.Win32.Devices.Display;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.Graphics.Gdi;
using global::Windows.Win32.UI.Accessibility;
using global::Windows.Win32.UI.WindowsAndMessaging;

namespace Broiler.Writer.Windows.Tests;

/// <summary>What somebody sets for the whole desktop: how large everything is, in which colors, and what was copied.</summary>
internal static unsafe class WindowsDesktop
{
    private const uint UnicodeText = 13;

    /// <summary>Whether this is a machine on which nobody works, and whose desktop may be changed.</summary>
    public static bool IsNobodys { get; } = Environment.GetEnvironmentVariable("CI") is "true";

    /// <summary>The steps of the scale in the settings of Windows.</summary>
    private static readonly int[] Scales = [100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500];

    public static Rectangle Screen => new(0, 0, PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSCREEN), PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CYSCREEN));

    /// <summary>What there is to see in a part of the screen, as a number that is another one if anything is different.</summary>
    public static string Look(Rectangle place)
    {
        using var picture = new Bitmap(place.Width, place.Height);
        using (Graphics graphics = Graphics.FromImage(picture))
            graphics.CopyFromScreen(place.Location, Point.Empty, place.Size);
        using var file = new MemoryStream();
        picture.Save(file, System.Drawing.Imaging.ImageFormat.Bmp);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.ToArray()));
    }

    public static string Copied
    {
        get
        {
            Open();
            try
            {
                HANDLE text = PInvoke.GetClipboardData(UnicodeText);
                return text.IsNull ? string.Empty : Marshal.PtrToStringUni((nint)PInvoke.GlobalLock((HGLOBAL)text.Value)) ?? string.Empty;
            }
            finally
            {
                PInvoke.CloseClipboard();
            }
        }

        set
        {
            Open();
            try
            {
                PInvoke.EmptyClipboard();
                PInvoke.SetClipboardData(UnicodeText, new HANDLE(Marshal.StringToHGlobalUni(value)));
            }
            finally
            {
                PInvoke.CloseClipboard();
            }
        }
    }

    /// <summary>
    /// Makes everything on the first screen larger, as the settings of Windows do. Null where the screen is too small
    /// for that, and otherwise what puts it back.
    /// </summary>
    /// <remarks>Windows offers programs no way to do this. This is the one its settings use, which has been the same since Windows 8.1.</remarks>
    public static IDisposable? Scale(int percent, Action<string> note)
    {
        PInvoke.GetDisplayConfigBufferSizes(QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS, out uint paths, out uint modes);
        var path = new DISPLAYCONFIG_PATH_INFO[paths];
        var mode = new DISPLAYCONFIG_MODE_INFO[modes];
        fixed (DISPLAYCONFIG_PATH_INFO* firstPath = path)
        fixed (DISPLAYCONFIG_MODE_INFO* firstMode = mode)
        {
            WIN32_ERROR error = PInvoke.QueryDisplayConfig(QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS, &paths, firstPath, &modes, firstMode, null);
            if (error != WIN32_ERROR.NO_ERROR || paths == 0)
            {
                note($"Windows describes no screen: {error}.");
                return null;
            }
        }

        var range = new ScaleRange { Header = HeaderOf(path[0], -3, sizeof(ScaleRange)) };
        int answer = PInvoke.DisplayConfigGetDeviceInfo(&range.Header);
        int recommended = -range.Smallest;
        note($"The screen is {Screen.Width} x {Screen.Height} at {(answer == 0 ? Scales[recommended + range.Current] + "%, and goes up to " + Scales[recommended + range.Largest] + "%" : "a scale that cannot be read: " + answer)}.");
        int wanted = Array.IndexOf(Scales, percent) - recommended;
        if (answer != 0 || wanted > range.Largest || wanted < range.Smallest || !Set(path[0], wanted, note))
            return null;

        int before = range.Current;
        return new Undo(() => Set(path[0], before, note));
    }

    /// <summary>Gives the screen all the pixels it can have. The machines of the continuous integration begin with fewer than the window of the Writer.</summary>
    [ModuleInitializer]
    internal static void MakeRoom()
    {
        if (!IsNobodys)
            return;

        var best = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        var mode = new DEVMODEW { dmSize = (ushort)sizeof(DEVMODEW) };
        for (uint index = 0; PInvoke.EnumDisplaySettings(null, (ENUM_DISPLAY_SETTINGS_MODE)index, ref mode); index++)
        {
            if (mode.dmPelsWidth * (long)mode.dmPelsHeight > best.dmPelsWidth * (long)best.dmPelsHeight && mode.dmPelsWidth <= 3840)
                best = mode;
        }

        if (best.dmPelsWidth > 0)
            PInvoke.ChangeDisplaySettings(best, CDS_TYPE.CDS_FULLSCREEN);
    }

    /// <summary>Turns the theme with high contrast on, and returns what puts the other one back.</summary>
    public static IDisposable HighContrast()
    {
        HIGHCONTRASTW on = new() { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        Ask(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST, &on, 0);
        HIGHCONTRASTW_FLAGS before = on.dwFlags;
        on.dwFlags |= HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON;
        Ask(SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETHIGHCONTRAST, &on, SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS.SPIF_SENDCHANGE);
        return new Undo(() =>
        {
            HIGHCONTRASTW off = new() { cbSize = (uint)sizeof(HIGHCONTRASTW), dwFlags = before };
            Ask(SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETHIGHCONTRAST, &off, SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS.SPIF_SENDCHANGE);
        });

        static void Ask(SYSTEM_PARAMETERS_INFO_ACTION action, HIGHCONTRASTW* value, SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS update)
        {
            if (!PInvoke.SystemParametersInfo(action, value->cbSize, value, update))
                throw new Win32Exception();
        }
    }

    private static bool Set(DISPLAYCONFIG_PATH_INFO path, int relative, Action<string> note)
    {
        var scale = new ScaleChange { Header = HeaderOf(path, -4, sizeof(ScaleChange)), Relative = relative };
        int answer = PInvoke.DisplayConfigSetDeviceInfo(&scale.Header);
        if (answer != 0)
            note($"Windows does not change the scale: {answer}.");
        return answer == 0;
    }

    private static DISPLAYCONFIG_DEVICE_INFO_HEADER HeaderOf(DISPLAYCONFIG_PATH_INFO path, int type, int size) => new()
    {
        type = (DISPLAYCONFIG_DEVICE_INFO_TYPE)type,
        size = (uint)size,
        adapterId = path.sourceInfo.adapterId,
        id = path.sourceInfo.id,
    };

    private static void Open()
    {
        // Another program may have it for a moment.
        for (int attempt = 0; !PInvoke.OpenClipboard(default); attempt++)
        {
            if (attempt == 20)
                throw new Win32Exception();
            Thread.Sleep(50);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScaleRange
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER Header;
        public int Smallest;
        public int Current;
        public int Largest;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScaleChange
    {
        public DISPLAYCONFIG_DEVICE_INFO_HEADER Header;
        public int Relative;
    }

    private sealed class Undo(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
