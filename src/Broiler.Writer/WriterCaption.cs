using System;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>Draws a line of text in a control of the Writer's own.</summary>
/// <remarks>
/// Broiler.UI puts the middle of a caption where its own ink has it. That is right for one alone, and moves
/// "Help" up beside "File", because it has a letter that reaches down. Everything here stands on the line that
/// Broiler.UI gives a caption without such letters, so that both kinds of controls go together.
/// </remarks>
internal static class WriterCaption
{
    private const string Ellipsis = "…";

    /// <param name="origin">The top left corner of the line, which is as tall as lines of the font are.</param>
    /// <param name="scale">How many pixels there are to a unit. The line is put on whole ones, and the text is sharp.</param>
    public static void Draw(BRenderList list, string text, BFontStyle font, BColor color, BPoint origin, double scale)
    {
        if (!double.IsFinite(scale) || scale <= 0)
            scale = 1;
        double baseline = StandardControlPaint.CaptionTextRun("H", font, color).Baseline!.Value;
        double top = (Math.Floor(((origin.Y + baseline) * scale) + 0.5) / scale) - baseline;
        list.DrawText(new BTextRun(text, font, color) { Baseline = baseline }, new BPoint(origin.X, top));
    }

    /// <summary>A text, or as much of its beginning as there is room for and dots for the rest.</summary>
    public static string Fit(string text, BFontStyle font, double width)
    {
        if (BTextMeasurer.MeasureAdvance(text, font) <= width)
            return text;

        int length = text.Length;
        while (length > 0 && BTextMeasurer.MeasureAdvance(text[..length].TrimEnd() + Ellipsis, font) > width)
            length -= length > 1 && char.IsLowSurrogate(text[length - 1]) ? 2 : 1;
        return length == 0 ? string.Empty : text[..length].TrimEnd() + Ellipsis;
    }
}
