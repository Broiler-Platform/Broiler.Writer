using System;
using System.Collections.Generic;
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
/// <param name="Capitals">Every capitalization there is in it, each as the bit of its number.</param>
/// <param name="Alignments">The same for the alignments of its paragraphs.</param>
/// <param name="Lists">The same for the kinds of list they are in, or none.</param>
internal readonly record struct WriterFormatting(
    string? Family,
    double? Size,
    bool? Bold,
    bool? Italic,
    bool? Underline,
    bool? Strikethrough,
    int Capitals,
    int Alignments,
    int Lists)
{
    /// <summary>
    /// Whether what <paramref name="command"/> turns on is on for everything selected, for none of it, or
    /// for some of it, which is null. A command that turns nothing on is not on.
    /// </summary>
    public bool? IsOn(RichEditCommand command) => command switch
    {
        RichEditCommand.Bold => Bold,
        RichEditCommand.Italic => Italic,
        RichEditCommand.Underline => Underline,
        RichEditCommand.Strikethrough => Strikethrough,
        RichEditCommand.AllCaps => Has(Capitals, (int)TextCapitalization.AllCaps),
        RichEditCommand.SmallCaps => Has(Capitals, (int)TextCapitalization.SmallCaps),
        RichEditCommand.AlignLeft => Has(Alignments, (int)TextAlignment.Left),
        RichEditCommand.AlignCenter => Has(Alignments, (int)TextAlignment.Center),
        RichEditCommand.AlignRight => Has(Alignments, (int)TextAlignment.Right),
        RichEditCommand.AlignJustify => Has(Alignments, (int)TextAlignment.Justify),
        RichEditCommand.BulletList => Has(Lists, (int)ListKind.Bullet),
        RichEditCommand.NumberedList => Has(Lists, (int)ListKind.Numbered),
        _ => false,
    };

    public static WriterFormatting Of(UiRichEdit editor)
    {
        RichTextDocument document = editor.Document;
        WriterFormatting? common = null;
        foreach (InlineStyle style in SelectedStyles(editor))
            common = common is { } so ? so.And(Of(document, style)) : Of(document, style);

        int alignments = 0;
        int lists = 0;
        int last = document.ParagraphIndexAt(editor.Selection.End);
        for (int index = document.ParagraphIndexAt(editor.Selection.Start); index <= last; index++)
        {
            ParagraphStyle style = document.Paragraphs[index].Style;
            alignments |= 1 << (int)style.Alignment;
            lists |= 1 << (int)style.ListKind;
        }

        return (common ?? Of(document, editor.CaretInlineStyle)) with { Alignments = alignments, Lists = lists };
    }

    /// <summary>
    /// The style of the first letter that is selected, or of the next one that is typed when none is. A dialog
    /// that has room for one style begins with this.
    /// </summary>
    public static InlineStyle FirstOf(UiRichEdit editor)
    {
        foreach (InlineStyle style in SelectedStyles(editor))
            return style;
        return editor.CaretInlineStyle;
    }

    /// <summary>The style of each piece of text that is selected, one after the other.</summary>
    private static IEnumerable<InlineStyle> SelectedStyles(UiRichEdit editor)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        if (selection.IsEmpty)
            yield break;

        int first = document.ParagraphIndexAt(selection.Start);
        int last = document.ParagraphIndexAt(selection.End);
        for (int index = first; index <= last; index++)
        {
            RichTextParagraph paragraph = document.Paragraphs[index];
            int start = index == first ? document.OffsetAt(selection.Start) : 0;
            int end = index == last ? document.OffsetAt(selection.End) : paragraph.Length;
            int at = 0;
            foreach (StyleRun run in paragraph.Runs)
            {
                // A picture has a font like any character has, and nobody can see which.
                if (at < end && at + run.Length > start && !run.Style.IsImage)
                    yield return run.Style;
                at += run.Length;
            }
        }
    }

    /// <summary>
    /// The formatting in a few words, for the line along the bottom: what all of it has that plain text of
    /// <paramref name="document"/> has not, and that there is more when only some of it does.
    /// </summary>
    public string Describe(RichTextDocument document)
    {
        WriterFormatting plain = Of(document, InlineStyle.Default);
        var names = new List<string>();
        if (Bold == true) names.Add("bold");
        if (Italic == true) names.Add("italic");
        if (Underline == true) names.Add("underline");
        if (Strikethrough == true) names.Add("strike");
        if (IsOn(RichEditCommand.AllCaps) == true) names.Add("all caps");
        if (IsOn(RichEditCommand.SmallCaps) == true) names.Add("small caps");
        if (Family is not null && !string.Equals(Family, plain.Family, StringComparison.OrdinalIgnoreCase)) names.Add(Family);
        if (Size is { } points && points != plain.Size) names.Add(WriterFonts.DescribeSize(points));
        bool isMixed = Family is null || Size is null || (Bold, Italic, Underline, Strikethrough) is (null, _, _, _) or (_, null, _, _) or (_, _, null, _) or (_, _, _, null) ||
            (Capitals & (Capitals - 1)) != 0;
        if (isMixed)
            names.Add(WriterValueBox.Mixed.ToLowerInvariant());
        return names.Count == 0 ? "plain" : string.Join(" + ", names);
    }

    /// <summary>The formatting of one style, with what it leaves to the document filled in.</summary>
    public static WriterFormatting Of(RichTextDocument document, InlineStyle style) => new(
        WriterFonts.FamilyOf(document, style), WriterFonts.SizeOf(document, style),
        style.Bold, style.Italic, style.Underline, style.Strikethrough, 1 << (int)style.Capitalization, Alignments: 0, Lists: 0);

    private WriterFormatting And(WriterFormatting other) => new(
        string.Equals(Family, other.Family, StringComparison.OrdinalIgnoreCase) ? Family : null,
        Same(Size, other.Size),
        Same(Bold, other.Bold),
        Same(Italic, other.Italic),
        Same(Underline, other.Underline),
        Same(Strikethrough, other.Strikethrough),
        Capitals | other.Capitals,
        Alignments: 0,
        Lists: 0);

    private static T? Same<T>(T? one, T? other) where T : struct => Nullable.Equals(one, other) ? one : null;

    private static bool? Has(int kinds, int kind) => kinds == 1 << kind ? true : (kinds & (1 << kind)) != 0 ? null : false;
}
