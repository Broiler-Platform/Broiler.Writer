using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Documents;
using Broiler.Documents.Docx;
using Broiler.Documents.FormatCodes;
using Broiler.Documents.Markdown;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;
using Broiler.Documents.Rtf;
using Broiler.Graphics;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.Menu.Standard;
using Broiler.UI.PrintDialog;
using Broiler.UI.PrintDialog.Standard;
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
using Broiler.Graphics.Imaging;
using Broiler.Documents.Resources;

namespace Broiler.Writer;

internal sealed class WriterApp : IDisposable
{
    private readonly WriterUiHost _host;
    private readonly Action _requestClose;
    private readonly Action? _requestOpenDocument;
    private readonly Action<string, bool, Action<bool>>? _requestSaveDocument;
    private readonly IUiPrintHost? _printHost;
    private readonly Action<Uri>? _openUrl;
    private readonly WriterDocumentChanges _documentChanges;
    private readonly bool _compactMode;
    private readonly UiSession _session;
    private readonly WriterUiDispatcher _uiDispatcher;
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
    private readonly WriterStatusBar _statusBar;
    private readonly Action<string>? _setWindowTitle;
    private readonly Action<bool>? _setTicking;
    private readonly StandardTooltip _tooltip;
    private readonly StandardTooltipController _tooltips;
    private bool _isTicking;

    /// <summary>The menu entry last said aloud, so that no key repeats it.</summary>
    private UiMenuItem? _saidMenuItem;

    /// <summary>What the menu was asked for, until it has closed.</summary>
    private Action? _chosenEntry;
    private bool _worksInCodes;
    private readonly WriterDocumentFormats _documentFormats;
    private readonly DocumentCodecCatalog _documentCatalog;
    private readonly UiFileDialogFilter[] _openDocumentFileFilters;
    private readonly UiFileDialogFilter[] _saveDocumentFileFilters;
    private readonly List<(UiMenuItem Item, RichEditCommand Command)> _richEditMenuItems = [];
    private readonly List<(StandardButton Button, RichEditCommand Command)> _toolbarActionButtons = [];
    private readonly List<(StandardToggleButton Button, RichEditCommand Command)> _toolbarToggleButtons = [];
    private readonly List<(UiMenuItem Item, double Zoom)> _zoomMenuItems = [];
    private StandardComboBox? _zoomCombo;
    private double _zoom = WriterZoom.Default;

    /// <summary>
    /// The shortcut whose key went down and has not come up yet. No head tells the Writer which
    /// key-downs are a held key repeating, so this is what keeps a held Ctrl+S to one save.
    /// </summary>
    private WriterShortcut? _heldShortcut;
    private UiMenuItem? _fontMenuItem;
    private UiMenuItem? _formatCodesMenuItem;
    private StandardButton? _fontToolbarButton;
    private string? _currentDocumentPath;
    private string _documentName = UntitledDocumentName;

    /// <summary>
    /// The document as the file behind it holds it, or null when no file is known to: a recovered
    /// draft, or a host's save that may have stopped half way.
    /// </summary>
    /// <remarks>
    /// The model is immutable and the editor's history keeps the documents themselves, so undoing
    /// back to a save brings back this very object, and a different edit made from the same point
    /// never does. Whether anything is unsaved is therefore whether the editor shows this object,
    /// whatever the change was: text, formatting, a table or a picture.
    /// </remarks>
    private RichTextDocument? _savedDocument;

    /// <summary>
    /// Which document is open, counted up each time another replaces it. A save that finishes
    /// late uses it to tell an edited document from a different one.
    /// </summary>
    private int _documentGeneration;

    /// <summary>Whether the caption currently carries the mark for unsaved changes.</summary>
    private bool _isMarkedModified;

    /// <summary>True from the moment the print dialog opens until its job has been handed over.</summary>
    private bool _printing;

    /// <summary>
    /// A finished print job waiting to be reported. The job ends on a worker thread, and the
    /// status line is the UI thread's, so the result is parked here and picked up by the next
    /// frame rather than shown from where it arrived.
    /// </summary>
    private Task<UiPrintResult>? _finishedPrint;

    /// <summary>
    /// Depth of the loads that are currently replacing the document wholesale. The editor raises
    /// DocumentChanged for a programmatic load exactly as it does for a keystroke, so without this
    /// every file would be marked modified the instant it finished opening.
    /// </summary>
    private int _replacingDocument;
    private readonly WriterFolders _folders = new();

    /// <summary>
    /// The decisions made about this document's pictures. Replaced when a
    /// document is opened, and added to when one is inserted, so a save writes
    /// exactly the resources this session decided on.
    /// </summary>
    private DocumentConversionContextBuilder _resources =
        new(DocumentResourcePolicy.AllowOwnDocuments);

    /// <summary>
    /// PNG encodings of the pictures an opened PDF left as decoded samples, made
    /// when a save needs them and kept for the next one.
    /// </summary>
    private readonly WriterPictureEncoding _pictureEncoding = new();
    private string _lastAction = "Ready";

    /// <summary>
    /// Shows the last thing that went wrong, until it is put right or dismissed. Kept apart from
    /// <see cref="_lastAction"/> because one is worth showing and the other is not: "Bold" is not
    /// worth a place on screen, and "Could not open report.docx" is. Deciding that by looking for
    /// words like "failed" in the action text was the first attempt, and it missed "Could not" -
    /// which is exactly the kind of thing sniffing prose gets wrong.
    /// </summary>
    private readonly WriterProblemBar _problemBar;

    /// <summary>
    /// What the last save, print or open came to, shown on the status line for as long as it is
    /// true: the next edit makes "Saved report.docx" yesterday's news.
    /// </summary>
    private string? _confirmation;
    private IReadOnlyList<DocumentDiagnostic> _lastReadDiagnostics = Array.Empty<DocumentDiagnostic>();
    private (string Name, IReadOnlyList<DocumentDiagnostic> Notes)? _lastSaveNotes;

    /// <summary>The prompt waiting for a document's password, or null when none is.</summary>
    private WriterPasswordPrompt? _passwordPrompt;
    private StandardDialog? _importReview;

    // The Writer opens files its user chose, so reading their pictures and
    // saving them again is what was asked for. The policy is stated here
    // rather than inherited, and a host with a different relationship to its
    // input would state a different one.
    private static readonly DocumentReadOptions OpenReadOptions =
        new(resourcePolicy: DocumentResourcePolicy.AllowOwnDocuments);
    private string _lastReadFileName = "this document";

    private static readonly BSize FileDialogPreferredSize = new(820, 520);
    private static readonly BSize FontDialogPreferredSize = new(560, 384);
    private static readonly BSize PrintDialogPreferredSize = new(760, 520);
    private static readonly UiFileDialogFilter[] OpenPictureFileFilters =
    [
        new("Images", "*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp", ".png"),
        new("PNG (*.png)", "*.png", ".png"),
        new("JPEG (*.jpg, *.jpeg)", "*.jpg;*.jpeg", ".jpg"),
        new("GIF (*.gif)", "*.gif", ".gif"),
        new("Bitmap (*.bmp)", "*.bmp", ".bmp"),
    ];

    /// <summary>The widest a freshly inserted picture is placed at, in editor units.</summary>
    private const double MaxInsertedPictureWidth = 420;

    /// <summary>What a document with no file behind it is called.</summary>
    private const string UntitledDocumentName = "Untitled document";

    /// <summary>The application's own name, which the window caption ends with.</summary>
    private const string ApplicationName = "Broiler Writer";

    /// <param name="printHost">
    /// How this head prints, or null where it cannot: File, Print and Ctrl+P are then
    /// unavailable rather than failing.
    /// </param>
    /// <param name="documentFormats">
    /// The formats this Writer offers. Null composes
    /// <see cref="WriterDocumentFormats.CreateDefault"/> — the RTF, DOCX, ODT,
    /// HTML and Markdown set every head carries. A head that carries more (the
    /// desktop heads register the PDF codec for opening) passes its own set here,
    /// which is what keeps that codec out of the heads that did not ask for it.
    /// </param>
    /// <param name="wakeUiThread">
    /// Makes the window call <see cref="RunPosted"/> soon, whether or not it is being drawn. It is
    /// called on any thread. Null where asking for a frame is enough, because every frame does it
    /// first.
    /// </param>
    public WriterApp(
        WriterUiHost host,
        Action requestClose,
        Action? requestOpenDocument = null,
        Action<string, bool, Action<bool>>? requestSaveDocument = null,
        bool compactMode = false,
        WriterDocumentFormats? documentFormats = null,
        Action<string>? setWindowTitle = null,
        Action<bool>? setTicking = null,
        IUiPrintHost? printHost = null,
        Action<Uri>? openUrl = null,
        Action? wakeUiThread = null)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _printHost = printHost;
        _openUrl = openUrl;
        _requestClose = requestClose ?? throw new ArgumentNullException(nameof(requestClose));
        _requestOpenDocument = requestOpenDocument;
        _requestSaveDocument = requestSaveDocument;
        _compactMode = compactMode;
        _setWindowTitle = setWindowTitle;
        _setTicking = setTicking;
        _documentFormats = documentFormats ?? WriterDocumentFormats.CreateDefault();
        _documentCatalog = _documentFormats.CreateOpenCatalog();
        _openDocumentFileFilters = _documentFormats.CreateOpenFilters();
        _saveDocumentFileFilters = _documentFormats.CreateSaveFilters();
        _uiDispatcher = new WriterUiDispatcher(wakeUiThread ?? _host.RequestInvalidate);
        _session = new StandardUiSessionBuilder()
            .WithDispatcher(_uiDispatcher)
            .Build(_host);

        _editor = new StandardRichEdit
        {
#if BROILER_SHARED_PARAGRAPH_COMPOSITION
            UseSharedParagraphComposition = true,
#endif
            ToolTipText = "Document editor",
            AccessibleName = WriterPageLayout.DocumentName,
            PreferredSize = new BSize(760, 520),
            PlaceholderText = "Start writing in Broiler Writer...",
            Font = new BFontStyle("Segoe UI", 17),
            Background = WriterPalette.Page,
            BorderColor = WriterPalette.EditorBorder,
            FocusRing = WriterPalette.Accent,

            // A hairline when the editor is not focused, and the accent only when it is. The
            // border used to be two pixels of blue whatever was happening, which made the frame
            // the loudest element in the window and left focus with nothing to announce itself
            // with. The page reads as paper against the darker canvas now, so the frame can be
            // almost nothing.
            BorderThickness = 1,
            FocusRingThickness = 1.6,
            CornerRadius = 4,
            HorizontalScrollPolicy = RichEditScrollPolicy.Auto,
            PaddingX = 18,
            PaddingY = 16,
        };
        _pageEditor = WriterPageLayout.CreateEditor(_editor);
        _pageEditor.PictureSelectionChanged += (_, _) =>
        {
            _formatCodesController?.RefreshSelection();
            RefreshUi();
        };
        _formatCodesView = new StandardFormatCodeView
        {
            ToolTipText = "Format codes inspector",
            PreferredSize = new BSize(760, 160),
            Font = new BFontStyle("Cascadia Mono", 14),
            Background = WriterPalette.FormatCodesSurface,
            Foreground = WriterPalette.Title,
            InlineCodeForeground = WriterPalette.FormatCodesInline,
            ParagraphCodeForeground = WriterPalette.FormatCodesParagraph,
            StructureCodeForeground = WriterPalette.FormatCodesStructure,
            EscapeForeground = WriterPalette.FormatCodesEscape,
            PendingForeground = WriterPalette.FormatCodesPending,
            BorderColor = WriterPalette.EditorBorder,
            FocusRing = WriterPalette.Accent,
            BorderThickness = 1,
            FocusRingThickness = 1.6,
            CornerRadius = 4,
        };
        _formatCodesSplitter = new StandardSplitter
        {
            ToolTipText = "Drag to resize format codes panel",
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
        // The document's name used to be a heading inside the window. It is in the title bar now,
        // where every other application puts it, so the workspace starts directly under the
        // toolbar and the name is not said twice.
        _paneHeader = new StandardLabel
        {
            ToolTipText = "Format codes inspector",
            Text = "Formatting Codes",
            Font = new BFontStyle("Segoe UI", 12, BFontWeight.SemiBold),
            Foreground = WriterPalette.Muted,
        };
        _statusBar = new WriterStatusBar(_pageEditor.StatusNavigation);

        _rootWindow = new StandardWindow
        {
            Title = "Broiler Writer",
            Background = WriterPalette.Canvas,
            BorderColor = WriterPalette.WindowBorder,
            ActiveBorderColor = WriterPalette.Accent,
            BorderThickness = 1,
        };
        // Icon buttons say nothing about themselves, so the shortcut and the name have to be
        // reachable by resting on one. The tooltip is an owned window of the root, drawn over
        // everything else, and deactivated because it is a label rather than somewhere to go.
        _tooltip = new StandardTooltip
        {
            Font = new BFontStyle("Segoe UI", 12),
            Background = WriterPalette.MenuPopup,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.EditorBorder,
        };
        _tooltips = new StandardTooltipController(_tooltip);
        _problemBar = new WriterProblemBar(compactMode, ShowProblemDetails, () => ShowProblem(null), FocusEditor);
        _content = new WriterContent(
            _menu,
            _toolbar,
            _problemBar,
            _pageEditor,
            _formatCodesSplitter,
            _paneHeader,
            _formatCodesView,
            _statusBar);
        if (compactMode)
            _content.IsFormatCodesVisible = false;
        _rootWindow.AddChild(_content);
        _rootWindow.OpenOwnedWindow(_tooltip, new BRect(0, 0, 1, 1));
        _tooltip.Deactivate();

        SeedDocument();
        UpdateWindowTitle();
        _formatCodesController = new WriterFormatCodesController(
            _editor, _formatCodesView, _session.Dispatcher);
        _session.AddRoot(_rootWindow);
        FocusEditor();
        _documentChanges = new WriterDocumentChanges(_rootWindow, () => _host.ViewportSize,
            () => IsModified, () => _documentName, SaveDocument);
        _rootWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            RequestClose();
        };

