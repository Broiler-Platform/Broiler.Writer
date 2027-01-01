using System;
using Broiler.Documents.Model;
using Broiler.UI.RichEdit;

namespace Broiler.Writer;

/// <summary>
/// The formatting that everything selected has in common, or that the next letter will have when nothing
/// is selected. Whatever is not the same throughout is null.
/// </summary>
/// <remarks>
/// The editor answers for the last letter of a selection. That is what its commands go by, and it is not
/// what somebody sees who has a bold heading and the text under it selected.
/// </remarks>
/// <param name="Family">The font, which is the document's own where the text names none.</param>
/// <param name="Size">The size in points, which is the document's own where the text states none.</param>
internal readonly record struct WriterFormatting(
    string? Family,
    double? Size,
    bool? Bold,
    bool? Italic,
    bool? Underline,
    bool? Strikethrough,
    TextCapitalization? Capitalization,
    TextAlignment? Alignment,
    ListKind? List)
{
    public static WriterFormatting Of(UiRichEdit editor)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        int first = document.ParagraphIndexAt(selection.Start);
        int last = document.ParagraphIndexAt(selection.End);
        int from = document.OffsetAt(selection.Start);
        int to = document.OffsetAt(selection.End);

        WriterFormatting? common = null;
        for (int index = first; index <= last && !selection.IsEmpty; index++)
        {
            RichTextParagraph paragraph = document.Paragraphs[index];
            int start = index == first ? from : 0;
            int end = index == last ? to : paragraph.Length;
            int at = 0;
            foreach (StyleRun run in paragraph.Runs)
            {
                // A picture has a font like any character has, and nobody can see which.
                if (at < end && at + run.Length > start && !run.Style.IsImage)
                    common = common is { } so ? so.And(Of(document, run.Style)) : Of(document, run.Style);
                at += run.Length;
            }
        }

        WriterFormatting result = common ?? Of(document, editor.CaretInlineStyle);
        ParagraphStyle paragraphs = document.Paragraphs[first].Style;
        result = result with { Alignment = paragraphs.Alignment, List = paragraphs.ListKind };
        for (int index = first + 1; index <= last; index++)
        {
            ParagraphStyle style = document.Paragraphs[index].Style;
            result = result with
            {
                Alignment = Same(result.Alignment, style.Alignment),
                List = Same(result.List, style.ListKind),
            };
        }

        return result;
    }

    /// <summary>The formatting of one style, with what it leaves to the document filled in.</summary>
    public static WriterFormatting Of(RichTextDocument document, InlineStyle style) => new(
        WriterFonts.FamilyOf(document, style), WriterFonts.SizeOf(document, style),
        style.Bold, style.Italic, style.Underline, style.Strikethrough, style.Capitalization, Alignment: null, List: null);

    private WriterFormatting And(WriterFormatting other) => new(
        string.Equals(Family, other.Family, StringComparison.OrdinalIgnoreCase) ? Family : null,
        Same(Size, other.Size),
        Same(Bold, other.Bold),
        Same(Italic, other.Italic),
        Same(Underline, other.Underline),
        Same(Strikethrough, other.Strikethrough),
        Same(Capitalization, other.Capitalization),
        Alignment: null,
        List: null);

    private static T? Same<T>(T? one, T? other) where T : struct => Nullable.Equals(one, other) ? one : null;
}
