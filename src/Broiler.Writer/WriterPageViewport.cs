using System;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.PrintPreview;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>A host that can say where the text caret was last drawn.</summary>
internal interface IWriterCaretHost
{
    UiTextCaretInfo? LastCaret { get; }
}

internal static partial class WriterPageLayout
{
    /// <summary>
    /// Keeps the reader's place when the zoom or the window changes. Both used to leave the scroll
    /// offset alone while everything under it moved, so zooming to 200% in a small window showed
    /// the page's top margin and no caret until the next key was pressed.
    /// </summary>
    internal sealed partial class PageLayoutContent
    {
        /// <summary>How much of the window's width is kept for the text that leads up to the caret.</summary>
        private const double LeadingShare = 2.0 / 3.0;

        /// <summary>The room left beside the caret, so it is not drawn on the very edge.</summary>
        private const double CaretMargin = 16;

        private BSize? _viewport;

        /// <summary>
        /// Whether the continuous view showed the caret when it was last drawn. It does not say so
        /// itself, and by the time a zoom is chosen from a menu the caret has already been put away.
        /// </summary>
        private bool _continuousCaretInView = true;

        /// <summary>
        /// A point on a page and where in the window it was seen. Neither the zoom nor the size of
        /// the window moves a point on its page.
        /// </summary>
        /// <param name="Page">The page the point is on.</param>
        /// <param name="Point">The point, in the page's own units. Ignored for the caret, which is looked up again.</param>
        /// <param name="Offset">How far into the window it was.</param>
        /// <param name="IsCaret">Whether it is the caret, which has to end up in view and not only near it.</param>
        private readonly record struct ReadingPlace(int Page, BPoint Point, BPoint Offset, bool IsCaret);

        internal void SetZoom(double zoom)
        {
            ReadingPlace? place = CaptureReadingPlace(Bounds.Size);
            _preview.ZoomMode = UiPrintPreviewZoom.Custom;
            _preview.Zoom = zoom * 96 / 72;
            if (place is { } kept)
                RestoreReadingPlace(kept);
            if (!IsPaginationEnabled && _continuousCaretInView)
                RevealContinuousCaret();
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        }

        /// <summary>
        /// Called while the surface is being arranged in a window of another size, or beside a pane
        /// that has come or gone. The scroll offset still means the same place on the page, so only
        /// a caret that has just been pushed out needs anything done.
        /// </summary>
        private void KeepPlaceInNewViewport(BSize viewport)
        {
            BSize? previous = _viewport;
            _viewport = viewport;
            if (previous is not { } old || old == viewport)
                return;

            if (!IsPaginationEnabled)
            {
                if (_continuousCaretInView)
                    RevealContinuousCaret();
            }
            else if (CaptureReadingPlace(old) is { IsCaret: true } place)
            {
                RestoreReadingPlace(place);
            }
        }

        private void RevealContinuousCaret() => (_body as StandardRichEdit)?.RevealCaret();

        /// <summary>Notes, as the continuous view is drawn, whether the caret it drew can be seen.</summary>
        private void NoteContinuousCaret(IUiHost host)
        {
            if (host is IWriterCaretHost { LastCaret: { } caret } && ReferenceEquals(caret.Owner, _body))
                _continuousCaretInView = !_body.Bounds.Intersect(caret.Bounds).IsEmpty;
        }

