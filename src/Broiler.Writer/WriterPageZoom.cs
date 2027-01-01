using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.PrintPreview;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

internal static partial class WriterPageLayout
{
    /// <summary>
    /// The size the document is read at, and what that size follows. Only this surface knows how much
    /// room is left once the toolbar, the codes and the status line have taken theirs, so the number
    /// belongs to it and the controls that show it ask for it.
    /// </summary>
    internal sealed partial class PageLayoutContent
    {
        /// <summary>Pages are measured in points. At 100% one of them is this much of the window.</summary>
        private const double UnitsPerPoint = 96.0 / 72.0;

        private WriterZoomFit _fit;
        private RichTextDocument? _fittedDocument;
        private RichTextRange _fittedSelection;
        private DocumentShape? _fittedShape;
        private WriterFlowGeometry? _flow;

        /// <summary>The size the document is read at: 1 is the size it states.</summary>
        internal double Zoom { get; private set; } = WriterZoom.Default;

        /// <summary>What the zoom follows. A selection that has changed since is no longer one that fits.</summary>
        internal WriterZoomFit Fit =>
            _fit != WriterZoomFit.Selection ||
            _body.Selection == _fittedSelection && ReferenceEquals(WriterGraphics.Selected(_body), _fittedShape)
                ? _fit : WriterZoomFit.None;

        /// <summary>
        /// Raised when the zoom has followed the window or the page, which happens in the middle of
        /// laying the window out and without anybody having asked for it just then.
        /// </summary>
        internal event EventHandler? ZoomFollowed;

        /// <summary>
        /// Whether there is anything to fit. The continuous view has no pages, and no selection is no
        /// size.
        /// </summary>
        internal bool CanFit(WriterZoomFit fit) => fit switch
        {
            WriterZoomFit.Page => IsPaginationEnabled,
            WriterZoomFit.Width => true,
            WriterZoomFit.Selection => !_body.Selection.IsEmpty ||
                IsPaginationEnabled && WriterGraphics.Selected(_body) is not null,
            _ => false,
        };

        /// <summary>Reads the document at a percentage, and keeps to it whatever the window does.</summary>
        internal void SetZoom(double zoom)
        {
            _fit = WriterZoomFit.None;
            ReadingPlace? place = CaptureReadingPlace(Bounds.Size);
            Scale(zoom);
            ReturnTo(place);
        }

        /// <summary>
        /// Makes the page, its width or the selection as large as the window shows all of. The first
        /// two go on fitting when the window or the page gets another size.
        /// </summary>
        internal void FitTo(WriterZoomFit fit)
        {
            if (!CanFit(fit))
                return;

            _fit = fit;
            _fittedDocument = null;
            if (HasRoom(Bounds.Size))
                FitInto(Bounds.Size, CaptureReadingPlace(Bounds.Size));
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        }

        private static bool HasRoom(BSize viewport) => viewport.Width > 0 && viewport.Height > 0;

        private void Scale(double zoom)
        {
            Zoom = WriterZoom.Normalize(zoom);
            _preview.ZoomMode = UiPrintPreviewZoom.Custom;
            _preview.Zoom = Zoom * UnitsPerPoint;
            if (_body is StandardRichEdit editor)
                editor.Zoom = Zoom;
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        }

        private void ReturnTo(ReadingPlace? place)
        {
            if (place is { } kept)
                RestoreReadingPlace(kept);
            if (!IsPaginationEnabled && _continuousCaretInView)
                RevealContinuousCaret();
        }

