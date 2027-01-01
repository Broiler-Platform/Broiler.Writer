using System;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.PrintPreview;
using Broiler.UI.RichEdit;
using Broiler.Graphics.Color;
using Broiler.Graphics.Paging;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Resources;
using Broiler.Graphics.Text;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.Input.Text;
using Broiler.Input.Touch;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterPageLayout
{
    /// <summary>What the text being written is called, in pages or without them.</summary>
    internal const string DocumentName = "Document";

#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
    internal static LayoutVisualTextMeasurer? VisualTextMeasurer { get; set; }
#endif

    internal static DocumentPaginator CreatePaginator(string fontFamily, bool editorGeometry = false, bool drawNonPrintingShapes = false) =>
        new(DocumentPaginator.CreateDefaultSettings() with
        {
            DefaultFontFamily = fontFamily,
            DrawNonPrintingShapes = drawNonPrintingShapes,
#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
            IncludeSourceGeometry = editorGeometry,
            VisualTextMeasurer = editorGeometry ? VisualTextMeasurer : null,
#endif
        });

    internal static PaginatedDocument Paginate(RichTextDocument document, string fontFamily) =>
        CreatePaginator(fontFamily, editorGeometry: true).Paginate(document, DocumentPaginator.PreferredSetup(document));

    internal static void AddPaginationMenu(WriterCommands dispatcher, UiMenuItem view, PageLayoutContent editor, Action refresh)
    {
        var item = new UiMenuItem("pagination", "Pagination")
        {
            CommandName = "view.pagination",
            IsCheckable = true,
            IsChecked = editor.IsPaginationEnabled,
        };
        view.Children.Add(item);
        dispatcher.Add(new StandardCommand("view.pagination", () =>
        {
            editor.SetPaginationEnabled(!editor.IsPaginationEnabled);
            item.IsChecked = editor.IsPaginationEnabled;
            refresh();
        }));
    }

    internal static PageLayoutContent CreateEditor(StandardRichEdit editor, bool compactMode = false) =>
        new(Paginate(editor.Document, editor.Font.FamilyName), () => { }, _ => { },
            editor, editor.Font.FamilyName, null, embedded: true) { UsesTouch = compactMode };

    internal static void Show(UiWindow owner, BSize viewport, UiRichEdit editor, string fontFamily,
        Action<string>? reportPageText = null, bool editGraphics = false)
    {
        StandardDialog dialog = WriterDialogs.Create("Page Layout");
        var content = new PageLayoutContent(Paginate(editor.Document, fontFamily), () => dialog.Accept(),
            selection =>
            {
                if (dialog.Accept())
                {
                    editor.Selection = selection;
                    if (editor is StandardRichEdit rich)
                        rich.RevealCaret();
                    editor.Session?.SetFocus(editor);
                }
            }, editor, fontFamily, reportPageText);
        dialog.AddChild(content);

        // Escape and the close button are for the text editor first, while that is open.
        dialog.Closing += (_, e) => e.Cancel = e.Reason is UiWindowCloseReason.Programmatic or UiWindowCloseReason.User && content.LeaveDraft();
        dialog.ResultCompleted += (_, _) => reportPageText?.Invoke("");
        try
        {
            // The pages can use all the height there is.
            dialog.PreferredSize = new BSize(1000, double.PositiveInfinity);
            WriterDialogs.Show(dialog, owner, viewport);
            content.FocusPreview();
            content.InitializeGraphics(owner, viewport);
            if (editGraphics) content.BeginGraphics();
        }
        catch
        {
            dialog.Dispose();
            throw;
        }
    }

    internal sealed partial class PageLayoutContent : UiElement, IUiTextEditor
    {
        private PaginatedDocument _pages;
        private readonly StandardPrintPreview _preview;
        private readonly StandardButton _previous;
        private readonly StandardButton _next;
        private readonly StandardButton _close;
        private readonly WriterDialogKeyboard? _keyboard;
        private readonly StandardButton _go;
        private int? _bodyParagraph;
        private WriterPageOccurrence? _bodyLine;
        private RichTextRange? _pageSelection;
        private readonly StandardButton _edit;
        private readonly StandardButton _type;
        private readonly WriterActionRows? _actions;
        private readonly UiRichEdit _body;
        private readonly string _fontFamily;
        private readonly Action<string>? _reportPageText;
        private RichTextDocument _snapshot;
        private WriterPageLineIndex _pageGeometry;
        // The same source offset can appear at the end of one line and the start of another.
        private (RichTextPosition Focus, RichEditLineId Line, double? InlineCoordinate)? _caretLine;
        private StandardRichEdit? _draft;
        private int _draftPage;
        private bool _revealDraftCaret;
        private bool _shiftDown;
        private bool _typing;
        private InputEventHeader? _compositionHeader;
        private readonly bool _embedded;
        private readonly EngineHost? _engineHost;
        private bool _syncing;
        private double _scrollY;
        private double _scrollX;
        private readonly BRenderList _previewCommands = new();
        private BPageImageCache? _stripImages;
        private IUiImageHost? _stripImagesHost;
        internal WriterPageNavigation? StatusNavigation { get; }
        private RichTextPosition? _dragAnchor;
        private bool _revealEmbeddedCaret;
        internal event EventHandler? PictureSelectionChanged;
        internal bool IsPaginationEnabled { get; private set; } = true;

        internal void SetPaginationEnabled(bool enabled)
        {
            if (!_embedded || IsPaginationEnabled == enabled) return;
            ClosePageContextMenu();
            CancelComposition();
            _caretLine = null;
            _dragAnchor = null;
            Session?.ReleaseInputCapture(this);
            IsPaginationEnabled = enabled;
            Focusable = enabled;

            // Each view has a width of its own to fit, one has no page, and a selection was fitted in the other.
            if (!CanFit(_fit) || _fit == WriterZoomFit.Selection)
                _fit = WriterZoomFit.None;
            _fittedDocument = null;
            _engineHost!.ShowEditor = !enabled;
            var visibility = enabled ? UiVisibility.Visible : UiVisibility.Collapsed;
            _preview.Visibility = visibility;
            StatusNavigation!.Visibility = visibility;
            if (enabled) SyncTyping();
            Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
            FocusEditor();
        }

        // Keep the editing engine attached for clipboard and text services. Only
        // the paginated surface paints it; the continuous layout is never shown.
        private sealed class EngineHost(StandardRichEdit editor) : UiElement
        {
            internal void AttachEditor() { AddChild(editor); SetHiddenFromAccessibility(editor, true); }
            internal bool ShowEditor { set => SetHiddenFromAccessibility(editor, !value); }
            protected override void RenderCore(UiRenderContext context)
            {
                if (!editor.IsHiddenFromAccessibility) base.RenderCore(context);
            }
        }

        internal void FocusEditor()
        {
            if (!IsPaginationEnabled)
            {
                Session?.SetFocus(_body);
                if (_body is StandardRichEdit editor) editor.RevealCaret();
                return;
            }
            SyncTyping();
            _pageSelection = _body.Selection;
            _typing = true;
            Focusable = true;
            Session?.SetFocus(this);
        }

        private double PageGap => _preview.PagePadding;

        private double GetPageTop(int pageIndex)
        {
            double y = _preview.PagePadding;
            double scale = _preview.Zoom;
            for (int i = 0; i < pageIndex && i < _preview.PageCount; i++)
                y += _pages.GetPage(i).Size.Height * scale + PageGap;
            return y;
        }

        private double GetTotalContentHeight(double viewportHeight)
        {
            if (_preview.PageCount == 0)
                return viewportHeight;
            int last = _preview.PageCount - 1;
            double bottom = GetPageTop(last) + _pages.GetPage(last).Size.Height * _preview.Zoom + _preview.PagePadding;
            return Math.Max(viewportHeight, bottom);
        }

        private double GetTotalContentWidth(double viewportWidth)
        {
            double max = viewportWidth;
            double scale = _preview.Zoom;
            for (int i = 0; i < _preview.PageCount; i++)
                max = Math.Max(max, _pages.GetPage(i).Size.Width * scale + 2 * _preview.PagePadding);
            return max;
        }

        private double MaxScrollY => Math.Max(0, GetTotalContentHeight(Bounds.Height) - Bounds.Height);

        private double MaxScrollX => Math.Max(0, GetTotalContentWidth(Bounds.Width) - Bounds.Width);

        private BRect GetEmbeddedPageRect(int pageIndex)
        {
            double scale = _preview.Zoom;
            BSize size = _pages.GetPage(pageIndex).Size;
            double left = Bounds.Left + PageLeft(pageIndex, Bounds.Width) - _scrollX;
            double top = Bounds.Top + GetPageTop(pageIndex) - _scrollY;
            return new BRect(left, top, size.Width * scale, size.Height * scale);
        }

        private void SyncPageIndexToScroll()
        {
            if (!_embedded || _preview.PageCount == 0 || Bounds.Height <= 0)
                return;
            double viewTop = _scrollY;
            double viewBottom = _scrollY + Bounds.Height;
            int bestPage = _preview.PageIndex;
            double bestOverlap = -1;
            double scale = _preview.Zoom;
            double y = _preview.PagePadding;
            for (int i = 0; i < _preview.PageCount; i++)
            {
                double h = _pages.GetPage(i).Size.Height * scale;
                double overlap = Math.Min(viewBottom, y + h) - Math.Max(viewTop, y);
                if (overlap > bestOverlap)
                {
                    bestOverlap = overlap;
                    bestPage = i;
                }
                y += h + PageGap;
            }
            if (bestPage != _preview.PageIndex)
                _preview.PageIndex = bestPage;
        }

        private void ScrollToPage(int pageIndex)
        {
            if (!_embedded || _preview.PageCount == 0)
                return;
            int clamped = Math.Clamp(pageIndex, 0, _preview.PageCount - 1);
            _scrollY = Math.Clamp(GetPageTop(clamped) - _preview.PagePadding, 0, MaxScrollY);
        }

        private int FindEmbeddedPageAt(BPoint point, bool nearest)
        {
            if (_preview.PageCount == 0)
                return -1;
            int best = -1;
            double bestDistance = double.PositiveInfinity;
            for (int i = 0; i < _preview.PageCount; i++)
            {
                BRect rect = GetEmbeddedPageRect(i);
                if (rect.Contains(point))
                    return i;
                if (nearest)
                {
                    double dy = point.Y < rect.Top ? rect.Top - point.Y : point.Y > rect.Bottom ? point.Y - rect.Bottom : 0;
                    if (dy < bestDistance)
                    {
                        bestDistance = dy;
                        best = i;
                    }
                }
            }
            return best;
        }

        private bool ScrollViewport(UiInputEvent input)
        {
            bool horizontal = input.KeyModifiers.HasFlag(KeyboardModifierState.Shift) || input.WheelAxis == MouseWheelAxis.Horizontal;
            if (horizontal)
                _scrollX = Math.Clamp(_scrollX - input.WheelDeltaNotches * 48, 0, MaxScrollX);
            else
            {
                _scrollY = Math.Clamp(_scrollY - input.WheelDeltaNotches * 48, 0, MaxScrollY);
                SyncPageIndexToScroll();
            }
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
            return true;
        }

        private void BodyChanged(object? sender, EventArgs args)
        {
            if (_syncing || !IsPaginationEnabled) return;
            _syncing = true;
            try { SyncTyping(); }
            finally { _syncing = false; }
        }

        internal PageLayoutContent(PaginatedDocument pages, Action close, Action<RichTextRange> jump,
            UiRichEdit body, string fontFamily, Action<string>? reportPageText, bool embedded = false)
        {
            _pages = pages;
            _preview = new StandardPrintPreview { Pages = pages };
            _previous = PageButton("Previous", () =>
            {
                if (_preview.PreviousPage() && _embedded)
                {
                    ScrollToPage(_preview.PageIndex);
                    Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
                }
            });
            _next = PageButton("Next", () =>
            {
                if (_preview.NextPage() && _embedded)
                {
                    ScrollToPage(_preview.PageIndex);
                    Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
                }
            });

            // In the dialog they are two of its buttons. In the window they are on the status line.
            StandardButton PageButton(string text, Action click) =>
                embedded ? WriterQuietButton.Create(text, text, text, 0, click) : Button(text, click);
            _body = body;
            _snapshot = body.Document;
            _pageGeometry = new WriterPageLineIndex(pages, _snapshot, fontFamily);
            _fontFamily = fontFamily;
            _reportPageText = reportPageText;
            _embedded = embedded;
            if (embedded && body is StandardRichEdit engine)
            {
                _engineHost = new EngineHost(engine);
                _engineHost.AttachEditor();
                AddChild(_engineHost);
                _typing = Focusable = true;
                _pageSelection = body.Selection;
                body.DocumentChanged += BodyChanged;
                body.SelectionChanged += BodyChanged;
            }
            _edit = Button("Edit text", EditOrApply);
            _type = Button("Type on page", ToggleTyping);
            _type.ToolTipText = "Edit the text where it is printed. Ctrl+Tab moves from the page to the buttons.";
            _close = Button("Close", () =>
            {
                if (_draft is null)
                    close();
                else
                    EndDraft();
            });
            CreateGraphicsButtons();
            _go = Button("Go to body", () =>
            {
                if (ReferenceEquals(_snapshot, _body.Document) && PageSelection() is { } selected)
                    jump(selected);
            });
            _preview.ToolTipText = "Click text to place the caret. Shift-click to select text.";
            AddChild(_preview);
            if (!embedded)
            {
                AddChild(_previous);
                AddChild(_next);
            }
            AddChild(_go);
            AddChild(_edit);
            AddChild(_type);
            AddChild(_objects);
            AddChild(_objectProperties);
            AddChild(_close);
            if (!embedded)
            {
                _close.IsDefault = true;
                _keyboard = new WriterDialogKeyboard(this, () => _preview);

                // In the order they are added above, which is the order Tab visits them in.
                _actions = new WriterActionRows(
                    [_previous, _next, _go, _edit, _type, _objects, _objectProperties], [_close]);
                _actions.Reserve(_edit, "Edit text", "Apply");
                _actions.Reserve(_type, "Type on page", "Finish typing");
                _actions.Reserve(_objects, "Edit objects", "Finish objects");
                _actions.Reserve(_close, "Close", "Discard");
            }
            if (embedded)
            {
                _preview.ShowCaption = false;
                _preview.Backdrop = WriterPalette.Canvas;

                // It paints the page this element is the editor of. Offered as well, it is a picture
                // of the same text for a screen reader to stop at.
                SetHiddenFromAccessibility(_preview, true);
                StatusNavigation = new WriterPageNavigation(_previous, _next);
                foreach (var button in new[] { _close, _go, _edit, _type, _objects, _objectProperties })
                    button.Visibility = UiVisibility.Collapsed;
            }
            _preview.PageIndexChanged += (_, _) =>
            {
                if (_draft is not null && _preview.PageIndex != _draftPage)
                    _preview.PageIndex = _draftPage;
                ReportPageText();
                UpdateNavigation();
                Invalidate(UiInvalidationKind.Semantic);
            };
            UpdateNavigation();
            if (embedded) SetZoom(1);
        }

        internal void FocusPreview()
        {
            _preview.Session?.SetFocus(_preview);
            ReportPageText();
        }

        protected override void OnAttached()
        {
            base.OnAttached();
            _keyboard?.Follow(Session);
            if (Session is { } session)
                session.InputDispatched += OnSessionInputDispatched;
        }

        protected override void OnDetached()
        {
            ClosePageContextMenu();
            CancelComposition();
            ReleaseStripImages();
            _keyboard?.Follow(null);
            if (Session is { } session)
            {
                session.InputDispatched -= OnSessionInputDispatched;
                if (session.Host is IUiTextInputHost textHost)
                    textHost.ClearCaret(this);
            }
            base.OnDetached();
        }

        private void OnSessionInputDispatched(object? sender, UiInputEvent input)
        {
            if (input.Kind == UiInputEventKind.KeyboardKey)
                _shiftDown = (input.KeyModifiers & SelectionShiftModifiers) != 0 ||
                    input.KeyName is "Shift" or "ShiftLeft" or "ShiftRight" && input.KeyTransition == KeyboardKeyTransition.Down;
            if (_embedded) return;
            if (HandleGraphicsPointer(input)) return;
            if (_draft is not null || Session?.FocusedElement != _preview)
                return;
            if (input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down &&
                input.KeyName is "Space" or " ")
            {
                _go.Click();
                return;
            }
            if (IsSelectionPress(input) ||
                input.Kind == UiInputEventKind.TouchContact && input.TouchContactState == TouchContactState.Pressed)
                SelectOnPage(input);
        }

        private static bool IsSelectionPress(UiInputEvent input) =>
            input.Kind == UiInputEventKind.PointerButton && input.MouseButton == MouseButton.Left &&
            input.MouseButtonTransition == MouseButtonTransition.Down;

        private BPoint PagePointFor(int pageIndex, BRect paper, BPoint point)
        {
            var size = _pages.GetPage(pageIndex).Size;
            return new((point.X - paper.Left) * size.Width / paper.Width, (point.Y - paper.Top) * size.Height / paper.Height);
        }

        private bool SelectOnPage(UiInputEvent input)
        {
            if (_preview.PageCount == 0)
                return false;

            int pageIndex;
            BRect paper;
            if (_embedded)
            {
                pageIndex = FindEmbeddedPageAt(input.Position, nearest: false);
                if (pageIndex < 0)
                    return false;
                paper = GetEmbeddedPageRect(pageIndex);
                if (pageIndex != _preview.PageIndex)
                    _preview.PageIndex = pageIndex;
            }
            else
            {
                if (!_preview.PageBounds.Contains(input.Position))
                    return false;
                pageIndex = _preview.PageIndex;
                paper = _preview.PageBounds;
            }

            _caretLine = null;
            BPoint position = PagePointFor(pageIndex, paper, input.Position);
            var layoutPage = _pages.Layout.Pages[pageIndex];
            var floating = layoutPage.Shapes.Where(shape => shape.Image is not null && shape.Bounds.Contains(position))
                .OrderByDescending(shape => !shape.BehindText).ThenByDescending(shape => shape.ZOrder).FirstOrDefault();
            if (floating is not null && _graphicsSources.TryGetValue(floating.ZOrder, out var source))
            {
                WriterGraphics.Select(_body, source);
                _pageSelection = RichTextRange.Caret(_snapshot.PositionAt(Math.Clamp(source.ParagraphIndex, 0, _snapshot.ParagraphCount - 1), 0));
                _body.Selection = _pageSelection.Value;
                if (_typing) FocusTyping();
                PictureSelectionChanged?.Invoke(this, EventArgs.Empty);
                Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
            }
            else if (WriterPageOccurrences.PictureAt(layoutPage, _snapshot, position) is { } picture)
            {
                WriterGraphics.Select(_body, null);
                CancelComposition();
                _pageSelection = picture.Range;
                _body.Selection = picture.Range;
                PictureSelectionChanged?.Invoke(this, EventArgs.Empty);
                if (_typing) FocusTyping();
                Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
            }
            else if (_pageGeometry.HitTest(pageIndex, position,
                _embedded ? RichEditHitTestMode.Nearest : RichEditHitTestMode.Exact) is { } hit)
            {
                WriterGraphics.Select(_body, null);
                RichTextPosition focus = hit.Position;
                RememberCaretLine(focus, hit.Line, position.X);
                _pageSelection = (_shiftDown || (input.KeyModifiers & SelectionShiftModifiers) != 0) && PageSelection() is { } previous
                    ? new RichTextRange(previous.Anchor, focus) : RichTextRange.Caret(focus);
                _body.Selection = _pageSelection.Value;
                PictureSelectionChanged?.Invoke(this, EventArgs.Empty);
                if (_typing)
                {
                    CancelComposition();
                    FocusTyping();
                    if (_embedded)
                    {
                        _dragAnchor = _pageSelection.Value.Anchor;
                        Session?.CaptureInput(this);
                    }
                }
                _go.IsEnabled = true;
                Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
            }
            return true;
        }

        private const KeyboardModifierState SelectionShiftModifiers =
            KeyboardModifierState.Shift | KeyboardModifierState.LeftShift | KeyboardModifierState.RightShift;

        private RichTextRange? PageSelection() => _pageSelection ?? (_bodyLine is { } line
            ? RichTextRange.Caret(_snapshot.PositionAt(line.Paragraph, line.Offset)) : null);

        private void ToggleTyping()
        {
            _typing = !_typing;
            Focusable = _typing;
            _type.Text = _typing ? "Finish typing" : "Type on page";
            if (_typing)
            {
                _pageSelection = PageSelection() ?? RichTextRange.Caret(RichTextDocument.Start);
                FocusTyping();
            }
            else
            {
                CancelComposition();
                if (Session?.Host is IUiTextInputHost host)
                    host.ClearCaret(this);
                FocusPreview();
            }
            UpdateNavigation();
            Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }

        private void FocusTyping()
        {
            _body.Selection = _pageSelection!.Value;
            Session?.SetFocus(this);
        }

        // The embedded preview paints the page. The editor owns its input so
        // menus and modal windows can consume a press before it reaches the page.
        protected override bool ShouldHitTestChildren(BPoint point) =>
            !_embedded || !IsPaginationEnabled;

        protected override bool OnInput(UiInputEvent input)
        {
            if (_embedded && !IsPaginationEnabled) return base.OnInput(input);
#if BROILER_UI_HOSTED_RICH_EDIT_MENU
            if (_embedded && HandleHostedPageContextMenu(input)) return true;
#else
            if (_embedded && HandleLegacyPageContextMenuKey(input)) return true;
#endif
            if (_embedded && input.Kind == UiInputEventKind.TouchContact)
            {
                FollowFinger(input);
                return true;
            }
            if (_embedded && Bounds.Contains(input.Position))
            {
                if (input.Kind == UiInputEventKind.PointerWheel)
                    return ScrollViewport(input);
                if (IsSelectionPress(input))
                {
                    if (SelectOnPage(input))
                        return true;
                    Session?.SetFocus(this);
                }
            }
            if (input.Kind == UiInputEventKind.PointerButton &&
                input.MouseButton == MouseButton.Right && input.MouseButtonTransition == MouseButtonTransition.Down &&
                OpenPageContextMenu(input.Position))
                return true;
            // Going back to the text lets go of an object. A key that comes up was pressed for something else,
            // such as the Escape that closed a menu.
            if (_embedded && WriterGraphics.Selected(_body) is not null &&
                (input.Kind is UiInputEventKind.TextInput or UiInputEventKind.TextComposition ||
                 input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down))
            {
                WriterGraphics.Select(_body, null);
                PictureSelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            if (_embedded && _dragAnchor is { } anchor)
            {
                if (input.Kind == UiInputEventKind.PointerButton && input.MouseButtonTransition == MouseButtonTransition.Up)
                {
                    _dragAnchor = null;
                    Session?.ReleaseInputCapture(this);
                    return true;
                }
                if (input.Kind == UiInputEventKind.PointerMove && Session?.CapturedElement == this && _preview.PageCount > 0)
                {
                    int pageIndex = FindEmbeddedPageAt(input.Position, nearest: true);
                    if (pageIndex >= 0)
                    {
                        var point = PagePointFor(pageIndex, GetEmbeddedPageRect(pageIndex), input.Position);
                        if (_pageGeometry.HitTest(pageIndex, point, RichEditHitTestMode.Nearest) is { } hit)
                        {
                            RememberCaretLine(hit.Position, hit.Line, point.X);
                            _body.Selection = new RichTextRange(anchor, hit.Position);
                        }
                    }
                    return true;
                }
            }
            if (_graphicsMode && HandleGraphicsKey(input)) return true;
            if (!_typing || Session?.FocusedElement != this)
                return base.OnInput(input);
            if (input.Kind is not (UiInputEventKind.KeyboardKey or UiInputEventKind.TextInput or UiInputEventKind.TextComposition))
                return base.OnInput(input);
            if (WriterTables.HandleTab(_body, input))
            {
                SyncTyping();
                Session?.SetFocus(this);
                return true;
            }
            if (input.Kind == UiInputEventKind.KeyboardKey && input.KeyName is "PageUp" or "PageDown")
            {
                if (input.KeyTransition == KeyboardKeyTransition.Down)
                {
                    _preview.PageIndex += input.KeyName == "PageUp" ? -1 : 1;
                    if (_embedded)
                    {
                        ScrollToPage(_preview.PageIndex);
                        Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
                    }
                }
                return true;
            }
            if (input.Kind == UiInputEventKind.KeyboardKey &&
                input.KeyName is "Home" or "End" or "Up" or "Down")
            {
                const KeyboardModifierState shift = KeyboardModifierState.Shift |
                    KeyboardModifierState.LeftShift | KeyboardModifierState.RightShift;
                if ((input.KeyModifiers & ~shift) == 0)
                {
                    if (input.KeyTransition == KeyboardKeyTransition.Down && _compositionHeader is null)
                        MovePageCaret(input.KeyName, (input.KeyModifiers & shift) != 0);
                    return true;
                }
            }
            bool handled = _body.DispatchInput(input);
            if (input.Kind == UiInputEventKind.TextComposition)
                _compositionHeader = input.CompositionState is TextCompositionState.Started or TextCompositionState.Updated
                    ? input.Header : null;
            SyncTyping();
            return handled || base.OnInput(input);
        }

        private void CancelComposition()
        {
            if (_compositionHeader is not { } header)
                return;
            _compositionHeader = null;
            if (!_body.IsDisposed)
                _body.DispatchInput(UiInputEvent.FromTextComposition(new TextCompositionEvent(header, "", TextCompositionState.Cancelled)));
        }

        private void RememberCaretLine(RichTextPosition focus, RichEditLineId? line, double? inlineCoordinate = null) =>
            _caretLine = line is { } id ? (focus, id, inlineCoordinate) : null;

        private RichEditLineId? PreferredLine(RichTextPosition focus) =>
            _caretLine is { } caret && caret.Focus == focus ? caret.Line : null;

        private RichEditLineGeometry? LineForCaret(RichTextPosition focus) =>
            _pageGeometry.GetLine(focus, PreferredLine(focus), _preview.PageIndex);

        private RichEditCaretGeometry? CaretGeometry(RichTextPosition focus) =>
            _pageGeometry.GetCaret(focus, PreferredLine(focus), _preview.PageIndex,
                _caretLine is { } caret && caret.Focus == focus ? caret.InlineCoordinate : null);

        private void MovePageCaret(string key, bool extend)
        {
            var range = _body.Selection;
            if (LineForCaret(range.Focus) is not { } source)
                return;

            var target = source;
            double? targetInline = null;
            RichTextPosition position = key is "Home" or "Up" ? source.Start : source.End;
            if (key is "Up" or "Down" && _pageGeometry.GetRelativeLine(source.Id, key == "Up" ? -1 : 1) is { } adjacent)
            {
                target = adjacent;
                double caretX = CaretGeometry(range.Focus)?.InlineCoordinate ?? source.InlineStart;
                double relativeX = Math.Max(0, caretX - source.InlineStart);
                targetInline = target.InlineStart + relativeX;
                position = _pageGeometry.GetPositionInLine(target.Id, targetInline.Value) ?? target.Start;
            }

            var selection = extend ? new RichTextRange(range.Anchor, position) : RichTextRange.Caret(position);
            RememberCaretLine(position, target.Id, targetInline);
            _pageSelection = selection;
            _body.Selection = selection;
            RevealOnPage(position);
            Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }

        private IUiTextEditor? TextEditor => _typing ? _body as IUiTextEditor : null;
        public UiTextEditorMetrics GetTextEditorMetrics() => TextEditor?.GetTextEditorMetrics() ?? default;
        public string GetTextEditorRange(int start, int maxLength) => TextEditor?.GetTextEditorRange(start, maxLength) ?? "";
        public bool DeleteSurroundingText(int beforeLength, int afterLength) =>
            ApplyTextService(editor => editor.DeleteSurroundingText(beforeLength, afterLength));
        public bool SetEditorSelection(int start, int end) => ApplyTextService(editor => editor.SetEditorSelection(start, end));
        public bool SetComposingRegion(int start, int end) => ApplyTextService(editor => editor.SetComposingRegion(start, end));
        public bool PerformEditorAction(UiTextEditorAction action) => ApplyTextService(editor => editor.PerformEditorAction(action));

        private bool ApplyTextService(Func<IUiTextEditor, bool> apply)
        {
            if (TextEditor is not { } editor || !apply(editor))
                return false;
            SyncTyping();
            return true;
        }

        private void SyncTyping()
        {
            RichTextRange selection = _body.Selection;
            if (!ReferenceEquals(_snapshot, _body.Document))
                RefreshPages(selection);
            else if (_pageSelection != selection)
            {
                if (_caretLine is { } caret && caret.Focus != selection.Focus)
                    _caretLine = null;
                _pageSelection = selection;
                if (_embedded && selection.IsEmpty && selection.Focus == RichTextDocument.Start)
                    _scrollX = _scrollY = 0;
                RevealOnPage(selection.Focus);
            }
            Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }

        private void RefreshPages(RichTextRange selection)
        {
            PaginatedDocument updated;
            if (_embedded)
            {
                var scene = WriterGraphics.CreateScene(_body.Document, _fontFamily);
                updated = scene.Pages;
                _graphicsSources = scene.Sources;
            }
            else updated = Paginate(_body.Document, _fontFamily);
            PaginatedDocument previous = _pages;
            _snapshot = _body.Document;
            _pageSelection = selection;
            _pages = updated;
            _stripImages?.Clear();
            _pageGeometry = new WriterPageLineIndex(updated, _snapshot, _fontFamily);
            _caretLine = null;
            _preview.Pages = updated;
            RevealOnPage(selection.Focus);
            ReportPageText();
            previous.Dispose();
        }

        private void RevealOnPage(RichTextPosition focus)
        {
            _revealEmbeddedCaret = false;
            if (LineForCaret(focus) is { } line)
            {
                _preview.PageIndex = line.Id.Fragment;
                if (_embedded)
                {
                    if (Bounds.Height <= 0)
                    {
                        _revealEmbeddedCaret = true;
                        return;
                    }
                    BRect caret = CaretGeometry(focus)?.Bounds ?? BRect.Empty;
                    double scale = _preview.Zoom;
                    double pageTop = GetPageTop(line.Id.Fragment);
                    double top = pageTop + (caret.IsEmpty ? line.Top : caret.Top) * scale;
                    double bottom = pageTop + (caret.IsEmpty ? line.Top + line.Height : caret.Bottom) * scale;
                    double height = Math.Max(1, Bounds.Height);
                    double maxScrollY = MaxScrollY;
                    if (top < _scrollY) _scrollY = Math.Clamp(top - 8, 0, maxScrollY);
                    else if (bottom > _scrollY + height) _scrollY = Math.Clamp(bottom - height + 8, 0, maxScrollY);
                    if (!caret.IsEmpty)
                    {
                        double left = PageLeft(line.Id.Fragment, Bounds.Width) + caret.Left * scale;
                        if (left < _scrollX) _scrollX = Math.Max(0, left - 8);
                        else if (left + 1 > _scrollX + Bounds.Width) _scrollX = Math.Clamp(left + 9 - Bounds.Width, 0, MaxScrollX);
                    }
                    Invalidate(UiInvalidationKind.Arrange);
                }
            }
        }

        protected override void RenderCore(UiRenderContext context)
        {
            if (_embedded && !IsPaginationEnabled)
            {
                base.RenderCore(context);
                ContinueSurround(context.RenderList);
                PaintMatchesInFlow(context);
                NoteContinuousCaret(context.Host);
                return;
            }
            if (_graphicsMode) SyncGraphics();
            if (_embedded)
            {
                context.RenderList.PushClip(Bounds);
                context.RenderList.FillRect(Bounds, _preview.Backdrop);
            }
            foreach (UiElement child in Children)
            {
                if (child == _preview)
                {
                    if (_embedded)
                        RenderEmbeddedStrip(context);
                    else
                        RenderPreview(context, skipBackdrop: false);
                }
                else
                    child.Render(context);
            }
            if (_embedded) context.RenderList.PopClip();
            if (_embedded) PaintMatchesOnPages(context);
            if (_graphicsMode) context.Defer(PaintGraphics);
            if (!_graphicsMode && _draft is null && _pageSelection is { } range && _preview.PageCount > 0)
                PaintSelection(context, range);
#if BROILER_UI_HOSTED_RICH_EDIT_MENU
            if (_embedded && _body is StandardRichEdit editor)
                editor.RenderContextMenuOverlay(context, this);
#endif
        }

        /// <summary>
        /// Takes the grey around the sheet of the continuous view to its edges. The editor leaves its own
        /// margin in the colour of the paper, which put a white frame around the grey.
        /// </summary>
        private void ContinueSurround(BRenderList list)
        {
            if (_body is not StandardRichEdit { Document.PageGeometry: { IsUsable: true } } editor)
                return;

            // Up to the line that says whether the editor has the keyboard.
            double line = Math.Ceiling(Math.Max(editor.BorderThickness, editor.FocusRingThickness));
            BRect outer = editor.Bounds;
            var width = Math.Max(0, outer.Width - (2 * line));
            var middle = Math.Max(0, outer.Height - (2 * editor.PaddingY));
            list.FillRect(new BRect(outer.Left + line, outer.Top + line, width, editor.PaddingY - line), editor.PageSurround);
            list.FillRect(new BRect(outer.Left + line, outer.Bottom - editor.PaddingY, width, editor.PaddingY - line), editor.PageSurround);
            list.FillRect(new BRect(outer.Left + line, outer.Top + editor.PaddingY, editor.PaddingX - line, middle), editor.PageSurround);
            list.FillRect(new BRect(outer.Right - editor.PaddingX, outer.Top + editor.PaddingY, editor.PaddingX - line, middle), editor.PageSurround);
        }

        private void RenderEmbeddedStrip(UiRenderContext context)
        {
            if (_preview.PageCount == 0)
            {
                RenderPreview(context, skipBackdrop: true);
                return;
            }

            int current = _preview.PageIndex;
            for (int i = 0; i < _preview.PageCount; i++)
            {
                if (i == current)
                {
                    RenderPreview(context, skipBackdrop: true);
                    continue;
                }

                BRect pageRect = GetEmbeddedPageRect(i);
                BRect shadowRect = new(pageRect.Left, pageRect.Top, pageRect.Width + 3, pageRect.Height + 3);
                if (shadowRect.Intersect(Bounds).IsEmpty)
                    continue;

                RenderEmbeddedPage(context, i, pageRect);
            }
        }

        private void RenderEmbeddedPage(UiRenderContext context, int pageIndex, BRect pageRect)
        {
            BPage page = _pages.GetPage(pageIndex);
            double scale = _preview.Zoom;
            if (scale <= 0 || !double.IsFinite(scale))
                return;

            BRenderList list = context.RenderList;
            list.FillRect(new BRect(pageRect.Left + 3, pageRect.Top + 3, pageRect.Width, pageRect.Height), _preview.ShadowColor);
            list.FillRect(pageRect, _preview.PaperColor);

            list.PushClip(pageRect);
            list.PushTransform(new BMatrix3x2(scale, 0, 0, scale, pageRect.Left, pageRect.Top));
            _previewCommands.Clear();
            BPageImageCache? images = StripImagesFor(context.Host);
            if (images is not null)
                images.AppendPage(page, _previewCommands);
            else
                page.AppendTo(_previewCommands, _ => BImageHandle.Invalid);
            AppendNormalizedPreviewCommands(list, skipBackdrop: false);
            list.PopTransform();
            list.PopClip();

            list.StrokeRect(pageRect, _preview.PaperBorder, 1);
        }

        private BPageImageCache? StripImagesFor(IUiHost host)
        {
            if (host is not IUiImageHost imageHost)
            {
                ReleaseStripImages();
                return null;
            }

            if (!ReferenceEquals(imageHost, _stripImagesHost))
            {
                ReleaseStripImages();
                _stripImagesHost = imageHost;
                _stripImages = new BPageImageCache(imageHost.CreateImage, imageHost.ReleaseImage);
            }

            return _stripImages;
        }

        private void ReleaseStripImages()
        {
            _stripImages?.Dispose();
            _stripImages = null;
            _stripImagesHost = null;
        }

        private void RenderPreview(UiRenderContext context, bool skipBackdrop)
        {
            _previewCommands.Clear();
            _preview.Render(new UiRenderContext(_previewCommands, context.Session, context.Host));
            AppendNormalizedPreviewCommands(context.RenderList, skipBackdrop);
        }

        private void AppendNormalizedPreviewCommands(BRenderList target, bool skipBackdrop)
        {
            bool skippedBackdrop = false;
            foreach (BRenderCommand command in _previewCommands.Commands)
            {
                if (skipBackdrop && !skippedBackdrop &&
                    command is BRenderCommand.FillRect fill &&
                    fill.Color == _preview.Backdrop &&
                    fill.Rect == _preview.Bounds)
                {
                    skippedBackdrop = true;
                    continue;
                }
                // Pagination positions text and decorations using a baseline at 0.8 em
                // from the text origin. DirectWrite otherwise uses the font's default ascent.
                target.Append(command is BRenderCommand.DrawText { Text.Baseline: null } text
                    ? text with { Text = text.Text with { Baseline = text.Text.Font.Size * 0.8 } }
                    : command);
            }
        }

        protected override UiSemanticNode GetSemanticNodeCore()
        {
            UiSemanticNode node = base.GetSemanticNodeCore();
            if (_embedded && !IsPaginationEnabled) return node;
#if BROILER_UI_HOSTED_RICH_EDIT_MENU
            if (_embedded && _body is StandardRichEdit editor && editor.GetContextMenuSemanticNode(this) is { } menu)
                node = node with { Children = [.. node.Children, menu] };
#endif
            if (_draft is not null || _preview.PageCount == 0)
                return node;
            BRect paper = _preview.PageBounds.IsEmpty ? _preview.Bounds : _preview.PageBounds;
            var page = _pages.Layout.Pages[_preview.PageIndex];
            // The editor's own text is the body, so beside it a page adds only what is around that.
            var stories = WriterPageOccurrences.ReadableLines(page)
                .Where(line => !_embedded || line.Story != WriterPageStory.Body).ToLookup(line => line.Story);
            var text = new UiSemanticNode(UiSemanticRole.Group, $"Rendered page {page.Number} of {_preview.PageCount}", paper,
                UiSemanticState.Visible | UiSemanticState.Enabled | UiSemanticState.ReadOnly,
                [.. new[] { WriterPageStory.Header, WriterPageStory.Body, WriterPageStory.Note, WriterPageStory.Footer }
                    .Where(story => stories.Contains(story))
                    .Select(story => new UiSemanticNode(UiSemanticRole.Label,
                        string.Join("\n", stories[story].Select(line => line.Text)), paper,
                        UiSemanticState.Visible | UiSemanticState.Enabled | UiSemanticState.ReadOnly, [])
                    {
                        Description = story switch
                        {
                            WriterPageStory.Header => "Page header",
                            WriterPageStory.Footer => "Page footer",
                            WriterPageStory.Note => "Page notes",
                            _ => "Page body",
                        },
                    })]);
            return node with
            {
                Role = _typing ? UiSemanticRole.RichEdit : UiSemanticRole.Group,
                Name = _embedded ? DocumentName : _typing ? "Page Layout editor" : _graphicsMode ? "Page Layout objects" : "Page Layout content",
                State = node.State | UiSemanticState.Enabled | (Session?.FocusedElement == this ? UiSemanticState.Focused : UiSemanticState.None),
                TextInfo = _typing ? _body.GetSemanticNode().TextInfo : null,
                Children = [.. text.Children.Count > 0 || !_embedded ? [text] : Array.Empty<UiSemanticNode>(),
                    .. GraphicsSemantics(), .. node.Children],
            };
        }

        private void ReportPageText()
        {
            if (_reportPageText is null)
                return;
            if (_draft is not null || _preview.PageCount == 0)
            {
                _reportPageText("");
                return;
            }
            LayoutPage page = _pages.Layout.Pages[_preview.PageIndex];
            string text = string.Join("\n", WriterPageOccurrences.ReadableLines(page)
                .OrderBy(line => line.Story switch
                {
                    WriterPageStory.Header => 0,
                    WriterPageStory.Body => 1,
                    WriterPageStory.Note => 2,
                    _ => 3,
                }).Select(line => line.Text));
            _reportPageText($"Page {page.Number} of {_preview.PageCount}\n{text}");
        }

        private BRect PageClip(BRect viewport) =>
            PageClip(viewport, _preview.PageIndex, _preview.PageBounds);

        private BRect PageClip(BRect viewport, int pageIndex, BRect paper)
        {
            BRect visible = viewport.Intersect(paper);
            if (visible.IsEmpty)
                return BRect.Empty;
            BPoint start = PagePointFor(pageIndex, paper, visible.Location);
            BPoint end = PagePointFor(pageIndex, paper, new BPoint(visible.Right, visible.Bottom));
            return new BRect(start.X, start.Y, end.X - start.X, end.Y - start.Y);
        }

        private void PaintSelection(UiRenderContext context, RichTextRange range)
        {
            BRect viewport = _embedded ? Bounds : _preview.Bounds;
            context.RenderList.PushClip(viewport);
            bool publishedCaret = false;
            int startPage = _embedded ? 0 : _preview.PageIndex;
            int endPage = _embedded ? _preview.PageCount - 1 : _preview.PageIndex;
            for (int fragment = startPage; fragment <= endPage; fragment++)
            {
                BRect paper = _embedded ? GetEmbeddedPageRect(fragment) : _preview.PageBounds;
                if (paper.IsEmpty || paper.Intersect(viewport).IsEmpty)
                    continue;
                var page = _pages.GetPage(fragment);
                double x = paper.Width / page.Size.Width;
                double y = paper.Height / page.Size.Height;
                BRect clip = PageClip(viewport, fragment, paper);
                if (_body.SecondarySelection is { IsEmpty: false } secondary)
                    foreach (var box in _pageGeometry.GetSelectionBounds(fragment, secondary, clip))
                        context.RenderList.FillRect(new BRect(paper.Left + box.Left * x, paper.Top + box.Top * y,
                            Math.Max(1, box.Width * x), box.Height * y), BColor.FromArgb(0x55FFD166));
                if (WriterGraphics.Selected(_body) is { } selected)
                {
                    var shape = _pages.Layout.Pages[fragment].Shapes
                        .Where(s => _graphicsSources.TryGetValue(s.ZOrder, out var src) && ReferenceEquals(src, selected))
                        .FirstOrDefault();
                    if (shape is not null)
                        context.RenderList.StrokeRect(new BRect(paper.Left + shape.Bounds.Left * x,
                            paper.Top + shape.Bounds.Top * y, shape.Bounds.Width * x, shape.Bounds.Height * y),
                            WriterPalette.Accent, 2);
                }
                BRect caret = CaretGeometry(range.Focus) is { } geometry && geometry.Line.Fragment == fragment
                    ? geometry.Bounds : BRect.Empty;
                if (range.IsEmpty)
                {
                    if (!caret.IsEmpty)
                        context.RenderList.FillRect(new BRect(paper.Left + caret.Left * x, paper.Top + caret.Top * y,
                            1, caret.Height * y), WriterPalette.Accent);
                }
                else
                {
                    bool outline = WriterGraphics.InlineAt(_body) is { } picture && picture.Range == range;
                    foreach (BRect box in _pageGeometry.GetSelectionBounds(fragment, range, clip))
                    {
                        var bounds = new BRect(paper.Left + box.Left * x, paper.Top + box.Top * y,
                            Math.Max(1, box.Width * x), box.Height * y);
                        context.RenderList.FillRect(bounds, BColor.FromArgb(0x55377BD1));
                        if (outline)
                            context.RenderList.StrokeRect(bounds, WriterPalette.Accent, 2);
                    }
                }
                if (!publishedCaret && !caret.IsEmpty && PublishCaret(context.Host,
                    new BRect(paper.Left + caret.Left * x, paper.Top + caret.Top * y, 1, caret.Height * y)) is { } screenCaret)
                {
                    publishedCaret = true;
                    if (_body is StandardRichEdit { CompositionText.Length: > 0 } composing)
                        PaintComposition(context, paper, screenCaret, composing);
                }
            }
            // What is typed goes to the caret also when that has been scrolled out of sight. A phone that is not told of
            // one takes its keyboard away.
            if (!publishedCaret)
                PublishCaret(context.Host, new BRect(viewport.Left, viewport.Top, 1, 0));
            context.RenderList.PopClip();
        }

        /// <summary>Tells the platform where the caret is while typing goes to this page, and gives the place back if so.</summary>
        private BRect? PublishCaret(IUiHost host, BRect place)
        {
            if (!_typing || Session?.FocusedElement != this || host is not IUiTextInputHost input)
                return null;
            var metrics = GetTextEditorMetrics();
            input.PublishCaret(new UiTextCaretInfo(this, place, metrics.SelectionEnd, metrics.SelectionStart,
                metrics.SelectionEnd - metrics.SelectionStart, metrics.HasComposingRegion));
            return place;
        }

        private static void PaintComposition(UiRenderContext context, BRect paper, BRect caret, StandardRichEdit editor)
        {
            BFontStyle font = editor.Font with { Size = Math.Clamp(caret.Height, 12, 18) };
            double width = Math.Min(paper.Width, BTextMeasurer.MeasureAdvance(editor.CompositionText, font) + 8);
            double height = Math.Min(paper.Height, BTextMeasurer.GetLineHeight(font) + 6);
            double left = Math.Clamp(caret.Left, paper.Left, paper.Right - width);
            double top = Math.Clamp(caret.Bottom, paper.Top, paper.Bottom - height);
            var box = new BRect(left, top, width, height);
            context.RenderList.PushClip(box);
            context.RenderList.FillRect(box, editor.Background);
            context.RenderList.DrawText(new BTextRun(editor.CompositionText, font, editor.Foreground), new BPoint(left + 4, top + 2));
            context.RenderList.FillRect(new BRect(left + 3, box.Bottom - 2, Math.Max(0, width - 6), 1), WriterPalette.Accent);
            context.RenderList.PopClip();
        }

        private void EditOrApply()
        {
            if (_draft is { } draft)
            {
                if (!ReferenceEquals(_snapshot, _body.Document))
                    return;
                var selection = draft.Selection;
                bool changed = _body.ApplyDocumentEdit(_snapshot, draft.Document, selection);
                EndDraft();
                if (changed)
                    RefreshPages(selection);

                return;
            }

            if (!_edit.IsEnabled || !ReferenceEquals(_snapshot, _body.Document))
                return;
            if (_typing)
                ToggleTyping();
            _draftPage = _preview.PageIndex;
            _draft = new StandardRichEdit
            {
                Document = _snapshot,
                PaddingX = 12,
                PaddingY = 10,
                Background = BColor.White,
                BorderColor = WriterPalette.Accent,
                BorderThickness = 1,
                AccessibleName = "Page Layout document editor",
                ToolTipText = "Apply updates Page Layout. Discard closes the editor without applying changes. Ctrl+Tab moves to both.",
                // It covers the pages, so it comes before the buttons, and the pages are no stop.
                TabIndex = -1,
            };
            _preview.IsTabStop = false;
            if (_body is StandardRichEdit standard)
                _draft.Font = standard.Font;
            _draft.Selection = PageSelection() ?? RichTextRange.Caret(RichTextDocument.Start);
            _revealDraftCaret = true;
            AddChild(_draft);
            ReportPageText();
            _edit.Text = "Apply";
            _close.Text = "Discard";
            (_edit.IsDefault, _close.IsDefault) = (true, false);
            UpdateNavigation();
            Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange);
            Session?.SetFocus(_draft);
        }

        /// <summary>
        /// Leaves the text editor and not the dialog. What was typed there is nowhere else yet, so that is asked
        /// about first: Escape used to close all of it and drop the text. False when no text is being edited.
        /// </summary>
        internal bool LeaveDraft()
        {
            if (_draft is not { } draft)
                return false;
            if (ReferenceEquals(draft.Document, _snapshot) || _graphicsOwner is null)
            {
                EndDraft();
                return true;
            }

            StandardDialog question = WriterDialogs.Create("Changed text");
            question.ResultCompleted += (_, e) =>
            {
                if (!ReferenceEquals(draft, _draft))
                    return;
                if (e.Result.Kind == UiDialogResultKind.Accepted)
                    EditOrApply();
                else if (e.Result.Kind == UiDialogResultKind.Rejected)
                    EndDraft();
                else
                    Session?.SetFocus(draft);
            };
            WriterDialogs.Show(question, new WriterForm("", "What you have changed here is not in the document yet. Discard will lose it.", [],
                [Button("Apply", () => question.Accept()), Button("Discard", () => question.Reject()), Button("Cancel", () => question.Cancel())]),
                _graphicsOwner, _graphicsViewport, WriterDialogs.QuestionWidth);
            return true;
        }

        private void EndDraft()
        {
            var draft = _draft!;
            _draft = null;
            _preview.IsTabStop = true;
            RemoveChild(draft);
            draft.Dispose();
            _edit.Text = "Edit text";
            _close.Text = "Close";
            (_edit.IsDefault, _close.IsDefault) = (false, true);
            UpdateNavigation();
            FocusPreview();
        }


        protected override BSize MeasureCore(BSize availableSize)
        {
            if (_embedded && !IsPaginationEnabled)
            {
                _body.Measure(availableSize);
                return availableSize;
            }
            if (_embedded)
            {
                _preview.Measure(availableSize);
                return availableSize;
            }
            _preview.Measure(new BSize(availableSize.Width, PreviewHeight(availableSize)));
            _actions!.Measure(availableSize.Width);
            _draft?.Measure(availableSize);
            return availableSize;
        }

        protected override void ArrangeCore(BRect bounds)
        {
            if (_embedded && !IsPaginationEnabled)
            {
                _engineHost!.Arrange(bounds);
                _body.Arrange(bounds);
                KeepPlaceInNewViewport(bounds.Size);
                return;
            }
            if (_embedded)
            {
                KeepPlaceInNewViewport(bounds.Size);
                if (_revealEmbeddedCaret) RevealOnPage(_body.Selection.Focus);
                _engineHost!.Arrange(BRect.Empty);
                // The engine still needs a stable width for nonvisual commands.
                _body.Arrange(new BRect(0, 0, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height)));
                if (_preview.PageCount == 0)
                {
                    _preview.Arrange(bounds);
                    return;
                }

                double totalHeight = GetTotalContentHeight(bounds.Height);
                double previewWidth = GetTotalContentWidth(bounds.Width);
                _scrollY = Math.Clamp(_scrollY, 0, Math.Max(0, totalHeight - bounds.Height));
                _scrollX = Math.Clamp(_scrollX, 0, Math.Max(0, previewWidth - bounds.Width));
                int current = Math.Clamp(_preview.PageIndex, 0, _preview.PageCount - 1);
                double currentHeight = _pages.GetPage(current).Size.Height * _preview.Zoom + 2 * _preview.PagePadding;
                double currentTop = GetPageTop(current) - _preview.PagePadding;
                _preview.Arrange(new BRect(bounds.Left - _scrollX, bounds.Top + currentTop - _scrollY, previewWidth, currentHeight));
                return;
            }
            double previewHeight = PreviewHeight(bounds.Size);
            _preview.Arrange(new BRect(bounds.Left, bounds.Top, bounds.Width, previewHeight));
            double buttonsHeight = _actions!.HeightFor(bounds.Width);
            _actions.Arrange(new BRect(bounds.Left, Math.Max(bounds.Top, bounds.Bottom - buttonsHeight), bounds.Width, buttonsHeight));
            if (_draft is not null)
            {
                BRect paper = _preview.PageBounds;
                double draftWidth = Math.Min(Math.Max(420, paper.Width), Math.Max(1, bounds.Width - 16));
                double draftHeight = Math.Max(1, previewHeight - 10);
                double left = bounds.Left + (bounds.Width - draftWidth) / 2;
                double top = bounds.Top + 8;
                _draft.Arrange(new BRect(left, top, draftWidth, draftHeight));
                if (_revealDraftCaret)
                {
                    _revealDraftCaret = false;
                    _draft.RevealCaret();
                }
            }
        }

        // What the buttons leave of the dialog, however many rows they need.
        private double PreviewHeight(BSize size) =>
            Math.Max(0, size.Height - _actions!.HeightFor(size.Width) - _actions.Gap);

        protected override void Dispose(bool disposing)
        {
            if (disposing && _embedded)
            {
                _body.DocumentChanged -= BodyChanged;
                _body.SelectionChanged -= BodyChanged;
                _flow?.Dispose();
                _flowMatches?.Dispose();
            }
            base.Dispose(disposing);
            if (disposing)
            {
                ReleaseStripImages();
                _pages.Dispose();
            }
        }

        private void UpdateNavigation()
        {
            _previous.IsEnabled = _preview.PageIndex > 0;
            _next.IsEnabled = _preview.PageIndex + 1 < _preview.PageCount;
            StatusNavigation?.Show(_preview.PageIndex + 1, _preview.PageCount);
            if (_draft is not null)
            {
                _previous.IsEnabled = _next.IsEnabled = _go.IsEnabled = false;
                _type.IsEnabled = _objects.IsEnabled = _objectProperties.IsEnabled = false;
                return;
            }
            WriterPageOccurrence? first = _preview.PageCount == 0 ? null : WriterPageOccurrences.Get(_pages.Layout.Pages[_preview.PageIndex])
                .FirstOrDefault(occurrence => occurrence.Story == WriterPageStory.Body);
            _objects.IsEnabled = _draft is null && !_typing;
            _objectProperties.IsEnabled = _graphicsMode && !_body.IsReadOnly && WriterGraphics.Selected(_body) is { } shape && WriterGraphics.Editable(shape);
            _bodyLine = first;
            _bodyParagraph = first?.Paragraph;
            _edit.IsEnabled = !_graphicsMode && !_body.IsReadOnly && _body.IsEnabled;
            _type.IsEnabled = _edit.IsEnabled && _body is IUiTextEditor;
            _go.IsEnabled = _bodyParagraph.HasValue || _pageSelection is not null;
        }

        private static StandardButton Button(string text, Action click)
        {
            var button = new StandardButton { Text = text };
            button.Clicked += (_, _) => click();
            return button;
        }
    }
}
