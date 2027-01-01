using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;

namespace Broiler.Writer;

/// <summary>
/// The document behind Help, Open sample document: the keys that work, what the Formatting Codes are
/// for, and some text to try both on.
/// </summary>
/// <remarks>
/// A text like it used to be what the Writer started with, and the first thing anybody did was to
/// delete it. It only names what this Writer answers, which a test holds it to.
/// </remarks>
internal static class WriterSampleDocument
{
    private const double KeysWidth = 190;
    private const double MeaningWidth = 260;
    private static readonly TableCellPadding Padding = new(6, 3, 6, 3);

    private static readonly InlineStyle Bold = InlineStyle.Default with { Bold = true };
    private static readonly InlineStyle Italic = InlineStyle.Default with { Italic = true };
    private static readonly ParagraphStyle Body = ParagraphStyle.Default with { SpacingAfter = 8 };

    /// <param name="inBrowser">Whether a browser keeps some of the keys for itself.</param>
    /// <param name="canPrint">Whether there is a printer to speak of.</param>
    public static RichTextDocument Create(bool inBrowser = false, bool canPrint = true)
    {
        var paragraphs = new List<RichTextParagraph>
        {
            Heading(1, "Welcome to Broiler Writer", spacingBefore: 0),
            Text("This is a document to try things on. It has no file yet, so nothing you do here can spoil one. " +
                "Change it, save it under a name of your own, or close it."),
            Heading(2, "Keys", spacingBefore: 8),
            Text("Every command is in the menus. These keys are quicker."),
        };

        DocumentTable table = AddKeys(paragraphs, Keys(inBrowser, canPrint));

        paragraphs.AddRange(
        [
            Heading(2, "Formatting Codes", spacingBefore: 16),
            Text("Ctrl+Shift+F3 opens a pane under the page that spells out what the text is made of, and closes it again. This sentence has a ",
                ("bold", Bold), (" word and an ", InlineStyle.Default), ("italic", Italic),
                (" one, and the pane shows a code where each of them starts and ends.", InlineStyle.Default)),
            Step("Click a code to see on the page what it applies to."),
            Step("With the caret in front of a code, press Delete to take that formatting away. Ctrl+Z brings it back."),
            Step("Press Escape to go back to the page."),
            Heading(2, "Reading", spacingBefore: 8),
            Text("View has Fit page and Fit width, which go on fitting when the window changes. " +
                "Turn Pagination off there to write without pages."),
            Text($"{WriterShortcuts.Find.Gesture} looks in the text and in tables. Headers, footers and notes are left out."),
        ]);
        return RichTextDocument.FromParagraphs(paragraphs).WithTables([table]);
    }

    /// <summary>The keys worth knowing first, and what each is for.</summary>
    private static IEnumerable<(string Keys, string Meaning)> Keys(bool inBrowser, bool canPrint)
    {
        // A browser opens a window of its own on Ctrl+N, and keeps Ctrl+L and Ctrl+R as well.
        yield return inBrowser
            ? ("Ctrl+O, Ctrl+S", "Open, save")
            : ($"{WriterShortcuts.New.Gesture}, {WriterShortcuts.Open.Gesture}, {WriterShortcuts.Save.Gesture}", "New document, open, save");
        if (canPrint && !inBrowser)
            yield return ("Ctrl+P", "Print");
        yield return ("Ctrl+Z, Ctrl+Y", "Undo, redo");
        yield return ("Ctrl+B, Ctrl+I, Ctrl+U", "Bold, italic, underline");
        if (!inBrowser)
        {
            WriterShortcut[] alignment = [WriterShortcuts.AlignLeft, WriterShortcuts.AlignCenter, WriterShortcuts.AlignRight, WriterShortcuts.Justify];
            yield return (string.Join(", ", alignment.Select(shortcut => shortcut.Gesture)), "Align left, centre, right, justify");
        }

        yield return ($"{WriterShortcuts.Find.Gesture}, {WriterShortcuts.Replace.Gesture}, F3", "Find, replace, find the next");
        yield return ("Ctrl+plus, Ctrl+minus, Ctrl+0", "Larger, smaller, actual size");
        yield return ("Ctrl+Shift+F3", "Show or hide the Formatting Codes");
        yield return ("F6", "From the page to the codes, the menu and back");
    }

    private static DocumentTable AddKeys(List<RichTextParagraph> paragraphs, IEnumerable<(string Keys, string Meaning)> keys)
    {
        int start = paragraphs.Count;
        CellBorders rule = CellBorders.All(TableBorder.Solid(BColor.FromArgb(0xFF, 0xC3, 0xCC, 0xD6)));
        BColor heading = BColor.FromArgb(0xFF, 0xEE, 0xF3, 0xF8);
        var rows = new List<TableRow> { Row("Keys", "What they do", Bold, heading, isHeader: true) };
        rows.AddRange(keys.Select(key => Row(key.Keys, key.Meaning, InlineStyle.Default, default, isHeader: false)));
        return new DocumentTable(start, paragraphs.Count - start, rows, [KeysWidth, MeaningWidth]);

        TableRow Row(string left, string right, InlineStyle style, BColor shading, bool isHeader)
        {
            int first = paragraphs.Count;
            paragraphs.Add(RichTextParagraph.Create(left, style));
            paragraphs.Add(RichTextParagraph.Create(right, style));
            return new TableRow([Cell(first, 0), Cell(first + 1, 1)], isHeader);

            TableCell Cell(int paragraph, int column) => new(paragraph, 1, column, shading: shading, borders: rule, padding: Padding);
        }
    }

    private static RichTextParagraph Heading(int level, string text, float spacingBefore) => RichTextParagraph.Create(text,
        Bold with { FontSize = level == 1 ? 20 : 14 },
        ParagraphStyle.Default with { HeadingLevel = level, SpacingBefore = spacingBefore, SpacingAfter = 6, KeepWithNext = true });

    private static RichTextParagraph Step(string text) => RichTextParagraph.Create(text, InlineStyle.Default,
        ParagraphStyle.Default with { ListKind = ListKind.Numbered, SpacingAfter = 4 });

    private static RichTextParagraph Text(string text, params (string Text, InlineStyle Style)[] more)
    {
        RichTextParagraph paragraph = RichTextParagraph.Create(text, InlineStyle.Default, Body);
        foreach ((string part, InlineStyle style) in more)
            paragraph = paragraph.InsertText(paragraph.Length, part, style);
        return paragraph;
    }
}
