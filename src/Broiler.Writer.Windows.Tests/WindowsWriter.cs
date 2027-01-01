using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Windows.Automation;
using System.Windows.Automation.Text;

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

    private readonly Process _process;
    private readonly string _settings;
    private readonly byte[]? _ownSettings;
    private readonly ConcurrentQueue<string> _focused = new();
    private readonly AutomationFocusChangedEventHandler _focusChanged;

    private WindowsWriter()
    {
        // Somebody's own settings are put back when the check is over.
        _settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Broiler", "writer.settings.json");
        _ownSettings = File.Exists(_settings) ? File.ReadAllBytes(_settings) : null;
        ForgetSettings();

        Folder = Directory.CreateTempSubdirectory("writer-check-").FullName;
        _process = Process.Start(new ProcessStartInfo(Executable) { UseShellExecute = false, WorkingDirectory = Folder })
            ?? throw new InvalidOperationException("The Writer did not start.");
        Main = Until(() => WindowsInput.WindowsOf(_process.Id).FirstOrDefault(window => window.Title.Contains("Broiler Writer", StringComparison.Ordinal)).Handle,
            handle => handle != IntPtr.Zero, "The window of the Writer");
        Window = AutomationElement.FromHandle(Main);

        _focusChanged = (sender, _) => Note(sender as AutomationElement);
        Automation.AddAutomationFocusChangedEventHandler(_focusChanged);
        WindowsInput.Place(Main, 0, 0, 1000, 720);
        Front();
    }

    /// <summary>The Writer that was built with these checks, or another one, such as the published, that is named for them.</summary>
    public static string Executable =>
        Environment.GetEnvironmentVariable("BROILER_WRITER_EXE") is { Length: > 0 } other ? other
            : Path.GetFullPath(typeof(WindowsWriter).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(one => one.Key == "Writer").Value!);

    public IntPtr Main { get; }

    public AutomationElement Window { get; }

    /// <summary>A folder for what is saved. It goes when the check is over.</summary>
    public string Folder { get; }

    public string Title => WindowsInput.TitleOf(Main);

    public bool IsRunning => !_process.HasExited;

    public AutomationElement Document => Find(Window, "Document", ControlType.Edit, ControlType.Document);

    public static WindowsWriter Start() => new();

    // --- What is there ---------------------------------------------------------------

    /// <summary>The control of that name and of one of these kinds, which may take a moment to come.</summary>
    public AutomationElement Find(AutomationElement within, string name, params ControlType[] kinds) =>
        Until(() => within.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, name)).Cast<AutomationElement>()
            .FirstOrDefault(element => kinds.Contains(element.Current.ControlType)),
            element => element is not null, () => $"{string.Join(" or ", kinds.Select(Kind))} '{name}' in\n{Describe(within)}\n")!;

    /// <summary>The window of a dialog, by its title.</summary>
    public AutomationElement Dialog(string title) =>
        AutomationElement.FromHandle(Until(() => WindowsInput.WindowsOf(_process.Id).FirstOrDefault(window => window.Title == title).Handle,
            handle => handle != IntPtr.Zero, () => $"A window called '{title}' beside {string.Join(", ", Titles)}"));

    public IReadOnlyList<string> Titles => [.. WindowsInput.WindowsOf(_process.Id).Select(window => window.Title)];

    public void UntilGone(string title) => Until(() => !Titles.Contains(title), isGone => isGone, "That '" + title + "' goes");

    public void UntilEnded() => Until(() => _process.HasExited, hasEnded => hasEnded, "That the Writer ends");

    /// <summary>What has the keyboard, as a screen reader asks for it.</summary>
    public AutomationElement Focus(string name)
    {
        AutomationElement? last = null;
        return Until(() => last = AutomationElement.FocusedElement, element => Name(element) == name, () => $"The keyboard at '{name}' and not at '{Name(last)}'")!;
    }

    /// <summary>The names of what the keyboard went to since the last time this was asked, as they were announced.</summary>
    public string[] Visited()
    {
        var names = new List<string>();
        while (_focused.TryDequeue(out string? name))
        {
            if (names.LastOrDefault() != name)
                names.Add(name);
        }

        return [.. names];
    }

    public string Read(AutomationElement text) => Text(text).DocumentRange.GetText(-1).Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');

    public string Selected(AutomationElement text) => string.Concat(Text(text).GetSelection().Select(range => range.GetText(-1)));

    public static TextPattern Text(AutomationElement element) => (TextPattern)element.GetCurrentPattern(TextPattern.Pattern);

    public static void Invoke(AutomationElement button) => ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    public static ToggleState State(AutomationElement button) => ((TogglePattern)button.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState;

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

    /// <summary>Presses the middle of a control with the mouse.</summary>
    public void Click(AutomationElement element)
    {
        System.Windows.Rect place = element.Current.BoundingRectangle;
        Guard();
        WindowsInput.Click(place.Left + (place.Width / 2), place.Top + (place.Height / 2));
        Thread.Sleep(60);
    }

    public static T Until<T>(Func<T> read, Func<T, bool> isRight, string what) => Until(read, isRight, () => what);

    /// <summary>Waits until something is as it has to be, and says what was waited for if it never is.</summary>
    public static T Until<T>(Func<T> read, Func<T, bool> isRight, Func<string> what)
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
            }
            catch (Exception exception) when (exception is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
            {
                // It went while it was read, as a window does that closes.
                error = exception;
            }

            Thread.Sleep(50);
        }
        while (Stopwatch.GetElapsedTime(start) < Patience);

        throw new TimeoutException(what() + " was waited for in vain. The last that was seen: " + last + (error is null ? "" : "\n" + error));
    }

    /// <summary>Everything there is to see of the Writer from here, for a check that did not pass.</summary>
    public string DescribeAll()
    {
        var text = new StringBuilder();
        text.AppendLine($"{Executable} on {Environment.OSVersion}, {(IsRunning ? "running" : "ended with " + _process.ExitCode)}");
        text.AppendLine($"In front: '{WindowsInput.TitleOf(WindowsInput.Foreground().Window)}'. The keyboard: '{Name(AutomationElement.FocusedElement)}'. It was at: {string.Join(", ", Visited())}");
        foreach ((IntPtr handle, string title) in IsRunning ? WindowsInput.WindowsOf(_process.Id) : [])
            text.AppendLine("== " + title).AppendLine(Describe(AutomationElement.FromHandle(handle)));
        return text.ToString();
    }

    /// <summary>A part of the window as a client reads it, a line for each element.</summary>
    public static string Describe(AutomationElement root)
    {
        var text = new StringBuilder();
        Add(root, 0);
        return text.ToString();

        void Add(AutomationElement element, int depth)
        {
            try
            {
                AutomationElement.AutomationElementInformation now = element.Current;
                text.Append(' ', depth * 2).Append(Kind(now.ControlType)).Append(" '").Append(now.Name).Append('\'');
                if (now.HelpText.Length > 0)
                    text.Append(" (").Append(now.HelpText).Append(')');
                if (!now.IsEnabled)
                    text.Append(" disabled");
                if (now.HasKeyboardFocus)
                    text.Append(" HAS THE KEYBOARD");
                string patterns = string.Join(" ", element.GetSupportedPatterns().Select(pattern => pattern.ProgrammaticName.Replace("PatternIdentifiers.Pattern", "")));
                text.Append(patterns.Length == 0 ? "" : " [" + patterns + "]").AppendLine();
                for (AutomationElement? child = TreeWalker.ControlViewWalker.GetFirstChild(element); child is not null; child = TreeWalker.ControlViewWalker.GetNextSibling(child))
                    Add(child, depth + 1);
            }
            catch (ElementNotAvailableException)
            {
                text.Append(' ', depth * 2).AppendLine("(gone)");
            }
        }
    }

    public static string Kind(ControlType kind) => kind.ProgrammaticName.Replace("ControlType.", "");

    public void Dispose()
    {
        Automation.RemoveAutomationFocusChangedEventHandler(_focusChanged);
        if (!_process.HasExited)
        {
            _process.Kill();
            _process.WaitForExit();
        }

        _process.Dispose();
        if (_ownSettings is not null)
            File.WriteAllBytes(_settings, _ownSettings);
        else
            ForgetSettings();
        Directory.Delete(Folder, recursive: true);
    }

    private void ForgetSettings()
    {
        if (File.Exists(_settings))
            File.Delete(_settings);
    }

    private void Front() => Until(() =>
    {
        if (WindowsInput.Foreground().Process != _process.Id)
            WindowsInput.BringToFront(Main);
        return WindowsInput.Foreground();
    }, front => front.Process == _process.Id, "The Writer in front of everything else");

    /// <summary>Keeps the keys of a check out of the windows of other programs.</summary>
    private void Guard()
    {
        (IntPtr window, int process) = WindowsInput.Foreground();
        if (process != _process.Id)
            throw new InvalidOperationException($"'{WindowsInput.TitleOf(window)}' of another program is in front, so no key is pressed.");
    }

    private void Note(AutomationElement? element)
    {
        try
        {
            if (element is not null && element.Current.ProcessId == _process.Id)
                _focused.Enqueue(element.Current.Name);
        }
        catch (ElementNotAvailableException)
        {
        }
    }

    private static string? Name(AutomationElement? element)
    {
        try
        {
            return element?.Current.Name;
        }
        catch (ElementNotAvailableException)
        {
            return null;
        }
    }
}
