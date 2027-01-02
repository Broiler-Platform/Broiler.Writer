using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Xml.Linq;
using Broiler.Documents;

namespace Broiler.Writer.Android.Tests;

/// <summary>An emulated phone with the Writer on it, used from outside with fingers and keys.</summary>
/// <remarks>
/// It is reached with adb, which has to be on the path. To Android the Writer is one picture, so its text is read from
/// the draft it writes when somebody leaves it. Where the keys of the keyboard are is known for one screen and for
/// Google's keyboard, which is what most phones have.
/// </remarks>
internal sealed class Phone
{
    private const string Writer = "org.broiler.writer";
    private const string Draft = "files/writer-recovery-v1.checkpoint";

    private static readonly Dictionary<char, Point> Keys = new()
    {
        ['q'] = new(59, 1717), ['w'] = new(165, 1717), ['e'] = new(270, 1717), ['r'] = new(378, 1717), ['t'] = new(484, 1717),
        ['y'] = new(591, 1717), ['u'] = new(699, 1717), ['i'] = new(807, 1717), ['o'] = new(914, 1717), ['p'] = new(1020, 1717),
        ['a'] = new(112, 1872), ['s'] = new(217, 1872), ['d'] = new(325, 1872), ['f'] = new(431, 1872), ['g'] = new(538, 1872),
        ['h'] = new(646, 1872), ['j'] = new(752, 1872), ['k'] = new(859, 1872), ['l'] = new(965, 1872),
        ['z'] = new(217, 2026), ['x'] = new(323, 2026), ['c'] = new(431, 2026), ['v'] = new(538, 2026), ['b'] = new(646, 2026),
        ['n'] = new(754, 2026), ['m'] = new(859, 2026), ['\b'] = new(992, 2026),
        [','] = new(217, 2180), [' '] = new(608, 2180), ['.'] = new(859, 2180), ['\n'] = new(992, 2180),
    };

    private static readonly Lazy<string?> Missing = new(FindWhatIsMissing);

    /// <summary>The keyboard takes seconds for the first letters after the phone was started, and loses some of them.</summary>
    private static readonly Lazy<bool> IsReady = new(() =>
    {
        Open();
        Until(() =>
        {
            Type("a");
            return ReadText().Length > 0;
        }, "The first letter", 120);
        return true;
    });

    private static readonly Lazy<string> Activity = new(() => Shell("cmd package resolve-activity --brief " + Writer).Trim().Split('\n')[^1].Trim());

    /// <summary>Why these checks cannot run, or null where they can.</summary>
    public static string? WhyNot => Missing.Value;

    public static bool KeyboardIsShown => Shell("dumpsys input_method").Contains("mInputShown=true");

    private static string? FindWhatIsMissing()
    {
        try
        {
            string serial = Adb("get-serialno").Trim();
            if (!serial.StartsWith("emulator-", StringComparison.Ordinal))
                return $"Takes away what the Writer has stored, and so it is only for an emulator. This is {serial}.";
        }
        catch (Exception nobody) when (nobody is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "There is no emulator. " + nobody.Message;
        }

        if (!Shell("pm list packages " + Writer).Contains(Writer))
            return "The Writer is not installed on it.";
        string size = Shell("wm size").Trim();
        string density = Shell("wm density").Trim();
        string keyboard = Shell("settings get secure default_input_method").Trim();
        return size.EndsWith("1080x2400", StringComparison.Ordinal) && density.EndsWith("420", StringComparison.Ordinal) &&
            keyboard.StartsWith("com.google.android.inputmethod.latin/", StringComparison.Ordinal)
            ? null : $"Nobody has looked where the keys are with {size}, {density} and {keyboard}.";
    }

    /// <summary>The Writer as it is after it was installed, with the keyboard open.</summary>
    public static void Begin()
    {
        if (IsReady.Value)
            Open();
    }

    private static void Open()
    {
        Shell("settings put system accelerometer_rotation 0");
        Shell("settings put system user_rotation 0");
        Shell("pm clear " + Writer);
        Shell("logcat -c");
        Start();
        Until(() => KeyboardIsShown, "The keyboard, which comes with the empty page");
        Thread.Sleep(1000);
    }

