using Broiler.Graphics;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Windowing;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.Input.Text;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.Label.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The application in a window of a given size, driven the way a head drives it: input goes in
/// through <see cref="WriterApp.Dispatch"/> and what the user sees comes out of a rendered frame.
/// </summary>
/// <remarks>
/// A command run through the dispatcher proves the command works. It says nothing about whether a
/// key or a click reaches it, which is how Ctrl+S came to be advertised in a tooltip and answered
/// by nothing. Checks that are about reaching a command go through here.
/// </remarks>
internal sealed class WriterSession : IDisposable
{
#pragma warning disable CS0618
    private readonly StandardLegacyGraphicsInputAdapter _windows = new("broiler-writer");
#pragma warning restore CS0618
    private readonly BImageRenderer _renderer = new();
    private BSize _size;
    private string? _clipboard;
    private long _sequence;

    /// <summary>The settings of somebody who works with the Formatting Codes open.</summary>
    private static string ShownCodes => (WriterWorkspace.Default with { ShowsFormattingCodes = true }).WriteTo(null);

    /// <param name="codes">
    /// Whether the Formatting Codes are open, as they were left the last time. They are unless a test
    /// says otherwise, because that leaves everything else the least room.
    /// </param>
    /// <param name="settings">What was left the last time, in place of <paramref name="codes"/>.</param>
    public WriterSession(
        double width = 1120,
        double height = 780,
        Action? requestClose = null,
        Action? requestOpenDocument = null,
        Action<string, bool, Action<bool>>? requestSaveDocument = null,
        bool compactMode = false,
        IUiPrintHost? printHost = null,
        bool dialogWindows = false,
        bool codes = true,
        IWriterSettings? settings = null,
        IWriterSearchScheduler? searchScheduler = null,
        IUiClock? clock = null,
        Action<bool>? setTicking = null)
    {
        _size = new BSize(width, height);
        Host = dialogWindows
            ? new DialogWindowHost(() => _size, () => _clipboard, text => _clipboard = text)
            : new WriterUiHost(() => _size, () => 1, () => { }, _ => { },
                () => _clipboard, text => _clipboard = text, getRenderer: () => _renderer);
        App = new WriterApp(Host, requestClose ?? (() => { }), requestOpenDocument, requestSaveDocument,
            compactMode, printHost: printHost, settings: settings ?? (codes ? new WriterFixtures.Settings(ShownCodes) : null),
            searchScheduler: searchScheduler, clock: clock, setTicking: setTicking);
        App.RenderFrame();
    }

    public WriterUiHost Host { get; }

    public WriterApp App { get; }

    /// <summary>What was copied last.</summary>
    public string? Clipboard => _clipboard;

    /// <summary>The dialog in front of the document, or null when nothing is.</summary>
    public UiElement? Modal => Front.ModalElement;

    /// <summary>
    /// The session that has the keyboard: a dialog's own when it has a window to itself, as on
    /// Windows, and the main window's otherwise.
    /// </summary>
    public UiSession Front =>
        (Host as DialogWindowHost)?.Windows.LastOrDefault()?.Session ?? App.Session;

    /// <summary>Everything drawn in the next frame, in paint order.</summary>
    public string[] DrawnText() => [.. App.RenderFrame().Commands
        .OfType<BRenderCommand.DrawText>()
        .Select(command => command.Text.Text)];

    /// <summary>
    /// The page the status line shows, by the name it has for a screen reader. What is drawn says
    /// less than that in a narrow window.
    /// </summary>
    public string PageShown()
    {
        App.RenderFrame();
        return Assert.Single(Visible(App.StatusBar.Children).OfType<StandardLabel>()
            .Select(label => label.GetSemanticNode().Name), name => name.StartsWith("Page ", StringComparison.Ordinal));
    }

    /// <summary>Resizes the window and draws it, as a head does on a native resize.</summary>
    public void Resize(double width, double height)
    {
        _size = new BSize(width, height);
        App.Invalidate();
        App.RenderFrame();
    }

    public void Command(string name) =>
        Assert.True(App.Menu.CommandDispatcher!.TryExecute(name), "The command " + name + " did not run.");

    /// <summary>Draws the window until the print dialog is open, if one was asked for. The printers come from another thread.</summary>
    public void WaitForPrinters() => WriterFixtures.WaitForPrinters(App);

    /// <summary>Presses and releases a key named as the Linux, Android and browser heads name it.</summary>
    public void Press(string name, KeyboardModifierState modifiers = KeyboardModifierState.None)
    {
        KeyDown(name, modifiers);
        KeyUp(name, modifiers);
    }

    public void KeyDown(string name, KeyboardModifierState modifiers = KeyboardModifierState.None) =>
        Dispatch(Key(name, modifiers, KeyboardKeyTransition.Down));

