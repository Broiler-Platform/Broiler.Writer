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

    /// <summary>Taller than any document, so that nothing is left out for being scrolled away.</summary>
    private const double Endless = 1e9;

    private readonly StandardRichEdit _unseen = new() { SecondarySelectionBackground = Mark };

    /// <summary>
    /// The rectangles <paramref name="range"/> covers in <paramref name="shown"/>, were it
    /// <paramref name="width"/> wide and read at <paramref name="zoom"/>. They are measured from the
    /// editor's top left corner with nothing scrolled. None are found while it is in no window.
    /// </summary>
    public IReadOnlyList<BRect> Locate(StandardRichEdit shown, RichTextRange range, double width, double zoom)
    {
        if (shown.Session is not { } session)
            return [];

        Follow(shown);
        _unseen.Zoom = zoom;
        _unseen.SecondarySelection = range;
        _unseen.Measure(new BSize(width, Endless));
        _unseen.Arrange(new BRect(0, 0, width, Endless));

        var drawn = new BRenderList();
        _unseen.Render(new UiRenderContext(drawn, session, session.Host));
        return [.. drawn.Commands.OfType<BRenderCommand.FillRect>()
            .Where(command => command.Color == Mark).Select(command => command.Rect)];
    }

    public void Dispose() => _unseen.Dispose();

    /// <summary>Takes over everything that decides where a line breaks and how tall it is.</summary>
    private void Follow(StandardRichEdit shown)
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
        if (!ReferenceEquals(_unseen.Document, shown.Document))
            _unseen.Document = shown.Document;
    }
}