    /// <summary>Starts it, or comes back to it.</summary>
    public static void Start()
    {
        // Android may still be about to end it after its data was cleared, and then the start is lost with it.
        for (int attempt = 1; !IsInFront; attempt++)
        {
            Assert.True(attempt <= 4, "The Writer did not come to the front.\n" + Describe());
            Shell($"am start -n {Activity.Value}");
            for (var patience = Stopwatch.StartNew(); !IsInFront && patience.Elapsed < TimeSpan.FromSeconds(15);)
                Thread.Sleep(300);
        }

        Thread.Sleep(2000);
    }

    private static bool IsInFront => Shell("dumpsys window | grep mCurrentFocus || true").Contains(Writer + "/");

    /// <summary>Goes to the home screen.</summary>
    public static void Leave()
    {
        Press("HOME");
        Thread.Sleep(1500);
    }

    /// <summary>Ends it behind the home screen, as Android does when it needs the memory.</summary>
    public static void End()
    {
        Leave();
        EndBehind();
    }

    /// <summary>Ends it behind whatever is in front of it, such as Android's file picker.</summary>
    public static void EndBehind() => Until(() =>
    {
        // Nothing happens as long as Android does not count it among what nobody looks at.
        Shell("am kill " + Writer);
        return Shell($"pidof {Writer} || true").Trim().Length == 0;
    }, "That it has ended", 60);

    /// <summary>What is in the document. To find out, the Writer is left for a moment.</summary>
    public static string ReadText()
    {
        Leave();
        string text = ReadDraft() ?? string.Empty;
        Start();
        return text;
    }

    /// <summary>The draft the Writer would come back with, or null where it has none.</summary>
    public static string? ReadDraft()
    {
        byte[] draft = Run(["exec-out", $"run-as {Writer} sh -c 'cat {Draft} 2>/dev/null || true'"]);
        return draft.Length == 0 ? null : Read(draft);
    }

    /// <summary>
    /// Makes the draft one of a file somewhere else, which nobody has given the Writer. That is how it finds its own
    /// when Android has taken back what the picker gave it, and there is no command for that.
    /// </summary>
    public static void MoveFileOfDraft(string location)
    {
        string file = WriterRecoveryFile.PathBeside(Draft);
        Shell($"run-as {Writer} sed -i 's#\"location\": .*#\"location\": \"{location}\",#' {file}");
        Assert.Contains(location, Shell($"run-as {Writer} cat {file}"));
    }

    /// <summary>What is in each of the RTF files in a folder, in the order of their names.</summary>
    public static string[] ReadFiles(string folder) =>
        [.. Shell($"ls {folder}/*.rtf 2>/dev/null || true").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(file => Run(["exec-out", $"cat '{file}'"]))
            .Select(bytes => bytes.Length == 0 ? string.Empty : Read(bytes))];

    private static string Read(byte[] document)
    {
        string format = WriterRecoveryCheckpoint.IsDocx(document) ? WriterRecoveryCheckpoint.DocxV1 : WriterRecoveryCheckpoint.Rtf;
        return WriterRecoveryCheckpoint.Read(format, document, new DocumentReadOptions()).Document.PlainText;
    }

    /// <summary>Types on the keyboard of the screen, one key after the other.</summary>
    public static void Type(string text)
    {
        Shell(string.Join("; ", text.Select(letter => $"input tap {Keys[letter].X} {Keys[letter].Y}; sleep 0.2")));
        Thread.Sleep(600);
    }

    /// <summary>Types on a real keyboard, which an emulator has.</summary>
    public static void TypeKeys(string text)
    {
        Shell($"input text '{text.Replace(" ", "%s")}'");
        Thread.Sleep(1500);
    }

    public static void Press(params string[] keys) => Shell("input keyevent " + string.Join(' ', keys));

    public static void PressTogether(params string[] keys) => Shell("input keycombination " + string.Join(' ', keys));

    public static void Tap(Point at)
    {
        Shell($"input tap {at.X} {at.Y}");
        Thread.Sleep(1000);
    }

    public static void Swipe(Point from, Point to, int milliseconds = 400)
    {
        Shell($"input swipe {from.X} {from.Y} {to.X} {to.Y} {milliseconds}");
        Thread.Sleep(600);
    }

    /// <summary>Turns the phone on its side, or back.</summary>
    public static void Turn(bool isOnItsSide)
    {
        Shell("settings put system user_rotation " + (isOnItsSide ? 1 : 0));
        Thread.Sleep(3000);
    }

