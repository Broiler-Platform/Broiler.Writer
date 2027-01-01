using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.UI;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>The places a search found, to be marked where they are.</summary>
/// <param name="Document">The document they were found in. Another one has others.</param>
/// <param name="Active">Which of them is shown, or -1.</param>
internal sealed record WriterHighlights(RichTextDocument Document, IReadOnlyList<WriterMatch> Matches, int Active);

internal static partial class WriterPageLayout
{
    /// <summary>
    /// Marks what a search found, on the pages and in the continuous view. Every place has a tint, and
    /// the one that is shown a frame as well, so that it takes no eye for colours to tell it from the
    /// others.
    /// </summary>
    internal sealed partial class PageLayoutContent
    {
        private readonly Dictionary<int, (int Match, BRect Box)[]> _matchBoxes = [];
        private IReadOnlyList<WriterMatch>? _boxedMatches;
        private PaginatedDocument? _boxedPages;
        private WriterFlowGeometry? _flowMatches;

        /// <summary>What to mark, or null for nothing.</summary>
        internal WriterHighlights? Highlights
        {
            get;
            set
            {
                if (field == value)
                    return;
                field = value;
                Invalidate(UiInvalidationKind.Render);
            }
        }

        /// <summary>
        /// Selects a place somebody was taken to. One that was out of sight comes up in the middle of the
        /// window, with what is before and after it, and one that was not stays where it is.
        /// </summary>
        internal void SelectInContext(RichTextRange range)
        {
            if (!IsPaginationEnabled)
            {
                var editor = (StandardRichEdit)_body;
                double before = editor.VerticalScrollOffset;
                editor.Selection = range;
                editor.RevealCaret();
                double moved = editor.VerticalScrollOffset - before;
                double room = editor.Bounds.Height - (2 * editor.PaddingY);
                if (moved != 0 && room > 0)
                    WriterFlowGeometry.ScrollTo(editor, editor.VerticalScrollOffset + (Math.Sign(moved) * room / 2));
                Invalidate(UiInvalidationKind.Render);
                return;
            }

            (double X, double Y) scrolled = (_scrollX, _scrollY);
            _body.Selection = range;
            if (!ReferenceEquals(_snapshot, _body.Document))
                return;

            RevealOnPage(range.Focus);
            bool startsAbove = _pageGeometry.GetLine(range.Start) is { } first &&
                GetPageTop(first.Id.Fragment) + (first.Top * _preview.Zoom) < _scrollY;
            if (!HasRoom(Bounds.Size) || (_scrollX, _scrollY) == scrolled && !startsAbove)
                return;

            RestoreReadingPlace(new ReadingPlace(0, default, new BPoint(Bounds.Width / 2, Bounds.Height / 2), IsCaret: true));
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        }

        private void PaintMatchesOnPages(UiRenderContext context)
        {
            if (Highlights is not { } shown || !ReferenceEquals(shown.Document, _snapshot))
                return;

            if (!ReferenceEquals(_boxedMatches, shown.Matches) || !ReferenceEquals(_boxedPages, _pages))
            {
                _matchBoxes.Clear();
                (_boxedMatches, _boxedPages) = (shown.Matches, _pages);
            }

            context.RenderList.PushClip(Bounds);
            for (int page = 0; page < _preview.PageCount; page++)
            {
                BRect paper = GetEmbeddedPageRect(page);
                if (paper.Intersect(Bounds).IsEmpty)
                    continue;

                if (!_matchBoxes.TryGetValue(page, out (int Match, BRect Box)[]? boxes))
                    _matchBoxes.Add(page, boxes = [.. _pageGeometry.GetMatchBounds(page, shown.Matches)]);
                double scale = _preview.Zoom;
                foreach ((int match, BRect box) in boxes)
                {
                    PaintMatch(context.RenderList, new BRect(paper.Left + (box.Left * scale), paper.Top + (box.Top * scale),
                        box.Width * scale, box.Height * scale), match == shown.Active);
                }
            }

            context.RenderList.PopClip();
        }

        private void PaintMatchesInFlow(UiRenderContext context)
        {
            if (Highlights is not { } shown || !ReferenceEquals(shown.Document, _body.Document))
                return;

            var editor = (StandardRichEdit)_body;
            _flowMatches ??= new WriterFlowGeometry();
            context.RenderList.PushClip(new BRect(editor.Bounds.Left + editor.PaddingX, editor.Bounds.Top + editor.PaddingY,
                Math.Max(0, editor.Bounds.Width - (2 * editor.PaddingX)), Math.Max(0, editor.Bounds.Height - (2 * editor.PaddingY))));
            foreach ((int match, BRect box) in _flowMatches.LocateShown(editor, shown.Matches))
                PaintMatch(context.RenderList, box, match == shown.Active);
            context.RenderList.PopClip();
        }

        private static void PaintMatch(BRenderList list, BRect box, bool isActive)
        {
            if (isActive)
                list.StrokeRect(new BRect(box.Left - 1, box.Top, box.Width + 2, box.Height), WriterPalette.Accent, 1.5);
            else
                list.FillRect(box, WriterPalette.Match);
        }
    }
}
