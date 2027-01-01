using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;
using Broiler.Graphics.Geometry;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>Body lines in page order, with source lookup for one pagination snapshot.</summary>
/// <remarks>
/// A page leaves out the spaces and tabs a line ends with, as nobody sees them on paper. In an editor the caret is
/// behind them after every space that is typed, and there was none until the next letter came. A phone put its
/// keyboard away each time.
/// </remarks>
internal sealed class WriterPageLineIndex : IRichEditGeometry
{
    /// <summary>What ends a line and not its paragraph.</summary>
    private const char LineBreak = '\u2028';

    private static int _nextRevision;
    private readonly int _revision = Interlocked.Increment(ref _nextRevision);
    private readonly PaginatedDocument _pages;
    private readonly RichTextDocument _document;
    private readonly List<Line> _lines = [];
    private readonly Dictionary<int, Line[]> _byParagraph;
    private readonly ILookup<int, Line> _byPage;
    private readonly string _fontFamily;
    private (Line Line, int Offset, double Width)? _blank;

    /// <param name="fontFamily">The font of text that does not say which one it has.</param>
    internal WriterPageLineIndex(PaginatedDocument pages, RichTextDocument document, string fontFamily)
    {
        _pages = pages;
        _document = document;
        _fontFamily = fontFamily;
#if !BROILER_DOCUMENTS_SOURCE_GEOMETRY
        (int Paragraph, int End) above = (-1, 0);
#endif
        for (int pageIndex = 0; pageIndex < pages.PageCount; pageIndex++)
        {
            LayoutPage page = pages.Layout.Pages[pageIndex];
            foreach (var (layout, occurrence) in WriterPageOccurrences.SourceLines(page))
            {
                if (occurrence.Story != WriterPageStory.Body || occurrence.Paragraph >= document.ParagraphCount ||
                    occurrence.Bounds.Height <= 0)
                    continue;
#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
                var spans = WriterPageOccurrences.SourceSpans(layout, occurrence);
                if (spans.Length == 0 && layout.EmptyLineSourceOffset is null)
                    continue;
                _lines.Add(new Line(_lines.Count, pageIndex, layout, occurrence, document.Paragraphs[occurrence.Paragraph], spans));
#else
                RichTextParagraph paragraph = document.Paragraphs[occurrence.Paragraph];
                var pieces = layout.Pieces.Where(piece => piece.Width > 0 && piece.X < occurrence.Bounds.Right)
                    .Select(piece => (Piece: piece, Length: WriterPageOccurrences.SourceLength(paragraph, piece)))
                    .Where(item => item.Length > 0).ToArray();
                // A line with no known source positions cannot supply a visual caret.
                int? empty = pieces.Length > 0 ? 0 : EmptyLineStart(paragraph, above.Paragraph == occurrence.Paragraph ? above.End : null);
                if (empty is not { } start)
                    continue;
                var line = new Line(_lines.Count, pageIndex, layout, occurrence, paragraph, start, pieces,
                    !page.VerticalWriting && !paragraph.Style.RightToLeft);
                _lines.Add(line);
                above = (occurrence.Paragraph, line.VisibleEnd);
#endif
            }
        }

        _byParagraph = _lines.GroupBy(line => line.Paragraph)
            .ToDictionary(group => group.Key, group => group.OrderBy(line => line.Start).ToArray());
        _byPage = _lines.ToLookup(line => line.PageIndex);
    }

    public RichEditTextHit? HitTest(int fragment, BPoint point, RichEditHitTestMode mode)
    {
        if ((uint)fragment >= (uint)_pages.PageCount)
            return null;
        var page = _pages.Layout.Pages[fragment];
        var hit = mode == RichEditHitTestMode.Nearest
            ? WriterPageOccurrences.NearestBodyAt(page, _document, point)
            : WriterPageOccurrences.BodyAt(page, _document, point);
        if (hit is null)
            return null;
        int offset = _document.OffsetAt(_document.PositionAt(hit.Paragraph, hit.Offset));
        var at = _byPage[fragment].Where(line => line.Paragraph == hit.Paragraph && line.Bounds == hit.Bounds).ToArray();
        if (at is [{ IsEmpty: true } empty])
            offset = empty.Start;
        var line = at.FirstOrDefault(line => offset >= line.Start && offset <= line.End);
        if (line is not null && offset == line.VisibleEnd)
            offset = OffsetInBlank(line, point.X);
        return new RichEditTextHit(_document.PositionAt(hit.Paragraph, offset), line is null ? null : Id(line));
    }