        _editor.SelectionChanged += (_, _) => RefreshUi();
        _editor.DocumentChanged += (_, _) =>
        {
            _confirmation = null;
            RefreshModifiedMark();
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
        _formatCodesController.GraphicsSelectionChanged += (_, _) =>
        {
            _pageEditor.Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
            RefreshUi();
        };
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

    public UiSession Session => _session;

    /// <summary>The document currently in the editor.</summary>
    internal RichTextDocument Document => _editor.Document;

    /// <summary>
    /// The diagnostics of the most recent read, kept so a document that opens
    /// unexpectedly blank can be explained rather than guessed at.
    /// </summary>
    internal IReadOnlyList<DocumentDiagnostic> LastReadDiagnostics => _lastReadDiagnostics;

    /// <summary>The prompt waiting for a document's password, or null when none is.</summary>
    internal WriterPasswordPrompt? PasswordPrompt => _passwordPrompt;
    internal StandardDialog? ImportReviewDialog => _importReview;

    /// <summary>The formats this Writer was composed with.</summary>
    internal WriterDocumentFormats DocumentFormats => _documentFormats;

    /// <summary>The most recent status-bar line, which is where a refused open is reported.</summary>
    internal string LastAction => _lastAction;

    /// <summary>What went wrong and is still shown, or null.</summary>
    internal string? Problem => _problemBar.Problem?.Text;

    /// <summary>Where it is shown, so a test can press what the user would.</summary>
    internal WriterProblemBar ProblemBar => _problemBar;

    /// <summary>The line along the bottom.</summary>
    internal WriterStatusBar StatusBar => _statusBar;

    /// <summary>What keeps the Formatting Codes pane in step with the document.</summary>
    internal WriterFormatCodesController FormatCodesController => _formatCodesController;

    /// <summary>The size the document is being read at, which nothing but the view depends on.</summary>
    internal double Zoom => _zoom;

    /// <summary>The menu bar, so a test can reach a command surface the user reaches by opening a menu.</summary>
    internal StandardMenu Menu => _menu;

    /// <summary>The toolbar, so a test can check that nothing on it is drawn past its edge.</summary>
    internal StandardToolbar Toolbar => _toolbar;

    /// <summary>The document surface, so a test can type into it and read back where it sits.</summary>
    internal StandardRichEdit Editor => _editor;

    /// <summary>True when this head can print, so File, Print and Ctrl+P are offered.</summary>
    internal bool CanPrint => _printHost is not null;

    /// <summary>True while a print dialog is open or its job is being handed to the printer.</summary>
    internal bool IsPrinting => _printing;

    public BRenderList RenderFrame()
    {
        RunPosted();
        ReportFinishedPrint();
        return _session.RenderFrame();
    }

    /// <summary>
    /// Does what other threads have asked of the window. Only the loop that draws it may call this.
    /// </summary>
    internal void RunPosted() => _uiDispatcher.RunPosted();

    public void Dispatch(UiInputEvent input)
    {
        input = WriterKeyNames.Normalize(input);
        RememberText(input);
        if (!IsDialogOpen && HandleZoomShortcut(input))
        {
            _host.RequestInvalidate();
            return;
        }

        if (AcceptsShortcuts && HandleFormattingCodesShortcut(input))
        {
            _host.RequestInvalidate();
            return;
        }

        if (HandleShortcut(input))
        {
            UpdateTooltip(input);
            _host.RequestInvalidate();
            return;
        }

        if (input.Kind == UiInputEventKind.KeyboardKey && AcceptsShortcuts &&
            WriterPrintShortcut.IsPrint(input.KeyName, input.NativeKeyCode, input.KeyModifiers, input.KeyTransition == KeyboardKeyTransition.Down))
        {
            ShowPrintDialog();
            _host.RequestInvalidate();
            return;
        }

        if (_session.FocusedElement == _editor && WriterTables.HandleTab(_editor, input))
            return;
        if (HandleClosedMenuKey(input) || WriterWindowInput.Dispatch(_session, input))
            _host.RequestInvalidate();

        RunChosenEntry();
        ReturnFromChrome(input);
        SayMenuSelection(input);
        UpdateTooltip(input);
    }

    /// <summary>A command of the menu as something that waits for the menu to close. See <see cref="RunAfterMenu"/>.</summary>
    private Action AfterMenu(Action action) => () => RunAfterMenu(action);

    /// <summary>
    /// Runs what a menu entry stands for once the menu is out of the way, and at once when no menu
    /// is open. The menu runs its entry while it is still open and puts the focus back where it was
    /// afterwards, which took the keyboard away from the dialog that had just come up, and left the
    /// dialog to hand it back to the menu.
    /// </summary>
    private void RunAfterMenu(Action action)
    {
        if (_menu is { IsOpen: true })
            _chosenEntry += action;
        else
            action();
    }

    private void RunChosenEntry()
    {
        if (_menu.IsOpen)
            return;

        Action? chosen = _chosenEntry;
        _chosenEntry = null;
        if (chosen is null)
            return;

        chosen();
        _host.RequestInvalidate();
    }

    /// <summary>
    /// The menu bar after F6, before a menu is open. The menu returns the focus to whatever had it
    /// when it opened, so that is made the text and not the bar itself, and Escape goes back there.
    /// </summary>
    private bool HandleClosedMenuKey(UiInputEvent input)
    {
        if (_session.FocusedElement != _menu || _menu.IsOpen || IsDialogOpen ||
            input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down)
        {
            return false;
        }

        if (input.IsKey(0x1B, "Escape"))
        {
            ReturnToText();
            return true;
        }

        if (!input.IsKey(0x28, "Down") && !input.IsKey(0x0D, "Enter") && !input.IsKey(0x20, "Space"))
            return false;

        ReturnToText();
        return _menu.OpenPopup();
    }

    /// <summary>
    /// Gives the keyboard back to the text once the mouse is done with something around it. A button
    /// takes the focus when it is pressed, and then held on to it: the next thing typed went nowhere.
    /// </summary>
    private void ReturnFromChrome(UiInputEvent input)
    {
        // Whatever is still open or being dragged has the input captured.
        if (input.Kind != UiInputEventKind.PointerButton || input.MouseButtonTransition != MouseButtonTransition.Up ||
            IsDialogOpen || _session.CapturedElement is not null || _session.FocusedElement is not { } focused)
        {
            return;
        }

        if (focused == _formatCodesSplitter || focused.IsDescendantOf(_toolbar) || focused.IsDescendantOf(_statusBar))
            ReturnToText();
        else if (focused == _formatCodesView || focused == EditorSurface)
            _worksInCodes = focused == _formatCodesView;
    }

    /// <summary>
    /// Notes which of the two texts is being worked on, for the way back from a menu or a button.
    /// F6 passes through the Formatting Codes on its way to the menu, which is not working in them.
    /// </summary>
    private void RememberText(UiInputEvent input)
    {
        bool isWork = input.Kind is UiInputEventKind.TextInput or UiInputEventKind.TextComposition ||
            (input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down && !input.IsKey(0x75, "F6"));
        if (isWork && _session.FocusedElement is { } focused && (focused == _formatCodesView || focused == EditorSurface))
            _worksInCodes = focused == _formatCodesView;
    }

    private void ReturnToText()
    {
        if (_worksInCodes && _content.IsFormatCodesVisible)
            _session.SetFocus(_formatCodesView);
        else
            FocusEditor();
    }

    /// <summary>
    /// Says which menu entry the keyboard has reached. Broiler.UI draws the entries of a menu bar
    /// but does not describe them, so without this a screen reader says "Menu bar" and then nothing,
    /// whatever the arrows do.
    /// </summary>
    private void SayMenuSelection(UiInputEvent input)
    {
        UiMenuItem? selected = _menu.IsOpen ? WriterAccessibleNames.SelectedIn(_menu) : null;
        if (ReferenceEquals(selected, _saidMenuItem))
            return;

        _saidMenuItem = selected;
        if (selected is not null && input.Kind is UiInputEventKind.KeyboardKey or UiInputEventKind.TextInput)
            _session.AnnounceStatus(_menu, WriterAccessibleNames.Describe(selected, isTopLevel: _menu.SelectedPath.Count == 1));
    }

    /// <summary>
    /// Lets a pending tooltip's delay advance. A host that only draws when something changed has
    /// to call this while <see cref="WantsTick"/> is true, or the delay never elapses.
    /// </summary>
    public void AnimationTick()
    {
        if (_tooltips.Tick())
            _host.RequestInvalidate();

        SyncTicking();
    }

    /// <summary>Whether anything is currently waiting on the clock rather than on input.</summary>
    public bool WantsTick => _tooltips.IsWaiting;

    /// <summary>
    /// Points the tooltip at whatever the pointer is resting on. Anything that is not a pointer
    /// move dismisses it: a click, a keystroke or a menu opening all mean the user has moved on.
    /// </summary>
    private void UpdateTooltip(UiInputEvent input)
    {
        bool changed = input.Kind == UiInputEventKind.PointerMove
            ? _tooltips.PointerMoved(input.Position)
            : _tooltips.Dismiss();

        SyncTicking();
        if (changed)
            _host.RequestInvalidate();
    }

    /// <summary>Tells the head to start or stop ticking, and only when the answer changes.</summary>
    private void SyncTicking()
    {
        bool wanted = _tooltips.IsWaiting;
        if (wanted == _isTicking)
            return;

        _isTicking = wanted;
        _setTicking?.Invoke(wanted);
    }

    public void Invalidate() => _host.RequestInvalidate();

    public bool LoadDocument(Stream stream, string displayName)
    {
        ArgumentNullException.ThrowIfNull(stream);
        displayName = string.IsNullOrWhiteSpace(displayName) ? "Untitled.rtf" : displayName;

        try
        {
            long start = stream.CanSeek ? stream.Position : 0;

            // The input replays the probed prefix ahead of the rest, so a stream
            // the host cannot rewind is still probed and read exactly once.
            using DocumentInput input = DocumentInput.FromStream(stream);
            DocumentCodecSelection selection = ReadDocument(displayName, input);
            if (!MayReplaceDocument(selection.Result))
            {
                // The caller's stream may be gone by the time a password is
                // typed, so one that can be rewound is copied now and read again
                // from the copy. One that cannot is refused as it always was.
                if (PasswordNeed(selection) is { } need && CopyForRetry(stream, start) is { } reopen)
                    AskForPassword(displayName, selection.Match!, need.Support, need.Reason, reopen, CommitOpened);
                else
                    FailOpen(DescribeRefusedOpen(Path.GetFileName(displayName), selection));

                RefreshUi();
                return false;
            }

            if (ReviewPartialOpen(displayName, selection, CommitOpened))
                return false;
            CommitOpened(displayName, selection);
            RefreshUi();
            return true;
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            FailOpen("Open failed: " + ex.Message);
            RefreshUi();
            return false;
        }
    }

    public bool WriteDocument(Stream stream, string displayName, bool updateIdentity = true)
    {
        ArgumentNullException.ThrowIfNull(stream);
        displayName = string.IsNullOrWhiteSpace(displayName) ? "Untitled.rtf" : displayName;

        try
        {
            RichTextDocument document = BeginSave();
            DocumentWriteResult result = WriteDocument(displayName, document, out byte[] bytes);
            WriterSavePolicy.EnsureComplete(result);
            stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
            if (updateIdentity)
            {
                _lastSaveNotes = result.Diagnostics.Count == 0 ? null : (Path.GetFileName(displayName), result.Diagnostics);
                FinishReviewedSave(new WriterPreparedSave(displayName, document, _documentGeneration, bytes, result));
            }
            return true;
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            FailSave(ex.Message, path: null, retry: null, ShowSaveDialog);
            return false;
        }
    }

    internal void WriteRecoveryCheckpoint(string path)
    {
        RichTextDocument document = _pictureEncoding.EncodeDecodedPictures(_editor.Document, _resources, out _);
        var candidate = WriterRecoveryCheckpoint.Capture(document,
            new DocumentWriteOptions(resources: _resources.Build()), CreateRecoveryReadOptions());
        WriterSavePolicy.CommitFile(path, candidate.Bytes);
    }

    internal void RestoreRecoveryCheckpoint(string path, bool legacyRtf)
    {
        var options = CreateRecoveryReadOptions();
        using FileStream input = File.OpenRead(path);
        if (input.Length > options.Limits.MaxDocumentBytes)
            throw new InvalidDataException("The recovery file exceeds the size limit.");
        byte[] bytes = new byte[(int)input.Length];
        input.ReadExactly(bytes);

        string format = !legacyRtf && WriterRecoveryCheckpoint.IsDocx(bytes)
            ? WriterRecoveryCheckpoint.DocxV1
            : WriterRecoveryCheckpoint.Rtf;
        DocumentReadResult result = WriterRecoveryCheckpoint.Read(format, bytes, options);
        if (!WriterDocumentLoadPolicy.MayReplace(result, rejectLimits: true) ||
            (!legacyRtf && result.Status != DocumentResultStatus.Success))
            throw new InvalidDataException("The recovery file could not be restored.");

        _currentDocumentPath = null;
        _lastReadDiagnostics = result.Diagnostics;
        _lastReadFileName = "Recovered draft";
        _resources = DocumentConversionContextBuilder.Continuing(result.Resources, DocumentResourcePolicy.AllowOwnDocuments);
        ReplaceDocument(() =>
        {
            _editor.Document = result.Document;
            _editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        });
        // The checkpoint is the Writer's own, so nothing the user saved holds this draft yet.
        _savedDocument = null;
        SetDocumentName(_lastReadFileName);
        ShowProblem(null);
        _lastAction = "Recovered draft";
        FocusEditor();
        RefreshUi();
    }

    private static DocumentReadOptions CreateRecoveryReadOptions() =>
        new(resourcePolicy: DocumentResourcePolicy.AllowOwnDocuments);

    /// <summary>
    /// Reports a host failure opening or closing a save stream. The host writes straight into the
    /// file, so what the file holds now is not known to be any revision of the document.
    /// </summary>
    public void ReportSaveFailure(string message)
    {
        _savedDocument = null;
        RefreshModifiedMark();
        FailSave(message, _currentDocumentPath, SaveDocument, ShowSaveDialog);
    }

    private void FailSave(string message, string? path, Action? retry, Action chooseAnother) =>
        ShowProblem(new WriterProblem(WriterTask.Save, "Save failed: " + message)
        {
            Path = path,
            Retry = retry,
            ChooseAnother = chooseAnother,
        });

    private void FailOpen(string text, string? path = null, Action? retry = null) =>
        ShowProblem(new WriterProblem(WriterTask.Open, text)
        {
            Path = path,
            Retry = retry,
            ChooseAnother = ShowOpenDialog,
        });

    /// <summary>
    /// Shows a problem, or takes away the one being shown. It is said aloud here and nowhere else,
    /// so a screen reader hears it once however often the window is drawn.
    /// </summary>
    private void ShowProblem(WriterProblem? problem)
    {
        _problemBar.Problem = problem;
        if (problem is not null)
        {
            _confirmation = null;
            _lastAction = problem.Text;
            _session.AnnounceStatus(_problemBar, problem.Text);
        }

        RefreshUi();
    }

    /// <summary>Takes a problem away because what it was about has now worked.</summary>
    private void Resolve(WriterTask task)
    {
        if (_problemBar.Problem?.Task == task)
            ShowProblem(null);
    }

    private void ShowProblemDetails(WriterProblem problem)
    {
        WriterNotes.CreateProblemDialog(problem).ShowModal(_rootWindow, GetFontDialogPlacement());
        RefreshUi();
    }

    /// <summary>Says on the status line that something worked, and says it aloud.</summary>
    private void Confirm(string text)
    {
        _lastAction = _confirmation = text;
        RefreshUi();
        _session.AnnounceStatus(_statusBar, text);
    }

    /// <summary>
    /// <paramref name="retry"/> when trying again could go differently. A disk makes room and a
    /// drive comes back; a name nobody can write stays one.
    /// </summary>
    private static Action? RetryAfter(Exception error, Action retry) =>
        error is IOException or UnauthorizedAccessException ? retry : null;

    public void Dispose()
    {
        _formatCodesController.Dispose();
        _session.Dispose();
    }

    private StandardMenu CreateMenu()
    {
        var dispatcher = new StandardCommandDispatcher();
        dispatcher.Add(new StandardCommand("file.new", AfterMenu(NewDocument)));
        dispatcher.Add(new StandardCommand("file.open", AfterMenu(ShowOpenDialog)));
        dispatcher.Add(new StandardCommand("file.save", AfterMenu(SaveDocument)));
        dispatcher.Add(new StandardCommand("file.save-as", AfterMenu(ShowSaveDialog)));
        dispatcher.Add(new StandardCommand("file.print", AfterMenu(ShowPrintDialog), () => _printHost is not null && !_printing));
        dispatcher.Add(new StandardCommand("file.exit", AfterMenu(RequestClose)));
        dispatcher.Add(new StandardCommand("insert.picture", AfterMenu(ShowInsertPictureDialog)));
        dispatcher.Add(new StandardCommand("view.formatting-codes", ToggleFormattingCodes));
        dispatcher.Add(new StandardCommand("view.zoom.in", () => StepZoom(WriterZoomStep.In)));
        dispatcher.Add(new StandardCommand("view.zoom.out", () => StepZoom(WriterZoomStep.Out)));
        dispatcher.Add(new StandardCommand("view.zoom.reset", () => StepZoom(WriterZoomStep.Reset)));
        AddZoomLevelCommands(dispatcher);
        AddFormatCodeCommands(dispatcher);
        dispatcher.Add(new StandardCommand("format.text-color", AfterMenu(() => ShowCharacterColor(RichEditCommand.SetForeground)),
            () => _editor.GetCommandState(RichEditCommand.SetForeground).IsEnabled));
        dispatcher.Add(new StandardCommand("format.highlight", AfterMenu(() => ShowCharacterColor(RichEditCommand.SetBackground)),
            () => _editor.GetCommandState(RichEditCommand.SetBackground).IsEnabled));
        dispatcher.Add(new StandardCommand("format.link", AfterMenu(ShowLinkEditor),
            () => _editor.GetCommandState(RichEditCommand.InsertText).IsEnabled));
        dispatcher.Add(new StandardCommand("format.font", AfterMenu(ShowFontDialog), () => _editor.GetCommandState(RichEditCommand.SetFont).IsEnabled));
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
        AddRichEditCommand(dispatcher, "paragraph.justify", RichEditCommand.AlignJustify);
        AddRichEditCommand(dispatcher, "paragraph.bullets", RichEditCommand.BulletList);
        AddRichEditCommand(dispatcher, "paragraph.numbered", RichEditCommand.NumberedList);
        AddRichEditCommand(dispatcher, "paragraph.indent", RichEditCommand.Indent);
        AddRichEditCommand(dispatcher, "paragraph.outdent", RichEditCommand.Outdent);

        var file = new UiMenuItem("file", "File") { AccessKey = 'F' };
        file.Children.Add(ShortcutItem("new", "New document", WriterShortcuts.New, 'N'));
        file.Children.Add(ShortcutItem("open", "Open...", WriterShortcuts.Open, 'O'));
        file.Children.Add(new UiMenuItem("save-separator", "") { IsSeparator = true });
        file.Children.Add(ShortcutItem("save", "Save", WriterShortcuts.Save, 'S'));
        file.Children.Add(ShortcutItem("save-as", "Save as...", WriterShortcuts.SaveAs, 'A'));
        file.Children.Add(new UiMenuItem("print-separator", "") { IsSeparator = true });
        file.Children.Add(new UiMenuItem("page-layout", "Page Layout...") { CommandName = "view.page-layout" });
        var pageSetup = new UiMenuItem("page-setup", "Page setup") { AccessKey = 'U' };
        WriterFormattingDialog.AddPageStructureCommands(dispatcher, pageSetup, _editor, () => _rootWindow,
            () => _host.ViewportSize, RunAfterMenu);
        file.Children.Add(pageSetup);
        file.Children.Add(new UiMenuItem("print", "Print...") { CommandName = "file.print", AccessKey = 'P', Accelerator = "Ctrl+P" });
        file.Children.Add(new UiMenuItem("exit-separator", "") { IsSeparator = true });
        file.Children.Add(new UiMenuItem("exit", "Exit") { CommandName = "file.exit", AccessKey = 'X' });

        var edit = new UiMenuItem("edit", "Edit") { AccessKey = 'E' };
        edit.Children.Add(RichEditItem("undo", "Undo", "edit.undo", RichEditCommand.Undo, 'U', accelerator: "Ctrl+Z"));
        edit.Children.Add(RichEditItem("redo", "Redo", "edit.redo", RichEditCommand.Redo, 'R', accelerator: "Ctrl+Y"));
        edit.Children.Add(new UiMenuItem("clipboard-separator", "") { IsSeparator = true });
        edit.Children.Add(RichEditItem("cut", "Cut", "edit.cut", RichEditCommand.Cut, 'T', accelerator: "Ctrl+X"));
        edit.Children.Add(RichEditItem("copy", "Copy", "edit.copy", RichEditCommand.Copy, 'C', accelerator: "Ctrl+C"));
        edit.Children.Add(RichEditItem("paste", "Paste", "edit.paste", RichEditCommand.Paste, 'P', accelerator: "Ctrl+V"));
        edit.Children.Add(new UiMenuItem("selection-separator", "") { IsSeparator = true });
        edit.Children.Add(RichEditItem("select-all", "Select all", "edit.select-all", RichEditCommand.SelectAll, 'A', accelerator: "Ctrl+A"));

        var format = new UiMenuItem("format", "Format") { AccessKey = 'O' };
        _fontMenuItem = new UiMenuItem("font", "Font...") { CommandName = "format.font", AccessKey = 'F' };
        format.Children.Add(_fontMenuItem);
        format.Children.Add(new UiMenuItem("styles-separator", "") { IsSeparator = true });
        format.Children.Add(RichEditItem("bold", "Bold", "format.bold", RichEditCommand.Bold, 'B', checkable: true, accelerator: "Ctrl+B"));
        format.Children.Add(RichEditItem("italic", "Italic", "format.italic", RichEditCommand.Italic, 'I', checkable: true, accelerator: "Ctrl+I"));
        format.Children.Add(RichEditItem("underline", "Underline", "format.underline", RichEditCommand.Underline, 'U', checkable: true, accelerator: "Ctrl+U"));
        format.Children.Add(RichEditItem("strike", "Strikethrough", "format.strike", RichEditCommand.Strikethrough, 'S', checkable: true));
        format.Children.Add(RichEditItem("all-caps", "All caps", "format.all-caps", RichEditCommand.AllCaps, 'A', checkable: true));
        format.Children.Add(RichEditItem("small-caps", "Small caps", "format.small-caps", RichEditCommand.SmallCaps, 'M', checkable: true));
        WriterAdvancedCharacterFormatting.AddFormattingItems(dispatcher, format, _editor, RefreshAdvancedCharacterFormatting,
            AfterMenu(() => WriterFormattingDialog.ShowLanguage(_rootWindow, _host.ViewportSize, _editor, RefreshAdvancedCharacterFormatting)));
        format.Children.Add(new UiMenuItem("color-separator", "") { IsSeparator = true });
        format.Children.Add(new UiMenuItem("text-color", "Text color...") { CommandName = "format.text-color" });
        format.Children.Add(new UiMenuItem("highlight", "Highlight...") { CommandName = "format.highlight" });
        format.Children.Add(new UiMenuItem("link", "Link...") { CommandName = "format.link" });
        format.Children.Add(new UiMenuItem("clear-separator", "") { IsSeparator = true });
        format.Children.Add(RichEditItem("clear", "Clear formatting", "format.clear", RichEditCommand.ClearFormatting, 'C'));

        format.Children.Add(new UiMenuItem("insert-separator", "") { IsSeparator = true });
        format.Children.Add(new UiMenuItem("picture", "Insert picture...")
        {
            CommandName = "insert.picture",
            AccessKey = 'R',
        });

        format.Children.Add(new UiMenuItem("codes-separator", "") { IsSeparator = true });
        var insertCode = new UiMenuItem("insert-code", "Insert Code") { AccessKey = 'D' };
        insertCode.Children.Add(new UiMenuItem("code-bold", "Bold") { CommandName = "formatcodes.insert.bold" });
        insertCode.Children.Add(new UiMenuItem("code-italic", "Italic") { CommandName = "formatcodes.insert.italic" });
        insertCode.Children.Add(new UiMenuItem("code-underline", "Underline") { CommandName = "formatcodes.insert.underline" });
        insertCode.Children.Add(new UiMenuItem("code-strike", "Strikethrough") { CommandName = "formatcodes.insert.strike" });
        insertCode.Children.Add(new UiMenuItem("code-all-caps", "All caps") { CommandName = "formatcodes.insert.all-caps" });
        insertCode.Children.Add(new UiMenuItem("code-small-caps", "Small caps") { CommandName = "formatcodes.insert.small-caps" });
        insertCode.Children.Add(new UiMenuItem("breaks-separator", "") { IsSeparator = true });
        insertCode.Children.Add(new UiMenuItem("code-tab", "Tab") { CommandName = "formatcodes.insert.tab" });
        insertCode.Children.Add(new UiMenuItem("code-line-break", "Soft line break") { CommandName = "formatcodes.insert.line-break" });
        insertCode.Children.Add(new UiMenuItem("code-paragraph-break", "Paragraph break") { CommandName = "formatcodes.insert.paragraph-break" });
        // Last of the three breaks, and the largest. The pane has always drawn
        // [Page Break] and offered to delete one; this is where a document gets
        // to state one in the first place.
        insertCode.Children.Add(new UiMenuItem("code-page-break", "Page break") { CommandName = "formatcodes.insert.page-break" });
        insertCode.Children.Add(new UiMenuItem("graphics-separator", "") { IsSeparator = true });
        insertCode.Children.Add(new UiMenuItem("code-picture", "Picture...") { CommandName = "formatcodes.insert.picture" });
        insertCode.Children.Add(new UiMenuItem("code-shape", "Shape or text box...") { CommandName = "formatcodes.insert.shape" });
        format.Children.Add(insertCode);
        format.Children.Add(new UiMenuItem("remove-code", "Remove selected code")
        {
            CommandName = "formatcodes.remove-code",
        });

        var paragraph = new UiMenuItem("paragraph", "Paragraph") { AccessKey = 'P' };
        paragraph.Children.Add(RichEditItem("left", "Align left", WriterShortcuts.AlignLeft.CommandName, RichEditCommand.AlignLeft, 'L', checkable: true, WriterShortcuts.AlignLeft.Gesture));
        paragraph.Children.Add(RichEditItem("center", "Align center", WriterShortcuts.AlignCenter.CommandName, RichEditCommand.AlignCenter, 'C', checkable: true, WriterShortcuts.AlignCenter.Gesture));
        paragraph.Children.Add(RichEditItem("right", "Align right", WriterShortcuts.AlignRight.CommandName, RichEditCommand.AlignRight, 'R', checkable: true, WriterShortcuts.AlignRight.Gesture));
        paragraph.Children.Add(RichEditItem("justify", "Justify", WriterShortcuts.Justify.CommandName, RichEditCommand.AlignJustify, 'J', checkable: true, WriterShortcuts.Justify.Gesture));
        paragraph.Children.Add(new UiMenuItem("lists-separator", "") { IsSeparator = true });
        paragraph.Children.Add(RichEditItem("bullets", "Bullets", "paragraph.bullets", RichEditCommand.BulletList, 'B', checkable: true));
        paragraph.Children.Add(RichEditItem("numbered", "Numbered", "paragraph.numbered", RichEditCommand.NumberedList, 'N', checkable: true));
        paragraph.Children.Add(new UiMenuItem("indent-separator", "") { IsSeparator = true });
        paragraph.Children.Add(RichEditItem("indent", "Indent", "paragraph.indent", RichEditCommand.Indent, 'I'));
        paragraph.Children.Add(RichEditItem("outdent", "Outdent", "paragraph.outdent", RichEditCommand.Outdent, 'O'));
        paragraph.Children.Add(new UiMenuItem("properties-separator", "") { IsSeparator = true });
        WriterFormattingDialog.AddParagraphCommands(dispatcher, paragraph, _editor, () => _rootWindow,
            () => _host.ViewportSize, RunAfterMenu);
        format.Children.Add(new UiMenuItem("paragraph-separator", "") { IsSeparator = true });
        format.Children.Add(paragraph);

        var view = new UiMenuItem("view", "View") { AccessKey = 'V' };
        _formatCodesMenuItem = new UiMenuItem("formatting-codes", "Formatting Codes")
        {
            CommandName = "view.formatting-codes",
            Accelerator = "Ctrl+Shift+F3",
            AccessKey = 'F',
            IsCheckable = true,
            IsChecked = true,
        };
        view.Children.Add(_formatCodesMenuItem);
        WriterPageLayout.AddPaginationMenu(dispatcher, view, _pageEditor, RefreshUi);
        dispatcher.Add(new StandardCommand("view.page-layout", AfterMenu(() =>
            WriterPageLayout.Show(_rootWindow, _host.ViewportSize, _editor, _editor.Font.FamilyName))));
        WriterAdvancedCharacterFormatting.AddViewItem(dispatcher, view, _editor, RefreshUi);
        dispatcher.Add(new StandardCommand("view.notes", AfterMenu(ShowEditingViewNotes)));
        view.Children.Add(new UiMenuItem("zoom-separator", "") { IsSeparator = true });
        view.Children.Add(new UiMenuItem("zoom-in", "Zoom in") { CommandName = "view.zoom.in", AccessKey = 'I' });
        view.Children.Add(new UiMenuItem("zoom-out", "Zoom out") { CommandName = "view.zoom.out", AccessKey = 'O' });
        view.Children.Add(new UiMenuItem("zoom-reset", "Actual size") { CommandName = "view.zoom.reset", AccessKey = 'A' });
        view.Children.Add(CreateZoomMenu());

        view.Children.Add(new UiMenuItem("notes-separator", "") { IsSeparator = true });
        view.Children.Add(new UiMenuItem("view-notes", "Editing view notes...") { CommandName = "view.notes" });

        var help = new UiMenuItem("help", "Help") { AccessKey = 'H' };
        help.Children.Add(new UiMenuItem("notes", "Notes for this document...") { CommandName = "help.notes", AccessKey = 'N' });
        dispatcher.Add(new StandardCommand("help.notes", AfterMenu(ShowDocumentNotes), () => _lastReadDiagnostics.Count > 0));
        help.Children.Add(new UiMenuItem("save-notes", "Last save notes...") { CommandName = "help.save-notes" });
        dispatcher.Add(new StandardCommand("help.save-notes", AfterMenu(ShowSaveNotes), () => _lastSaveNotes is not null));
        help.Children.Add(new UiMenuItem("about-separator", "") { IsSeparator = true });
        help.Children.Add(new UiMenuItem("about", "About Broiler Writer") { CommandName = "help.about", AccessKey = 'A' });
        dispatcher.Add(new StandardCommand("help.about", AfterMenu(ShowAbout)));

        var menu = new StandardMenu
        {
            AccessibleName = "Menu bar",
            PresentationMode = UiMenuPresentationMode.MenuBar,
            PreferredSize = new BSize(360, _compactMode ? 40 : 30),
            MenuBarHeight = _compactMode ? 40 : 30,
            ItemHeight = _compactMode ? 44 : 28,
            PopupWidth = 210,
            Font = new BFontStyle("Segoe UI", 14),
            Background = WriterPalette.MenuSurface,
            PopupBackground = WriterPalette.MenuPopup,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.EditorBorder,
            SelectedBackground = WriterPalette.MenuSelected,
            CommandDispatcher = dispatcher,
        };
        var table = WriterFormattingDialog.CreateTableMenu(dispatcher, _editor, () => _rootWindow,
            () => _host.ViewportSize, RunAfterMenu);
        var graphics = WriterFormattingDialog.CreateGraphicsMenu(dispatcher, _editor, () => _rootWindow,
            () => _host.ViewportSize, action => RunAfterMenu(() =>
            {
                action();
                _formatCodesController?.RefreshSelection();
                _pageEditor.Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
                RefreshUi();
            }));
        menu.SetItems([file, edit, format, view, table, graphics, help]);
        return menu;
    }

    /// <summary>
    /// One command per level on the ladder, named after the percentage it
    /// selects. The menu and the toolbar both go through these rather than
    /// setting the zoom themselves, so every way of choosing 150% is the same
    /// way.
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

    /// <summary>
    /// The ladder as a checkable submenu. It offers the levels and says which one
    /// the document is being read at, which is the half of it a menu can do that
    /// Zoom in and Zoom out cannot.
    /// </summary>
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

    /// <summary>
    /// The toolbar's zoom picker. It shows the level the document is being read
    /// at and drops down the whole ladder, which is the one control that answers
    /// "what am I looking at" without opening a menu.
    /// </summary>
    private StandardComboBox CreateZoomCombo()
    {
        var combo = new StandardComboBox
        {
            ToolTipText = "Zoom level",
            PreferredSize = new BSize(74, _compactMode ? 40 : 30),
            MaxDropDownItems = WriterZoom.Levels.Count,
            ItemHeight = _compactMode ? 40 : 26,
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
        WriterAccessibleNames.NameWithValue(combo, "Zoom");
        return combo;
    }

    /// <summary>
    /// Reads the document at <paramref name="zoom"/>. The editor is where the
    /// number lives; the menu, the picker and the status line are told from here,
    /// so none of them can disagree with what is on screen.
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
        dispatcher.Add(new StandardCommand("formatcodes.insert.picture", AfterMenu(ShowInsertPictureDialog),
            () => _editor.IsEnabled && !_editor.IsReadOnly));
        dispatcher.Add(new StandardCommand("formatcodes.insert.shape",
            AfterMenu(() => WriterFormattingDialog.ShowInsertShapeDialog(_rootWindow, _host.ViewportSize, _editor)),
            () => _editor.IsEnabled && !_editor.IsReadOnly));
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
        FormatCodeToken? token = _formatCodesView.CurrentToken;
        if (token?.EditDescriptor is null && _formatCodesView.HasSelection && _formatCodesController.Projection is { } projection)
        {
            int start = _formatCodesView.SelectionStart;
            foreach (FormatCodeToken candidate in projection.Tokens)
            {
                if (candidate.ProjectedStart <= start && start < candidate.ProjectedStart + candidate.ProjectedLength)
                {
                    token = candidate;
                    break;
                }
            }
        }
        if (token is not null)
            _formatCodesController.RemoveTokenFormatting(token);
        _lastAction = _formatCodesController.Status;
        RefreshUi();
    }

    /// <summary>
    /// The side of an icon button. Square, because there is no caption to make it wider, and a
    /// row of squares is what stops the bar reading as a row of form buttons.
    /// </summary>
    private double IconButtonExtent => _compactMode ? 40 : 30;

    /// <summary>The icon inside that button. A touch bar gets a larger one along with a larger button.</summary>
    private double IconExtent => _compactMode ? 22 : 16;

    private StandardToolbar CreateToolbar()
    {
        var toolbar = new StandardToolbar
        {
            ToolTipText = "Document actions toolbar",
            Title = "Document toolbar",
            PreferredSize = new BSize(0, _compactMode ? 50 : 40),
            Orientation = UiToolbarOrientation.Horizontal,
            Padding = 5,
            Spacing = 3,

            // Groups are opened with space rather than with rules. The bar has seven of them, and
            // seven drawn lines across it would be the heaviest thing in the window.
            GroupExtent = _compactMode ? 12 : 9,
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
        StandardButton newButton = ToolbarAction("New", WriterShortcuts.New.Describe("New document"), NewDocument, WriterIcons.NewDocument);
        StandardButton openButton = ToolbarAction("Open", WriterShortcuts.Open.Describe("Open..."), ShowOpenDialog, WriterIcons.OpenDocument);
        StandardButton saveButton = ToolbarAction("Save", WriterShortcuts.Save.Describe("Save"), SaveDocument, WriterIcons.Save);
        StandardButton saveAsButton = ToolbarAction("Save as", WriterShortcuts.SaveAs.Describe("Save as..."), ShowSaveDialog, WriterIcons.SaveAs);
        StandardButton undoButton = ToolbarCommand("Undo", "Undo (Ctrl+Z)", RichEditCommand.Undo, WriterIcons.Undo);
        StandardButton redoButton = ToolbarCommand("Redo", "Redo (Ctrl+Y)", RichEditCommand.Redo, WriterIcons.Redo);

        // Font and the zoom level keep their words: a typeface name and a percentage are values,
        // not commands, and no picture states either of them.
        StandardButton fontButton = ToolbarText("Font...", "Font...", 62, ShowFontDialog);
        _fontToolbarButton = fontButton;

        // B, I, U and S stay letters too. A letterform is the one icon a font draws better than
        // geometry does, and everybody already reads these four.
        StandardToggleButton boldButton = ToolbarToggle("B", "Bold (Ctrl+B)", RichEditCommand.Bold, BFontWeight.Bold);
        StandardToggleButton italicButton = ToolbarToggle("I", "Italic (Ctrl+I)", RichEditCommand.Italic, BFontWeight.Normal, BFontSlant.Italic);
        StandardToggleButton underlineButton = ToolbarToggle("U", "Underline (Ctrl+U)", RichEditCommand.Underline, BFontWeight.Normal);
        StandardToggleButton strikeButton = ToolbarToggle("S", "Strikethrough", RichEditCommand.Strikethrough, BFontWeight.Normal);
        StandardButton clearButton = ToolbarCommand("Clear", "Clear formatting", RichEditCommand.ClearFormatting, WriterIcons.ClearFormatting);
        StandardToggleButton leftButton = ToolbarToggle("Left", WriterShortcuts.AlignLeft.Describe("Align left"), RichEditCommand.AlignLeft, BFontWeight.Normal, icon: WriterIcons.AlignLeft);
        StandardToggleButton centerButton = ToolbarToggle("Center", WriterShortcuts.AlignCenter.Describe("Align center"), RichEditCommand.AlignCenter, BFontWeight.Normal, icon: WriterIcons.AlignCenter);
        StandardToggleButton rightButton = ToolbarToggle("Right", WriterShortcuts.AlignRight.Describe("Align right"), RichEditCommand.AlignRight, BFontWeight.Normal, icon: WriterIcons.AlignRight);
        StandardToggleButton justifyButton = ToolbarToggle("Justify", WriterShortcuts.Justify.Describe("Justify"), RichEditCommand.AlignJustify, BFontWeight.Normal, icon: WriterIcons.AlignJustify);
        StandardToggleButton bulletsButton = ToolbarToggle("Bullets", "Bullet list", RichEditCommand.BulletList, BFontWeight.Normal, icon: WriterIcons.BulletList);
        StandardToggleButton numberedButton = ToolbarToggle("Numbered", "Numbered list", RichEditCommand.NumberedList, BFontWeight.Normal, icon: WriterIcons.NumberedList);
        StandardButton indentButton = ToolbarCommand("Indent", "Indent", RichEditCommand.Indent, WriterIcons.Indent);
        StandardButton outdentButton = ToolbarCommand("Outdent", "Outdent", RichEditCommand.Outdent, WriterIcons.Outdent);

        // Ahead of the formatting groups rather than after them: this toolbar is
        // already wider than the window it opens in, and a control at the end is
        // one the user never sees. The compact toolbar drops the group entirely
        // and reaches zoom through the View menu, as it does alignment and lists.
        StandardButton zoomOutButton = ToolbarText("-", "Zoom out (Ctrl+minus)", IconButtonExtent, () => StepZoom(WriterZoomStep.Out));
        StandardButton zoomInButton = ToolbarText("+", "Zoom in (Ctrl+plus)", IconButtonExtent, () => StepZoom(WriterZoomStep.In));
        StandardComboBox zoomCombo = CreateZoomCombo();
        _zoomCombo = zoomCombo;

        toolbar.AddChild(newButton);
        toolbar.AddChild(openButton);
        toolbar.AddChild(saveButton);
        if (!_compactMode)
            toolbar.AddChild(saveAsButton);
        toolbar.AddChild(undoButton);
        if (!_compactMode)
        {
            toolbar.AddChild(redoButton);
            toolbar.AddChild(zoomOutButton);
            toolbar.AddChild(zoomCombo);
            toolbar.AddChild(zoomInButton);
            toolbar.AddChild(fontButton);
        }
        toolbar.AddChild(boldButton);
        toolbar.AddChild(italicButton);
        toolbar.AddChild(underlineButton);
        if (!_compactMode)
        {
            toolbar.AddChild(strikeButton);
            toolbar.AddChild(clearButton);
            toolbar.AddChild(leftButton);
            toolbar.AddChild(centerButton);
            toolbar.AddChild(rightButton);
            toolbar.AddChild(justifyButton);
            toolbar.AddChild(bulletsButton);
            toolbar.AddChild(numberedButton);
            toolbar.AddChild(indentButton);
            toolbar.AddChild(outdentButton);
        }

        // File | history | zoom | character | paragraph | lists | indent. Every break is a gap and
        // none is a rule: seven drawn lines across the bar would be the heaviest thing in the
        // window, and the space alone is enough to find the groups by. The guards below have to
        // match the AddChild guards exactly - SetBreakBefore throws for a child the bar does not
        // have, and on the compact bar only Android would ever find out.
        toolbar.SetBreakBefore(undoButton, UiToolbarBreak.Gap);
        if (_compactMode)
        {
            // The compact bar has no Font button, so the character group has to open at B.
            toolbar.SetBreakBefore(boldButton, UiToolbarBreak.Gap);
        }
        else
        {
            toolbar.SetBreakBefore(zoomOutButton, UiToolbarBreak.Gap);
            toolbar.SetBreakBefore(fontButton, UiToolbarBreak.Gap);
            toolbar.SetBreakBefore(leftButton, UiToolbarBreak.Gap);
            toolbar.SetBreakBefore(bulletsButton, UiToolbarBreak.Gap);
            toolbar.SetBreakBefore(indentButton, UiToolbarBreak.Gap);
        }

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
        button.Clicked += (_, _) => RunToolbarAction(action);
        return button;
    }

    /// <summary>A button that keeps its caption, for the values no picture states.</summary>
    private StandardButton ToolbarText(string text, string tip, double width, Action action)
    {
        StandardButton button = CreateToolbarButton(text, tip, width, icon: null);
        button.Clicked += (_, _) => RunToolbarAction(action);
        return button;
    }

    /// <summary>
    /// Runs a button's action with the focus already back in the text, which is where a dialog the
    /// action shows then returns it to.
    /// </summary>
    private void RunToolbarAction(Action action)
    {
        ReturnToText();
        action();
        RefreshUi();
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
            AccessibleName = WriterAccessibleNames.CommandIn(tip),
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

    private StandardButton CreateToolbarButton(
        string text,
        string tip,
        double width,
        Action<BRenderList, BRect, BColor>? icon) =>
        new()
        {
            // The caption stays set even when an icon is what gets drawn: the overflow drop-down
            // shows it. A screen reader gets the command's whole name, which "B" and "+" are not.
            Text = text,
            AccessibleName = WriterAccessibleNames.CommandIn(tip),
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

    /// <summary>A menu entry for a command that has a shortcut, which both come from the same table.</summary>
    private static UiMenuItem ShortcutItem(string id, string text, WriterShortcut shortcut, char accessKey) =>
        new(id, text)
        {
            CommandName = shortcut.CommandName,
            Accelerator = shortcut.Gesture,
            AccessKey = accessKey,
        };

    private UiMenuItem RichEditItem(string id, string text, string commandName, RichEditCommand command, char accessKey,
        bool checkable = false, string? accelerator = null)
    {
        var item = new UiMenuItem(id, text)
        {
            CommandName = commandName,
            AccessKey = accessKey,
            Accelerator = accelerator,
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

    public void RequestClose() => _documentChanges.Run(_requestClose);

    private void NewDocument() => _documentChanges.Run(NewDocumentCore);

    private void NewDocumentCore()
    {
        _currentDocumentPath = null;
        ReplaceDocument(() => _editor.SetPlainText(string.Empty));
        SetDocumentName(UntitledDocumentName);
        ShowProblem(null);
        _lastAction = "New document";
        FocusEditor();
        RefreshUi();
    }

    private void ShowOpenDialog() => _documentChanges.Run(ShowOpenDialogCore);

    private void ShowOpenDialogCore()
    {
        if (_requestOpenDocument is not null)
        {
            _requestOpenDocument();
            _lastAction = "Open document";
            RefreshUi();
            return;
        }

        var dialog = new StandardFileDialog
        {
            Mode = UiFileDialogMode.Open,
            CurrentDirectory = _folders.ForDocuments(_currentDocumentPath),
            FileName = _currentDocumentPath is null ? string.Empty : Path.GetFileName(_currentDocumentPath),
            PreferredSize = FileDialogPreferredSize,
        };
        dialog.SetFileTypeFilters(_openDocumentFileFilters);
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind == UiDialogResultKind.Accepted && !string.IsNullOrWhiteSpace(e.Result.Value))
                OpenDocument(e.Result.Value);
        };

        dialog.ShowOpenModal(_rootWindow, GetDialogPlacement());
        FocusFileName(dialog);
        _lastAction = "Open document";
        RefreshUi();
    }

    private void SaveDocument() => SaveDocument(static _ => { });

    private void SaveDocument(Action<bool> completed)
    {
        if (_requestSaveDocument is not null)
        {
            _requestSaveDocument(SuggestedDocumentName(), _currentDocumentPath is null, completed);
            return;
        }

        if (string.IsNullOrWhiteSpace(_currentDocumentPath))
        {
            ShowSaveDialog(completed);
            return;
        }

        SaveDocumentAs(_currentDocumentPath, completed);
    }

    private void ShowSaveDialog() => ShowSaveDialog(static _ => { });

    /// <param name="completed">Told whether the document was saved in the end.</param>
    /// <param name="name">The name to suggest, for a save that got as far as having one. Null suggests the document's own.</param>
    /// <param name="extension">The format to start with. Null starts with the document's own.</param>
    private void ShowSaveDialog(Action<bool> completed, string? name = null, string? extension = null)
    {
        if (_requestSaveDocument is not null)
        {
            _lastAction = "Save document as";
            RefreshUi();
            _requestSaveDocument(SuggestedDocumentName(), true, completed);
            return;
        }

        string? fileName = Path.GetFileNameWithoutExtension(name ?? _currentDocumentPath);
        if (string.IsNullOrWhiteSpace(fileName))
            fileName = "Untitled";

        var dialog = new StandardFileDialog
        {
            Mode = UiFileDialogMode.Save,
            CurrentDirectory = _folders.ForDocuments(_currentDocumentPath),
            FileName = fileName,
            PreferredSize = FileDialogPreferredSize,
        };
        dialog.SetFileTypeFilters(
            _saveDocumentFileFilters,
            GetFileTypeFilterIndex(_saveDocumentFileFilters, extension ?? _currentDocumentPath));
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind == UiDialogResultKind.Accepted && !string.IsNullOrWhiteSpace(e.Result.Value))
                SaveDocumentAs(e.Result.Value, completed);
            else
                completed(false);
        };

        dialog.ShowSaveModal(_rootWindow, GetDialogPlacement());
        FocusFileName(dialog);
        _lastAction = "Save document as";
        RefreshUi();
    }

    private void OpenDocument(string path)
    {
        try
        {
            string fullPath = ResolveDocumentPath(path);

            // Streamed rather than File.ReadAllBytes: the read's own limits decide
            // how much of a file is allowed into memory, so an oversized document
            // is refused instead of being materialized and then measured.
            using FileStream file = File.OpenRead(fullPath);
            using DocumentInput input = DocumentInput.FromStream(file);
            DocumentCodecSelection selection = ReadDocument(fullPath, input);
            if (!MayReplaceDocument(selection.Result))
            {
                // A document that needs a password is read again from the file
                // once one is typed; this stream is closed by then.
                if (PasswordNeed(selection) is { } need)
                {
                    AskForPassword(
                        fullPath,
                        selection.Match!,
                        need.Support,
                        need.Reason,
                        () => DocumentInput.FromStream(File.OpenRead(fullPath), leaveOpen: false),
                        CommitOpenedFile);
                }
                else
                {
                    FailOpen(DescribeRefusedOpen(Path.GetFileName(fullPath), selection), fullPath);
                }

                RefreshUi();
                return;
            }

            if (!ReviewPartialOpen(fullPath, selection, CommitOpenedFile))
                CommitOpenedFile(fullPath, selection);
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            // The document may have been edited since, so a second try asks about it again.
            FailOpen("Open failed: " + ex.Message, path,
                RetryAfter(ex, () => _documentChanges.Run(() => OpenDocument(path))));
        }

        RefreshUi();
    }

    private void SaveDocumentAs(string path, Action<bool> completed)
    {
        ReviewSave(path, Commit, () => ShowSaveDialog(completed, path), () => completed(false), resolvePath: true);

        void Commit(WriterPreparedSave save)
        {
            bool saved = false;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(save.Name)!);
                WriterSavePolicy.CommitFile(save.Name, save.Bytes);
                FinishReviewedSave(save);
                _folders.DocumentUsed(save.Name);
                saved = true;
            }
            catch (Exception ex) when (IsFileOperationException(ex))
            {
                // The file is replaced in one step or not at all, so whatever it held it still
                // holds, and undoing back to that is still undoing back to a saved document.
                FailSave(ex.Message, save.Name,
                    RetryAfter(ex, () => SaveDocumentAs(save.Name, static _ => { })),
                    () => ShowSaveDialog(static _ => { }, save.Name, Path.GetExtension(save.Name)));
            }
            completed(saved);
        }
    }