    public void KeyUp(string name, KeyboardModifierState modifiers = KeyboardModifierState.None) =>
        Dispatch(Key(name, modifiers, KeyboardKeyTransition.Up));

    /// <summary>
    /// Presses and releases a key through the adapter the Windows head uses, which numbers every
    /// key and names none of them.
    /// </summary>
    public void PressWindows(int virtualKey, bool control = false, bool shift = false, bool alt = false)
    {
        var key = new BKeyEventArgs(virtualKey, control, shift, alt);
        Dispatch(_windows.FromKey(key, KeyboardKeyTransition.Down));
        Dispatch(_windows.FromKey(key, KeyboardKeyTransition.Up));
    }

    /// <summary>Types text a character at a time, as a keyboard delivers it.</summary>
    public void Type(string text)
    {
        foreach (char character in text)
            Dispatch(UiInputEvent.FromTextInput(new TextInputEvent(Header(), character.ToString())));
    }

    public void Compose(string text, TextCompositionState state) =>
        Dispatch(UiInputEvent.FromTextComposition(new TextCompositionEvent(Header(), text, state)));

    public void Click(UiElement element)
    {
        App.RenderFrame();
        BRect bounds = element.Bounds;
        Assert.False(bounds.IsEmpty, "The control was not laid out, so it cannot be clicked.");
        Click(new BPoint(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2));
    }

    public void Click(BPoint point)
    {
        Dispatch(Button(point, MouseButtonTransition.Down));
        Dispatch(Button(point, MouseButtonTransition.Up));
    }

    /// <summary>Presses at the first point, moves through the others with a frame between, and lets go at the last.</summary>
    public void Drag(IReadOnlyList<BPoint> path)
    {
        Dispatch(Button(path[0], MouseButtonTransition.Down));
        foreach (BPoint point in path.Skip(1))
        {
            Dispatch(UiInputEvent.FromMouseMove(new MouseMoveEvent(Header(),
                InputPoint.ClientDeviceIndependentPixels(point.X, point.Y), MouseButtons.Left)));
            App.RenderFrame();
        }

        Dispatch(Button(path[^1], MouseButtonTransition.Up));
        App.RenderFrame();
    }

    /// <summary>Opens a menu with the mouse and clicks an entry in it, by way of those that lead to it.</summary>
    public void Choose(string menu, params string[] entries)
    {
        Click(Assert.Single(App.Menu.Titles, title => title.Text == menu));
        foreach (string entry in entries)
            Click(Assert.Single(App.Menu.Popups[^1].Entries, candidate => candidate.Text == entry));
    }

    /// <summary>Clicks the words as they are drawn, which is how a menu entry is reached with a mouse.</summary>
    public void ClickText(string drawn)
    {
        BRenderCommand.DrawText text = Assert.Single(
            WriterRenderCoordinates.ScreenText(App.RenderFrame()), command => command.Text.Text == drawn);
        Click(new BPoint(text.Origin.X + 2, text.Origin.Y + 5));
    }

    /// <summary>Presses the left button on a control and holds it, until <see cref="Release"/>.</summary>
    public void Hold(UiElement element) => Dispatch(Button(Middle(element), MouseButtonTransition.Down));

    public void Release(UiElement element) => Dispatch(Button(Middle(element), MouseButtonTransition.Up));

    private static BPoint Middle(UiElement element) =>
        new(element.Bounds.Left + (element.Bounds.Width / 2), element.Bounds.Top + (element.Bounds.Height / 2));

    /// <summary>Presses at a point, and goes on holding.</summary>
    public void Hold(BPoint point) => Dispatch(Button(point, MouseButtonTransition.Down));

    /// <summary>Moves the mouse to a point with no button held.</summary>
    public void PointAt(BPoint point) =>
        Dispatch(UiInputEvent.FromMouseMove(new MouseMoveEvent(Header(),
            InputPoint.ClientDeviceIndependentPixels(point.X, point.Y), MouseButtons.None)));

    /// <summary>Presses and lets go of the right button at a point.</summary>
    public void RightClick(BPoint point)
    {
        foreach (MouseButtonTransition transition in new[] { MouseButtonTransition.Down, MouseButtonTransition.Up })
        {
            Dispatch(UiInputEvent.FromMouseButton(new MouseButtonEvent(Header(), InputPoint.ClientDeviceIndependentPixels(point.X, point.Y),
                transition == MouseButtonTransition.Down ? MouseButtons.Right : MouseButtons.None, MouseButton.Right, transition)));
        }
    }