    public RichEditLineGeometry? GetLine(RichTextPosition position, RichEditLineId? preferredLine = null, int? preferredFragment = null) =>
        ResolveLine(position, preferredLine, preferredFragment) is { } line ? Describe(line) : null;

    public RichEditLineGeometry? GetRelativeLine(RichEditLineId line, int delta, bool clamp = false)
    {
        if (ResolveId(line) is not { } source)
            return null;
        long index = (long)source.Order + delta;
        if (clamp)
            index = Math.Clamp(index, 0, _lines.Count - 1);
        return index >= 0 && index < _lines.Count ? Describe(_lines[(int)index]) : null;
    }

    public RichTextPosition? GetPositionInLine(RichEditLineId line, double inlineCoordinate)
    {
        if (ResolveId(line) is not { } target)
            return null;
        int offset = target.OffsetAt(Math.Min(inlineCoordinate, target.Bounds.Right));
        return _document.PositionAt(target.Paragraph, offset == target.VisibleEnd ? OffsetInBlank(target, inlineCoordinate) : offset);
    }

    public RichEditCaretGeometry? GetCaret(RichTextPosition position, RichEditLineId? preferredLine = null, int? preferredFragment = null) =>
        GetCaret(position, preferredLine, preferredFragment, null);

    internal RichEditCaretGeometry? GetCaret(RichTextPosition position, RichEditLineId? preferredLine, int? preferredFragment,
        double? preferredInlineCoordinate)
    {
        if (ResolveLine(position, preferredLine, preferredFragment) is not { } line)
            return null;
        int offset = _document.OffsetAt(position);
        BRect bounds = offset > line.VisibleEnd
            ? CaretInBlank(line, offset)
            : line.CaretBounds(offset, preferredInlineCoordinate);
        return new RichEditCaretGeometry(Id(line), bounds.Height > 0 ? bounds.Left : line.Bounds.Left, bounds);
    }

    /// <summary>The caret behind spaces that a line ends with. They may go on past the margin, and it stays there, as in other word processors.</summary>
    private BRect CaretInBlank(Line line, int offset)
    {
        BRect end = line.CaretBounds(line.VisibleEnd, null);
        return end.IsEmpty ? end : new BRect(
            line.IsReversed ? Math.Min(end.Left, Math.Max(end.Left - BlankWidth(line, offset), line.Left))
                : Math.Max(end.Left, Math.Min(end.Left + BlankWidth(line, offset), line.Right)),
            end.Top, end.Width, end.Height);
    }

    /// <summary>Which of the places behind the last letter of a line is the nearest to <paramref name="x"/>.</summary>
    private int OffsetInBlank(Line line, double x)
    {
        if (line.End == line.VisibleEnd || line.CaretBounds(line.VisibleEnd, null) is not { IsEmpty: false } end ||
            (line.IsReversed ? x >= end.Left : x <= end.Left))
            return line.VisibleEnd;

        // Each of them has to be measured, and there may be hundreds.
        double wanted = Math.Abs(x - end.Left);
        int low = line.VisibleEnd + 1;
        int high = line.End;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if (Width(middle) < wanted)
                low = middle + 1;
            else
                high = middle;
        }

        return wanted - Width(low - 1) < Width(low) - wanted ? low - 1 : low;

        double Width(int offset) => offset == line.VisibleEnd ? 0 : Math.Abs(CaretInBlank(line, offset).Left - end.Left);
    }

    /// <summary>
    /// How much room the spaces and tabs between the last letter of a line and <paramref name="offset"/> take. A letter
    /// behind them keeps them on the line, so the line is set once more with one, by what sets the page.
    /// </summary>
    private double BlankWidth(Line line, int offset)
    {
        if (_blank is { } known && known.Line == line && known.Offset == offset)
            return known.Width;

        RichTextParagraph paragraph = _document.Paragraphs[line.Paragraph];
        RichTextParagraph text = paragraph.SplitAt(offset).Head.SplitAt(line.Start).Tail;
        text = text.InsertText(text.Length, line.IsReversed ? "\u05D0" : "i", paragraph.StyleBefore(offset))
            .WithParagraphStyle(paragraph.Style with { FirstLineIndent = line.Start == 0 ? paragraph.Style.FirstLineIndent : null, DropCap = null });
        RichTextDocument alone = RichTextDocument.FromParagraphs([text]).WithStyleDefaults(_document.StyleDefaults)
            .WithPageGeometry((_document.PageGeometry ?? PageGeometry.A4) with { Width = 10_000, ColumnCount = 1 });
        using PaginatedDocument pages = WriterPageLayout.Paginate(alone, _fontFamily);
        var set = new WriterPageLineIndex(pages, alone, _fontFamily);
        double width = Seen(offset - line.Start) is { IsEmpty: false } letter && Seen(line.VisibleEnd - line.Start) is { IsEmpty: false } last
            ? Math.Abs(letter.Left - last.Left) : 0;
        _blank = (line, offset, width);
        return width;

        // Nothing is measured for this one, where the letter is not to be seen either, as in hidden text.
        BRect Seen(int place) => set.Find(0, place, null) is { } found && place <= found.VisibleEnd ? found.CaretBounds(place, null) : BRect.Empty;
    }