    internal void ReviewSave(string name, Action<WriterPreparedSave> commit, Action chooseAnother, Action cancel,
        bool resolvePath = false)
    {
        _lastSaveNotes = null;
        WriterPreparedSave save;
        try
        {
            if (resolvePath)
                name = ResolveDocumentPath(name);
            RichTextDocument document = BeginSave();
            DocumentWriteResult result = WriteDocument(name, document, out byte[] bytes);
            _lastSaveNotes = result.Diagnostics.Count == 0 ? null : (Path.GetFileName(name), result.Diagnostics);
            WriterSavePolicy.EnsureComplete(result);
            save = new WriterPreparedSave(name, document, _documentGeneration, bytes, result);
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            FailSave(ex.Message, name, retry: null, chooseAnother);
            FocusEditor();
            cancel();
            return;
        }

        if (!save.RequiresReview)
        {
            commit(save);
            return;
        }

        StandardDialog dialog = WriterNotes.CreateDialog(Path.GetFileName(save.Name), save.Result.Diagnostics, reviewSave: true);
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind == UiDialogResultKind.Accepted)
                commit(save);
            else if (e.Result.Kind == UiDialogResultKind.Rejected)
                chooseAnother();
            else
            {
                _lastAction = "Save canceled";
                FocusEditor();
                RefreshUi();
                cancel();
            }
        };
        dialog.ShowModal(_rootWindow, GetFontDialogPlacement());
        RefreshUi();
    }

    /// <summary>
    /// The document a save is about to write. Taking it also ends the run of typing in progress:
    /// what is typed next would otherwise join the same undo step, and a step that reaches across
    /// a save leaves no way to undo back to it.
    /// </summary>
    private RichTextDocument BeginSave()
    {
        _editor.BreakUndoGroup();
        return _editor.Document;
    }

    internal void FinishReviewedSave(WriterPreparedSave save)
    {
        string fileName = Path.GetFileName(save.Name);

        // A host can finish a save long after it began. Only the revision that was written counts
        // as saved, so edits made meanwhile stay unsaved, and a document opened meanwhile is
        // neither renamed nor marked by a save that was never about it.
        if (!save.RequiresReview && save.Generation == _documentGeneration)
        {
            _currentDocumentPath = save.Name;
            _savedDocument = save.Document;
            SetDocumentName(fileName);
        }
        Resolve(WriterTask.Save);
        FocusEditor();
        Confirm(save.RequiresReview
            ? "Saved " + fileName + " with format changes. Editing copy kept."
            : "Saved " + fileName);
    }

    private void ShowInsertPictureDialog()
    {
        var dialog = new StandardFileDialog
        {
            Mode = UiFileDialogMode.Open,
            CurrentDirectory = _folders.ForPictures(_currentDocumentPath),
            PreferredSize = FileDialogPreferredSize,
        };
        dialog.SetFileTypeFilters(OpenPictureFileFilters);
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind == UiDialogResultKind.Accepted && !string.IsNullOrWhiteSpace(e.Result.Value))
                InsertPicture(e.Result.Value);
        };

        dialog.ShowOpenModal(_rootWindow, GetDialogPlacement());
        FocusFileName(dialog);
        _lastAction = "Insert picture";
        RefreshUi();
    }

    /// <summary>
    /// Reads an image file and inserts it at the caret as a single inline image
    /// character. The size comes from the decoded pixels, scaled down so a photo
    /// straight from a camera does not arrive several thousand units wide.
    /// </summary>
    internal bool InsertPicture(string path)
    {
        try
        {
            string fullPath = Path.GetFullPath(path);
            byte[] bytes = File.ReadAllBytes(fullPath);
            string? contentType = WriterImageFormats.ContentTypeFor(fullPath, bytes);
            if (contentType is null)
            {
                FailPicture("Insert picture failed: unsupported image format", fullPath);
                return false;
            }

            BSize size = WriterImageFormats.MeasureDisplaySize(bytes, MaxInsertedPictureWidth);
            // A picture the user picked from their own disk is theirs, and
            // admitting it here is what lets a later save write it out.
            InlineImage image = _resources.AdmitImage(
                new InlineImage(
                    bytes,
                    contentType,
                    size.Width,
                    size.Height,
                    altText: Path.GetFileNameWithoutExtension(fullPath),
                    name: Path.GetFileNameWithoutExtension(fullPath)),
                DocumentResourceProvenance.CallerSupplied,
                DocumentResourceDisposition.Embedded);

            // The rich-paste primitive is the only insertion path that carries a
            // style of its own; InsertText takes the caret's style, which has no
            // image on it.
            bool inserted = _editor.InsertDocument(RichTextDocument.FromParagraphs(
            [
                RichTextParagraph.Create(
                    InlineImage.PlaceholderText,
                    _editor.CaretInlineStyle with { Image = image }),
            ]));
            if (!inserted)
            {
                FailPicture("Insert picture failed: this document cannot be edited", fullPath);
                return false;
            }

            _folders.PictureUsed(fullPath);
            Resolve(WriterTask.InsertPicture);
            _lastAction = "Inserted picture " + Path.GetFileName(fullPath);
            FocusEditor();
            RefreshUi();
            return true;
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            FailPicture("Insert picture failed: " + ex.Message, path, RetryAfter(ex, () => InsertPicture(path)));
            return false;
        }
    }

    private void FailPicture(string text, string path, Action? retry = null) =>
        ShowProblem(new WriterProblem(WriterTask.InsertPicture, text)
        {
            Path = path,
            Retry = retry,
            ChooseAnother = ShowInsertPictureDialog,
        });

    private void RefreshAdvancedCharacterFormatting()
    {
        if (_editor.Selection.IsEmpty)
            _formatCodesController.Refresh();
        RefreshUi();
    }

    private void ShowCharacterColor(RichEditCommand command) =>
        WriterFormattingDialog.ShowColor(_rootWindow, _host.ViewportSize, _editor, command, RefreshUi);

    private void ShowLinkEditor() =>
        WriterFormattingDialog.ShowLink(_rootWindow, _host.ViewportSize, _editor, _openUrl ?? WriterAbout.OpenDesktopUrl);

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

        WriterAccessibleNames.Apply(dialog);
        dialog.ShowFontModal(_rootWindow, GetFontDialogPlacement());
        _lastAction = "Font dialog";
        RefreshUi();
    }

    /// <summary>
    /// Applies what the font dialog returned, whose size is in points.
    /// </summary>
    /// <remarks>
    /// The editor takes a font in its own units, so the point size the user chose
    /// is converted on the way in. What is reported back to them is the number
    /// they picked, not the one the editor stored.
    /// </remarks>
    private void ApplySelectedFont(BFontStyle font, bool underline, bool strikethrough)
    {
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

    /// <summary>
    /// Shows what the last read reported. The status bar can say a document
    /// opened with notes; this is where the user finds out what they were.
    /// </summary>
    private void ShowDocumentNotes()
    {
        if (_lastReadDiagnostics.Count == 0)
        {
            _lastAction = "No notes for this document";
            RefreshUi();
            return;
        }

        StandardDialog dialog = WriterNotes.CreateDialog(_lastReadFileName, _lastReadDiagnostics);
        dialog.ShowModal(_rootWindow, GetFontDialogPlacement());
        _lastAction = "Notes for " + _lastReadFileName;
        RefreshUi();
    }

    private void ShowSaveNotes()
    {
        if (_lastSaveNotes is not { } save)
            return;

        StandardDialog dialog = WriterNotes.CreateDialog("saving " + save.Name, save.Notes);
        dialog.ShowModal(_rootWindow, GetFontDialogPlacement());
        RefreshUi();
    }

    private void ShowEditingViewNotes()
    {
        StandardDialog dialog = WriterNotes.CreateViewDialog(_editor.Document, _editor.ShowHiddenText, IsPaginationEnabled);
        dialog.ShowModal(_rootWindow, GetFontDialogPlacement());
        RefreshUi();
    }

    /// <summary>
    /// Prints the document as it stands: laid out on its own page by
    /// <see cref="DocumentPaginator"/>, chosen and previewed in the print dialog - or in the
    /// platform's own print UI where there is one - and handed to the head's print host.
    /// </summary>
    private void ShowPrintDialog()
    {
        if (_printHost is null)
        {
            _lastAction = "Printing is not available here";
            RefreshUi();
            return;
        }

        if (_printing)
            return;

        DocumentPaginator paginator = WriterPageLayout.CreatePaginator(_editor.Font.FamilyName);
        var document = new RichTextPagedDocument(_editor.Document, _documentName, paginator);

        Task<UiPrintResult> printing;
        try
        {
            printing = UiPrintDialog.PrintAsync(_printHost, document, CreatePrintDialog, _rootWindow, GetPrintDialogPlacement());
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            FailPrint(exception.Message);
            return;
        }

        _printing = true;
        _lastAction = "Print";
        RefreshUi();
        printing.ContinueWith(task =>
        {
            Volatile.Write(ref _finishedPrint, task);
            _host.RequestInvalidate();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private UiPrintDialog CreatePrintDialog()
    {
        var dialog = new StandardPrintDialog
        {
            PreferredSize = PrintDialogPreferredSize,
            TitleFont = new BFontStyle("Segoe UI", 14, BFontWeight.SemiBold),
            LabelFont = new BFontStyle("Segoe UI", 13),
        };
        WriterAccessibleNames.Apply(dialog);
        return dialog;
    }

    /// <summary>Shows on the status line how the last print job ended.</summary>
    private void ReportFinishedPrint()
    {
        Task<UiPrintResult>? finished = Interlocked.Exchange(ref _finishedPrint, null);
        if (finished is null)
            return;

        _printing = false;
        if (finished.IsFaulted)
        {
            FailPrint(finished.Exception?.GetBaseException().Message ?? "the job failed");
            return;
        }

        UiPrintResult result = finished.IsCanceled ? UiPrintResult.Cancelled : finished.Result;
        switch (result.Outcome)
        {
            case UiPrintOutcome.Printed:
                Resolve(WriterTask.Print);
                Confirm(result.PagesPrinted == 1
                    ? "Printed 1 page"
                    : "Printed " + result.PagesPrinted.ToString(CultureInfo.CurrentCulture) + " pages");
                break;
            case UiPrintOutcome.Cancelled:
                _lastAction = "Printing cancelled";
                RefreshUi();
                break;
            default:
                FailPrint(result.Message ?? "the printer refused the job");
                break;
        }
    }

    /// <summary>The print dialog is where another printer is chosen, so trying again is all there is to offer.</summary>
    private void FailPrint(string message) =>
        ShowProblem(new WriterProblem(WriterTask.Print, "Could not print: " + message) { Retry = ShowPrintDialog });

    private BRect GetPrintDialogPlacement()
    {
        BSize viewport = _host.ViewportSize;
        double width = PrintDialogPreferredSize.Width;
        double height = PrintDialogPreferredSize.Height;
        double x = Math.Max(12, (viewport.Width - width) / 2);
        double y = Math.Max(42, (viewport.Height - height) / 2);
        return new BRect(x, y, Math.Min(width, Math.Max(420, viewport.Width - 24)), Math.Min(height, Math.Max(320, viewport.Height - 64)));
    }

    private void ShowAbout()
    {
        FocusEditor();
        WriterAbout.Show(_rootWindow, _host.ViewportSize, typeof(WriterApp).Assembly, _openUrl);
    }

    private void SeedDocument()
    {
        ReplaceDocument(() =>
        {
            _editor.SetPlainText(
                "Broiler Writer\n" +
                "This preview is a Broiler.UI window with a Broiler-rendered menu and StandardRichEdit document surface.\n" +
                "Use the Edit and Format menus, or keyboard shortcuts such as Ctrl+B, Ctrl+I, Ctrl+U, Ctrl+Z, and Ctrl+Y. The editor is drawn through Broiler.Graphics rather than a native RICHEDIT control.");

            RichTextPosition start = RichTextDocument.Start;
            RichTextPosition end = _editor.Document.ParagraphEnd(start);
            _editor.Selection = new RichTextRange(start, end);
            _editor.ExecuteCommand(RichEditCommand.Bold);
            _editor.Selection = RichTextRange.Caret(_editor.Document.End);
        });
        _lastAction = "Ready";
    }

    /// <summary>
    /// The caret's font as the font dialog should show it: size in <b>points</b>.
    /// </summary>
    /// <remarks>
    /// A font dialog shows points, because that is the number a person means when
    /// they say twelve, and it is the number the document stores. The editor
    /// measures in its own device-independent pixels, so the caret's fallback is
    /// converted and the document's own size is used as it stands. This used to
    /// hand the dialog whichever number came first, so the size a user saw for a
    /// twelve-point document depended on whether that document had said anything.
    /// </remarks>
    private BFontStyle CurrentEditorFont()
    {
        InlineStyle style = _editor.CaretInlineStyle;
        return _editor.Font with
        {
            FamilyName = string.IsNullOrWhiteSpace(style.FontFamily) ? _editor.Font.FamilyName : style.FontFamily,
            Size = style.FontSize is > 0
                ? style.FontSize.Value
                : BFontStyle.PixelsToPoints(_editor.Font.Size),
            Weight = style.Bold ? BFontWeight.Bold : _editor.Font.Weight,
            Slant = style.Italic ? BFontSlant.Italic : _editor.Font.Slant,
        };
    }

    private BRect GetDialogPlacement()
    {
        BSize viewport = _host.ViewportSize;
        double width = FileDialogPreferredSize.Width;
        double height = FileDialogPreferredSize.Height;
        double x = Math.Max(12, (viewport.Width - width) / 2);
        double y = Math.Max(42, (viewport.Height - height) / 2);
        return new BRect(x, y, Math.Min(width, Math.Max(280, viewport.Width - 24)), Math.Min(height, Math.Max(180, viewport.Height - 64)));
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

    private BRect GetPasswordDialogPlacement()
    {
        BSize viewport = _host.ViewportSize;
        BSize preferred = WriterPasswordPrompt.PreferredSize;
        double x = Math.Max(12, (viewport.Width - preferred.Width) / 2);
        double y = Math.Max(72, (viewport.Height - preferred.Height) / 2);
        return new BRect(x, y, Math.Min(preferred.Width, Math.Max(320, viewport.Width - 24)), Math.Min(preferred.Height, Math.Max(180, viewport.Height - 84)));
    }

    /// <summary>
    /// Puts the caret in a file dialog's name box with the suggested name selected, so the first
    /// thing typed replaces it. The dialog itself opens with the focus on its frame. Not on the
    /// compact head, where focusing a text box brings up a keyboard over the files it lists.
    /// </summary>
    private void FocusFileName(StandardFileDialog dialog)
    {
        WriterAccessibleNames.Apply(dialog);
        if (_compactMode)
            return;

        // Asked of the box rather than of this window: a dialog with a window of its own has a
        // session of its own too.
        dialog.FileNameEdit.SelectAll();
        dialog.FileNameEdit.Session?.SetFocus(dialog.FileNameEdit);
    }

    private string SuggestedDocumentName()
    {
        string name = Path.GetFileName(_currentDocumentPath ?? string.Empty);
        return string.IsNullOrWhiteSpace(name) ? "Untitled.rtf" : name;
    }

    private static int GetFileTypeFilterIndex(IReadOnlyList<UiFileDialogFilter> filters, string? path)
    {
        string extension = Path.GetExtension(path ?? string.Empty);
        if (string.IsNullOrWhiteSpace(extension))
            return 0;

        for (int i = 0; i < filters.Count; i++)
        {
            if (FilterIncludesExtension(filters[i], extension))
                return i;
        }

        return 0;
    }

    private static bool FilterIncludesExtension(UiFileDialogFilter filter, string extension)
    {
        foreach (string pattern in filter.Pattern.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (StringComparer.Ordinal.Equals(pattern, "*") || StringComparer.Ordinal.Equals(pattern, "*.*"))
                return true;

            if (pattern.StartsWith("*.", StringComparison.Ordinal) &&
                string.Equals(pattern[1..], extension, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private string ResolveDocumentPath(string path)
    {
        string fullPath = Path.GetFullPath(path);
        return Path.HasExtension(fullPath) ? fullPath : fullPath + _documentFormats.DefaultExtension;
    }

    /// <summary>
    /// Selects a codec for <paramref name="input"/> and reads it through the one
    /// authoritative catalog path, so the bytes the probe saw are the bytes the
    /// codec reads and a source is never buffered twice to make that true.
    /// </summary>
    private DocumentCodecSelection ReadDocument(string fullPath, DocumentInput input)
    {
        _importReview?.Cancel();
        var hints = new DocumentSourceHints(fileName: fullPath);
        var request = new DocumentReadRequest(input, OpenReadOptions, hints: hints);
        DocumentCodecSelection selection = _documentFormats.ReadCompoundFile?.Invoke(_documentCatalog, request)
            ?? _documentCatalog.SelectAndRead(input, OpenReadOptions, hints);
        return Record(fullPath, selection);
    }

    private bool ReviewPartialOpen(string path, DocumentCodecSelection selection,
        Action<string, DocumentCodecSelection> commit)
    {
        if (selection.Result.Status != DocumentResultStatus.Partial ||
            _documentFormats.FindFor(selection.Codec)?.ReviewPartialImport != true)
            return false;

        StandardDialog dialog = WriterNotes.CreateImportReview(Path.GetFileName(path), selection.Result.Diagnostics);
        _importReview = dialog;
        dialog.ResultCompleted += (_, e) =>
        {
            _importReview = null;
            if (e.Result.Kind == UiDialogResultKind.Accepted)
                commit(path, selection);
            else
            {
                _lastAction = "Open canceled";
                FocusEditor();
            }
            RefreshUi();
        };
        dialog.ShowModal(_rootWindow, GetFontDialogPlacement());
        RefreshUi();
        return true;
    }

    /// <summary>
    /// Reads <paramref name="input"/> again with the codec that read it first,
    /// under <paramref name="options"/> - the path a password takes. The catalog
    /// is not asked again: the codec that asked for the password is the one to
    /// give it to, and options typed for it would be refused by any other.
    /// </summary>
    private DocumentCodecSelection ReadDocument(string fullPath, DocumentInput input, DocumentCodecMatch match, DocumentReadOptions options) =>
        Record(fullPath, new DocumentCodecSelection(match, match.Codec.Read(new DocumentReadRequest(input, options))));

    private DocumentCodecSelection Record(string fullPath, DocumentCodecSelection selection)
    {

        _lastReadDiagnostics = selection.Result.Diagnostics;
        _lastReadFileName = Path.GetFileName(fullPath);
        LogReadDiagnostics(selection.Codec?.Name ?? "no codec", fullPath, selection.Result);
        return selection;
    }

    /// <summary>Puts a document read from a file in the editor.</summary>
    private void CommitOpenedFile(string fullPath, DocumentCodecSelection selection)
    {
        CommitOpened(fullPath, selection);
        _folders.DocumentUsed(fullPath);
    }

    /// <summary>Puts a document that was read in the editor, under the name it came with.</summary>
    private void CommitOpened(string documentPath, DocumentCodecSelection selection)
    {
        _resources = DocumentConversionContextBuilder.Continuing(
            selection.Result.Resources, DocumentResourcePolicy.AllowOwnDocuments);
        _currentDocumentPath = documentPath;
        _lastAction = DescribeOpen(Path.GetFileName(documentPath), selection.Result);
        ReplaceDocument(() =>
        {
            _editor.Document = selection.Result.Document;
            _editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        });
        SetDocumentName(Path.GetFileName(documentPath));
        ShowProblem(null);
        FocusEditor();

        // The caption already says what was opened. What it cannot say is that the reader left
        // something out, and that used to be written down where nobody could see it.
        if (!string.Equals(_lastAction, "Opened " + _documentName, StringComparison.Ordinal))
            Confirm(_lastAction);
    }

    /// <summary>
    /// What the format that refused <paramref name="selection"/> can do with a
    /// password, and why it refused, when a password would change the answer.
    /// </summary>
    private (WriterPasswordSupport Support, WriterPasswordReason Reason)? PasswordNeed(DocumentCodecSelection selection)
    {
        if (selection.Match is null || _documentFormats.FindFor(selection.Codec)?.Passwords is not { } support)
            return null;

        WriterPasswordReason reason = support.ReasonFor(selection.Result);
        return reason == WriterPasswordReason.None ? null : (support, reason);
    }

    /// <summary>
    /// A way to read a caller's stream again after the caller has let it go, or
    /// null for a stream that cannot be rewound.
    /// </summary>
    private static Func<DocumentInput>? CopyForRetry(Stream stream, long start)
    {
        if (!stream.CanSeek)
            return null;

        stream.Position = start;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        byte[] bytes = copy.ToArray();
        return () => DocumentInput.FromBytes(bytes);
    }

    /// <summary>
    /// Asks for the password a document needs. The answer is read with the
    /// codec that asked, a wrong one is asked for again, and cancelling leaves
    /// the open document as it was.
    /// </summary>
    private void AskForPassword(
        string documentPath,
        DocumentCodecMatch match,
        WriterPasswordSupport support,
        WriterPasswordReason reason,
        Func<DocumentInput> reopen,
        Action<string, DocumentCodecSelection> commit)
    {
        string fileName = Path.GetFileName(documentPath);
        var prompt = new WriterPasswordPrompt(
            fileName,
            reason,
            password => ReadWithPassword(documentPath, match, support, password, reopen, commit),
            () => DeclinePassword(fileName, reason,
                () => AskForPassword(documentPath, match, support, reason, reopen, commit)));

        _passwordPrompt = prompt;
        _lastAction = "Password needed to open " + fileName;
        prompt.Dialog.ShowModal(_rootWindow, GetPasswordDialogPlacement());
        prompt.Focus();
    }

    private void ReadWithPassword(
        string documentPath,
        DocumentCodecMatch match,
        WriterPasswordSupport support,
        string password,
        Func<DocumentInput> reopen,
        Action<string, DocumentCodecSelection> commit)
    {
        _passwordPrompt = null;
        try
        {
            DocumentCodecSelection selection;
            using (DocumentInput input = reopen())
                selection = ReadDocument(documentPath, input, match, support.WithPassword(OpenReadOptions, password));

            if (MayReplaceDocument(selection.Result))
                commit(documentPath, selection);
            else if (support.ReasonFor(selection.Result) is var again && again != WriterPasswordReason.None)
                AskForPassword(documentPath, match, support, again, reopen, commit);
            else
                FailOpen(DescribeRefusedOpen(Path.GetFileName(documentPath), selection));
        }
        catch (Exception ex) when (IsFileOperationException(ex))
        {
            FailOpen("Open failed: " + ex.Message);
        }

        RefreshUi();
    }

    private void DeclinePassword(string fileName, WriterPasswordReason reason, Action askAgain)
    {
        _passwordPrompt = null;
        FailOpen(DescribeDeclinedPassword(fileName, reason), path: null, () => _documentChanges.Run(askAgain));
        FocusEditor();
    }

    /// <summary>The status line after the user cancels a password prompt.</summary>
    internal static string DescribeDeclinedPassword(string fileName, WriterPasswordReason reason) =>
        "Did not open " + fileName +
        (reason == WriterPasswordReason.OwnerRequired
            ? ": its permissions do not allow its content to be copied without the owner password"
            : ": it is protected by a password") +
        ". The open document is unchanged.";

    /// <summary>
    /// Whether a read may replace what is in the editor.
    /// </summary>
    /// <remarks>
    /// Two reads must never land in the editor. A <see cref="DocumentResultStatus.Rejected"/>
    /// one carries a placeholder rather than content, and committing it would
    /// throw away the open document in exchange for nothing. So would a read that
    /// recovered no text at all and knows it is incomplete — a scanned PDF with no
    /// text layer is the shape that produces it — where "empty" is a report about
    /// the reader, not about the file. A read that produced text is committed even
    /// when it is <see cref="DocumentResultStatus.Partial"/>; the status line says
    /// so rather than passing it off as a clean open.
    /// </remarks>
    internal static bool MayReplaceDocument(DocumentReadResult result) =>
        WriterDocumentLoadPolicy.MayReplace(result);

    /// <summary>Why a read was refused, for the status bar.</summary>
    internal static string DescribeRefusedOpen(string fileName, DocumentCodecSelection selection)
    {
        string reason = FirstProblem(selection.Result) ?? (selection.Codec is null
            ? "no registered format recognized it"
            : "the " + selection.Codec.Name + " reader recovered no content from it");

        return "Could not open " + fileName + ": " + reason.TrimEnd('.') + ". The open document is unchanged.";
    }

    private static string? FirstProblem(DocumentReadResult result)
    {
        foreach (DocumentDiagnostic diagnostic in result.Diagnostics)
        {
            if (diagnostic.Severity != DocumentDiagnosticSeverity.Info)
                return diagnostic.Message;
        }

        return null;
    }

    /// <summary>
    /// Writes the read diagnostics to stderr when
    /// <c>BROILER_WRITER_DOCUMENT_LOG</c> is set. Off by default: the status bar
    /// carries the summary, and this is the switch for chasing one bad file.
    /// </summary>
    private static void LogReadDiagnostics(string codecName, string fullPath, DocumentReadResult result)
    {
        if (!IsDocumentLoggingEnabled)
            return;

        Console.Error.WriteLine(
            "[writer] read " + Path.GetFileName(fullPath) + " via " + codecName + ": " +
            result.Document.ParagraphCount.ToString(CultureInfo.InvariantCulture) + " paragraph(s), " +
            result.Document.PlainText.Length.ToString(CultureInfo.InvariantCulture) + " character(s), " +
            result.Diagnostics.Count.ToString(CultureInfo.InvariantCulture) + " diagnostic(s)");
        foreach (DocumentDiagnostic diagnostic in result.Diagnostics)
            Console.Error.WriteLine("[writer]   " + diagnostic);
    }

    private static bool IsDocumentLoggingEnabled =>
        Environment.GetEnvironmentVariable("BROILER_WRITER_DOCUMENT_LOG") is "1" or "true" or "TRUE" or "on";

    /// <summary>
    /// Builds the status-bar text for a completed open. Info-level notes are
    /// routine and stay out of the count; a read that produced no text at all is
    /// called out, because "nothing happened" is the one outcome the user cannot
    /// otherwise tell apart from an empty file.
    /// </summary>
    internal static string DescribeOpen(string fileName, DocumentReadResult result)
    {
        string text = "Opened " + fileName;
        if (result.Document.PlainText.Length == 0)
            text += " (no readable content)";

        int notes = 0;
        foreach (DocumentDiagnostic diagnostic in result.Diagnostics)
        {
            if (diagnostic.Severity != DocumentDiagnosticSeverity.Info)
                notes++;
        }

        if (notes > 0)
            text += " with " + notes.ToString(CultureInfo.InvariantCulture) + " note(s)";

        // A partial read is a different outcome from a clean one, not a clean one
        // with footnotes, so it is never reported as undifferentiated success.
        return result.Status == DocumentResultStatus.Partial
            ? text + "; parts of it were skipped or approximated"
            : text;
    }

    /// <summary>
    /// Writes through the codec the host registered for the target extension.
    /// A format registered for opening only has no entry here, so a save cannot
    /// reach a writer the host did not enable — not through the Save dialog,
    /// whose filters come from the same set, and not through a typed filename
    /// either.
    /// </summary>
    private DocumentWriteResult WriteDocument(
        string fullPath,
        RichTextDocument document,
        out byte[] bytes)
    {
        string extension = Path.GetExtension(fullPath);
        WriterDocumentFormat format = _documentFormats.FindForSave(extension) ??
            throw new NotSupportedException(
                "Unsupported save format '" + extension + "'. Use " +
                _documentFormats.DescribeSaveExtensions() + ".");

        // An opened PDF's pictures are decoded samples, and every format needs
        // encoded bytes: without this they were left out of the saved file.
        RichTextDocument written = _pictureEncoding.EncodeDecodedPictures(document, _resources, out _);

        using var stream = new MemoryStream();
        var options = new DocumentWriteOptions(resources: _resources.Build());
        DocumentWriteResult result = format.Codec.Descriptor.Name is "DOC" or "XLS"
            ? format.Codec.Write(new DocumentWriteRequest(written, stream, options, requireAtomic: true, isStaged: true))
            : format.Codec.Write(written, stream, options);
        bytes = stream.ToArray();
        result = WriterSavePolicy.ReviewCharacterFormatting(extension, written, result);
        result = WriterSavePolicy.ReviewParagraphFormatting(format.Codec, written, bytes, result);
        return format.Codec switch
        {
            RtfDocumentCodec => WriterSavePolicy.ReviewRtfLists(written, bytes, result),
            DocxDocumentCodec => WriterSavePolicy.ReviewDocxNestedPictures(bytes, result),
            MarkdownDocumentCodec => WriterSavePolicy.ReviewMarkdownCapitalization(written, result),
            _ => result,
        };
    }

    private static bool IsFileOperationException(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException;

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

    /// <summary>
    /// The zoom gestures the editor does not own: Ctrl with plus, minus or zero,
    /// and Ctrl with the wheel. They are answered before the session sees them,
    /// or Ctrl and the wheel would scroll the document it was asked to resize.
    /// </summary>
    /// <remarks>
    /// Whether Ctrl is down is read off the wheel event. It used to be remembered from the last
    /// key event, and a dialog with a window of its own takes the key-up with it: after Ctrl+S
    /// the wheel would have gone on zooming a document it was asked to scroll.
    /// </remarks>
    private bool HandleZoomShortcut(UiInputEvent input)
    {
        WriterZoomStep step = input.Kind switch
        {
            UiInputEventKind.KeyboardKey => WriterZoom.StepFor(
                input.KeyName,
                input.NativeKeyCode,
                input.KeyModifiers,
                input.KeyTransition == KeyboardKeyTransition.Down),
            UiInputEventKind.PointerWheel => WriterZoom.StepForWheel(
                (input.KeyModifiers & KeyboardModifierState.Control) != KeyboardModifierState.None,
                input.WheelDeltaNotches),
            _ => WriterZoomStep.None,
        };

        if (step == WriterZoomStep.None)
            return false;

        StepZoom(step);
        return true;
    }

    /// <summary>Whether a dialog is in front of the document, drawn in this window or in one of its own.</summary>
    private bool IsDialogOpen => _session.ModalElement is not null || _session.IsBlockedByExternalModal;

    /// <summary>
    /// Whether the application's own shortcuts may act. A dialog owns the keyboard until it closes,
    /// and so does an open menu. So does an input method: while it composes, Ctrl+N and Ctrl+P
    /// choose between its candidates.
    /// </summary>
    private bool AcceptsShortcuts =>
        !IsDialogOpen && !_menu.IsOpen &&
        _editor.CompositionText.Length == 0 && _formatCodesView.CompositionText.Length == 0;

    /// <summary>
    /// Runs the command a shortcut names, through the dispatcher the menu uses, once for each time
    /// the key is pressed.
    /// </summary>
    private bool HandleShortcut(UiInputEvent input)
    {
        // A click is a deliberate act of its own, so whatever was held before it is over.
        if (input.Kind == UiInputEventKind.PointerButton)
            _heldShortcut = null;
        if (input.Kind != UiInputEventKind.KeyboardKey)
            return false;

        if (input.KeyTransition != KeyboardKeyTransition.Down)
        {
            if (_heldShortcut?.IsLetterOf(input) == true)
                _heldShortcut = null;
            return false;
        }

        if (WriterShortcuts.PressedBy(input) is not { } shortcut || !AcceptsShortcuts)
        {
            _heldShortcut = null;
            return false;
        }

        if (ReferenceEquals(shortcut, _heldShortcut))
            return true;

        _heldShortcut = shortcut;
        _menu.CommandDispatcher!.TryExecute(shortcut.CommandName);

        // A dialog the command opened may have a window of its own, and then the key comes up over
        // there. It keeps the repeats away by itself, and waiting here for a key-up that is not
        // coming would lose the next press instead.
        if (!AcceptsShortcuts)
            _heldShortcut = null;
        return true;
    }

    private bool HandleFormattingCodesShortcut(UiInputEvent input)
    {
        if (input.Kind != UiInputEventKind.KeyboardKey)
            return false;

        bool isDown = input.KeyTransition == KeyboardKeyTransition.Down;
        string keyName = input.KeyName ?? string.Empty;
        if (WriterFormatCodesShortcut.IsToggle(keyName, input.KeyModifiers, isDown, isRepeat: false))
        {
            ToggleFormattingCodes();
            return true;
        }

        if (!WriterFormatCodesShortcut.IsFocusCycle(keyName, input.KeyModifiers, isDown, isRepeat: false))
            return false;

        CycleFormattingCodesFocus(WriterFormatCodesShortcut.IsReverseFocusCycle(input.KeyModifiers));
        return true;
    }

    internal bool IsPaginationEnabled =>
        _pageEditor.IsPaginationEnabled;

    internal UiElement EditorSurface =>
        _pageEditor.IsPaginationEnabled ? _pageEditor : _editor;

    private void FocusEditor()
    {
        _pageEditor.FocusEditor();
    }

    /// <summary>
    /// Moves between the parts of the window with F6: the document, the codes below it, then back
    /// round to the menu at the top and a problem shown under it. What is hidden is not a stop, and
    /// from anywhere else the first press comes back to the document.
    /// </summary>
    private void CycleFormattingCodesFocus(bool reverse)
    {
        var stops = new List<UiElement> { EditorSurface };
        if (_content.IsFormatCodesVisible)
            stops.Add(_formatCodesView);
        stops.Add(_menu);
        if (_problemBar.Problem is not null)
            stops.Add(_problemBar);

        UiElement? focused = _session.FocusedElement;
        int current = stops.FindIndex(stop => stop == focused || focused?.IsDescendantOf(stop) == true);
        UiElement next = current < 0
            ? EditorSurface
            : stops[(current + (reverse ? stops.Count - 1 : 1)) % stops.Count];
        if (next != _problemBar)
            _session.SetFocus(next);
        else
            _problemBar.FocusActions();
        _lastAction = "Focus moved with F6";
        RefreshUi();
    }

    private void RefreshUi()
    {
        _paneHeader.Text = "Formatting Codes";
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

        _statusBar.Status = BuildStatus();
        _host.RequestInvalidate();
    }

    /// <summary>
    /// What the status line says: on the left what is in the document, which does not change while
    /// you look at it and so is worth a fixed place to look, and on the right the state you are
    /// working in.
    /// </summary>
    /// <remarks>
    /// The line used to carry seven pipe-separated segments, three of which restated something
    /// already on screen - whether the Formatting Codes pane was shown, which the pane itself
    /// answers by being there, and the last command run, which was often just "Open document" and
    /// is not a status at all. What is left is the formatting under the caret and the zoom, both
    /// of which are things you cannot otherwise see, and what the last save or print came to for as
    /// long as that holds. What went wrong has a row of its own, the <see cref="WriterProblemBar"/>.
    /// </remarks>
    private WriterStatus BuildStatus() => new(
        _editor.Document.ParagraphCount, _editor.GetPlainText().Length, !_editor.Selection.IsEmpty,
        CurrentStyleText(), WriterZoom.Describe(_zoom), _confirmation);

    /// <summary>
    /// Names the document. Everything the user sees of a document's identity comes through here.
    /// </summary>
    private void SetDocumentName(string? name)
    {
        _documentName = string.IsNullOrWhiteSpace(name) ? UntitledDocumentName : name;
        UpdateWindowTitle();
    }

    /// <summary>
    /// Brings the caption's mark in line with <see cref="IsModified"/>, which an edit, an undo and
    /// a redo can each change in either direction.
    /// </summary>
    private void RefreshModifiedMark()
    {
        // A load raises DocumentChanged exactly as a keystroke does, before the document it brings
        // in has been recorded as the saved one.
        if (_replacingDocument == 0 && IsModified != _isMarkedModified)
            UpdateWindowTitle();
    }

    /// <summary>
    /// Replaces the document with one that counts as saved as it stands: an empty one, or one that
    /// was just read from its file.
    /// </summary>
    private void ReplaceDocument(Action replace)
    {
        _lastSaveNotes = null;
        _replacingDocument++;
        try
        {
            replace();
        }
        finally
        {
            _replacingDocument--;
        }

        _documentGeneration++;
        _savedDocument = _editor.Document;
    }

    /// <summary>
    /// The window caption: the document, then the application. A leading dot marks unsaved
    /// changes - quieter than an asterisk, and it reads as a mark rather than as punctuation that
    /// got into the file name.
    /// </summary>
    internal string WindowTitle =>
        (IsModified ? "• " : string.Empty) + _documentName + " — " + ApplicationName;

    private void UpdateWindowTitle()
    {
        _isMarkedModified = IsModified;
        string title = WindowTitle;
        _rootWindow.Title = title;
        _setWindowTitle?.Invoke(title);
    }

    /// <summary>
    /// The application's mark, at the size a window manager asked for. Drawn from the same
    /// geometry as the toolbar icons, in the Writer's own colours.
    /// </summary>
    internal static BPixelBuffer CreateAppIcon(int size) =>
        WriterIcons.RenderAppIcon(size, WriterPalette.Page, WriterPalette.Accent, WriterPalette.Title);

    /// <summary>The name of the open document, with no decoration.</summary>
    internal string DocumentName => _documentName;

    /// <summary>Whether the document differs from what was last opened or saved.</summary>
    internal bool IsModified => !ReferenceEquals(_editor.Document, _savedDocument);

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
            RichEditCommand.AlignJustify => "Justify",
            RichEditCommand.BulletList => "Bullet list",
            RichEditCommand.NumberedList => "Numbered list",
            RichEditCommand.SetFont => "Font",
            _ => command.ToString(),
        };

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
        private const double WorkspaceTop = 14;
        private const double StatusGap = 12;
        private const double PaneHeaderHeight = 20;
        private const double MinWidth = 900;
        private const double MinHeight = 620;

        private readonly StandardMenu _menu;
        private readonly StandardToolbar _toolbar;
        private readonly WriterProblemBar _problemBar;
        private readonly UiElement _editor;
        private readonly StandardSplitter _formatCodesSplitter;
        private readonly StandardLabel _paneHeader;
        private readonly StandardFormatCodeView _formatCodesView;
        private readonly WriterStatusBar _statusBar;
        private bool _isFormatCodesVisible = true;

        public WriterContent(
            StandardMenu menu,
            StandardToolbar toolbar,
            WriterProblemBar problemBar,
            UiElement editor,
            StandardSplitter formatCodesSplitter,
            StandardLabel paneHeader,
            StandardFormatCodeView formatCodesView,
            WriterStatusBar statusBar)
        {
            _menu = menu;
            _toolbar = toolbar;
            _problemBar = problemBar;
            _editor = editor;
            _formatCodesSplitter = formatCodesSplitter;
            _paneHeader = paneHeader;
            _formatCodesView = formatCodesView;
            _statusBar = statusBar;

            AddChild(_editor);
            AddChild(_formatCodesSplitter);
            AddChild(_paneHeader);
            AddChild(_formatCodesView);
            AddChild(_statusBar);
            AddChild(_problemBar);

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
            _toolbar.Measure(new BSize(width, _toolbar.PreferredSize.Height));
            _problemBar.Measure(new BSize(width, height));
            _editor.Measure(new BSize(contentWidth, Math.Max(240, height - ChromeHeight())));
            if (_isFormatCodesVisible)
            {
                _formatCodesSplitter.Measure(new BSize(contentWidth, WriterFormatCodesLayout.SplitterThickness));
                _paneHeader.Measure(new BSize(contentWidth, PaneHeaderHeight));
                _formatCodesView.Measure(new BSize(contentWidth, Math.Max(WriterFormatCodesLayout.MinimumPaneHeight, height * 0.25)));
            }
            _statusBar.Measure(new BSize(contentWidth, _statusBar.LineHeight));

            return new BSize(width, height);
        }

        /// <summary>
        /// Everything above and below the workspace. Kept in one place because the editor's measure
        /// and the arrange pass have to agree about it, and they used to agree by both containing
        /// the number 182.
        /// </summary>
        private double ChromeHeight() =>
            _menu.MenuBarHeight + _toolbar.PreferredSize.Height + _problemBar.DesiredSize.Height +
            WorkspaceTop + StatusGap + _statusBar.LineHeight + (Margin * 2);

        protected override void ArrangeCore(BRect finalRect)
        {
            double toolbarHeight = _toolbar.PreferredSize.Height;
            _menu.Arrange(new BRect(finalRect.Left, finalRect.Top, finalRect.Width, _menu.MenuBarHeight));
            _toolbar.Arrange(new BRect(finalRect.Left, finalRect.Top + _menu.MenuBarHeight, finalRect.Width, toolbarHeight));

            // Empty when nothing is wrong, and then it takes no room either.
            double problemTop = finalRect.Top + _menu.MenuBarHeight + toolbarHeight;
            double problemHeight = _problemBar.DesiredSize.Height;
            _problemBar.Arrange(new BRect(finalRect.Left, problemTop, finalRect.Width, problemHeight));

            double margin = finalRect.Width < 600 ? 12 : Margin;
            double x = finalRect.Left + margin;
            double y = problemTop + problemHeight + WorkspaceTop;
            double width = Math.Max(0, finalRect.Width - (margin * 2));

            double statusTop = finalRect.Bottom - margin - _statusBar.LineHeight;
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

            _statusBar.Arrange(new BRect(x, statusTop, width, _statusBar.LineHeight));
        }

        protected override void RenderCore(UiRenderContext context)
        {
            context.RenderList.FillRect(Bounds, WriterPalette.Canvas);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top, Bounds.Width, _menu.MenuBarHeight), WriterPalette.MenuSurface);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top + _menu.MenuBarHeight, Bounds.Width, 1), WriterPalette.MenuRule);
            context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top + _menu.MenuBarHeight + _toolbar.PreferredSize.Height, Bounds.Width, 1), WriterPalette.MenuRule);
            base.RenderCore(context);

            // The bar marks the menu that is open, and with none open nothing says that the keys go
            // to it now.
            if (Session is { IsFocusVisible: true } session && session.FocusedElement == _menu && !_menu.IsOpen)
            {
                BRect bar = _menu.Bounds;
                context.RenderList.StrokeRect(new BRect(bar.Left + 2, bar.Top + 2,
                    Math.Max(0, bar.Width - 4), Math.Max(0, bar.Height - 4)), WriterPalette.Accent, 2);
            }
        }
    }
}
