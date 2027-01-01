using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.Accessibility;

namespace Broiler.Writer.Windows.Tests;

/// <summary>
/// The Writer as Windows runs it: a process of its own, which these checks reach only as a person and a screen
/// reader do, with keys, the mouse and UI Automation.
/// </summary>
/// <remarks>
/// The checks inside the process cannot tell whether Windows passes any of it on. That is how every control came
/// to be described and the whole window still was one pane without a name.
/// </remarks>
internal sealed class WindowsWriter : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    private readonly string _settings;
    private readonly byte[]? _ownSettings;
    private readonly Listener _listener = new();
    private Process _process;

    public WindowsWriter()
    {
        // Somebody's own settings are put back when the check is over.
        _settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Broiler", "writer.settings.json");
        _ownSettings = File.Exists(_settings) ? File.ReadAllBytes(_settings) : null;
        ForgetSettings();

        Folder = Directory.CreateTempSubdirectory("writer-check-").FullName;
        WindowsControl.Automation.AddFocusChangedEventHandler(null!, _listener);
        Start();
    }

    /// <summary>The Writer that was built with these checks, or another one, such as the published, that is named for them.</summary>
    public static string Executable =>
        Environment.GetEnvironmentVariable("BROILER_WRITER_EXE") is { Length: > 0 } other ? other
            : Path.GetFullPath(typeof(WindowsWriter).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(one => one.Key == "Writer").Value!);

    public HWND Main { get; private set; }

    public WindowsControl Window { get; private set; } = null!;

    /// <summary>A folder for what is saved. It goes when the check is over.</summary>
    public string Folder { get; }

    public string Title => WindowsInput.TitleOf(Main);

    public WindowsControl Document => Find("Edit", "Document");

    public IReadOnlyList<string> Titles => [.. WindowsInput.WindowsOf(_process.Id).Select(window => window.Title)];

    /// <summary>Starts the Writer, which finds the settings that one before it has left.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_process))]
    public void Start(params string[] arguments)
    {
        _process = Process.Start(new ProcessStartInfo(Executable, arguments) { UseShellExecute = false, WorkingDirectory = Folder })
            ?? throw new InvalidOperationException("The Writer did not start.");
        _listener.Process = _process.Id;
        Main = Until(() => WindowsInput.WindowsOf(_process.Id).FirstOrDefault(window => window.Title.Contains("Broiler Writer", StringComparison.Ordinal)).Handle,
            handle => !handle.IsNull, "The window of the Writer");
        Window = WindowsControl.Of(Main);
        WindowsControl.Automation.AddNotificationEventHandler(WindowsControl.Automation.ElementFromHandle(Main), TreeScope.TreeScope_Subtree, null!, _listener);

        // Whatever else has just been started, such as Narrator, may have the front for a while.
        Until(() =>
        {
            if (WindowsInput.Foreground().Process != _process.Id)
                WindowsInput.BringToFront(Main);
            return WindowsInput.Foreground();
        }, front => front.Process == _process.Id, () => "The Writer in front of everything else", TimeSpan.FromSeconds(40));
    }

    /// <summary>Ends the Writer without asking it, and starts it again.</summary>
    public void Restart()
    {
        End();
        Start();
    }

    // --- What is there ---------------------------------------------------------------

    /// <summary>The control of a kind and a name, which may take a moment to come.</summary>
    public WindowsControl Find(string kind, string name) => Find(Window, kind, name);

    public static WindowsControl Find(WindowsControl within, string kind, string name) =>
        Until(() => within.Named(name).FirstOrDefault(control => control.Kind == kind), control => control is not null,
            () => $"{kind} '{name}' in\n{within.Describe()}\n")!;

    /// <summary>The window of a dialog, by its title.</summary>
    public WindowsControl Dialog(string title, TimeSpan? patience = null) =>
        WindowsControl.Of(Until(() => WindowsInput.WindowsOf(_process.Id).FirstOrDefault(window => window.Title == title).Handle,
            handle => !handle.IsNull, () => $"A window called '{title}' beside {string.Join(", ", Titles)}", patience));

    public void UntilGone(string title) => Until(() => !Titles.Contains(title), isGone => isGone, "That '" + title + "' goes");

    public void UntilEnded() => Until(() => _process.HasExited, hasEnded => hasEnded, "That the Writer ends");

    public void UntilTitle(Func<string, bool> isRight, string what) => Until(() => Title, isRight, what);

    /// <summary>What has the keyboard, once it is what it has to be.</summary>
    public WindowsControl Focus(string name)
    {
        string last = string.Empty;
        return Until(() => WindowsControl.Focused, control => (last = control.Name) == name, () => $"The keyboard at '{name}' and not at '{last}'");
    }

    /// <summary>What the keyboard went to since this was asked last, as Windows told everybody who listens.</summary>
    public string[] Visited() => Take(_listener.Visited);

    /// <summary>What was announced since this was asked last.</summary>
    public string[] Said() => Take(_listener.Said);

    public void UntilSaid(string text)
    {
        var all = new List<string>();
        Until(() =>
        {
            all.AddRange(Said());
            return string.Join(" | ", all);
        }, said => said.Contains(text, StringComparison.Ordinal), $"Hearing '{text}'");
    }

    /// <summary>
    /// Keeps a picture of the window for somebody to look at, where BROILER_WRITER_PICTURES names a folder for
    /// them. It is taken from the screen, and so it shows what there is to see.
    /// </summary>
    public void Picture(string name)
    {
        if (Environment.GetEnvironmentVariable("BROILER_WRITER_PICTURES") is not { Length: > 0 } folder)
            return;

        // What was done last is drawn by then, and the caret as well.
        Thread.Sleep(300);
        Rectangle place = WindowsInput.PlaceOf(WindowsInput.Foreground().Window);
        foreach ((HWND window, _) in WindowsInput.WindowsOf(_process.Id))
            place = Rectangle.Union(place, WindowsInput.PlaceOf(window));
        place.Intersect(WindowsDesktop.Screen);
        using var picture = new Bitmap(place.Width, place.Height);
        using (Graphics graphics = Graphics.FromImage(picture))
            graphics.CopyFromScreen(place.Location, Point.Empty, place.Size);
        Directory.CreateDirectory(folder);
        picture.Save(Path.Combine(folder, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
    }

    // --- What is done ----------------------------------------------------------------

    public void Press(params string[] keys)
    {
        foreach (string key in keys)
        {
            Guard();
            WindowsInput.Press(key);
            Thread.Sleep(60);
        }
    }

    public void Type(string text)
    {
        Guard();
        WindowsInput.Type(text);
        Thread.Sleep(60);
    }

    /// <summary>Chooses an entry of a menu with the keys alone.</summary>
    public void Choose(string menu, params string[] entries)
    {
        Reach(menu, entries);
        Press("Enter");
    }

    /// <summary>
    /// Goes to an entry of a menu, or of one that opens from it, by what is said on the way and nothing else. An
    /// entry is known by how it begins.
    /// </summary>
    public WindowsControl Reach(string menu, params string[] entries)
    {
        // The codes come before the menu where they are open.
        Until(() =>
        {
            if (WindowsControl.Focused.Name != "Menu bar")
                Press("F6");
            return WindowsControl.Focused.Name;
        }, name => name == "Menu bar", "The menu bar after F6");
        int place = Find("Menu", "Menu bar").Children.Select(title => title.Name).ToList().IndexOf(menu);
        Step("Down");
        for (int index = 0; index < place; index++)
            Step("Right");
        foreach (string entry in entries)
        {
            if (entry != entries[0])
                Step("Right");
            var passed = new List<string> { WindowsControl.Focused.Name };
            while (!passed[^1].StartsWith(entry, StringComparison.Ordinal))
            {
                passed.Add(Step("Down"));
                if (passed.Count > 40)
                    throw new InvalidOperationException($"There is no '{entry}' among {string.Join("; ", passed.Distinct())}.");
            }
        }

        return WindowsControl.Focused;
    }

    /// <summary>Presses a key and waits until the keyboard is somewhere else.</summary>
    public string Step(string key)
    {
        string before = WindowsControl.Focused.Name;
        Press(key);
        return Until(() => WindowsControl.Focused.Name, name => name != before, $"That {key} leads away from '{before}'");
    }

    /// <summary>Presses the middle of a control with the mouse.</summary>
    public void Click(WindowsControl control)
    {
        Rectangle place = control.Place;
        Guard();
        WindowsInput.Click(place.Left + (place.Width / 2), place.Top + (place.Height / 2));
        Thread.Sleep(60);
    }

    /// <summary>Draws something from one place to another with the mouse.</summary>
    public void Drag(Point from, Point to)
    {
        Guard();
        WindowsInput.Drag(from, to);
        Thread.Sleep(60);
    }

    public static T Until<T>(Func<T> read, Func<T, bool> isRight, string what) => Until(read, isRight, () => what);

    /// <summary>Waits until something is as it has to be, and says what was waited for if it never is.</summary>
    public static T Until<T>(Func<T> read, Func<T, bool> isRight, Func<string> what, TimeSpan? patience = null)
    {
        long start = Stopwatch.GetTimestamp();
        Exception? error = null;
        T last = default!;
        do
        {
            try
            {
                if (isRight(last = read()))
                    return last;
                error = null;
            }
            catch (COMException exception)
            {
                // It went while it was read, as a window does that closes.
                error = exception;
            }

            Thread.Sleep(50);
        }
        while (Stopwatch.GetElapsedTime(start) < (patience ?? Patience));

        throw new TimeoutException(what() + " was waited for in vain. The last that was seen: " + last + (error is null ? "" : "\n" + error));
    }

    /// <summary>Everything there is to see of the Writer from here, for a check that did not pass.</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        text.AppendLine($"{Executable} on {Environment.OSVersion}, {(_process.HasExited ? "ended with " + _process.ExitCode : "running")}");
        text.AppendLine(WindowsInput.Stack());
        text.AppendLine($"The keyboard was at: {string.Join(", ", Visited())}. Said: {string.Join(" | ", Said())}");
        foreach ((HWND handle, string title) in _process.HasExited ? [] : WindowsInput.WindowsOf(_process.Id))
            text.AppendLine($"== {title} at {WindowsInput.PlaceOf(handle)}").AppendLine(WindowsControl.Of(handle).Describe());
        return text.ToString();
    }

    public void Dispose()
    {
        WindowsControl.Automation.RemoveAllEventHandlers();
        End();
        if (_ownSettings is not null)
            File.WriteAllBytes(_settings, _ownSettings);
        else
            ForgetSettings();
        Directory.Delete(Folder, recursive: true);
    }

    private void End()
    {
        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
    }

    private void ForgetSettings()
    {
        if (File.Exists(_settings))
            File.Delete(_settings);
    }

    /// <summary>Keeps the keys of a check out of the windows of other programs.</summary>
    private void Guard()
    {
        (HWND window, int process) = WindowsInput.Foreground();
        if (process != _process.Id)
            throw new InvalidOperationException($"'{WindowsInput.TitleOf(window)}' of another program is in front, so no key is pressed.");
    }

    private static string[] Take(ConcurrentQueue<string> queue)
    {
        var all = new List<string>();
        while (queue.TryDequeue(out string? one))
        {
            if (all.LastOrDefault() != one)
                all.Add(one);
        }

        return [.. all];
    }

    /// <summary>Hears what Windows tells a screen reader without being asked.</summary>
    private sealed class Listener : IUIAutomationFocusChangedEventHandler, IUIAutomationNotificationEventHandler
    {
        public int Process { get; set; }

        public ConcurrentQueue<string> Visited { get; } = new();

        public ConcurrentQueue<string> Said { get; } = new();

        public void HandleFocusChangedEvent(IUIAutomationElement sender)
        {
            try
            {
                var control = new WindowsControl(sender);
                if (control.Process == Process)
                    Visited.Enqueue(control.Name);
            }
            catch (COMException)
            {
                // It is gone again.
            }
        }

        public void HandleNotificationEvent(IUIAutomationElement sender, NotificationKind notificationKind, NotificationProcessing notificationProcessing, BSTR displayString, BSTR activityId) =>
            Said.Enqueue(displayString.ToString() ?? string.Empty);
    }
}
