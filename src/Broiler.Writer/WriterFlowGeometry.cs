using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.UI;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>Says where the continuous view draws a range of text, at any zoom.</summary>
/// <remarks>
/// The editor knows and has no way of being asked. It does paint a highlight wherever it is told
/// to, so a second editor that nobody sees is given the same document and the same width, and the
/// rectangles it fills in a colour nothing else has are the answer. The pages have
/// <see cref="WriterPageLineIndex"/> for this.
/// </remarks>
internal sealed class WriterFlowGeometry : IDisposable
{
    private static readonly BColor Mark = BColor.FromArgb(0x01020304);

    /// <summary>
    /// What the places of a search are filled in where nobody sees it. Hardly there, and with the
    /// number of the place for a colour, so that each rectangle says by itself whose it is.
    /// </summary>
    private const uint Numbered = 0x01000000;

    /// <summary>
    /// The most places times letters of a paragraph worth finding. The editor asks every letter of a
    /// paragraph for its style among all there are, so a text file without a single line break and one
    /// letter to look for would keep everybody waiting for seconds. This takes half of one.
    /// </summary>
    private const long MaximumEffort = 100_000_000;

    /// <summary>Taller than any document, so that nothing is left out for being scrolled away.</summary>
    private const double Endless = 1e9;

    private readonly StandardRichEdit _unseen = new() { SecondarySelectionBackground = Mark };
    private IReadOnlyList<WriterMatch>? _matches;
    private RichTextDocument? _matched;
    private RichTextDocument? _numbered;

    /// <summary>
    /// The rectangles <paramref name="range"/> covers in <paramref name="shown"/>, were it
    /// <paramref name="width"/> wide and read at <paramref name="zoom"/>. They are measured from the
    /// editor's top left corner with nothing scrolled. None are found while it is in no window.
    /// </summary>
    public IReadOnlyList<BRect> Locate(StandardRichEdit shown, RichTextRange range, double width, double zoom)
    {
        if (shown.Session is not { } session)
            return [];

        Follow(shown, shown.Document);
        _unseen.Zoom = zoom;
        _unseen.SecondarySelection = range;
        _unseen.Measure(new BSize(width, Endless));
        _unseen.Arrange(new BRect(0, 0, width, Endless));

        var drawn = new BRenderList();
        _unseen.Render(new UiRenderContext(drawn, session, session.Host));
        return [.. drawn.Commands.OfType<BRenderCommand.FillRect>()
            .Where(command => command.Color == Mark).Select(command => command.Rect)];
    }

    /// <summary>
    /// The places of a search that can be seen in <paramref name="shown"/> now, where they are in the
    /// window, with which of <paramref name="matches"/> each belongs to.
    /// </summary>
    /// <remarks>
    /// One that is never shown has room for one highlight. But it paints the background of every run, so
    /// the places are given one each and all of them found at once. That changes no letter and no width,
    /// and so nothing about where they are. Only what is in view is painted, which is as quick as
    /// drawing the editor itself. When there are too many of them for that, none are found.
    /// </remarks>
    public IReadOnlyList<(int Match, BRect Box)> LocateShown(StandardRichEdit shown, IReadOnlyList<WriterMatch> matches)
    {
        if (shown.Session is not { } session || shown.Bounds.IsEmpty)
            return [];

        if (!ReferenceEquals(_matches, matches) || !ReferenceEquals(_matched, shown.Document))
            (_matches, _matched, _numbered) = (matches, shown.Document, Number(shown.Document, matches));
        if (_numbered is null)
            return [];

        Follow(shown, _numbered);
        _unseen.Zoom = shown.Zoom;
        _unseen.SecondarySelection = null;
        _unseen.Measure(new BSize(shown.Bounds.Width, shown.Bounds.Height));
        _unseen.Arrange(shown.Bounds);
        ScrollTo(_unseen, shown.VerticalScrollOffset, shown.HorizontalScrollOffset);

        var drawn = new BRenderList();
        _unseen.Render(new UiRenderContext(drawn, session, session.Host));
        var places = new List<(int Match, BRect Box)>();
        foreach (BRenderCommand.FillRect fill in drawn.Commands.OfType<BRenderCommand.FillRect>())
        {
            uint number = fill.Color.ToArgb() - Numbered;
            if (number > 0 && number <= (uint)matches.Count)
                places.Add(((int)number - 1, fill.Rect));
        }

        return places;
    }