#if !BROILER_DOCUMENTS_SOURCE_GEOMETRY
    /// <summary>
    /// Where a line with nothing to see on it is in its paragraph: at the start of it, or behind the break that ended
    /// the line above, whose last letter is at <paramref name="above"/>. Null where neither explains the line.
    /// </summary>
    private static int? EmptyLineStart(RichTextParagraph paragraph, int? above)
    {
        int from = above ?? 0;
        int end = paragraph.Text.IndexOf(LineBreak, from);
        if (!string.IsNullOrWhiteSpace(paragraph.Text[from..(end < 0 ? paragraph.Length : end)]))
            return null;
        return above is null ? 0 : end < 0 ? null : end + 1;
    }
#endif

    public IEnumerable<BRect> GetSelectionBounds(int fragment, RichTextRange range, BRect clip)
    {
        if ((uint)fragment >= (uint)_pages.PageCount || range.IsEmpty || clip.IsEmpty)
            yield break;
        foreach (BRect bounds in WriterPageOccurrences.SelectionBoxes(_pages.Layout.Pages[fragment], _document, range))
        {
            BRect visible = bounds.Intersect(clip);
            if (!visible.IsEmpty)
                yield return visible;
        }
    }

    /// <summary>Where each of <paramref name="matches"/> is on a page, with which of them it is. They are in reading order.</summary>
    internal IEnumerable<(int Match, BRect Box)> GetMatchBounds(int page, IReadOnlyList<WriterMatch> matches)
    {
        foreach (IGrouping<int, Line> lines in _byPage[page].GroupBy(line => line.Paragraph))
        {
            // A long paragraph has only some of its places on this page.
            (int Paragraph, int Offset) from = (lines.Key, lines.Min(line => line.Start));
            int to = lines.Max(line => line.End);
            int low = 0;
            int high = matches.Count;
            while (low < high)
            {
                int middle = low + ((high - low) / 2);
                if ((matches[middle].Paragraph, matches[middle].End).CompareTo(from) <= 0)
                    low = middle + 1;
                else
                    high = middle;
            }

            for (int match = low; match < matches.Count && matches[match].Paragraph == lines.Key && matches[match].Start < to; match++)
            {
                foreach (BRect box in WriterPageOccurrences.SelectionBoxes(_pages.Layout.Pages[page], _document, matches[match].RangeIn(_document)))
                    yield return (match, box);
            }
        }
    }

    private RichEditLineId Id(Line line) => new(_revision, line.PageIndex, line.Order);

    private RichEditLineGeometry Describe(Line line) => new(Id(line),
        _document.PositionAt(line.Paragraph, line.Start), _document.PositionAt(line.Paragraph, line.End),
        line.Bounds.Left, line.Bounds.Top, line.Bounds.Height);

    private Line? ResolveId(RichEditLineId id) =>
        id.Revision == _revision && (uint)id.Index < (uint)_lines.Count && _lines[id.Index].PageIndex == id.Fragment
            ? _lines[id.Index] : null;

    private Line? ResolveLine(RichTextPosition position, RichEditLineId? preferredLine, int? preferredPage)
    {
        int paragraph = _document.ParagraphIndexAt(position);
        int offset = _document.OffsetAt(position);
        if (preferredLine is { } id && ResolveId(id) is { } line && line.Paragraph == paragraph &&
            offset >= line.Start && offset <= line.End)
            return line;
        return Find(paragraph, offset, preferredPage);
    }

    private Line? Find(int paragraph, int offset, int? preferredPage)
    {
        if (!_byParagraph.TryGetValue(paragraph, out var lines))
            return null;
        int lo = 0;
        int hi = lines.Length;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (lines[mid].Start <= offset) lo = mid + 1;
            else hi = mid;
        }
        if (lo == 0)
            return null;
        int start = lines[lo - 1].Start;
        int first = lo - 1;
        while (first > 0 && lines[first - 1].Start == start)
            first--;
        for (int i = first; i < lo; i++)
            if (lines[i].PageIndex == preferredPage)
                return lines[i];
        return lines[first];
    }

    private sealed class Line(
        int order, int pageIndex, LayoutLine layout, WriterPageOccurrence occurrence, RichTextParagraph paragraph,
#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
        WriterPageOccurrences.SourceSpan[] spans)