    /// <summary>Taps something of Android's own, such as the button of its file picker.</summary>
    public static void TapOn(string text)
    {
        Point at = default;
        Until(() => Find(text) is { } found && (at = found) != default, $"Something that says '{text}'");
        Tap(at);
    }

    private static Point? Find(string text)
    {
        Shell("uiautomator dump /sdcard/window.xml");
        string dump = Shell("cat /sdcard/window.xml");
        if (!dump.TrimStart().StartsWith('<'))
            return null;
        string? bounds = XDocument.Parse(dump).Descendants("node")
            .FirstOrDefault(node => string.Equals((string?)node.Attribute("text"), text, StringComparison.OrdinalIgnoreCase))?
            .Attribute("bounds")?.Value;
        if (bounds is null)
            return null;
        int[] sides = [.. bounds.Split(['[', ']', ','], StringSplitOptions.RemoveEmptyEntries).Select(side => int.Parse(side, CultureInfo.InvariantCulture))];
        return new Point((sides[0] + sides[2]) / 2, (sides[1] + sides[3]) / 2);
    }

    /// <summary>The screen as it is: four bytes for each point of it, of which the last says nothing.</summary>
    public static (Size Size, byte[] Points) Look()
    {
        const int header = 16;
        byte[] screen = Run(["exec-out", "screencap"]);
        var size = new Size(BinaryPrimitives.ReadInt32LittleEndian(screen), BinaryPrimitives.ReadInt32LittleEndian(screen.AsSpan(4)));
        return (size, screen[header..]);
    }

    /// <summary>How much of a part of the screen nobody has drawn on, which is black there and nowhere else.</summary>
    public static double BlackIn(Rectangle part)
    {
        (Size size, byte[] points) = Look();
        Assert.True(new Rectangle(Point.Empty, size).Contains(part), $"The screen has {size}, and {part} is not on it.");
        int black = 0;
        for (int y = part.Top; y < part.Bottom; y++)
        {
            for (int x = part.Left; x < part.Right; x++)
            {
                int at = ((y * size.Width) + x) * 4;
                if (points[at] == 0 && points[at + 1] == 0 && points[at + 2] == 0)
                    black++;
            }
        }

        return (double)black / (part.Width * part.Height);
    }

    /// <summary>Keeps a picture where BROILER_WRITER_PICTURES says, for a person to look at.</summary>
    public static void Picture(string name)
    {
        if (Environment.GetEnvironmentVariable("BROILER_WRITER_PICTURES") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Run(["exec-out", "screencap -p"]));
    }

    /// <summary>What the phone has to say when something went wrong.</summary>
    public static string Describe() => $"""
        {Shell("dumpsys window | grep -E 'mCurrentFocus|mFocusedApp' || true").Trim()}
        The keyboard is {(KeyboardIsShown ? "open" : "closed")}.
        {Shell("logcat -d -b crash -t 40 || true").Trim()}
        """;

    public static void Until(Func<bool> condition, string what, int seconds = 20)
    {
        for (var patience = Stopwatch.StartNew(); !condition(); Thread.Sleep(300))
            Assert.True(patience.Elapsed < TimeSpan.FromSeconds(seconds), what + " did not come.\n" + Describe());
    }

    public static string Shell(string command) => Adb("shell", command);

    private static string Adb(params string[] arguments) => System.Text.Encoding.UTF8.GetString(Run(arguments));

    private static byte[] Run(string[] arguments)
    {
        var start = new ProcessStartInfo("adb") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        using Process adb = Process.Start(start)!;
        using var output = new MemoryStream();
        Task<string> complaints = adb.StandardError.ReadToEndAsync();
        Task read = adb.StandardOutput.BaseStream.CopyToAsync(output);
        if (!adb.WaitForExit(TimeSpan.FromSeconds(60)))
        {
            adb.Kill();
            throw new InvalidOperationException($"adb {string.Join(' ', arguments)} did not come to an end.");
        }

        Task.WaitAll(complaints, read);
        return adb.ExitCode == 0 ? output.ToArray()
            : throw new InvalidOperationException($"adb {string.Join(' ', arguments)}: {complaints.Result.Trim()}");
    }
}