    /// <summary>Scrolls an editor to an offset, which it only offers to do as far as something is in view.</summary>
    public static void ScrollTo(StandardRichEdit editor, double down, double across = 0)
    {
        // Asking for as much as the window shows leaves it one place to go.
        double margin = editor.Document.PageGeometry is { IsUsable: true } sheet ? sheet.MarginTop * editor.Zoom : 0;
        editor.ScrollToStart();
        editor.MakeVisible(new BRect(LeftOf(editor) + across, editor.Bounds.Top + editor.PaddingY + margin + down,
            Math.Max(0, editor.Bounds.Width - (2 * editor.PaddingX)), Math.Max(0, editor.Bounds.Height - (2 * editor.PaddingY))));
    }

    public void Dispose() => _unseen.Dispose();

    /// <summary>Where the text of an editor starts that is not scrolled sideways.</summary>
    private static double LeftOf(StandardRichEdit editor)
    {
        if (editor.Document.PageGeometry is { IsUsable: true } sheet)
        {
            return editor.Bounds.Left + Math.Max(editor.PaddingX, (editor.Bounds.Width - (sheet.Width * editor.Zoom)) / 2) +
                (sheet.MarginLeft * editor.Zoom);
        }

        // A shape can stand to the left of the text, which makes room for it.
        double gutter = editor.Document.Shapes.Where(shape => shape.OffsetX < 0).Select(shape => -shape.OffsetX).DefaultIfEmpty(0).Max();
        return editor.Bounds.Left + editor.PaddingX + (gutter * editor.Zoom);
    }

    /// <summary>The document with a background of its own for each match, or null when that is not worth it.</summary>
    private static RichTextDocument? Number(RichTextDocument document, IReadOnlyList<WriterMatch> matches)
    {
        RichTextParagraph[] paragraphs = [.. document.Paragraphs];
        if (matches.Sum(match => (long)paragraphs[match.Paragraph].Length) > MaximumEffort)
            return null;

        int first = 0;
        while (first < matches.Count)
        {
            int paragraph = matches[first].Paragraph;
            int next = first;
            while (next < matches.Count && matches[next].Paragraph == paragraph)
                next++;

            int before = first;
            WriterMatch[] places = [.. matches.Skip(first).Take(next - first)];
            paragraphs[paragraph] = WriterReplacement.ChangeEach(paragraphs[paragraph], places, (part, index, start) =>
                part.ApplyInlineStyle(start, places[index].Length,
                    new InlineStyleDelta { Background = BColor.FromArgb(Numbered | (uint)(before + index + 1)) }));
            first = next;
        }

        return WriterReplacement.WithParagraphs(document, paragraphs);
    }

    /// <summary>Takes over everything that decides where a line breaks and how tall it is.</summary>
    private void Follow(StandardRichEdit shown, RichTextDocument document)
    {
        _unseen.Font = shown.Font;
        _unseen.PaddingX = shown.PaddingX;
        _unseen.PaddingY = shown.PaddingY;
        _unseen.IndentWidth = shown.IndentWidth;
        _unseen.TabStopWidth = shown.TabStopWidth;
        _unseen.Wrapping = shown.Wrapping;
        _unseen.ShowHiddenText = shown.ShowHiddenText;
#if BROILER_SHARED_PARAGRAPH_COMPOSITION
        _unseen.UseSharedParagraphComposition = shown.UseSharedParagraphComposition;
#endif
        _unseen.HorizontalScrollPolicy = shown.HorizontalScrollPolicy;
        if (!ReferenceEquals(_unseen.Document, document))
            _unseen.Document = document;
    }
}