        /// <summary>
        /// Fits again while the surface is being laid out, if it has to, and says whether it did.
        /// Typing is not a reason to move the page about, only another size of page is.
        /// </summary>
        /// <remarks>
        /// Scrolling to a page of another size is no reason either. The zoom would move the pages,
        /// that would show another one, and the two could go on answering each other.
        /// </remarks>
        private bool FitAgain(BSize? previous, BSize viewport)
        {
            bool resized = previous is { } before && before != viewport;
            if (_fit == WriterZoomFit.Selection && resized)
            {
                _fit = WriterZoomFit.None;
                ZoomFollowed?.Invoke(this, EventArgs.Empty);
            }

            if (_fit is not (WriterZoomFit.Page or WriterZoomFit.Width) || !HasRoom(viewport))
                return false;
            if (!resized && ReferenceEquals(_fittedDocument, _body.Document))
                return false;

            double zoom = Zoom;
            ReadingPlace? place = CaptureReadingPlace(previous ?? viewport);
            if (!resized && _fittedDocument is not null && WriterZoom.Same(ZoomToFit(viewport, PageOf(place)), zoom))
            {
                _fittedDocument = _body.Document;
                return false;
            }

            FitInto(viewport, place);
            if (!WriterZoom.Same(Zoom, zoom))
                ZoomFollowed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        private void FitInto(BSize viewport, ReadingPlace? place)
        {
            _fittedDocument = _body.Document;
            _fittedSelection = _body.Selection;
            _fittedShape = WriterGraphics.Selected(_body);
            if (_fit == WriterZoomFit.Selection)
            {
                if (IsPaginationEnabled)
                    FitSelectionOnPages(viewport);
                else
                    FitSelectionInFlow(viewport);
                return;
            }

            int page = PageOf(place);
            Scale(ZoomToFit(viewport, page));
            ReturnTo(place);
            if (!IsPaginationEnabled)
                return;

            // In the middle of the window, which the widest page of the document is and the one that
            // was fitted need not be. At the least zoom there is a page can still be wider than it.
            BSize paper = PaperSize(page);
            if (paper.Width <= viewport.Width)
                _scrollX = Math.Clamp(PageLeft(page, viewport.Width) + ((paper.Width - viewport.Width) / 2), 0, MaxScrollX);
            if (_fit == WriterZoomFit.Page && paper.Height <= viewport.Height)
            {
                ScrollToPage(page);
                _preview.PageIndex = page;
            }
        }

        /// <summary>The page being read: the caret's while that can be seen, and otherwise the one it has been scrolled to.</summary>
        private int PageOf(ReadingPlace? place) => place?.Page ?? _preview.PageIndex;

        /// <summary>The size a page is drawn at now.</summary>
        private BSize PaperSize(int page)
        {
            BSize size = _pages.GetPage(page).Size;
            return new BSize(size.Width * _preview.Zoom, size.Height * _preview.Zoom);
        }

        private double ZoomToFit(BSize viewport, int page)
        {
            if (!IsPaginationEnabled)
                return WriterZoom.Within((viewport.Width - (2 * ((StandardRichEdit)_body).PaddingX)) / ColumnWidth(_body.Document));

            BSize paper = _pages.GetPage(page).Size;
            double across = (viewport.Width - (2 * _preview.PagePadding)) / (paper.Width * UnitsPerPoint);
            double down = (viewport.Height - (2 * _preview.PagePadding)) / (paper.Height * UnitsPerPoint);
            return WriterZoom.Within(_fit == WriterZoomFit.Page ? Math.Min(across, down) : across);
        }

        /// <summary>
        /// What fills the continuous view from side to side: the sheet of a document that states one,
        /// and otherwise the lines it would be printed in, which that view breaks wherever the window
        /// ends. Fitted, they are about as long as they are on paper.
        /// </summary>
        private static double ColumnWidth(RichTextDocument document)
        {
            if (document.PageGeometry is { IsUsable: true } sheet)
                return sheet.Width;

            var setup = DocumentPaginator.PreferredSetup(document);
            return setup.PageSize.Width - setup.Margins.Left - setup.Margins.Right;
        }

        private void FitSelectionOnPages(BSize viewport)
        {
            if (FindSelectionOnPages() is not { } selected)
                return;

            double gaps = selected.Gaps * PageGap;
            double margins = 2 * _preview.PagePadding;
            Scale(WriterZoom.Within(Math.Min(
                (viewport.Width - margins) / (Math.Max(1, selected.Width) * UnitsPerPoint),
                (viewport.Height - margins - gaps) / (Math.Max(1, selected.Height) * UnitsPerPoint))));

            double scale = _preview.Zoom;
            double height = (selected.Height * scale) + gaps;
            if (selected.Width * scale > viewport.Width || height > viewport.Height)
            {
                // No zoom shows all of it. The end that moves is the one being worked at.
                RestoreReadingPlace(new ReadingPlace(0, default, new BPoint(viewport.Width / 2, viewport.Height / 2), IsCaret: true));
                return;
            }

            double middle = PageLeft(selected.Page, viewport.Width) + (PaperSize(selected.Page).Width / 2) + (selected.Middle * scale);
            double top = GetPageTop(selected.Page) + (selected.Top * scale);
            _scrollX = Math.Clamp(middle - (viewport.Width / 2), 0, MaxScrollX);
            _scrollY = Math.Clamp(top + ((height - viewport.Height) / 2), 0, MaxScrollY);
            SyncPageIndexToScroll();
        }

        /// <summary>What is selected, in points.</summary>
        /// <param name="Page">The page it starts on.</param>
        /// <param name="Gaps">How many gaps between pages it goes on across.</param>
        /// <param name="Top">How far down that page it starts.</param>
        /// <param name="Middle">How far right of the middle of a page its own middle is. Pages of any width share theirs.</param>
        /// <param name="Width">How wide it is.</param>
        /// <param name="Height">How tall it is, without the gaps.</param>
        private readonly record struct SelectedArea(int Page, int Gaps, double Top, double Middle, double Width, double Height);

        private SelectedArea? FindSelectionOnPages()
        {
            int first = -1;
            int last = -1;
            double left = double.PositiveInfinity;
            double right = double.NegativeInfinity;
            double top = 0;
            double bottom = 0;
            for (int page = 0; page < _preview.PageCount; page++)
            {
                double middle = _pages.GetPage(page).Size.Width / 2;
                foreach (BRect box in SelectedBoxes(page))
                {
                    left = Math.Min(left, box.Left - middle);
                    right = Math.Max(right, box.Right - middle);
                    if (first < 0)
                        (first, top) = (page, box.Top);
                    else if (first == page)
                        top = Math.Min(top, box.Top);
                    bottom = last == page ? Math.Max(bottom, box.Bottom) : box.Bottom;
                    last = page;
                }
            }

            if (first < 0)
                return null;

            double height = bottom - top;
            for (int page = first; page < last; page++)
                height += _pages.GetPage(page).Size.Height;
            return new SelectedArea(first, last - first, top, (left + right) / 2, right - left, height);
        }

        private IEnumerable<BRect> SelectedBoxes(int page)
        {
            if (WriterGraphics.Selected(_body) is { } selected)
            {
                return _pages.Layout.Pages[page].Shapes
                    .Where(shape => _graphicsSources.TryGetValue(shape.ZOrder, out var source) && ReferenceEquals(source, selected))
                    .Select(shape => shape.Bounds);
            }

            BSize paper = _pages.GetPage(page).Size;
            return _pageGeometry.GetSelectionBounds(page, _body.Selection, new BRect(0, 0, paper.Width, paper.Height));
        }

        /// <summary>
        /// The same in the continuous view, where it has to be tried. Larger letters also break into
        /// more lines there, so nothing but laying the text out says how tall it becomes.
        /// </summary>
        private void FitSelectionInFlow(BSize viewport)
        {
            var editor = (StandardRichEdit)_body;
            var room = new BSize(viewport.Width - (2 * editor.PaddingX), viewport.Height - (2 * editor.PaddingY));
            _flow ??= new WriterFlowGeometry();

            double fits = WriterZoom.Minimum;
            if (Area(fits) is not { } area || !IsWithin(area))
            {
                Scale(fits);
                RevealContinuousCaret();
                return;
            }

            double tooLarge = WriterZoom.Maximum;
            if (Area(tooLarge) is { } largest && IsWithin(largest))
                (fits, area) = (tooLarge, largest);

            // Until a better one would be no more than a fiftieth larger.
            while (tooLarge > fits * 1.02)
            {
                double between = WriterZoom.Within(Math.Sqrt(fits * tooLarge));
                if (between <= fits)
                    break;
                if (Area(between) is { } tried && IsWithin(tried))
                    (fits, area) = (between, tried);
                else
                    tooLarge = between;
            }

            Scale(fits);

            // As much as the window shows, with the selection in the middle of it. Asking for that much
            // leaves the editor one place to scroll to, and the area was measured from the start.
            editor.ScrollToStart();
            editor.MakeVisible(new BRect(
                editor.Bounds.Left + area.Left + ((area.Width - room.Width) / 2),
                editor.Bounds.Top + area.Top + ((area.Height - room.Height) / 2),
                room.Width, room.Height));

            BRect? Area(double zoom) =>
                _flow.Locate(editor, editor.Selection, viewport.Width, zoom) is { Count: > 0 } boxes ? Around(boxes) : null;

            bool IsWithin(BRect box) => box.Width <= room.Width && box.Height <= room.Height;
        }

        private static BRect Around(IReadOnlyList<BRect> boxes)
        {
            double left = boxes.Min(box => box.Left);
            double top = boxes.Min(box => box.Top);
            return new BRect(left, top, boxes.Max(box => box.Right) - left, boxes.Max(box => box.Bottom) - top);
        }
    }
}