        /// <summary>
        /// Where the reader is in a window of <paramref name="viewport"/>: at the caret, or the end
        /// of the selection that moves, while it can be seen. Otherwise they have scrolled away from
        /// it on purpose, and are reading the lines halfway down, from wherever those begin.
        /// </summary>
        private ReadingPlace? CaptureReadingPlace(BSize viewport)
        {
            if (!_embedded || _preview.PageCount == 0 || viewport.Width <= 0 || viewport.Height <= 0)
                return null;

            if (CaretInContent(viewport.Width) is { } caret &&
                caret.Bounds.Right > _scrollX && caret.Bounds.Left < _scrollX + viewport.Width &&
                caret.Bounds.Bottom > _scrollY && caret.Bounds.Top < _scrollY + viewport.Height)
            {
                return new ReadingPlace(caret.Page, default,
                    new BPoint(caret.Bounds.Left - _scrollX, caret.Bounds.Top - _scrollY), IsCaret: true);
            }

            // The left edge and not the middle of the width: lines start on the left, and holding on
            // to the middle of a short one leaves nothing but paper once the page has grown.
            var seen = new BPoint(0, viewport.Height / 2);
            double y = _scrollY + seen.Y;
            int page = 0;
            while (page + 1 < _preview.PageCount && GetPageTop(page + 1) <= y)
                page++;
            double scale = _preview.Zoom;
            return new ReadingPlace(page,
                new BPoint((_scrollX - PageLeft(page, viewport.Width)) / scale, (y - GetPageTop(page)) / scale),
                seen, IsCaret: false);
        }

        /// <summary>Scrolls so that <paramref name="place"/> is back where it was, or as near as it can be and still be seen.</summary>
        private void RestoreReadingPlace(ReadingPlace place)
        {
            double width = Bounds.Width;
            double height = Bounds.Height;
            double scale = _preview.Zoom;
            if (!place.IsCaret)
            {
                _scrollX = PageLeft(place.Page, width) + place.Point.X * scale - place.Offset.X;
                _scrollY = GetPageTop(place.Page) + place.Point.Y * scale - place.Offset.Y;
            }
            else if (CaretInContent(width) is { } caret)
            {
                // A line above and below where there is room for it, and the text that leads up to
                // the caret, from the start of its line if that is no further than it can be seen.
                double context = Math.Clamp((height - caret.Bounds.Height) / 2, 0, caret.Bounds.Height);
                _scrollY = Within(caret.Bounds.Top - place.Offset.Y,
                    caret.Bounds.Top - context, caret.Bounds.Bottom + context, height);

                double margin = Math.Min(CaretMargin, width / 4);
                double lead = Math.Max(caret.LineLeft, caret.Bounds.Left - width * LeadingShare);
                _scrollX = Within(caret.Bounds.Left - place.Offset.X,
                    lead - margin, caret.Bounds.Right + margin, width);
                _preview.PageIndex = caret.Page;
            }

            _scrollX = Math.Clamp(_scrollX, 0, MaxScrollX);
            _scrollY = Math.Clamp(_scrollY, 0, MaxScrollY);
            if (!place.IsCaret)
                SyncPageIndexToScroll();

            // The offset nearest the wanted one that shows everything from start to end. When that
            // is more than the window holds, the end wins: it is the side the caret is on.
            static double Within(double wanted, double start, double end, double size) =>
                Math.Max(Math.Min(wanted, start), end - size);
        }

        /// <summary>
        /// The caret in the coordinates the scroll offsets use, with the page it is on and where
        /// its line begins, for a window of the given width.
        /// </summary>
        private (int Page, double LineLeft, BRect Bounds)? CaretInContent(double viewportWidth)
        {
            var focus = _body.Selection.Focus;
            if (LineForCaret(focus) is not { } line)
                return null;

            BRect caret = CaretGeometry(focus)?.Bounds ?? BRect.Empty;
            if (caret.IsEmpty)
                caret = new BRect(line.InlineStart, line.Top, 1, line.Height);
            int page = line.Id.Fragment;
            double scale = _preview.Zoom;
            double left = PageLeft(page, viewportWidth);
            return (page, left + line.InlineStart * scale,
                new BRect(left + caret.Left * scale, GetPageTop(page) + caret.Top * scale, 1, caret.Height * scale));
        }

        /// <summary>The left edge of a page: in the middle of a window wider than it, and after the padding of any other.</summary>
        private double PageLeft(int page, double viewportWidth) => Math.Max(_preview.PagePadding,
            (GetTotalContentWidth(viewportWidth) - _pages.GetPage(page).Size.Width * _preview.Zoom) / 2);
    }
}
