using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Broiler.Graphics;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Windowing;
using Broiler.Graphics.Windows;
using Broiler.Hosting.Windows;
using Broiler.Hosting.Windows.Accessibility;
using Broiler.Input.Keyboard;
using Broiler.Native.Windows;
using Broiler.UI;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>Win32/Direct2D host for the platform-neutral Writer application.</summary>
[SupportedOSPlatform("windows7.0")]
internal sealed class WriterWindow : Direct2DWindow
{
    /// <summary>How often to look at the clock while a tooltip is waiting. Roughly 30 Hz.</summary>
    private const double TooltipTickMilliseconds = 33;

    /// <summary>The fallback icon is drawn once at this size and let the shell scale it down.</summary>
    private const int AppIconPixels = 64;

    private readonly WriterWindowsUiHost _host;
    private readonly WriterApp _app;

    // Created in OnCreated: the Win32 clipboard is addressed by window handle,
    // and there is no handle until the window exists.
    private WindowsClipboard? _clipboard;
    private WriterWindowCloseGuard? _closeGuard;
    private WriterWindowIcon? _icon;
    private WindowsAutomationBridge? _automation;

#pragma warning disable CS0618
    private readonly StandardLegacyGraphicsInputAdapter _legacyInput = new("broiler-writer");
#pragma warning restore CS0618

    public WriterWindow(WriterDocumentFormats documentFormats)
        : base(new BWindowOptions
        {
            Title = "Broiler Writer",
            ClientWidth = 1120,
            ClientHeight = 780,
            ClearColor = WriterPalette.Canvas,
            RenderOptions = new BRenderOptions(Antialias: true, VSync: true, SubpixelText: true),
        })
    {
#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
        WriterPageLayout.VisualTextMeasurer = WindowsVisualTextGeometry.Measure;
#endif
        // The Windows host, not the plain one: it offers IUiWindowHost, so a dialog breaks out
        // into its own OS window instead of rendering inside this one.
        _host = new WriterWindowsUiHost(
            () => ClientSize,
            () => DpiScale,
            Invalidate,
            static _ => { },
            () => this,
            ReadClipboardText,
            WriteClipboardText,
            getRenderer: () => Renderer);
        // The document's name belongs in the caption, so the Writer is given a way to put it there.
        // SetTitle is safe from here: the app only ever renames from the UI thread.
        _app = new WriterApp(
            _host,
            CloseNativeWindow,
            documentFormats: documentFormats,
            setWindowTitle: SetTitle,
            setTicking: SetTicking,
            printHost: new WindowsPrintHost(),
            // A message and not a frame: a screen reader asks about a minimized window as well, and
            // Windows draws none of those.
            wakeUiThread: () => PostToUiThread(RunPosted));
    }

    protected override void OnCreated()
    {
        // Until this, UI Automation saw one unnamed pane where the Writer is. The child window the
        // frames are drawn in is the one to answer for them: it is what is under the pointer and
        // what has the keyboard.
        _automation = new WindowsAutomationBridge(RenderNativeHandle, _app.Session, _app.Session.Roots[0], () => DpiScale);
        _closeGuard = new WriterWindowCloseGuard(NativeHandle, _app.RequestClose);
        _clipboard = new WindowsClipboard(NativeHandle);

        // The app named the document before this window existed, and SetTitle is a no-op until it
        // does, so the caption is pushed once more now that there is something to push it to.
        SetTitle(_app.WindowTitle);

        // The taskbar, Alt+Tab, the caption and its system menu show the window's icon, not the
        // executable's, so the Broiler.ico the build embeds has to be handed to the window. The
        // mark drawn from the toolbar geometry stands in only when there is no such icon to load,
        // which is when dotnet.exe hosts the Writer instead of its own executable.
        _icon = WriterWindowIcon.TryAttach(NativeHandle);
        if (_icon is null)
            SetIcon(WriterApp.CreateAppIcon(AppIconPixels));
    }

    /// <summary>
    /// Null rather than empty when there is no clipboard to read: the host
    /// treats that as "this machine offers none", which is what the window
    /// reports before it exists and if the OS refuses the clipboard.
    /// </summary>
    private string? ReadClipboardText() =>
        _clipboard is not null && _clipboard.TryGetText(out string text) ? text : null;

    private void WriteClipboardText(string text) => _clipboard?.SetText(text);

    protected override BRenderList? BuildRenderList(BSize clientSize) => _app.RenderFrame();

    protected override void OnResized(BSize clientSize, double dpiScale) => _app.Invalidate();

    /// <summary>
    /// Runs a timer only while something is waiting on the clock - today, a tooltip counting out
    /// its delay. A word processor draws when the document changes and not otherwise, so without a
    /// tick the delay would never elapse; with a permanent one the window would redraw sixty times
    /// a second to watch a pointer that is not moving.
    /// </summary>
    private void SetTicking(bool ticking)
    {
        if (ticking)
            StartAnimationTimer(TooltipTickMilliseconds);
        else
            StopAnimationTimer();
    }

    protected override void OnAnimationTick() => _app.AnimationTick();

    protected override void OnPointerDown(BPointerEventArgs e) =>
        Dispatch(_legacyInput.FromPointerButton(e));

    protected override void OnPointerMove(BPointerEventArgs e) =>
        Dispatch(_legacyInput.FromPointerMove(e));

    protected override void OnPointerUp(BPointerEventArgs e) =>
        Dispatch(_legacyInput.FromPointerButton(e));

    protected override void OnMouseWheel(BMouseWheelEventArgs e) =>
        Dispatch(_legacyInput.FromMouseWheel(e));

    protected override void OnKeyDown(BKeyEventArgs e) =>
        Dispatch(_legacyInput.FromKey(e, KeyboardKeyTransition.Down));

    protected override void OnKeyUp(BKeyEventArgs e) =>
        Dispatch(_legacyInput.FromKey(e, KeyboardKeyTransition.Up));

    protected override void OnTextInput(BTextInputEventArgs e) =>
        Dispatch(_legacyInput.FromText(e));

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Before the session it reads from.
            _automation?.Dispose();
            _closeGuard?.Dispose();
            _icon?.Dispose();
            // The app first: disposing its session closes any dialog that is still open, which
            // tears down the host window it broke out into. The host then only has to sweep up
            // whatever survived that.
            _app.Dispose();
            _host.Dispose();
        }

        base.Dispose(disposing);
    }

    private void RunPosted()
    {
        if (!IsDisposed)
            _app.RunPosted();
    }

    private void CloseNativeWindow()
    {
        if (!PostToUiThread(CloseNativeWindowNow))
            CloseNativeWindowNow();
    }

    private void CloseNativeWindowNow()
    {
        if (NativeHandle != IntPtr.Zero)
            _ = WindowNative.DestroyWindow(NativeHandle);
    }

    private void Dispatch(UiInputEvent input) => _app.Dispatch(input);

    protected override void OnNativeWindowMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        base.OnNativeWindowMessage(hwnd, message, wParam, lParam);
        if (hwnd == NativeHandle)
        {
            WindowsWindowSizing.OnMessage(hwnd, message, lParam, DpiScale);
            // Transfer Win32 focus from the top-level frame to the render child window
            // on activation and focus so keystrokes are never dropped.
            if ((message == 0x0006 && wParam.ToInt64() != 0) || message == 0x0007)
            {
                if (RenderNativeHandle != IntPtr.Zero)
                    _ = WindowNative.SetFocus(RenderNativeHandle);
            }
        }
    }
}
