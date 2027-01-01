using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using System.Text;
using Broiler.Documents.Resources;
using Broiler.Documents;
using Broiler.Documents.Doc;
using Broiler.Documents.Docx;
using Broiler.Documents.LegacyOffice;
using Broiler.Documents.FormatCodes;
using Broiler.Documents.Html;
using Broiler.Documents.Markdown;
using Broiler.Documents.Odt;
using Broiler.Documents.Model;
using Broiler.Documents.Rtf;
using Broiler.Graphics;
using Broiler.Graphics.WebAssembly;
using Broiler.Hosting.WebAssembly;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.Input.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.Menu.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Standard;
using Broiler.UI.Splitter;
using Broiler.UI.Splitter.Standard;
using Broiler.UI.ToggleButton.Standard;
using Broiler.UI.Toolbar;
using Broiler.UI.Toolbar.Standard;
using Broiler.UI.Tooltip.Standard;
using Broiler.UI.Window.Standard;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Color;
using Broiler.Graphics.Text;

namespace Broiler.Writer.WebAssembly;

/// <summary>
/// The browser counterpart of the desktop <c>Broiler.Writer.WriterApp</c>: the same Broiler.UI
/// window, menu, toolbar, and <see cref="StandardRichEdit"/> document surface, hosted on the real
/// <see cref="UiSession"/> and presented through the direct-Canvas 2D backend. Input is routed
/// through the <c>Broiler.Input</c> contracts. Because the browser sandbox has no ambient file
/// system, Open uses the browser file picker and Save/Save As download the encoded document; both
/// go through the identical <c>Broiler.Documents</c> RTF/DOCX/HTML/Markdown codecs.
/// </summary>
internal sealed partial class BrowserWriterDemo : IDisposable
{
    private WriterDocumentChanges? _documentChanges;
    private static readonly InputDeviceId PointerDevice = InputDeviceId.FromOpaqueValue("browser-primary-pointer");
    private static readonly InputDeviceId KeyboardDevice = InputDeviceId.FromOpaqueValue("browser-keyboard");
    private static readonly InputDeviceId TextDevice = InputDeviceId.FromOpaqueValue("browser-text");

    private const string DefaultDocumentExtension = ".rtf";
    private const string OpenAcceptExtensions = ".rtf,.doc,.docx,.odt,.html,.htm,.md,.markdown,.pdf";
    private static readonly BSize FontDialogPreferredSize = new(560, 384);
    private static readonly DocumentReadOptions BrowserReadOptions = new(
        limits: new DocumentLimits(maxDocumentBytes: MaximumFileBytes, maxRunLength: MaximumTextCharacters,
            maxParagraphCount: 10000, maxBinBytes: MaximumFileBytes),
        resourcePolicy: DocumentResourcePolicy.AllowOwnDocuments);

    private readonly BrowserCanvasUiHost _host;
    private readonly BrowserClipboard _clipboard;
    private readonly BrowserUiDispatcher _dispatcher;
    private readonly UiSession _session;
    private readonly StandardWindow _rootWindow;
    private readonly StandardRichEdit _editor;
    private readonly WriterPageLayout.PageLayoutContent _pageEditor;
    private readonly StandardFormatCodeView _formatCodesView;
    private readonly StandardSplitter _formatCodesSplitter;
    private readonly WriterFormatCodesController _formatCodesController;
    private readonly WriterContent _content;
    private readonly StandardMenu _menu;
    private readonly StandardToolbar _toolbar;
    private readonly StandardLabel _paneHeader;
    private readonly StandardLabel _status;
    private readonly StandardLabel _statusState;
    private string _documentName = UntitledDocumentName;
    private readonly BrowserDocumentState _documentState = new();
    private bool _isModified => _documentState.IsModified;
    private Action<bool>? _saveCompletion;
    private string? _exportName;
    private string _operationNotes = string.Empty;
    private bool _exportCanMarkClean;
    private bool _choosingExportName;
    private Action<bool>? _nameCompletion;
    private DocumentConversionContext _resources = DocumentConversionContext.Empty;
    internal const int MaximumFileBytes = 8 * 1024 * 1024;
    internal const int MaximumTextCharacters = 250000;
    private int _replacingDocument;
    private string? _problem;
    private readonly StandardTooltip _tooltip;
    private readonly StandardTooltipController _tooltips;
    private readonly WriterPictureEncoding _pictureEncoding = new();
    private readonly DocumentCodecCatalog _documentCatalog = new(new DocumentCodec[]
    {
        new RtfDocumentCodec(),
        new DocxDocumentCodec(),
        new DocDocumentCodec(),
        new OdtDocumentCodec(),
        new HtmlDocumentCodec(),
        new MarkdownDocumentCodec(),
        BrowserPdfDocuments.CreateCodec(),
    });
    private readonly List<(UiMenuItem Item, RichEditCommand Command)> _richEditMenuItems = [];
    private readonly List<(StandardButton Button, RichEditCommand Command)> _toolbarActionButtons = [];
    private readonly List<(StandardToggleButton Button, RichEditCommand Command)> _toolbarToggleButtons = [];
    private readonly List<(UiMenuItem Item, double Zoom)> _zoomMenuItems = [];
    private StandardComboBox? _zoomCombo;
    private double _zoom = WriterZoom.Default;
    private UiMenuItem? _fontMenuItem;
    private UiMenuItem? _formatCodesMenuItem;
    private StandardButton? _fontToolbarButton;
    private string _currentDocumentName = "Untitled document";
    private bool _hasSavedName;
    private string _lastAction = "Ready";
    private long _sequence;
    private MouseButtons _buttons;
    private bool _disposed;

    internal BrowserWriterDemo(
        BrowserCanvasRenderer renderer,
        bool reducedMotion,
        bool darkScheme,
        double width,
        double height,
        double dpr)
    {
        // The Writer chrome is a fixed light palette (matching the desktop app), so build the Standard
        // controls against the light theme regardless of the page's preference.
        _ = darkScheme;
        StandardControlPaint.ApplyTheme(StandardThemeTokens.Light);

        _host = new BrowserCanvasUiHost(renderer, reducedMotion, darkScheme: false)
        {
            ClearColor = WriterPalette.Canvas,
        };
        _dispatcher = new BrowserUiDispatcher(BrowserInterop.ScheduleFrame);
        // Trusted copy/cut/paste events stay synchronous; menu commands use the Async Clipboard API,
        // and a menu paste re-runs once the browser delivers the text.
        _clipboard = new BrowserClipboard(
            write: text => new ValueTask<bool>(BrowserInterop.ClipboardWriteText(text)),
            read: () => new ValueTask<string?>(BrowserInterop.ClipboardReadText()),
            replayPaste: () =>
            {
                if (_disposed) return;
                RunClipboardOperation("paste");
                BrowserInterop.ScheduleFrame();
            },
            reportFailure: message => ReportOperation("Failed", message));
        _host.Clipboard = _clipboard;
        _session = new StandardUiSessionBuilder()
            .WithDispatcher(_dispatcher)
            .WithClock(new BrowserUiClock())
            .Build(_host);
        _host.Resize(width, height, dpr);

        _editor = new StandardRichEdit
        {
#if BROILER_SHARED_PARAGRAPH_COMPOSITION
            UseSharedParagraphComposition = true,
#endif
            PreferredSize = new BSize(760, 520),
            PlaceholderText = "Start writing in Broiler Writer...",
            Font = new BFontStyle("Segoe UI", 17),
            Background = WriterPalette.Page,
            BorderColor = WriterPalette.EditorBorder,
            FocusRing = WriterPalette.Accent,
            HorizontalScrollPolicy = RichEditScrollPolicy.Auto,
            PaddingX = 18,
            PaddingY = 16,
        };
        _pageEditor = WriterPageLayout.CreateEditor(_editor);
        _pageEditor.PictureSelectionChanged += (_, _) => RefreshUi();
        _formatCodesView = new StandardFormatCodeView
        {
            PreferredSize = new BSize(760, 160),
            // The view lays out on a fixed-width grid, so it needs a genuinely monospace face. Use the
            // CSS generic "monospace" (the browser's default fixed-width font) rather than a named face
            // like "Cascadia Mono" that may be absent and fall back to a proportional font — which would
            // spread glyphs off the grid and open growing gaps between the codes.
            Font = new BFontStyle("monospace", 14),
            Background = WriterPalette.FormatCodesSurface,
            Foreground = WriterPalette.Title,
            InlineCodeForeground = WriterPalette.FormatCodesInline,
            ParagraphCodeForeground = WriterPalette.FormatCodesParagraph,
            StructureCodeForeground = WriterPalette.FormatCodesStructure,
            EscapeForeground = WriterPalette.FormatCodesEscape,
            PendingForeground = WriterPalette.FormatCodesPending,
            BorderColor = WriterPalette.EditorBorder,
            FocusRing = WriterPalette.Accent,
        };
        _formatCodesSplitter = new StandardSplitter
        {
            Orientation = UiSplitterOrientation.Horizontal,
            Minimum = 0.35,
            Maximum = 0.82,
            Value = 0.68,
            PreferredSize = new BSize(760, WriterFormatCodesLayout.SplitterThickness),
            Background = WriterPalette.FormatCodesSplitter,
            GripColor = WriterPalette.Muted,
            FocusRing = WriterPalette.Accent,
        };

        _menu = CreateMenu();
        _toolbar = CreateToolbar();
        // The document's name is the page title now, where a browser expects to find it, so the
        // heading that used to repeat it inside the window is gone and the workspace starts
        // directly under the toolbar.
        _paneHeader = new StandardLabel
        {
            Text = "Formatting Codes",
            Font = new BFontStyle("Segoe UI", 12, BFontWeight.SemiBold),
            Foreground = WriterPalette.Muted,
        };
        _status = new StandardLabel
        {
            Text = string.Empty,
            Font = new BFontStyle("Segoe UI", 13),
            Foreground = WriterPalette.Muted,
            Trimming = UiTextTrimming.CharacterEllipsis,
        };
        _statusState = new StandardLabel
        {
            Text = string.Empty,
            Font = new BFontStyle("Segoe UI", 13),
            Foreground = WriterPalette.Muted,
            Trimming = UiTextTrimming.CharacterEllipsis,
        };

        _rootWindow = new StandardWindow
        {
            Title = "Broiler Writer",
            Background = WriterPalette.Canvas,
            BorderColor = WriterPalette.WindowBorder,
            ActiveBorderColor = WriterPalette.Accent,
            BorderThickness = 1,
        };
        // Icon buttons say nothing about themselves, so resting on one has to name the command.
        _tooltip = new StandardTooltip
        {
            Font = new BFontStyle("Segoe UI", 12),
            Background = WriterPalette.MenuPopup,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.EditorBorder,
        };
        _tooltips = new StandardTooltipController(_tooltip);
        _content = new WriterContent(
            _menu,
            _toolbar,
            _pageEditor,
            _formatCodesSplitter,
            _paneHeader,
            _formatCodesView,
            _status,
            _statusState);
        _rootWindow.AddChild(_content);
        _rootWindow.OpenOwnedWindow(_tooltip, new BRect(0, 0, 1, 1));
        _tooltip.Deactivate();

        SeedDocument();
        UpdateWindowTitle();
        _formatCodesController = new WriterFormatCodesController(
            _editor, _formatCodesView, _session.Dispatcher);
        _session.AddRoot(_rootWindow);
        FocusEditor();

        _editor.SelectionChanged += (_, _) => RefreshUi();
        _editor.DocumentChanged += (_, _) =>
        {
            MarkModified();
            RefreshUi();
        };
        _editor.CommandExecuted += (_, e) =>
        {
            if (e.Command != RichEditCommand.InsertText)
                _lastAction = FriendlyCommandName(e.Command);
            RefreshUi();
        };
        _menu.ItemInvoked += (_, e) =>
        {
            WriterAdvancedCharacterFormatting.SyncInvokedItem(e.Item, _editor);
            if (!string.IsNullOrWhiteSpace(e.Item.CommandName))
                RefreshUi();
        };
        _formatCodesController.StatusChanged += (_, _) => RefreshUi();
        _formatCodesView.ExitRequested += (_, _) => FocusEditor();
        _formatCodesView.SearchRequested += (_, _) =>
        {
            _lastAction = "Formatting Codes search (Ctrl+F)";
            RefreshUi();
        };
        _formatCodesSplitter.ValueChanged += (_, _) =>
        {
            _content.Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
            _lastAction = "Formatting Codes pane resized";
            RefreshUi();
        };

        RefreshUi();
    }

