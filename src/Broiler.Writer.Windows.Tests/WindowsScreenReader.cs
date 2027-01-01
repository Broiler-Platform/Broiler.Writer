using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Windows.Win32.Foundation;
using Windows.Win32;

namespace Broiler.Writer.Windows.Tests;

/// <summary>NVDA beside the Writer, and what it says.</summary>
/// <remarks>
/// What a client can read and what somebody hears are two things: a screen reader decides which of it to say, and in
/// which order. NVDA writes each sentence into its log. It is a portable copy that BROILER_NVDA names, without a
/// voice, and leaves nothing behind.
/// </remarks>
internal sealed partial class WindowsScreenReader : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly string _folder = Directory.CreateTempSubdirectory("writer-nvda-").FullName;
    private long _heard;

    public WindowsScreenReader()
    {
        // Without a voice it is as quick as it can be, and needs no sound card.
        File.WriteAllText(Path.Combine(_folder, "nvda.ini"), """
            [general]
                language = en
                showWelcomeDialogAtStartup = False
                saveConfigurationOnExit = False
                askToExit = False
                playStartAndExitSounds = False
            [speech]
                synth = silence
            [update]
                autoCheck = False
                askedAllowUsageStats = True
                allowUsageStats = False
            """);

        // 12 is the level at which it notes what goes in and what comes out.
        _process = Process.Start(new ProcessStartInfo(Program!,
            ["--minimal", "--disable-addons", "--config-path=" + _folder, "--log-file=" + Log, "--log-level=12"]) { UseShellExecute = false })
            ?? throw new InvalidOperationException("NVDA did not start.");
        WindowsWriter.Until(() => Read().Contains("NVDA initialized", StringComparison.Ordinal), isReady => isReady, () => "NVDA, which has written\n" + Read(), Patience);
        Heard();
    }

    public static string? Program => Environment.GetEnvironmentVariable("BROILER_NVDA") is { Length: > 0 } program ? program : null;

    private string Log => Path.Combine(_folder, "nvda.log");

    /// <summary>What was said since this was asked last, once there is a pause.</summary>
    public string Heard()
    {
        string all = Read();
        for (int quiet = 0; quiet < 6; quiet++)
        {
            Thread.Sleep(100);
            string now = Read();
            if (now.Length != all.Length)
                quiet = 0;
            all = now;
        }

        string news = all[(int)Math.Min(_heard, all.Length)..];
        _heard = all.Length;
        return string.Join(" | ", Sentence().Matches(news).Select(match => Words(match.Groups[1].Value)).Where(words => words.Length > 0));
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }

        _process.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Something of it still has the log. The folder for what is temporary has room for one more.
        }
    }

    private string Read()
    {
        if (!File.Exists(Log))
            return string.Empty;
        using var file = new FileStream(Log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(file, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>The words of a list as Python writes it, without the commands to the voice between them.</summary>
    private static string Words(string list) => string.Join(" ", Word().Matches(Command().Replace(list, string.Empty))
        .Select(match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value).Where(word => word.Trim().Length > 0))
        .Replace("\\xa0", " ").Replace("\\n", " ").Replace("\\r", string.Empty).Replace("\\'", "'");

    [GeneratedRegex(@"^Speaking \[(.*)\]\s*$", RegexOptions.Multiline)]
    private static partial Regex Sentence();

    [GeneratedRegex(@"[A-Za-z]+Command ?\([^)]*\)|CancellableSpeech \([^)]*\)")]
    private static partial Regex Command();

    [GeneratedRegex(@"'((?:[^'\\]|\\.)*)'|""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Word();
}

/// <summary>Narrator beside the Writer, and what it says last.</summary>
/// <remarks>It keeps no record either, but newer versions of Windows copy its last sentence on Narrator+Ctrl+X.</remarks>
internal sealed class WindowsNarrator : IDisposable
{
    public WindowsNarrator()
    {
        // No tour, and no window of its own in front, for somebody who starts it for the first time.
        if (WindowsDesktop.IsNobodys)
        {
            foreach ((string key, string name) in new[] { ("QuickStart", "RunQuickStart"), ("NarratorHome", "AutoStart") })
                Registry.SetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Narrator\" + key, name, 0);
        }

        Process.Start(new ProcessStartInfo("narrator.exe") { UseShellExecute = true });

        // Some seconds later it shows what is new in it, and that takes the front.
        for (var patience = Stopwatch.StartNew(); patience.Elapsed < TimeSpan.FromSeconds(25); Thread.Sleep(500))
        {
            HWND front = WindowsInput.Foreground().Window;
            if (!IsNews(front))
                continue;
            WindowsInput.Press("Escape");
            Thread.Sleep(700);
            if (IsNews(WindowsInput.Foreground().Window))
                PInvoke.PostMessage(front, PInvoke.WM_CLOSE, default, default);
        }

        static bool IsNews(HWND window) => WindowsInput.TitleOf(window) is "Narrator updates" or "Speech recap";
    }

    /// <summary>
    /// Does something and returns what was said last, or nothing where Narrator does not copy. It has a voice and is
    /// behind with it after something long was typed, so this asks again until it has come to <paramref name="expected"/>.
    /// </summary>
    public string HeardAfter(Action action, string expected = "")
    {
        action();
        var patience = Stopwatch.StartNew();
        string heard = string.Empty;
        do
        {
            Thread.Sleep(2000);
            WindowsDesktop.Copied = string.Empty;
            WindowsInput.Press("Insert+Ctrl+X");
            Thread.Sleep(600);

            // That it has copied something is what it says last from then on, until there is something new.
            string last = WindowsDesktop.Copied.Trim().TrimEnd(',');
            if (!last.StartsWith("Copied last phrase", StringComparison.Ordinal))
                heard = last;
        }
        while ((heard.Length == 0 || !heard.Contains(expected)) && patience.Elapsed < TimeSpan.FromSeconds(30));
        return heard;
    }

    public void Dispose()
    {
        foreach (Process narrator in Process.GetProcessesByName("Narrator"))
        {
            narrator.Kill();
            narrator.Dispose();
        }
    }
}