    /// <summary>A finger coming down, moving or going up at a point.</summary>
    public void Touch(BPoint point, TouchContactState state) =>
        Dispatch(UiInputEvent.FromTouchContact(new TouchContactEvent(Header(), ContactId: 1,
            InputPoint.ClientDeviceIndependentPixels(point.X, point.Y), state)));

    /// <summary>Turns the wheel over a point, scrolling up for a positive number of notches.</summary>
    public void Wheel(BPoint point, double notches, bool withControl = false) =>
        Dispatch(UiInputEvent.FromMouseWheel(new MouseWheelEvent(Header(),
            InputPoint.ClientDeviceIndependentPixels(point.X, point.Y), MouseButtons.None, MouseWheelAxis.Vertical, notches, Modifiers: withControl ? InputModifiers.Control : InputModifiers.None)));

    /// <summary>The visible control of one kind that reports <paramref name="name"/>, which is how a screen reader finds it.</summary>
    public T Find<T>(string name) where T : UiElement =>
        Assert.Single(Visible(Front.Roots).OfType<T>(), element => element.GetSemanticNode().Name == name);

    /// <summary>Every visible element of the window, parents first.</summary>
    public static IEnumerable<UiElement> Visible(IEnumerable<UiElement> elements) => elements
        .Where(element => element.Visibility == UiVisibility.Visible)
        .SelectMany(element => new[] { element }.Concat(Visible(element.Children)));

    /// <summary>The next frame as pixels, one for each unit of the window.</summary>
    public BBitmap Picture() => _renderer.RenderToImage(App.RenderFrame(), BSurfaceDescriptor.Default(_size),
        new BFrameContext(WriterPalette.Canvas, 0, new BRenderOptions(Antialias: true, VSync: true, SubpixelText: true)));

    /// <summary>Draws the window to a PNG, for a check a person makes with their eyes.</summary>
    public void SaveImage(string path)
    {
        using BBitmap bitmap = Picture();
        File.WriteAllBytes(path, bitmap.Encode());
    }

    public void Dispose()
    {
        App.Dispose();
        Host.Dispose();
        _renderer.Dispose();
    }

    /// <summary>Sends input to the window in front, which is where the platform sends it.</summary>
    private void Dispatch(UiInputEvent input)
    {
        if (ReferenceEquals(Front, App.Session))
            App.Dispatch(input);
        else
            WriterWindowInput.Dispatch(Front, input);
    }

    private InputEventHeader Header() =>
        new(InputDeviceId.FromOpaqueValue("writer-session"), new InputTimestamp(++_sequence, 1_000, "test"), _sequence);

    /// <summary>A key going down or up, for handing to something directly.</summary>
    public UiInputEvent Key(string name, KeyboardModifierState modifiers = KeyboardModifierState.None,
        KeyboardKeyTransition transition = KeyboardKeyTransition.Down) =>
        UiInputEvent.FromKeyboardKey(new KeyboardKeyEvent(Header(), KeyboardKey.FromName(name), transition, modifiers,
            NativeKeyCode: 0, ScanCode: 0, RepeatCount: 1, IsExtended: false, WasDown: false));

    private UiInputEvent Button(BPoint point, MouseButtonTransition transition) =>
        UiInputEvent.FromMouseButton(new MouseButtonEvent(Header(),
            InputPoint.ClientDeviceIndependentPixels(point.X, point.Y),
            transition == MouseButtonTransition.Down ? MouseButtons.Left : MouseButtons.None,
            MouseButton.Left, transition));

    /// <summary>
    /// The Windows head's arrangement without Windows: every dialog breaks out into a window, and
    /// with it a session, of its own, and the main window takes no input until it closes.
    /// </summary>
    private sealed class DialogWindowHost(Func<BSize> size, Func<string?> getClipboard, Action<string> setClipboard)
        : WriterUiHost(size, () => 1, () => { }, _ => { }, getClipboard, setClipboard), IUiWindowHost
    {
        public List<DialogWindow> Windows { get; } = [];

        public IUiHostWindow CreateHostWindow(UiHostWindowRequest request)
        {
            var window = new DialogWindow(request.Placement, closed => Windows.Remove(closed));
            Windows.Add(window);
            return window;
        }
    }

    private sealed class DialogWindow(BRect placement, Action<DialogWindow> closed) : IUiHostWindow
    {
        public UiSession? Session { get; private set; }

        public BSize ViewportSize => new(placement.Width, placement.Height);

        public double Scale => 1;

        public event EventHandler? CloseRequested { add { } remove { } }

        public void Bind(UiSession session) => Session = session;

        public BRenderList CreateRenderList(int capacity = 0) => new(capacity);

        public void Invalidate(UiInvalidation invalidation) { }

        public void Present(BRenderList renderList) { }

        public void SetTitle(string title) { }

        public void Activate() { }

        public void Dispose() => closed(this);
    }
}