    internal double ViewportWidth => _host.ViewportSize.Width;

    internal double ViewportHeight => _host.ViewportSize.Height;

    internal void Resize(double width, double height, double dpr) =>
        _dispatcher.Post(() =>
        {
            if (_host.Resize(width, height, dpr))
                _rootWindow.Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        });

    internal void RenderScheduledFrame()
    {
        if (_disposed)
            return;

        long frameStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _dispatcher.Drain();
        _host.BeginFrame();
        // A tooltip counting out its delay needs frames to notice the clock, and an animation
        // frame is what a browser has instead of a timer. Only while one is waiting.
        if (_tooltips.Tick() || _tooltips.IsWaiting)
            BrowserInterop.ScheduleFrame();

        _session.RenderFrame();
        PublishFrameState();
        double elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(frameStarted).TotalMilliseconds;
        if (elapsed > 1000) Console.WriteLine("Writer frame exceeded 1s: " + elapsed.ToString("F0", CultureInfo.InvariantCulture) + "ms");
    }

    internal void PointerMove(double x, double y, int buttons, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            _buttons = (MouseButtons)buttons;
            _session.DispatchInput(UiInputEvent.FromMouseMove(new MouseMoveEvent(
                Header(PointerDevice, timestampMilliseconds),
                InputPoint.ClientDeviceIndependentPixels(x, y),
                _buttons)));
            if (_tooltips.PointerMoved(new BPoint(x, y)))
                BrowserInterop.ScheduleFrame();
            UpdateCursor(x, y);
        });

    internal void PointerButton(double x, double y, int buttons, int domButton, bool down, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            _buttons = (MouseButtons)buttons;
            _session.DispatchInput(UiInputEvent.FromMouseButton(new MouseButtonEvent(
                Header(PointerDevice, timestampMilliseconds),
                InputPoint.ClientDeviceIndependentPixels(x, y),
                _buttons,
                MapButton(domButton),
                down ? MouseButtonTransition.Down : MouseButtonTransition.Up)));
            UpdateCursor(x, y);
        });

    internal void PointerWheel(double x, double y, int buttons, bool horizontal, double deltaNotches, bool controlHeld, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            _buttons = (MouseButtons)buttons;

            // Ctrl and the wheel zooms rather than scrolls, and is answered
            // before the session sees it. The page listener already refuses the
            // browser's own zoom for this canvas, so the gesture is ours to take.
            WriterZoomStep wheelStep = horizontal
                ? WriterZoomStep.None
                : WriterZoom.StepForWheel(controlHeld, deltaNotches);
            if (wheelStep != WriterZoomStep.None)
            {
                StepZoom(wheelStep);
                return;
            }

            var input = UiInputEvent.FromMouseWheel(new MouseWheelEvent(
                Header(PointerDevice, timestampMilliseconds),
                InputPoint.ClientDeviceIndependentPixels(x, y),
                _buttons,
                horizontal ? MouseWheelAxis.Horizontal : MouseWheelAxis.Vertical,
                deltaNotches));
            _session.DispatchInput(input);
        });

    internal void KeyboardKey(string keyName, bool down, int modifiers, int nativeKeyCode, bool repeat, int location, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            var modifierState = (KeyboardModifierState)modifiers;

            WriterZoomStep zoomStep = WriterZoom.StepFor(keyName, nativeKeyCode, modifierState, down);
            if (zoomStep != WriterZoomStep.None)
            {
                StepZoom(zoomStep);
                return;
            }

            if (WriterFormatCodesShortcut.IsToggle(keyName, modifierState, down, repeat))
            {
                ToggleFormattingCodes();
                return;
            }
            if (WriterFormatCodesShortcut.IsFocusCycle(keyName, modifierState, down, repeat))
            {
                CycleFormattingCodesFocus(WriterFormatCodesShortcut.IsReverseFocusCycle(modifierState));
                return;
            }

            // App-level accelerators the RichEdit itself does not own: Ctrl+S saves, Ctrl+O opens.
            if (down && !repeat && (modifierState & KeyboardModifierState.Control) != 0)
            {
                if (StringComparer.OrdinalIgnoreCase.Equals(keyName, "S")) { if ((modifierState & KeyboardModifierState.Shift) != 0) SaveDocumentAs(); else SaveDocument(); return; }
                if (StringComparer.OrdinalIgnoreCase.Equals(keyName, "O")) { RequestOpenDocument(); return; }
                if (StringComparer.OrdinalIgnoreCase.Equals(keyName, "N")) { NewDocument(); return; }
            }

            var input = new KeyboardKeyEvent(
                Header(KeyboardDevice, timestampMilliseconds),
                Broiler.Input.Keyboard.KeyboardKey.FromName(keyName),
                down ? KeyboardKeyTransition.Down : KeyboardKeyTransition.Up,
                modifierState,
                nativeKeyCode,
                ScanCode: 0,
                RepeatCount: repeat ? 2 : 1,
                IsExtended: location != 0,
                WasDown: repeat,
                Location: Enum.IsDefined((KeyboardKeyLocation)location) ? (KeyboardKeyLocation)location : KeyboardKeyLocation.Standard);
            var key = UiInputEvent.FromKeyboardKey(input);
            if (_session.FocusedElement == _editor && WriterTables.HandleTab(_editor, key))
                return;
            _session.DispatchInput(key);
        });

    internal void TextInput(string text, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            if (string.IsNullOrEmpty(text))
                return;

            _session.DispatchInput(UiInputEvent.FromTextInput(new TextInputEvent(
                Header(TextDevice, timestampMilliseconds), text)));
        });

    internal void TextComposition(string text, int state, int selectionStart, int selectionLength, double timestampMilliseconds) =>
        _dispatcher.Post(() =>
        {
            TextCompositionState compositionState = Enum.IsDefined((TextCompositionState)state)
                ? (TextCompositionState)state
                : TextCompositionState.Updated;
            _session.DispatchInput(UiInputEvent.FromTextComposition(new TextCompositionEvent(
                Header(TextDevice, timestampMilliseconds),
                text ?? string.Empty,
                compositionState,
                Math.Max(0, selectionStart),
                Math.Max(0, selectionLength))));
        });

    internal string ClipboardEvent(string operation, string text)
    {
        if (_disposed)
            return string.Empty;

        _dispatcher.Drain();

        string output = _clipboard.DuringEvent(StringComparer.Ordinal.Equals(operation, "paste") ? text ?? string.Empty : null, () => RunClipboardOperation(operation)) ?? string.Empty;
        BrowserInterop.ScheduleFrame();
        return output;
    }

    internal void LoadDocument(string fileName, string base64Data) =>
        _dispatcher.Post(() =>
        {
            try
            {
                if (_documentState.IsExporting || _choosingExportName) throw new InvalidOperationException("Finish the current export before opening another document.");
                byte[] bytes = Convert.FromBase64String(base64Data ?? string.Empty);
                string name = DisplayFileName(fileName);
                if (bytes.Length > MaximumFileBytes) throw new IOException("The file exceeds the 8 MiB browser limit.");
                ValidateArchive(name, bytes);
                DocumentReadResult result = ReadDocument(name, bytes);
                if (!WriterDocumentLoadPolicy.MayReplace(result, rejectLimits: true)) {
                    ReportOperation("Failed", "Could not open the file. The current document is unchanged.", result.Diagnostics);
                    RefreshUi(); return;
                }
                if (result.Document.PlainText.Length > MaximumTextCharacters || result.Document.ParagraphCount > 10000)
                    throw new IOException("This document exceeds the browser text or paragraph limit.");
                long imagePixels = 0;
                foreach (var image in result.Document.Paragraphs.SelectMany(paragraph => paragraph.Runs).Select(run => run.Style.Image)
                    .Concat(result.Document.Shapes.Select(shape => shape.Image)).Where(image => image is not null)) {
                    if (image!.Resource.TryGetPixels(out var pixels)) {
                        BrowserImageBudget.Add(pixels!.Width, pixels.Height, ref imagePixels);
                        continue;
                    }
                    BrowserImageBudget.Add(image.Data.Span, ref imagePixels);
                    try { using var decoded = Broiler.Graphics.Imaging.BBitmap.Decode(image.Data.Span); }
                    catch (Exception error) when (error is not OutOfMemoryException) { throw new InvalidDataException("An embedded image could not be decoded. The current document is unchanged.", error); }
                }
                ReplaceDocument(() =>
                {
                    _editor.Document = WriterTables.NormalizeContinuationCells(result.Document);
                    _editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
                });
                _resources = result.Resources;
                _currentDocumentName = name; _hasSavedName = true;
                SetDocumentName(name, modified: false);
                ReportOperation("Opened", result.Status == DocumentResultStatus.Partial ? "Opened a supported subset of " + name + ". Review the format notes." : "Opened " + name, result.Diagnostics);
                FocusEditor();
            }
            catch (Exception ex) when (IsDocumentException(ex))
            {
                ReportOperation("Failed", "Open failed: " + ex.Message);
            }

            RefreshUi();
        });

    internal void CancelPointer(double timestampMilliseconds) =>
        _dispatcher.Post(() => CleanupPointer(timestampMilliseconds));

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        CleanupPointer(0);
        _formatCodesController.Dispose();
        _session.Dispose();
        _host.Dispose();
    }

    // ---- Menu -------------------------------------------------------------------------------

    private StandardMenu CreateMenu()
    {
        var dispatcher = new StandardCommandDispatcher();
        dispatcher.Add(new StandardCommand("file.new", NewDocument));
        dispatcher.Add(new StandardCommand("file.open", RequestOpenDocument));
        dispatcher.Add(new StandardCommand("file.save", SaveDocument));
        dispatcher.Add(new StandardCommand("file.save-as", SaveDocumentAs));
        dispatcher.Add(new StandardCommand("view.formatting-codes", ToggleFormattingCodes));
        dispatcher.Add(new StandardCommand("view.zoom.in", () => StepZoom(WriterZoomStep.In)));
        dispatcher.Add(new StandardCommand("view.zoom.out", () => StepZoom(WriterZoomStep.Out)));
        dispatcher.Add(new StandardCommand("view.zoom.reset", () => StepZoom(WriterZoomStep.Reset)));
        AddZoomLevelCommands(dispatcher);
        AddFormatCodeCommands(dispatcher);
        dispatcher.Add(new StandardCommand("format.text-color", () => ShowCharacterColor(RichEditCommand.SetForeground),
            () => _editor.GetCommandState(RichEditCommand.SetForeground).IsEnabled));
        dispatcher.Add(new StandardCommand("format.highlight", () => ShowCharacterColor(RichEditCommand.SetBackground),
            () => _editor.GetCommandState(RichEditCommand.SetBackground).IsEnabled));
        dispatcher.Add(new StandardCommand("format.link", ShowLinkEditor,
            () => _editor.GetCommandState(RichEditCommand.InsertText).IsEnabled));
        dispatcher.Add(new StandardCommand("format.font", ShowFontDialog, () => _editor.GetCommandState(RichEditCommand.SetFont).IsEnabled));
        AddRichEditCommand(dispatcher, "edit.undo", RichEditCommand.Undo);
        AddRichEditCommand(dispatcher, "edit.redo", RichEditCommand.Redo);
        AddRichEditCommand(dispatcher, "edit.cut", RichEditCommand.Cut);
        AddRichEditCommand(dispatcher, "edit.copy", RichEditCommand.Copy);
        AddRichEditCommand(dispatcher, "edit.paste", RichEditCommand.Paste);
        AddRichEditCommand(dispatcher, "edit.select-all", RichEditCommand.SelectAll);
        AddRichEditCommand(dispatcher, "format.bold", RichEditCommand.Bold);
        AddRichEditCommand(dispatcher, "format.italic", RichEditCommand.Italic);
        AddRichEditCommand(dispatcher, "format.underline", RichEditCommand.Underline);
        AddRichEditCommand(dispatcher, "format.strike", RichEditCommand.Strikethrough);
        AddRichEditCommand(dispatcher, "format.all-caps", RichEditCommand.AllCaps);
        AddRichEditCommand(dispatcher, "format.small-caps", RichEditCommand.SmallCaps);
        AddRichEditCommand(dispatcher, "format.clear", RichEditCommand.ClearFormatting);
        AddRichEditCommand(dispatcher, "paragraph.left", RichEditCommand.AlignLeft);
        AddRichEditCommand(dispatcher, "paragraph.center", RichEditCommand.AlignCenter);
        AddRichEditCommand(dispatcher, "paragraph.right", RichEditCommand.AlignRight);
        AddRichEditCommand(dispatcher, "paragraph.bullets", RichEditCommand.BulletList);
        AddRichEditCommand(dispatcher, "paragraph.numbered", RichEditCommand.NumberedList);
        AddRichEditCommand(dispatcher, "paragraph.indent", RichEditCommand.Indent);
        AddRichEditCommand(dispatcher, "paragraph.outdent", RichEditCommand.Outdent);

        var file = new UiMenuItem("file", "File") { AccessKey = 'F' };
        file.Children.Add(new UiMenuItem("new", "New document") { CommandName = "file.new", AccessKey = 'N' });
        file.Children.Add(new UiMenuItem("open", "Open...") { CommandName = "file.open", AccessKey = 'O' });
        file.Children.Add(new UiMenuItem("save", "Export download") { CommandName = "file.save", AccessKey = 'S' });
        file.Children.Add(new UiMenuItem("save-as", "Export as...") { CommandName = "file.save-as", AccessKey = 'A' });

        var edit = new UiMenuItem("edit", "Edit") { AccessKey = 'E' };
        edit.Children.Add(RichEditItem("undo", "Undo", "edit.undo", RichEditCommand.Undo, 'U'));
        edit.Children.Add(RichEditItem("redo", "Redo", "edit.redo", RichEditCommand.Redo, 'R'));
        edit.Children.Add(RichEditItem("cut", "Cut", "edit.cut", RichEditCommand.Cut, 'T'));
        edit.Children.Add(RichEditItem("copy", "Copy", "edit.copy", RichEditCommand.Copy, 'C'));
        edit.Children.Add(RichEditItem("paste", "Paste", "edit.paste", RichEditCommand.Paste, 'P'));
        edit.Children.Add(RichEditItem("select-all", "Select all", "edit.select-all", RichEditCommand.SelectAll, 'A'));

        var format = new UiMenuItem("format", "Format") { AccessKey = 'O' };
        _fontMenuItem = new UiMenuItem("font", "Font...") { CommandName = "format.font", AccessKey = 'F' };
        format.Children.Add(_fontMenuItem);
        format.Children.Add(RichEditItem("bold", "Bold", "format.bold", RichEditCommand.Bold, 'B', checkable: true));
        format.Children.Add(RichEditItem("italic", "Italic", "format.italic", RichEditCommand.Italic, 'I', checkable: true));
        format.Children.Add(RichEditItem("underline", "Underline", "format.underline", RichEditCommand.Underline, 'U', checkable: true));
        format.Children.Add(RichEditItem("strike", "Strikethrough", "format.strike", RichEditCommand.Strikethrough, 'S', checkable: true));
        format.Children.Add(RichEditItem("all-caps", "All caps", "format.all-caps", RichEditCommand.AllCaps, 'A', checkable: true));
        format.Children.Add(RichEditItem("small-caps", "Small caps", "format.small-caps", RichEditCommand.SmallCaps, 'M', checkable: true));
        format.Children.Add(new UiMenuItem("text-color", "Text color...") { CommandName = "format.text-color" });
        format.Children.Add(new UiMenuItem("highlight", "Highlight...") { CommandName = "format.highlight" });
        format.Children.Add(new UiMenuItem("link", "Link...") { CommandName = "format.link" });
        WriterAdvancedCharacterFormatting.AddFormattingItems(dispatcher, format, _editor, RefreshAdvancedCharacterFormatting,
            () => _dispatcher.Post(() => WriterFormattingDialog.ShowLanguage(_rootWindow, _host.ViewportSize, _editor, RefreshAdvancedCharacterFormatting)));
        format.Children.Add(RichEditItem("clear", "Clear formatting", "format.clear", RichEditCommand.ClearFormatting, 'C'));

        var insertCode = new UiMenuItem("insert-code", "Insert Code") { AccessKey = 'D' };
        insertCode.Children.Add(new UiMenuItem("code-bold", "Bold") { CommandName = "formatcodes.insert.bold" });
        insertCode.Children.Add(new UiMenuItem("code-italic", "Italic") { CommandName = "formatcodes.insert.italic" });
        insertCode.Children.Add(new UiMenuItem("code-underline", "Underline") { CommandName = "formatcodes.insert.underline" });
        insertCode.Children.Add(new UiMenuItem("code-strike", "Strikethrough") { CommandName = "formatcodes.insert.strike" });
        insertCode.Children.Add(new UiMenuItem("code-all-caps", "All caps") { CommandName = "formatcodes.insert.all-caps" });
        insertCode.Children.Add(new UiMenuItem("code-small-caps", "Small caps") { CommandName = "formatcodes.insert.small-caps" });
        insertCode.Children.Add(new UiMenuItem("code-tab", "Tab") { CommandName = "formatcodes.insert.tab" });
        insertCode.Children.Add(new UiMenuItem("code-line-break", "Soft line break") { CommandName = "formatcodes.insert.line-break" });
        insertCode.Children.Add(new UiMenuItem("code-paragraph-break", "Paragraph break") { CommandName = "formatcodes.insert.paragraph-break" });
        insertCode.Children.Add(new UiMenuItem("code-page-break", "Page break") { CommandName = "formatcodes.insert.page-break" });
        format.Children.Add(insertCode);
        format.Children.Add(new UiMenuItem("remove-code", "Remove selected code")
        {
            CommandName = "formatcodes.remove-code",
        });

        var paragraph = new UiMenuItem("paragraph", "Paragraph") { AccessKey = 'P' };
        paragraph.Children.Add(RichEditItem("left", "Align left", "paragraph.left", RichEditCommand.AlignLeft, 'L', checkable: true));
        paragraph.Children.Add(RichEditItem("center", "Align center", "paragraph.center", RichEditCommand.AlignCenter, 'C', checkable: true));
        paragraph.Children.Add(RichEditItem("right", "Align right", "paragraph.right", RichEditCommand.AlignRight, 'R', checkable: true));
        paragraph.Children.Add(RichEditItem("justify", "Justify", "paragraph.justify", RichEditCommand.AlignJustify, 'J', checkable: true));
        paragraph.Children.Add(RichEditItem("bullets", "Bullets", "paragraph.bullets", RichEditCommand.BulletList, 'B', checkable: true));
        paragraph.Children.Add(RichEditItem("numbered", "Numbered", "paragraph.numbered", RichEditCommand.NumberedList, 'N', checkable: true));
        paragraph.Children.Add(RichEditItem("indent", "Indent", "paragraph.indent", RichEditCommand.Indent, 'I'));
        paragraph.Children.Add(RichEditItem("outdent", "Outdent", "paragraph.outdent", RichEditCommand.Outdent, 'O'));
        WriterFormattingDialog.AddParagraphCommands(dispatcher, paragraph, _editor, () => _rootWindow,
            () => _host.ViewportSize, _dispatcher.Post);
        format.Children.Add(paragraph);

        var view = new UiMenuItem("view", "View") { AccessKey = 'V' };
        _formatCodesMenuItem = new UiMenuItem("formatting-codes", "Formatting Codes")
        {
            CommandName = "view.formatting-codes",
            AccessKey = 'F',
            IsCheckable = true,
            IsChecked = true,
        };
        view.Children.Add(_formatCodesMenuItem);
        WriterPageLayout.AddPaginationMenu(dispatcher, view, _pageEditor, RefreshUi);
        view.Children.Add(new UiMenuItem("page-layout", "Page Layout...") { CommandName = "view.page-layout" });
        WriterFormattingDialog.AddPageStructureCommands(dispatcher, view, _editor, () => _rootWindow,
            () => _host.ViewportSize, _dispatcher.Post);
        dispatcher.Add(new StandardCommand("view.page-layout", () => _dispatcher.Post(() => WriterPageLayout.Show(
            _rootWindow, _host.ViewportSize, _editor, _editor.Font.FamilyName, BrowserInterop.SetRenderedPageText))));
        WriterAdvancedCharacterFormatting.AddViewItem(dispatcher, view, _editor, RefreshUi);
        view.Children.Add(new UiMenuItem("zoom-in", "Zoom in") { CommandName = "view.zoom.in", AccessKey = 'I' });
        view.Children.Add(new UiMenuItem("zoom-out", "Zoom out") { CommandName = "view.zoom.out", AccessKey = 'O' });
        view.Children.Add(new UiMenuItem("zoom-reset", "Actual size") { CommandName = "view.zoom.reset", AccessKey = 'A' });
        view.Children.Add(CreateZoomMenu());

        var help = new UiMenuItem("help", "Help") { AccessKey = 'H' };
        help.Children.Add(new UiMenuItem("about", "About Broiler Writer") { CommandName = "help.about", AccessKey = 'A' });
        dispatcher.Add(new StandardCommand("help.about", ShowAbout));

        var menu = new StandardMenu
        {
            PresentationMode = UiMenuPresentationMode.MenuBar,
            PreferredSize = new BSize(360, 30),
            MenuBarHeight = 30,
            ItemHeight = 28,
            PopupWidth = 210,
            Font = new BFontStyle("Segoe UI", 14),
            Background = WriterPalette.MenuSurface,
            PopupBackground = WriterPalette.MenuPopup,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.EditorBorder,
            SelectedBackground = WriterPalette.MenuSelected,
            CommandDispatcher = dispatcher,
        };
        var office = new UiMenuItem("office", "Office") { AccessKey = 'I' };
        foreach (var (id, label) in new[] { ("home", "Back to Office"), ("recovery", "Recovery…"), ("information", "Document information…"), ("save-file", "Save to file…") }) {
            string action = id;
            string command = "office." + id;
            dispatcher.Add(new StandardCommand(command, () => BrowserInterop.WebMenu(action)));
            office.Children.Add(new UiMenuItem(command, label) { CommandName = command });
        }
        var table = WriterFormattingDialog.CreateTableMenu(dispatcher, _editor, () => _rootWindow,
            () => _host.ViewportSize, action => _dispatcher.Post(action));
        var graphics = WriterFormattingDialog.CreateGraphicsMenu(dispatcher, _editor, () => _rootWindow,
            () => _host.ViewportSize, action => _dispatcher.Post(action));
        menu.SetItems([file, edit, format, view, table, graphics, office, help]);
        return menu;
    }

    /// <summary>
    /// One command per level on the ladder, named after the percentage it
    /// selects, so the menu and the toolbar reach the zoom the same way the
    /// desktop head does.
    /// </summary>
    private void AddZoomLevelCommands(StandardCommandDispatcher dispatcher)
    {
        foreach (double level in WriterZoom.Levels)
        {
            double zoom = level;
            dispatcher.Add(new StandardCommand(ZoomCommandName(zoom), () => ApplyZoom(zoom)));
        }
    }

    private static string ZoomCommandName(double zoom) =>
        "view.zoom." + Math.Round(zoom * 100).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>The ladder as a checkable submenu, which is also where the current level is stated.</summary>
    private UiMenuItem CreateZoomMenu()
    {
        var zoom = new UiMenuItem("zoom", "Zoom") { AccessKey = 'Z' };
        foreach (double level in WriterZoom.Levels)
        {
            var item = new UiMenuItem(
                "zoom-" + Math.Round(level * 100).ToString("0", CultureInfo.InvariantCulture),
                WriterZoom.Describe(level))
            {
                CommandName = ZoomCommandName(level),
                IsCheckable = true,
                IsChecked = WriterZoom.Same(level, _zoom),
            };
            _zoomMenuItems.Add((item, level));
            zoom.Children.Add(item);
        }

        return zoom;
    }

    /// <summary>The toolbar's zoom picker: it shows the level and drops down the whole ladder.</summary>
    private StandardComboBox CreateZoomCombo()
    {
        var combo = new StandardComboBox
        {
            PreferredSize = new BSize(74, 30),
            MaxDropDownItems = WriterZoom.Levels.Count,
            ItemHeight = 26,
            Font = new BFontStyle("Segoe UI", 13),
            Background = WriterPalette.ToolbarButton,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            PopupBackground = WriterPalette.MenuPopup,
            SelectedBackground = WriterPalette.MenuSelected,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };

        var items = new List<UiComboBoxItem>(WriterZoom.Levels.Count);
        foreach (double level in WriterZoom.Levels)
            items.Add(new UiComboBoxItem(ZoomCommandName(level), WriterZoom.Describe(level)));
        combo.SetItems(items);
        combo.SelectIndex(Math.Max(0, WriterZoom.IndexOf(_zoom)));

        // Only a choice that differs is acted on: RefreshUi drives the selection
        // back from the zoom, and answering that would report a zoom the user
        // never asked for.
        combo.SelectionChanged += (_, e) =>
        {
            if ((uint)e.NewIndex >= (uint)WriterZoom.Levels.Count)
                return;

            double level = WriterZoom.Levels[e.NewIndex];
            if (!WriterZoom.Same(level, _zoom))
                ApplyZoom(level);
        };
        return combo;
    }

    /// <summary>
    /// Reads the document at <paramref name="zoom"/>. The editor is where the
    /// number lives; the menu, the picker and the status line are told from here.
    /// </summary>
    private void ApplyZoom(double zoom)
    {
        double resolved = WriterZoom.Normalize(zoom);
        bool changed = !WriterZoom.Same(resolved, _zoom);
        _zoom = resolved;
        _editor.Zoom = resolved;
        _pageEditor.SetZoom(resolved);
        _lastAction = changed
            ? "Zoom " + WriterZoom.Describe(resolved)
            : "Zoom already " + WriterZoom.Describe(resolved);
        RefreshUi();
    }

    private void StepZoom(WriterZoomStep step) => ApplyZoom(WriterZoom.Apply(_zoom, step));

    private void AddFormatCodeCommands(StandardCommandDispatcher dispatcher)
    {
        dispatcher.Add(new StandardCommand("formatcodes.insert.bold", () => RunFormatCodePalette(FormatCodePaletteEntry.Bold)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.italic", () => RunFormatCodePalette(FormatCodePaletteEntry.Italic)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.underline", () => RunFormatCodePalette(FormatCodePaletteEntry.Underline)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.strike", () => RunFormatCodePalette(FormatCodePaletteEntry.Strikethrough)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.all-caps", () => RunFormatCodePalette(FormatCodePaletteEntry.AllCaps)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.small-caps", () => RunFormatCodePalette(FormatCodePaletteEntry.SmallCaps)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.tab", () => RunFormatCodePalette(FormatCodePaletteEntry.Tab)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.line-break", () => RunFormatCodePalette(FormatCodePaletteEntry.LineBreak)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.paragraph-break", () => RunFormatCodePalette(FormatCodePaletteEntry.ParagraphBreak)));
        dispatcher.Add(new StandardCommand("formatcodes.insert.page-break", () => RunFormatCodePalette(FormatCodePaletteEntry.PageBreakBefore)));
        dispatcher.Add(new StandardCommand("formatcodes.remove-code", RemoveCurrentFormatCode));
    }

    private void RunFormatCodePalette(FormatCodePaletteEntry entry)
    {
        _formatCodesController.ExecutePaletteEntry(entry);
        _lastAction = _formatCodesController.Status;
        RefreshUi();
    }

    private void RemoveCurrentFormatCode()
    {
        if (_formatCodesView.CurrentToken is FormatCodeToken token)
            _formatCodesController.RemoveTokenFormatting(token);
        _lastAction = _formatCodesController.Status;
        RefreshUi();
    }

    // ---- Toolbar ----------------------------------------------------------------------------

    /// <summary>The side of an icon button, and of the icon inside it.</summary>
    private const double IconButtonExtent = 30;

    private const double IconExtent = 16;

    private StandardToolbar CreateToolbar()
    {
        var toolbar = new StandardToolbar
        {
            Title = "Document toolbar",
            PreferredSize = new BSize(0, 40),
            Orientation = UiToolbarOrientation.Horizontal,
            Padding = 5,
            Spacing = 3,

            // Groups are opened with space rather than with rules. Six drawn lines across the bar
            // would be the heaviest thing in the window.
            GroupExtent = 9,
            Background = WriterPalette.ToolbarSurface,
            BorderColor = WriterPalette.MenuRule,
            SeparatorColor = WriterPalette.MenuRule,
            CornerRadius = 0,

            // The bar is wider than the window on every head, so what does not
            // fit goes behind the chevron rather than off the edge.
            Foreground = WriterPalette.Title,
            PopupBackground = WriterPalette.MenuPopup,
            Font = new BFontStyle("Segoe UI", 15),
        };

        StandardButton newButton = ToolbarAction("New", "New document (Ctrl+N)", NewDocument, WriterIcons.NewDocument);
        StandardButton openButton = ToolbarAction("Open", "Open... (Ctrl+O)", RequestOpenDocument, WriterIcons.OpenDocument);
        StandardButton saveButton = ToolbarAction("Export", "Export download (Ctrl+S)", SaveDocument, WriterIcons.Save);
        StandardButton saveAsButton = ToolbarAction("Export as", "Export as (Ctrl+Shift+S)", SaveDocumentAs, WriterIcons.SaveAs);
        StandardButton undoButton = ToolbarCommand("Undo", "Undo (Ctrl+Z)", RichEditCommand.Undo, WriterIcons.Undo);
        StandardButton redoButton = ToolbarCommand("Redo", "Redo (Ctrl+Y)", RichEditCommand.Redo, WriterIcons.Redo);

        // Font and the zoom level keep their words: a typeface name and a percentage are values,
        // not commands, and no picture states either of them. B, I, U and S stay letters for the
        // same reason in reverse - a letterform is the one icon a font draws better than geometry.
        StandardButton fontButton = ToolbarText("Font...", "Font...", 62, ShowFontDialog);
        _fontToolbarButton = fontButton;
        StandardToggleButton boldButton = ToolbarToggle("B", "Bold (Ctrl+B)", RichEditCommand.Bold, BFontWeight.Bold);
        StandardToggleButton italicButton = ToolbarToggle("I", "Italic (Ctrl+I)", RichEditCommand.Italic, BFontWeight.Normal, BFontSlant.Italic);
        StandardToggleButton underlineButton = ToolbarToggle("U", "Underline (Ctrl+U)", RichEditCommand.Underline, BFontWeight.Normal);
        StandardToggleButton strikeButton = ToolbarToggle("S", "Strikethrough", RichEditCommand.Strikethrough, BFontWeight.Normal);
        StandardButton clearButton = ToolbarCommand("Clear", "Clear formatting", RichEditCommand.ClearFormatting, WriterIcons.ClearFormatting);
        StandardToggleButton leftButton = ToolbarToggle("Left", "Align left (Ctrl+L)", RichEditCommand.AlignLeft, BFontWeight.Normal, icon: WriterIcons.AlignLeft);
        StandardToggleButton centerButton = ToolbarToggle("Center", "Align center (Ctrl+E)", RichEditCommand.AlignCenter, BFontWeight.Normal, icon: WriterIcons.AlignCenter);
        StandardToggleButton rightButton = ToolbarToggle("Right", "Align right (Ctrl+R)", RichEditCommand.AlignRight, BFontWeight.Normal, icon: WriterIcons.AlignRight);
        StandardToggleButton bulletsButton = ToolbarToggle("Bullets", "Bullet list", RichEditCommand.BulletList, BFontWeight.Normal, icon: WriterIcons.BulletList);
        StandardToggleButton numberedButton = ToolbarToggle("Numbered", "Numbered list", RichEditCommand.NumberedList, BFontWeight.Normal, icon: WriterIcons.NumberedList);
        StandardButton indentButton = ToolbarCommand("Indent", "Indent", RichEditCommand.Indent, WriterIcons.Indent);
        StandardButton outdentButton = ToolbarCommand("Outdent", "Outdent", RichEditCommand.Outdent, WriterIcons.Outdent);

        // Ahead of the formatting groups rather than after them: this toolbar is
        // already wider than the window it opens in, and a control at the end is
        // one the user never sees.
        StandardButton zoomOutButton = ToolbarText("-", "Zoom out (Ctrl+minus)", IconButtonExtent, () => StepZoom(WriterZoomStep.Out));
        StandardButton zoomInButton = ToolbarText("+", "Zoom in (Ctrl+plus)", IconButtonExtent, () => StepZoom(WriterZoomStep.In));
        StandardComboBox zoomCombo = CreateZoomCombo();
        _zoomCombo = zoomCombo;

        toolbar.AddChild(newButton);
        toolbar.AddChild(openButton);
        toolbar.AddChild(saveButton);
        toolbar.AddChild(saveAsButton);
        toolbar.AddChild(undoButton);
        toolbar.AddChild(redoButton);
        toolbar.AddChild(zoomOutButton);
        toolbar.AddChild(zoomCombo);
        toolbar.AddChild(zoomInButton);
        toolbar.AddChild(fontButton);
        toolbar.AddChild(boldButton);
        toolbar.AddChild(italicButton);
        toolbar.AddChild(underlineButton);
        toolbar.AddChild(strikeButton);
        toolbar.AddChild(clearButton);
        toolbar.AddChild(leftButton);
        toolbar.AddChild(centerButton);
        toolbar.AddChild(rightButton);
        toolbar.AddChild(bulletsButton);
        toolbar.AddChild(numberedButton);
        toolbar.AddChild(indentButton);
        toolbar.AddChild(outdentButton);

        // File | history | zoom | character | paragraph | lists | indent, all gaps and no rules.
        toolbar.SetBreakBefore(undoButton, UiToolbarBreak.Gap);
        toolbar.SetBreakBefore(zoomOutButton, UiToolbarBreak.Gap);
        toolbar.SetBreakBefore(fontButton, UiToolbarBreak.Gap);
        toolbar.SetBreakBefore(leftButton, UiToolbarBreak.Gap);
        toolbar.SetBreakBefore(bulletsButton, UiToolbarBreak.Gap);
        toolbar.SetBreakBefore(indentButton, UiToolbarBreak.Gap);

        return toolbar;
    }

    /// <summary>An icon button that runs an application action.</summary>
    private StandardButton ToolbarAction(
        string text,
        string tip,
        Action action,
        Action<BRenderList, BRect, BColor> icon)
    {
        StandardButton button = CreateToolbarButton(text, tip, IconButtonExtent, icon);
        button.Clicked += (_, _) =>
        {
            action();
            RefreshUi();
        };
        return button;
    }

    /// <summary>A button that keeps its caption, for the values no picture states.</summary>
    private StandardButton ToolbarText(string text, string tip, double width, Action action)
    {
        StandardButton button = CreateToolbarButton(text, tip, width, icon: null);
        button.Clicked += (_, _) =>
        {
            action();
            RefreshUi();
        };
        return button;
    }

    private StandardButton ToolbarCommand(
        string text,
        string tip,
        RichEditCommand command,
        Action<BRenderList, BRect, BColor> icon)
    {
        StandardButton button = CreateToolbarButton(text, tip, IconButtonExtent, icon);
        button.Clicked += (_, _) => RunRichEditCommand(command);
        _toolbarActionButtons.Add((button, command));
        return button;
    }

    private StandardToggleButton ToolbarToggle(
        string text,
        string tip,
        RichEditCommand command,
        BFontWeight weight,
        BFontSlant slant = BFontSlant.Normal,
        Action<BRenderList, BRect, BColor>? icon = null)
    {
        var button = new StandardToggleButton
        {
            Text = text,
            ToolTipText = tip,
            PreferredSize = new BSize(IconButtonExtent, IconButtonExtent),
            Font = new BFontStyle("Segoe UI", 13, weight, slant),
            PaddingX = 7,
            PaddingY = 5,
            IconPainter = icon,
            IconExtent = IconExtent,
            Background = WriterPalette.ToolbarButton,
            CheckedBackground = WriterPalette.ToolbarButtonActive,
            IndeterminateBackground = WriterPalette.ToolbarButtonActive,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            DisabledForeground = WriterPalette.Muted,
            HoverBackground = WriterPalette.ToolbarButtonHover,
            PressedBackground = WriterPalette.ToolbarButtonPressed,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };
        button.Clicked += (_, _) => RunRichEditCommand(command);
        _toolbarToggleButtons.Add((button, command));
        return button;
    }

    private static StandardButton CreateToolbarButton(
        string text,
        string tip,
        double width,
        Action<BRenderList, BRect, BColor>? icon) =>
        new()
        {
            // The caption stays set even when an icon is what gets drawn: it is the name the
            // button reports to a screen reader, and the name the overflow drop-down finds it by.
            Text = text,
            ToolTipText = tip,
            PreferredSize = new BSize(width, IconButtonExtent),
            Font = new BFontStyle("Segoe UI", 13),
            PaddingX = 7,
            PaddingY = 5,
            IconPainter = icon,
            IconExtent = IconExtent,
            Background = WriterPalette.ToolbarButton,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            DisabledForeground = WriterPalette.Muted,
            SecondaryHoverBackground = WriterPalette.ToolbarButtonHover,
            SecondaryPressedBackground = WriterPalette.ToolbarButtonPressed,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };

    private void AddRichEditCommand(StandardCommandDispatcher dispatcher, string name, RichEditCommand command) =>
        dispatcher.Add(new StandardCommand(name, () => RunRichEditCommand(command), () => _editor.GetCommandState(command).IsEnabled));

    private UiMenuItem RichEditItem(string id, string text, string commandName, RichEditCommand command, char accessKey, bool checkable = false)
    {
        var item = new UiMenuItem(id, text)
        {
            CommandName = commandName,
            AccessKey = accessKey,
            IsCheckable = checkable,
        };
        _richEditMenuItems.Add((item, command));
        return item;
    }

    private void RunRichEditCommand(RichEditCommand command)
    {
        bool ran = WriterCapitalization.Execute(_editor, command);
        _lastAction = ran ? FriendlyCommandName(command) : FriendlyCommandName(command) + " unavailable";
        FocusEditor();
        RefreshUi();
    }

    // ---- Document operations (browser-native) -----------------------------------------------

    private void ConfirmDocumentChange(Action action)
    {
        if (_documentState.IsExporting || _choosingExportName) { ReportOperation("Failed", "Finish the current file operation first."); return; }
        _documentChanges ??= new WriterDocumentChanges(_rootWindow, () => _host.ViewportSize,
            () => _isModified, () => _documentName, SaveDocumentWithCompletion,
            saveLabel: "Export", detailText: "A download keeps this document open.", showCloseButton: false);
        _documentChanges.Run(action);
    }

    private void NewDocument() => ConfirmDocumentChange(NewDocumentCore);

    private void NewDocumentCore()
    {
        _currentDocumentName = "Untitled document";
        _hasSavedName = false;
        _resources = DocumentConversionContext.Empty;
        ReplaceDocument(() => _editor.SetPlainText(string.Empty));
        SetDocumentName(UntitledDocumentName, modified: false);
        ReportOperation("New", "New document");
        FocusEditor();
        RefreshUi();
    }

    private void RequestOpenDocument() => ConfirmDocumentChange(RequestOpenDocumentCore);

    private void RequestOpenDocumentCore()
    {
        BrowserInterop.RequestOpenFile(OpenAcceptExtensions);
        ReportOperation("Pending", "Choose a document to open.");
        RefreshUi();
    }

    private void SaveDocument()
        => SaveDocumentWithCompletion(null);

    private void SaveDocumentWithCompletion(Action<bool>? completed)
    {
        if (_documentState.IsExporting || _choosingExportName) { completed?.Invoke(false); return; }
        if (!_hasSavedName || Path.GetExtension(_currentDocumentName).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            SaveDocumentAsWithCompletion(completed);
            return;
        }

        DownloadDocument(_currentDocumentName, completed);
    }

    private void SaveDocumentAs()
        => SaveDocumentAsWithCompletion(null);

    private void SaveDocumentAsWithCompletion(Action<bool>? completed)
    {
        if (_documentState.IsExporting || _choosingExportName) { completed?.Invoke(false); return; }
        string suggested = _hasSavedName ? _currentDocumentName : "Untitled" + DefaultDocumentExtension;
        if (Path.GetExtension(suggested).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
            suggested = Path.ChangeExtension(suggested, DefaultDocumentExtension);
        _choosingExportName = true; _nameCompletion = completed;
        BrowserInterop.RequestExportName(suggested);
    }

    internal void ExportNameSelected(string name) => _dispatcher.Post(() => {
        if (!_choosingExportName) return;
        _choosingExportName = false; var completed = _nameCompletion; _nameCompletion = null;
        if (string.IsNullOrWhiteSpace(name)) { ReportOperation("Canceled", "Export canceled. The document is unchanged."); completed?.Invoke(false); RefreshUi(); return; }
        DownloadDocument(name, completed);
    });

    private void DownloadDocument(string name, Action<bool>? completed = null)
    {
        try
        {
            if (_documentState.IsExporting) { completed?.Invoke(false); return; }
            string resolved = EnsureExtension(DisplayFileName(name));
            DocumentWriteResult result = WriteDocument(resolved, _editor.Document, out byte[] bytes);
            EnsureWritableResult(result, bytes);
            if (ConfirmExport(resolved, result))
            {
                int token = BeginExport(resolved, result);
                _saveCompletion = completed;
                ReportOperation("Pending", "Preparing export of " + resolved, result.Diagnostics);
                BrowserInterop.DownloadFile(resolved, Convert.ToBase64String(bytes), token);
            }
            else
                completed?.Invoke(false);
        }
        catch (Exception ex) when (IsDocumentException(ex))
        {
            ReportOperation("Failed", "Export failed: " + ex.Message); completed?.Invoke(false);
        }

        FocusEditor();
        RefreshUi();
    }

    private int BeginExport(string name, DocumentWriteResult result)
    {
        _exportCanMarkClean = !WriterSavePolicy.RequiresReview(result);
        _exportName = name;
        return _documentState.BeginExport();
    }

    internal string PrepareHandleExport(string name)
    {
        _dispatcher.Drain();
        try {
            if (_documentState.IsExporting || _choosingExportName) throw new InvalidOperationException("A file operation is already in progress.");
            string resolved = EnsureExtension(DisplayFileName(name));
            DocumentWriteResult result = WriteDocument(resolved, _editor.Document, out byte[] bytes);
            EnsureWritableResult(result, bytes);
            if (!ConfirmExport(resolved, result))
                return string.Empty;
            int token = BeginExport(resolved, result);
            ReportOperation("Pending", "Writing " + resolved, result.Diagnostics);
            return token.ToString(CultureInfo.InvariantCulture) + "\0" + resolved + "\0" + Convert.ToBase64String(bytes);
        } catch (Exception error) when (IsDocumentException(error)) {
            ReportOperation("Failed", "Save failed: " + error.Message); return string.Empty;
        }
    }

    private bool ConfirmExport(string name, DocumentWriteResult result)
    {
        if (!WriterSavePolicy.RequiresReview(result))
            return true;

        string message = "Some document content or formatting may change in " + name + ".";
        string notes = string.Join("\n", result.Diagnostics
            .Where(note => note.Severity != DocumentDiagnosticSeverity.Info)
            .Take(5).Select(note => note.Code + ": " + note.Message));
        ReportOperation("Review", message, result.Diagnostics);
        if (BrowserInterop.ConfirmFormatChanges(message + "\n\n" + notes + "\n\nContinue with this file?"))
            return true;

        ReportOperation("Canceled", "Export canceled. Choose another format to preserve more of the document.", preserveNotes: true);
        return false;
    }

    internal void ExportCompleted(int token, string outcome, string error) => _dispatcher.Post(() => {
        if (!Enum.TryParse(outcome, out BrowserExportOutcome status)) status = BrowserExportOutcome.Failed;
        if (!_documentState.CompleteExport(token, status, _exportCanMarkClean)) return;
        if (_exportCanMarkClean && status is (BrowserExportOutcome.ExportInitiated or BrowserExportOutcome.SavedToHandle)) {
            _currentDocumentName = _exportName!; _hasSavedName = true; _documentName = _exportName!;
        }
        string message = status switch {
            BrowserExportOutcome.ExportInitiated => "Download requested for " + _exportName + ". Disk persistence is not confirmed; modified content stays open.",
            BrowserExportOutcome.SavedToHandle => _isModified ? "File written. Newer edits or conversion notes remain unsaved." : "Saved to file " + _exportName,
            BrowserExportOutcome.Canceled => "File operation canceled. The document is unchanged.",
            _ => "File operation failed: " + error + ". The document is unchanged.",
        };
        ReportOperation(status.ToString(), message, preserveNotes: true);
        UpdateWindowTitle();
        var completed = _saveCompletion; _saveCompletion = null; completed?.Invoke(status == BrowserExportOutcome.SavedToHandle && !_isModified);
        FocusEditor(); RefreshUi();
    });

    internal string PreviewText { get { string text = _editor.GetPlainText(); return text[..Math.Min(text.Length, 16000)]; } }
    internal string ViewNotes => WriterNotes.DescribeView(_editor.Document, _editor.ShowHiddenText, IsPaginationEnabled);
    internal void FileOperationMessage(string outcome, string message) => _dispatcher.Post(() => { ReportOperation(outcome, message); RefreshUi(); });

    private void ReportOperation(string outcome, string message, IReadOnlyList<DocumentDiagnostic>? diagnostics = null, bool preserveNotes = false)
    {
        _lastAction = message; _problem = outcome == "Failed" ? message : null;
        if (!preserveNotes) _operationNotes = diagnostics is null ? string.Empty : string.Join("\n", diagnostics.Take(100).Select(note => note.Severity + " · " + note.Code + ": " + note.Message)) +
            (diagnostics.Count > 100 ? "\nOnly the first 100 format notes are shown." : string.Empty);
        BrowserInterop.ReportOperation(outcome, message, _operationNotes);
    }

    private static void EnsureWritableResult(DocumentWriteResult result, byte[] bytes)
    {
        WriterSavePolicy.EnsureComplete(result);
        if (bytes.Length > MaximumFileBytes) throw new IOException("The export exceeds the 8 MiB browser limit.");
    }

    private static string DisplayFileName(string name)
    {
        string leaf = (name ?? string.Empty).Replace('\\', '/').Split('/')[^1].Trim();
        if (leaf.Length == 0 || leaf is "." or ".." || leaf.Any(char.IsControl)) throw new ArgumentException("Choose a document filename.");
        return leaf;
    }

    private static void ValidateArchive(string name, byte[] bytes)
    {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is not (".docx" or ".odt")) return;
        using var archive = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        if (archive.Entries.Count > 2000) throw new IOException("This archive has too many entries for the browser edition.");
        long expanded = 0;
        foreach (var entry in archive.Entries) {
            if (entry.Length > 32 * 1024 * 1024 - expanded) throw new IOException("This archive exceeds the browser expansion limit.");
            expanded += entry.Length;
        }
    }

    private DocumentReadResult ReadDocument(string name, byte[] bytes)
    {
        using var input = DocumentInput.FromBytes(bytes);
        var hints = new DocumentSourceHints(fileName: name);
        var request = new DocumentReadRequest(input, BrowserReadOptions, hints: hints);
        if (LegacyOfficeClassifier.ReadIfCompoundFile(_documentCatalog, request) is { } compound)
            return compound.Result;

        using var probeStream = new MemoryStream(bytes, writable: false);
        DocumentCodecMatch? match = _documentCatalog.Select(probeStream, hints);

        if (match is null || !match.Codec.CanRead)
            throw new NotSupportedException("No readable document codec recognized '" + Path.GetExtension(name) + "'.");

        using var readStream = new MemoryStream(bytes, writable: false);
        return match.Codec.Read(readStream, BrowserReadOptions);
    }

    private DocumentWriteResult WriteDocument(string name, RichTextDocument document, out byte[] bytes)
    {
        if (document.PlainText.Length > MaximumTextCharacters || document.ParagraphCount > 10000)
            throw new NotSupportedException("This export exceeds the browser text or paragraph limit. The document is kept open.");
        string extension = Path.GetExtension(name).ToLowerInvariant();
        using var stream = new MemoryStream();
        var resources = DocumentConversionContextBuilder.Continuing(_resources, DocumentResourcePolicy.AllowOwnDocuments);
        document = _pictureEncoding.EncodeDecodedPictures(document, resources, out _);
        var options = new DocumentWriteOptions(resources: resources.Build());
        DocumentWriteResult result = extension switch
        {
            ".rtf" => RtfWriter.Write(document, stream, options),
            ".doc" => _documentCatalog.FindByExtension(".doc")!.Write(
                new DocumentWriteRequest(document, stream, options, requireAtomic: true, isStaged: true)),
            ".docx" => DocxWriter.Write(document, stream, options),
            ".odt" => OdtWriter.Write(document, stream, options),
            ".html" or ".htm" => HtmlWriter.Write(document, stream, options),
            ".md" or ".markdown" => MarkdownWriter.Write(document, stream, options),
            _ => throw new NotSupportedException("Unsupported save format '" + extension + "'. Use .rtf, .doc, .docx, .odt, .html, or .md."),
        };

        bytes = stream.ToArray();
        result = WriterSavePolicy.ReviewCharacterFormatting(extension, document, result);
        result = WriterSavePolicy.ReviewParagraphFormatting(_documentCatalog.FindByExtension(extension), document, bytes, result, BrowserReadOptions);
        if (extension == ".rtf" && bytes.Length <= MaximumFileBytes)
            return WriterSavePolicy.ReviewRtfLists(document, bytes, result, BrowserReadOptions);
        if (extension == ".docx" && bytes.Length <= MaximumFileBytes)
            return WriterSavePolicy.ReviewDocxNestedPictures(bytes, result);
        if ((extension is ".md" or ".markdown") && result.Status != DocumentResultStatus.Rejected)
        {
            result = WriterSavePolicy.ReviewMarkdownCapitalization(document, result);
            return new DocumentWriteResult(result.BytesWritten, result.Diagnostics.Concat(new[] {
                DocumentDiagnostic.Warning("writer.browser.markdown.subset", "Markdown preserves a supported text/emphasis/link subset. Underline, exact fonts and page layout may be omitted; original editing content is retained and existing unsaved changes are not cleared.")
            }), DocumentResultStatus.Partial, result.DestinationState);
        }
        return result;
    }

    private static string EnsureExtension(string name) =>
        Path.HasExtension(name) ? name : name + DefaultDocumentExtension;

    private static bool IsDocumentException(Exception ex) =>
        ex is IOException or InvalidDataException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException or System.Xml.XmlException;

    // ---- Font dialog ------------------------------------------------------------------------

    private void RefreshAdvancedCharacterFormatting()
    {
        if (_editor.Selection.IsEmpty)
            _formatCodesController.Refresh();
        RefreshUi();
    }

    private void ShowCharacterColor(RichEditCommand command) =>
        _dispatcher.Post(() => WriterFormattingDialog.ShowColor(_rootWindow, _host.ViewportSize, _editor, command, RefreshUi));

    private void ShowLinkEditor() =>
        _dispatcher.Post(() => WriterFormattingDialog.ShowLink(_rootWindow, _host.ViewportSize, _editor,
            url => BrowserInterop.OpenUrl(url.AbsoluteUri)));

    private void ShowFontDialog()
    {
        if (!_editor.GetCommandState(RichEditCommand.SetFont).IsEnabled)
        {
            _lastAction = "Font unavailable";
            RefreshUi();
            return;
        }

        var dialog = new StandardFontDialog
        {
            CanClose = false,
            PreferredSize = FontDialogPreferredSize,
            SelectedFont = CurrentEditorFont(),
            Underline = _editor.GetCommandState(RichEditCommand.Underline).IsToggled,
            Strikethrough = _editor.GetCommandState(RichEditCommand.Strikethrough).IsToggled,
            SampleText = "Broiler Writer font preview",
            TitleFont = new BFontStyle("Segoe UI", 14, BFontWeight.SemiBold),
            LabelFont = new BFontStyle("Segoe UI", 13),
        };
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind == UiDialogResultKind.Accepted)
                ApplySelectedFont(dialog.SelectedFont, dialog.Underline, dialog.Strikethrough);
        };

        dialog.ShowFontModal(_rootWindow, GetFontDialogPlacement());
        _lastAction = "Font dialog";
        RefreshUi();
    }

    private void ApplySelectedFont(BFontStyle font, bool underline, bool strikethrough)
    {
        // The dialog works in points and the editor in its own units.
        BFontStyle editorFont = font with { Size = BFontStyle.PointsToPixels(font.Size) };

        bool ran = _editor.ExecuteCommand(RichEditCommand.SetFont, editorFont);
        ran |= ApplyDecoration(RichEditCommand.Underline, underline);
        ran |= ApplyDecoration(RichEditCommand.Strikethrough, strikethrough);
        _lastAction = ran
            ? "Font: " + font.FamilyName + " " + font.Size.ToString("0.###", CultureInfo.InvariantCulture)
            : "Font unavailable";
        FocusEditor();
        RefreshUi();
    }

    /// <summary>
    /// Puts one decoration into the state the dialog settled on. The editor's commands toggle
    /// rather than set, so this asks what it is first and only runs the command when the two
    /// disagree — running it unconditionally would turn off the underline the dialog was asked to
    /// leave on.
    /// </summary>
    private bool ApplyDecoration(RichEditCommand command, bool wanted)
    {
        RichEditCommandState state = _editor.GetCommandState(command);
        if (!state.IsEnabled || state.IsToggled == wanted)
            return false;

        return _editor.ExecuteCommand(command);
    }

    private BFontStyle CurrentEditorFont()
    {
        InlineStyle style = _editor.CaretInlineStyle;
        return _editor.Font with
        {
            FamilyName = string.IsNullOrWhiteSpace(style.FontFamily) ? _editor.Font.FamilyName : style.FontFamily,
            // Points, because that is what a font dialog shows and what the
            // document stores; the editor's own fallback is in its units.
            Size = style.FontSize is > 0
                ? style.FontSize.Value
                : BFontStyle.PixelsToPoints(_editor.Font.Size),
            Weight = style.Bold ? BFontWeight.Bold : _editor.Font.Weight,
            Slant = style.Italic ? BFontSlant.Italic : _editor.Font.Slant,
        };
    }

    private BRect GetFontDialogPlacement()
    {
        BSize viewport = _host.ViewportSize;
        double width = FontDialogPreferredSize.Width;
        double height = FontDialogPreferredSize.Height;
        double x = Math.Max(12, (viewport.Width - width) / 2);
        double y = Math.Max(72, (viewport.Height - height) / 2);
        return new BRect(x, y, Math.Min(width, Math.Max(320, viewport.Width - 24)), Math.Min(height, Math.Max(220, viewport.Height - 84)));
    }

    private void ShowAbout()
    {
        FocusEditor();
        WriterAbout.Show(_rootWindow, _host.ViewportSize, typeof(BrowserWriterDemo).Assembly,
            url => BrowserInterop.OpenUrl(url.AbsoluteUri));
    }

    // ---- Input plumbing ---------------------------------------------------------------------

    private void RunClipboardOperation(string operation)
    {
        switch (_session.FocusedElement)
        {
            case StandardFormatCodeView formatCodes:
                if (StringComparer.OrdinalIgnoreCase.Equals(operation, "copy"))
                    formatCodes.CopySelection();
                break;
            case WriterPageLayout.PageLayoutContent:
                _ = operation switch
                {
                    "copy" => _editor.ExecuteCommand(RichEditCommand.Copy),
                    "cut" => _editor.ExecuteCommand(RichEditCommand.Cut),
                    "paste" => _editor.ExecuteCommand(RichEditCommand.Paste),
                    _ => false,
                };
                break;
            case StandardRichEdit richEdit:
                _ = operation switch
                {
                    "copy" => richEdit.ExecuteCommand(RichEditCommand.Copy),
                    "cut" => richEdit.ExecuteCommand(RichEditCommand.Cut),
                    "paste" => richEdit.ExecuteCommand(RichEditCommand.Paste),
                    _ => false,
                };
                break;
            case StandardEdit edit:
                _ = operation switch
                {
                    "copy" => edit.Copy(),
                    "cut" => edit.Cut(),
                    "paste" => edit.Paste(),
                    _ => false,
                };
                break;
        }
    }

    private InputEventHeader Header(InputDeviceId device, double timestampMilliseconds) =>
        new(device, new InputTimestamp((long)Math.Max(0, timestampMilliseconds * 1000), 1_000_000, "browser-performance"), ++_sequence);

    private void CleanupPointer(double timestampMilliseconds)
    {
        var outside = InputPoint.ClientDeviceIndependentPixels(-1, -1);
        _session.DispatchInput(UiInputEvent.FromMouseMove(new MouseMoveEvent(
            Header(PointerDevice, timestampMilliseconds), outside, _buttons, InputEventSource.Synthetic)));

        foreach ((MouseButtons flag, MouseButton button) in ButtonMap)
        {
            if ((_buttons & flag) == 0)
                continue;
            _session.DispatchInput(UiInputEvent.FromMouseButton(new MouseButtonEvent(
                Header(PointerDevice, timestampMilliseconds), outside, MouseButtons.None, button,
                MouseButtonTransition.Up, InputEventSource.Synthetic)));
        }

        _buttons = MouseButtons.None;
        if (_session.CapturedElement is UiElement captured)
            _session.ReleaseInputCapture(captured);
        _host.SetCursor(UiCursorShape.Arrow);
    }

    private void UpdateCursor(double x, double y)
    {
        UiElement? target = _session.HitTest(new BPoint(x, y));
        UiCursorShape cursor = target switch
        {
            IUiTextEditor or StandardFormatCodeView => UiCursorShape.Text,
            Broiler.UI.PrintPreview.Standard.StandardPrintPreview => UiCursorShape.Text,
            StandardButton or StandardMenu or StandardToggleButton or StandardSplitter => UiCursorShape.Hand,
            _ => UiCursorShape.Arrow,
        };
        _host.SetCursor(cursor);
    }

    private void PublishFrameState()
    {
        UiTextCaretInfo? caret = _host.CurrentCaret;
        bool focusedIsText = _session.FocusedElement is IUiTextEditor or StandardFormatCodeView;
        BrowserInterop.PublishFrame(
            _host.FrameIndex,
            caret is not null,
            caret?.Bounds.X ?? 0,
            caret?.Bounds.Y ?? 0,
            caret?.Bounds.Width ?? 0,
            caret?.Bounds.Height ?? 0,
            caret?.CaretIndex ?? 0,
            caret?.SelectionStart ?? 0,
            caret?.SelectionLength ?? 0,
            focusedIsText,
            _status.Text + " · " + _statusState.Text,
            darkTheme: false);
    }

    // ---- Status + seeding -------------------------------------------------------------------

    private void SeedDocument()
    {
        ReplaceDocument(() => _editor.SetPlainText(
            "Broiler Writer\n" +
            "This browser build uses a Broiler.UI window, a paginated document editor, and the direct-Canvas 2D backend.\n" +
            "Use the Edit and Format menus, or keyboard shortcuts such as Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+Z, and Ctrl+Y. Open and Save round-trip through the Broiler.Documents RTF, DOCX, ODT, HTML, and Markdown codecs."));

        RichTextPosition start = RichTextDocument.Start;
        RichTextPosition end = _editor.Document.ParagraphEnd(start);
        _editor.Selection = new RichTextRange(start, end);
        _editor.ExecuteCommand(RichEditCommand.Bold);
        _editor.Selection = RichTextRange.Caret(_editor.Document.End);
        _lastAction = "Ready";
    }

    private void ToggleFormattingCodes()
    {
        _content.IsFormatCodesVisible = !_content.IsFormatCodesVisible;
        if (_formatCodesMenuItem is not null)
            _formatCodesMenuItem.IsChecked = _content.IsFormatCodesVisible;

        if (!_content.IsFormatCodesVisible &&
            (_session.FocusedElement == _formatCodesView || _session.FocusedElement == _formatCodesSplitter))
        {
            FocusEditor();
        }
        else if (_content.IsFormatCodesVisible)
        {
            _formatCodesController.Refresh();
        }

        _lastAction = _content.IsFormatCodesVisible
            ? "Formatting Codes shown"
            : "Formatting Codes hidden";
        RefreshUi();
    }

    internal bool IsPaginationEnabled =>
        _pageEditor.IsPaginationEnabled;

    private UiElement EditorSurface =>
        _pageEditor.IsPaginationEnabled ? _pageEditor : _editor;

    private void FocusEditor()
    {
        _pageEditor.FocusEditor();
    }

    private void CycleFormattingCodesFocus(bool reverse)
    {
        UiElement? focused = _session.FocusedElement;
        if (!_content.IsFormatCodesVisible)
        {
            _session.SetFocus(focused == _menu ? EditorSurface : _menu);
            return;
        }

        UiElement next = reverse
            ? focused == EditorSurface ? _menu : focused == _menu ? _formatCodesView : EditorSurface
            : focused == EditorSurface ? _formatCodesView : focused == _formatCodesView ? _menu : EditorSurface;
        _session.SetFocus(next);
        _lastAction = "Focus moved with F6";
        RefreshUi();
    }

    private void RefreshUi()
    {
        _paneHeader.Text = WriterPictureInformation.Describe(_editor);
        _paneHeader.ToolTipText = _paneHeader.Text;
        foreach ((UiMenuItem item, RichEditCommand command) in _richEditMenuItems)
        {
            RichEditCommandState state = WriterCapitalization.GetState(_editor, command);
            item.IsEnabled = state.IsEnabled;
            if (item.IsCheckable)
                item.IsChecked = state.IsToggled;
        }

        bool fontEnabled = _editor.GetCommandState(RichEditCommand.SetFont).IsEnabled;
        if (_fontMenuItem is not null)
            _fontMenuItem.IsEnabled = fontEnabled;
        if (_fontToolbarButton is not null)
            _fontToolbarButton.IsEnabled = fontEnabled;

        foreach ((StandardButton button, RichEditCommand command) in _toolbarActionButtons)
            button.IsEnabled = _editor.GetCommandState(command).IsEnabled;

        foreach ((StandardToggleButton button, RichEditCommand command) in _toolbarToggleButtons)
        {
            RichEditCommandState state = _editor.GetCommandState(command);
            button.IsEnabled = state.IsEnabled;
            button.IsChecked = state.IsToggled;
        }

        if (_formatCodesMenuItem is not null)
            _formatCodesMenuItem.IsChecked = _content.IsFormatCodesVisible;

        foreach ((UiMenuItem item, double level) in _zoomMenuItems)
            item.IsChecked = WriterZoom.Same(level, _zoom);

        int zoomIndex = WriterZoom.IndexOf(_zoom);
        if (_zoomCombo is not null && zoomIndex >= 0)
            _zoomCombo.SelectIndex(zoomIndex);

        _status.Text = BuildStatusFacts();
        _statusState.Text = BuildStatusState();
        BrowserInterop.ScheduleFrame();
    }

    /// <summary>What the status line says on the left: what is in the document.</summary>
    private string BuildStatusFacts()
    {
        int paragraphs = _editor.Document.ParagraphCount;
        int chars = _editor.GetPlainText().Length;
        string paragraphText = paragraphs.ToString(CultureInfo.InvariantCulture) + (paragraphs == 1 ? " paragraph" : " paragraphs");
        string charText = chars.ToString(CultureInfo.InvariantCulture) + (chars == 1 ? " character" : " characters");
        string facts = paragraphText + " · " + charText;
        return _editor.Selection.IsEmpty ? facts : facts + " · selection";
    }

    /// <summary>
    /// What it says on the right: the state you are working in, and anything that went wrong.
    /// </summary>
    private string BuildStatusState()
    {
        string state = CurrentStyleText() + " · " + WriterZoom.Describe(_zoom);
        return _problem is null ? state : _problem + " · " + state;
    }

    /// <summary>What a document with no file behind it is called.</summary>
    private const string UntitledDocumentName = "Untitled document";

    /// <summary>The application's own name, which the page title ends with.</summary>
    private const string ApplicationName = "Broiler Writer";

    /// <summary>
    /// Names the document, and says whether it has unsaved changes. In a browser the page title is
    /// the caption, so that is where it goes.
    /// </summary>
    private void SetDocumentName(string? name, bool modified)
    {
        _problem = null;
        _documentName = string.IsNullOrWhiteSpace(name) ? UntitledDocumentName : name;
        _documentState.Replaced(modified);
        UpdateWindowTitle();
    }

    private void MarkModified()
    {
        // A load raises DocumentChanged exactly as a keystroke does.
        if (_replacingDocument > 0)
            return;

        _documentState.Changed();
        UpdateWindowTitle();
    }

    private void ReplaceDocument(Action replace)
    {
        _replacingDocument++;
        try
        {
            replace();
        }
        finally
        {
            _replacingDocument--;
        }
    }

    /// <summary>The page title: the document, then the application, with a dot for unsaved changes.</summary>
    internal string WindowTitle =>
        (_isModified ? "• " : string.Empty) + _documentName + " — " + ApplicationName;

    private void UpdateWindowTitle()
    {
        BrowserInterop.SetHasUnsavedChanges(_isModified);
        BrowserInterop.SetDocumentState(_documentName, _isModified, _documentState.Generation, _documentState.Revision);
        _rootWindow.Title = WindowTitle;
        BrowserInterop.SetTitle(WindowTitle);
    }

    private string CurrentStyleText()
    {
        InlineStyle style = _editor.CaretInlineStyle;
        var names = new List<string>();
        if (style.Bold) names.Add("bold");
        if (style.Italic) names.Add("italic");
        if (style.Underline) names.Add("underline");
        if (style.Strikethrough) names.Add("strike");
        if (style.Capitalization == TextCapitalization.AllCaps) names.Add("all caps");
        if (style.Capitalization == TextCapitalization.SmallCaps) names.Add("small caps");
        if (!string.IsNullOrWhiteSpace(style.FontFamily)) names.Add(style.FontFamily);
        if (style.FontSize is > 0) names.Add(style.FontSize.Value.ToString("0.###", CultureInfo.InvariantCulture));
        return names.Count == 0 ? "plain" : string.Join(" + ", names);
    }

    private static string FriendlyCommandName(RichEditCommand command) =>
        command switch
        {
            RichEditCommand.SelectAll => "Select all",
            RichEditCommand.ClearFormatting => "Clear formatting",
            RichEditCommand.AllCaps => "All caps",
            RichEditCommand.SmallCaps => "Small caps",
            RichEditCommand.AlignLeft => "Align left",
            RichEditCommand.AlignCenter => "Align center",
            RichEditCommand.AlignRight => "Align right",
            RichEditCommand.BulletList => "Bullet list",
            RichEditCommand.NumberedList => "Numbered list",
            RichEditCommand.SetFont => "Font",
            _ => command.ToString(),
        };

    private static MouseButton MapButton(int domButton) => domButton switch
    {
        0 => MouseButton.Left,
        1 => MouseButton.Middle,
        2 => MouseButton.Right,
        3 => MouseButton.X1,
        4 => MouseButton.X2,
        _ => MouseButton.None,
    };

    private static readonly (MouseButtons Flag, MouseButton Button)[] ButtonMap =
    [
        (MouseButtons.Left, MouseButton.Left),
        (MouseButtons.Right, MouseButton.Right),
        (MouseButtons.Middle, MouseButton.Middle),
        (MouseButtons.X1, MouseButton.X1),
        (MouseButtons.X2, MouseButton.X2),
    ];

    // ---- Layout -----------------------------------------------------------------------------
    /// <summary>
    /// The window's contents: menu, toolbar, document, the Formatting Codes panel, and the status
    /// line.
    /// </summary>
    /// <remarks>
    /// The document's name used to sit here as a large heading above the editor. It has moved to
    /// the title bar, which is where an application says what is open; repeating it inside the
    /// window cost a row of vertical space and said nothing the caption did not. The workspace
    /// starts directly under the toolbar now.
    ///
    /// Formatting Codes is a panel rather than a second editor that happens to be underneath one.
    /// It has a header naming it and a splitter drawn as its top edge, so it reads as something
    /// attached to the window rather than as a document that lost its frame - and when it is
    /// hidden, its header and splitter go with it and the document takes the whole space.
    /// </remarks>
    private sealed class WriterContent : UiElement
    {
        private const double Margin = 24;
        private const double ToolbarHeight = 40;
        private const double WorkspaceTop = 14;
        private const double StatusLabelHeight = 22;
        private double StatusHeight => _pageNavigation?.Visibility == UiVisibility.Visible ? 30 : StatusLabelHeight;
        private const double StatusGap = 12;
        private const double PaneHeaderHeight = 20;
        private const double MinWidth = 900;
        private const double MinHeight = 620;

        private readonly StandardMenu _menu;
        private readonly StandardToolbar _toolbar;
        private readonly UiElement _editor;
        private readonly StandardSplitter _formatCodesSplitter;
        private readonly StandardLabel _paneHeader;
        private readonly StandardFormatCodeView _formatCodesView;
        private readonly StandardLabel _status;
        private readonly StandardLabel _statusState;
        private readonly UiElement? _pageNavigation;
        private bool _isFormatCodesVisible = true;

        public WriterContent(
            StandardMenu menu,
            StandardToolbar toolbar,
            UiElement editor,
            StandardSplitter formatCodesSplitter,
            StandardLabel paneHeader,
            StandardFormatCodeView formatCodesView,
            StandardLabel status,
            StandardLabel statusState)
        {
            _menu = menu;
            _toolbar = toolbar;
            _editor = editor;
            _pageNavigation = (editor as WriterPageLayout.PageLayoutContent)?.StatusNavigation;
            if (_pageNavigation is not null)
                AddChild(_pageNavigation);
            _formatCodesSplitter = formatCodesSplitter;
            _paneHeader = paneHeader;
            _formatCodesView = formatCodesView;
            _status = status;
            _statusState = statusState;

            AddChild(_editor);
            AddChild(_formatCodesSplitter);
            AddChild(_paneHeader);
            AddChild(_formatCodesView);
            AddChild(_status);
            AddChild(_statusState);

            // Children paint in order. Keep command popups above the document.
            AddChild(_toolbar);
            AddChild(_menu);
        }

        public bool IsFormatCodesVisible
        {
            get => _isFormatCodesVisible;
            set
            {
                if (_isFormatCodesVisible == value)
                    return;
                _isFormatCodesVisible = value;
                UiVisibility visibility = value ? UiVisibility.Visible : UiVisibility.Collapsed;
                _formatCodesSplitter.Visibility = visibility;
                _paneHeader.Visibility = visibility;
                _formatCodesView.Visibility = visibility;
                Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render);
            }
        }

        /// <summary>The height the pane's own chrome takes above the code view, or zero when hidden.</summary>
        private double PaneChromeHeight =>
            _isFormatCodesVisible ? WriterFormatCodesLayout.SplitterThickness + PaneHeaderHeight : 0;

        protected override BSize MeasureCore(BSize availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? MinWidth : Math.Max(0, availableSize.Width);
            double height = double.IsInfinity(availableSize.Height) ? MinHeight : Math.Max(0, availableSize.Height);
            double contentWidth = Math.Max(0, width - (Margin * 2));

            _menu.Measure(new BSize(width, _menu.MenuBarHeight));
            _toolbar.Measure(new BSize(width, ToolbarHeight));
            _editor.Measure(new BSize(contentWidth, Math.Max(240, height - ChromeHeight())));
            if (_isFormatCodesVisible)
            {
                _formatCodesSplitter.Measure(new BSize(contentWidth, WriterFormatCodesLayout.SplitterThickness));
                _paneHeader.Measure(new BSize(contentWidth, PaneHeaderHeight));
                _formatCodesView.Measure(new BSize(contentWidth, Math.Max(WriterFormatCodesLayout.MinimumPaneHeight, height * 0.25)));
            }
            _pageNavigation?.Measure(new BSize(contentWidth, StatusHeight));
            _status.Measure(new BSize(contentWidth, StatusLabelHeight));
            _statusState.Measure(new BSize(contentWidth, StatusLabelHeight));

            return new BSize(width, height);
        }

        /// <summary>
        /// Everything above and below the workspace. Kept in one place because the editor's measure
        /// and the arrange pass have to agree about it, and they used to agree by both containing
        /// the number 182.
        /// </summary>
        private double ChromeHeight() =>
            _menu.MenuBarHeight + ToolbarHeight + WorkspaceTop + StatusGap + StatusHeight + (Margin * 2);

        protected override void ArrangeCore(BRect finalRect)
        {
            const double toolbarHeight = ToolbarHeight;
            _menu.Arrange(new BRect(finalRect.Left, finalRect.Top, finalRect.Width, _menu.MenuBarHeight));
            _toolbar.Arrange(new BRect(finalRect.Left, finalRect.Top + _menu.MenuBarHeight, finalRect.Width, toolbarHeight));

            double margin = Margin;
            double x = finalRect.Left + margin;
            double y = finalRect.Top + _menu.MenuBarHeight + toolbarHeight + WorkspaceTop;
            double width = Math.Max(0, finalRect.Width - (margin * 2));

            double statusTop = finalRect.Bottom - margin - StatusHeight;
            double workspaceHeight = Math.Max(0, statusTop - y - StatusGap);

            // The pane's header and splitter come out of the workspace before it is split, so the
            // ratio the splitter reports still means what it says about the two text surfaces.
            double splitHeight = Math.Max(0, workspaceHeight - PaneChromeHeight);
            WriterFormatCodesLayoutResult layout = WriterFormatCodesLayout.Calculate(
                splitHeight, _formatCodesSplitter.Value, _isFormatCodesVisible);

            _editor.Arrange(new BRect(x, y, width, layout.EditorHeight));
            if (_isFormatCodesVisible)
            {
                double splitterTop = y + layout.EditorHeight;
                _formatCodesSplitter.DragExtent = Math.Max(1, splitHeight);
                _formatCodesSplitter.Arrange(new BRect(x, splitterTop, width, layout.SplitterHeight));

                double headerTop = splitterTop + layout.SplitterHeight;
                _paneHeader.Arrange(new BRect(x, headerTop, width, PaneHeaderHeight));
                _formatCodesView.Arrange(new BRect(x, headerTop + PaneHeaderHeight, width, layout.PaneHeight));
            }

            double navigationWidth = _pageNavigation?.Visibility == UiVisibility.Visible
                ? Math.Min(width, _pageNavigation.DesiredSize.Width)
                : 0;
            double stateWidth = Math.Min(width - navigationWidth, _statusState.DesiredSize.Width);
            double navigationLeft = Math.Min(x + (width - navigationWidth) / 2,
                x + width - stateWidth - navigationWidth);
            double factsRight = navigationWidth > 0 ? navigationLeft : x + width - stateWidth;
            double factsWidth = Math.Max(0, factsRight - x - 16);
            double labelTop = statusTop + (StatusHeight - StatusLabelHeight) / 2;
            _status.Arrange(new BRect(x, labelTop, factsWidth, StatusLabelHeight));
            _statusState.Arrange(new BRect(x + width - stateWidth, labelTop, stateWidth, StatusLabelHeight));
            if (navigationWidth > 0)
                _pageNavigation!.Arrange(new BRect(navigationLeft, statusTop, navigationWidth, StatusHeight));
        }

        protected override void RenderCore(UiRenderContext context)
        {
            context.RenderList.FillRect(Bounds, WriterPalette.Canvas);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top, Bounds.Width, _menu.MenuBarHeight), WriterPalette.MenuSurface);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top + _menu.MenuBarHeight, Bounds.Width, 1), WriterPalette.MenuRule);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top + _menu.MenuBarHeight + ToolbarHeight, Bounds.Width, 1), WriterPalette.MenuRule);
            base.RenderCore(context);
        }
    }
}