#else
        int emptyStart, (LayoutPiece Piece, int Length)[] pieces, bool horizontalLtr)
#endif
    {
        private int? _end;

        internal int Order { get; } = order;
        internal int PageIndex { get; } = pageIndex;
        internal int Paragraph => occurrence.Paragraph;
        internal BRect Bounds => occurrence.Bounds;

        /// <summary>How far to the left the text may go, whether or not it does.</summary>
        internal double Left => layout.IndentLeft;

        /// <summary>The same to the right.</summary>
        internal double Right => layout.IndentLeft + layout.IndentWidth;

        /// <summary>The last place on the line, which is behind its spaces where the paragraph or a break ends it.</summary>
        internal int End => _end ??= FindEnd();

        private int FindEnd()
        {
            int end = VisibleEnd;
            while (end < paragraph.Length && char.IsWhiteSpace(paragraph.Text[end]) && paragraph.Text[end] != LineBreak)
                end++;
            // Spaces between two words of which the second is on the next line belong to neither.
            return end == paragraph.Length || paragraph.Text[end] == LineBreak ? end : VisibleEnd;
        }

#if BROILER_DOCUMENTS_SOURCE_GEOMETRY
        internal bool IsEmpty => spans.Length == 0;
        internal bool IsReversed => paragraph.Style.RightToLeft;
        internal int Start { get; } = spans.Length == 0 ? occurrence.Offset : spans.Min(span => span.Start);

        /// <summary>Behind the last letter there is to see.</summary>
        internal int VisibleEnd { get; } = spans.Length == 0 ? occurrence.Offset : spans.Max(span => span.End);

        internal BRect CaretBounds(int offset, double? preferredInlineCoordinate)
        {
            if (spans.Length == 0)
                return new BRect(Bounds.Left, Bounds.Top, 1, Bounds.Height);
            double? best = null;
            foreach (var span in spans)
            {
                if (offset >= span.Start && offset <= span.End)
                {
                    double x = offset == span.End ? span.EndX : span.StartX;
                    if (preferredInlineCoordinate is not double preferred)
                        return new BRect(x, Bounds.Top, 1, Bounds.Height);
                    if (best is null || Math.Abs(x - preferred) < Math.Abs(best.Value - preferred))
                        best = x;
                }
            }
            return best is double edge ? new BRect(edge, Bounds.Top, 1, Bounds.Height) : BRect.Empty;
        }

        internal int OffsetAt(double x) => WriterPageOccurrences.OffsetAt(spans, x, Start);
#else
        internal bool IsEmpty => pieces.Length == 0;
        internal bool IsReversed => false;
        internal int Start { get; } = pieces.Length == 0 ? emptyStart : pieces.Min(item => item.Piece.SourceOffset);

        /// <summary>Behind the last letter there is to see.</summary>
        internal int VisibleEnd { get; } = pieces.Length == 0 ? emptyStart : pieces.Max(item => item.Piece.SourceOffset + item.Length);

        internal BRect CaretBounds(int offset, double? preferredInlineCoordinate)
        {
            if (!horizontalLtr)
                return BRect.Empty;
            if (pieces.Length == 0)
                return new BRect(Bounds.Left, Bounds.Top, 1, Bounds.Height);
            foreach (var (piece, length) in pieces)
            {
                int within = offset - piece.SourceOffset;
                if (within < 0 || within > length)
                    continue;
                double x = piece.X + WriterPageOccurrences.PieceAdvance(piece, length, within);
                return new BRect(Math.Min(x, Bounds.Right), Bounds.Top, 1, Bounds.Height);
            }
            return BRect.Empty;
        }

        internal int OffsetAt(double x)
        {
            if (!horizontalLtr || pieces.Length == 0)
                return Start;
            int offset = Start;
            foreach (var (piece, length) in pieces)
            {
                if (x < piece.X)
                    break;
                if (x < piece.X + piece.Width)
                    return Math.Min(piece.SourceOffset + length, WriterPageOccurrences.FindOffset(paragraph, piece, x - piece.X));
                offset = piece.SourceOffset + length;
            }
            return offset;
        }
#endif
    }
}
