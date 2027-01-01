using System.Reflection;
using System.Text;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>What counts as finding something, and what replacing it does to the document, without a window.</summary>
public sealed class WriterTextSearchTests
{
    private static readonly WriterSearchedView OnPages = new(HiddenText: false, HiddenSections: false, DeletedText: true);

    [Theory]
    [InlineData("The harbour and the Harbour", "harbour", false, false, "4+7 20+7")]
    [InlineData("The harbour and the Harbour", "harbour", true, false, "4+7")]
    [InlineData("harbours, harbour's, unharboured harbour", "harbour", false, true, "10+7 33+7")]
    [InlineData("harbour_1 harbour2 (harbour)", "harbour", false, true, "20+7")]
    [InlineData("aaaaa", "aa", false, false, "0+2 2+2")]
    [InlineData("one two", " ", false, false, "3+1")]
    [InlineData("C++ and C", "C++", false, true, "0+3")]
    [InlineData("a.b.c", ".", false, false, "1+1 3+1")]
    [InlineData("nothing of the kind", "harbour", false, false, "")]
    [InlineData("nothing", "", false, false, "")]
    [InlineData("", "harbour", false, false, "")]
    [InlineData("short", "a text longer than where it is looked for", false, false, "")]
    public void Plain_Text_Is_Found_Where_It_Is(string text, string query, bool matchCase, bool wholeWords, string expected)
    {
        Assert.Equal(expected, Places(text, query, matchCase, wholeWords));

        // And no differently when something in the text needs a closer look.
        Assert.Equal(expected, Places(text + "\u00B7", query, matchCase, wholeWords));
    }

    [Theory]
    // The same letter, written as one character or as two.
    [InlineData("Cr\u00E8me br\u00FBl\u00E9e", "cre\u0300me", "0+5")]
    [InlineData("Cre\u0300me", "cr\u00E8me", "0+6")]
    [InlineData("\u00C9t\u00E9 e\u0301te\u0301", "\u00C9T\u00C9", "0+3 4+5")]
    // Half a letter is not a letter.
    [InlineData("e\u0301te\u0301 e", "e", "6+1")]
    [InlineData("\u00E9", "e", "")]
    // Nor is half an emoji. The one of a pilot is a woman, a joiner and a rocket.
    [InlineData("\U0001F469\u200D\U0001F680 \U0001F680", "\U0001F680", "6+2")]
    [InlineData("\U0001F469\u200D\U0001F680", "\U0001F469\u200D\U0001F680", "0+5")]
    [InlineData("\U0001F44D\U0001F3FD \U0001F44D", "\U0001F44D", "5+2")]
    // What cannot be seen does not come between.
    [InlineData("10\u00A0km, 10\u202Fkm, 10 km", "10 km", "0+5 7+5 14+5")]
    [InlineData("co\u00ADoperate", "cooperate", "0+10")]
    [InlineData("cooperate", "co\u00ADoperate", "0+9")]
    // What can be seen does.
    [InlineData("\u201Cquoted\u201D", "\"quoted\"", "")]
    [InlineData("stra\u00DFe STRASSE", "strasse", "7+7")]
    // Other scripts.
    [InlineData("\u05E9\u05DC\u05D5\u05DD and \u05E9\u05DC\u05D5\u05DD", "\u05E9\u05DC\u05D5\u05DD", "0+4 9+4")]
    [InlineData("\u0421\u041B\u041E\u0412\u041E \u0441\u043B\u043E\u0432\u043E", "\u0441\u043B\u043E\u0432\u043E", "0+5 6+5")]
    [InlineData("\u6771\u4EAC\u90FD\u5E81", "\u4EAC\u90FD", "1+2")]
    public void Text_Is_Found_The_Way_It_Reads(string text, string query, string expected) =>
        Assert.Equal(expected, Places(text, query));

    [Theory]
    [InlineData("\u6771\u4EAC\u90FD\u5E81", "\u4EAC\u90FD", "1+2")]
    [InlineData("caf\u00E9s caf\u00E9", "caf\u00E9", "6+4")]
    [InlineData("cafe\u0301s cafe\u0301", "caf\u00E9", "7+5")]
    [InlineData("na\u00EFve na\u00EFvet\u00E9", "na\u00EFve", "0+5")]
    public void Whole_Words_Know_Other_Letters_Than_English_Ones(string text, string query, string expected) =>
        Assert.Equal(expected, Places(text, query, wholeWords: true));

    [Fact]
    public void A_Query_Of_Nothing_Visible_Looks_For_Nothing()
    {
        Assert.Empty(Find("co\u00ADoperate", "\u00AD"));
        Assert.Empty(Find("a " + InlineImage.PlaceholderText + " b", InlineImage.PlaceholderText));
    }

    [Fact]
    public void Looking_Closely_Finds_What_Looking_Quickly_Does()
    {
        // The two ways a text is searched, on texts made to have matches that touch and overlap.
        var random = new Random(12);
        for (int round = 0; round < 400; round++)
        {
            string text = Random(random, 40);
            string query = Random(random, 1 + random.Next(3));
            bool matchCase = random.Next(2) == 0;
            bool wholeWords = random.Next(2) == 0;
            string quickly = Places(text, query, matchCase, wholeWords);

            Assert.Equal(quickly, Places(text + "\u00B7", query, matchCase, wholeWords));
        }

        static string Random(Random random, int length) =>
            string.Concat(Enumerable.Range(0, length).Select(_ => "aAbB _-"[random.Next(7)]));
    }

    [Fact]
    public void A_Word_Is_Found_Across_Its_Formatting_And_In_Every_Cell()
    {
        RichTextDocument document = WriterFixtures.RepeatedWordAcrossRuns;
        List<WriterMatch> matches = Search(document, new WriterSearchQuery(WriterFixtures.RepeatedWord), OnPages);
        Assert.Equal(3, matches.Count);
        Assert.All(matches, match => Assert.Equal(WriterFixtures.RepeatedWord, TextOf(document, match)));
        Assert.Contains(matches, match => document.Paragraphs[0].StyleAt(match.Start).Bold && !document.Paragraphs[0].StyleAt(match.End - 1).Bold);

        document = WriterFixtures.ThreePages;
        Assert.Equal([2, 4], Search(document, new WriterSearchQuery("th", true), OnPages).Select(match => match.Paragraph));
    }

    [Fact]
    public void What_The_Document_Works_Out_Is_Found_And_Left_Alone()
    {
        InlineStyle plain = InlineStyle.Default;
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            Runs(("Page ", plain), ("3", plain with { PageField = new PageField(PageFieldKind.PageNumber) }), (" and 3", plain)),
            Runs(("box 3", plain with { IsFormElement = true }), (" 3", plain)),
            Runs(("3 struck", plain with { Revision = new TextRevision(RevisionKind.Deletion) }), (" 3", plain with { Revision = new TextRevision(RevisionKind.Insertion) })),
            RichTextParagraph.Plain("3"),
        ]).WithTables([new DocumentTable(3, 1, [new TableRow([new TableCell(3, 1, 0, formula: "=1+2")])])]);

        List<WriterMatch> matches = Search(document, new WriterSearchQuery("3"), OnPages);
        Assert.Equal([true, false, true, false, true, false, true], matches.Select(match => match.IsProtected));

        WriterReplacement result = WriterReplacement.Apply(document, matches, "4", RichTextRange.Caret(RichTextDocument.Start));
        Assert.Equal((3, 4), (result.Replaced, result.Skipped));
        Assert.Equal("Page 3 and 4\nbox 3 4\n3 struck 4\n3", result.Document.PlainText);
    }

    [Fact]
    public void Nothing_Is_Found_That_Is_Not_Shown_And_Nothing_Unseen_Is_Lost()
    {
        InlineStyle plain = InlineStyle.Default;
        InlineStyle hidden = plain with { Hidden = true };
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [Runs(("har", plain), ("secret", hidden), ("bour", plain)), Runs(("harbour", hidden)), RichTextParagraph.Plain("harbour")]);

        List<WriterMatch> onPages = Search(document, new WriterSearchQuery("harbour"), OnPages);
        Assert.Equal([new WriterMatch(0, 0, 13, IsProtected: true), new WriterMatch(2, 0, 7)], onPages);

        List<WriterMatch> shown = Search(document, new WriterSearchQuery("harbour"), OnPages with { HiddenText = true });
        Assert.Equal([new WriterMatch(1, 0, 7), new WriterMatch(2, 0, 7)], shown);
        Assert.Empty(Search(document, new WriterSearchQuery("secret"), OnPages));
        Assert.Single(Search(document, new WriterSearchQuery("secret"), OnPages with { HiddenText = true }));

        string after = WriterReplacement.Apply(document, onPages, "port", RichTextRange.Caret(RichTextDocument.Start)).Document.PlainText;
        Assert.Equal("harsecretbour\nharbour\nport", after);
    }

    [Fact]
    public void A_Section_That_Is_Not_Printed_Is_Searched_Where_It_Is_Shown()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("harbour\nharbour").WithSections(
            [new DocumentSection(0, 1, 1, 0, hidden: true), new DocumentSection(1, 1, 1, 0)]);

        Assert.Equal([1], Search(document, new WriterSearchQuery("harbour"), OnPages).Select(match => match.Paragraph));
        Assert.Equal(2, Search(document, new WriterSearchQuery("harbour"), OnPages with { HiddenSections = true }).Count);
    }

    [Fact]
    public void A_Picture_Or_A_Symbol_Comes_Between_Two_Halves_Of_A_Word()
    {
        InlineStyle plain = InlineStyle.Default;
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            Runs(("har", plain), (InlineImage.PlaceholderText, plain with { Image = Picture() }), ("bour", plain)),
            Runs(("har", plain), ("b", plain with { IsSymbolCharacter = true }), ("our", plain)),
        ]);

        Assert.Empty(Search(document, new WriterSearchQuery("harbour"), OnPages));
        Assert.Equal(2, Search(document, new WriterSearchQuery("har"), OnPages).Count);
    }

    [Fact]
    public void A_Replacement_Looks_Like_The_First_Letter_It_Replaces_And_Nothing_Around_It_Changes()
    {
        RichTextDocument document = WriterFixtures.RepeatedWordAcrossRuns;
        InlineStyle bold = InlineStyle.Default with { Bold = true };
        List<WriterMatch> matches = Search(document, new WriterSearchQuery("harbour"), OnPages);

        RichTextDocument after = WriterReplacement.Apply(document, matches, "port", RichTextRange.Caret(RichTextDocument.Start)).Document;

        Assert.Equal("The port was quiet. The port lights. A port.", after.PlainText);
        Assert.Equal([("The port was quiet. ", InlineStyle.Default), ("The port", bold), (" lights. A port.", InlineStyle.Default)], RunsOf(after.Paragraphs[0]));

        // And not like the one before it, where its formatting starts with the word.
        document = RichTextDocument.FromParagraphs([Runs(("in ", InlineStyle.Default), ("har", bold), ("bour now", InlineStyle.Default))]);
        after = WriterReplacement.Apply(document, Search(document, new WriterSearchQuery("harbour"), OnPages), "port",
            RichTextRange.Caret(RichTextDocument.Start)).Document;
        Assert.Equal([("in ", InlineStyle.Default), ("port", bold), (" now", InlineStyle.Default)], RunsOf(after.Paragraphs[0]));
    }

    [Theory]
    [InlineData("a cat and a cat", "cat", "category", "a category and a category", 2)]
    [InlineData("a cat and a cat", "cat", "", "a  and a ", 2)]
    [InlineData("aaaa", "aa", "a", "aa", 2)]
    [InlineData("Cat cat CAT", "cat", "cat", "cat cat cat", 3)]
    [InlineData("a cat", "cat", "two\nlines", "a two lines", 1)]
    [InlineData("10\u00A0km", "10 km", "six miles", "six miles", 1)]
    public void Every_Place_Is_Replaced_Once_And_What_Was_Put_There_Is_Not_Looked_At_Again(
        string text, string query, string replacement, string expected, int count)
    {
        RichTextDocument document = RichTextDocument.FromPlainText(text);
        WriterReplacement result = WriterReplacement.Apply(document, Find(text, query), replacement, RichTextRange.Caret(RichTextDocument.Start));

        Assert.Equal(expected, result.Document.PlainText);
        Assert.Equal((count, 0), (result.Replaced, result.Skipped));
    }

    [Fact]
    public void Replacing_Something_With_Itself_Is_Not_An_Edit()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("cat cat");
        WriterReplacement result = WriterReplacement.Apply(document, Find("cat cat", "cat"), "cat", RichTextRange.Caret(document.End));

        Assert.Same(document, result.Document);
        Assert.Equal(2, result.Replaced);
    }

    [Theory]
    [InlineData(0, 0)]      // before any of it
    [InlineData(6, 10)]     // between the two: "cat and" grew by four before it
    [InlineData(4, 9)]      // in the middle of the first: the end of what is there now
    [InlineData(15, 24)]    // after both
    public void The_Selection_Stays_With_The_Text_It_Was_In(int before, int after)
    {
        const string text = "a cat and a cat";
        RichTextDocument document = RichTextDocument.FromPlainText(text);
        WriterReplacement result = WriterReplacement.Apply(document, Find(text, "cat"), "catfish", RichTextRange.Caret(document.PositionAt(0, before)));

        Assert.Equal("a catfish and a catfish", result.Document.PlainText);
        Assert.Equal(result.Document.PositionAt(0, after), result.Selection.Focus);
    }

    [Fact]
    public void Everything_Beside_The_Paragraphs_Is_Kept()
    {
        // A property this does not know about would otherwise be lost by the first Replace all.
        RichTextDocument document = WriterFixtures.ThreePages.WithPageGeometry(PageGeometry.A4)
            .WithSections([new DocumentSection(0, 9, 2, 12)]).WithShowsRevisions(false)
            .WithShapes([new DocumentShape(0, 30, 20, 100, 60)]).WithPageBackground(ShapeFill.Solid(BColor.White))
            .WithRunningContent(RunningContent.Empty.WithHeader(PageSelection.Default, [RichTextParagraph.Plain("A header")]))
            .WithNoteNumbering(new NoteNumbering(FootnoteStart: 4))
            .WithStyleDefaults(DocumentStyleDefaults.Default with { FontFamily = "Georgia" });
        WriterReplacement result = WriterReplacement.Apply(document,
            Search(document, new WriterSearchQuery("page"), OnPages), "side", RichTextRange.Caret(RichTextDocument.Start));
        Assert.Equal(3, result.Replaced);

        RichTextDocument fresh = RichTextDocument.FromPlainText("fresh");
        foreach (PropertyInfo property in typeof(RichTextDocument).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.Name is not ("Paragraphs" or "PlainText" or "End" or "Notes")))
        {
            object? before = property.GetValue(document);
            object? after = property.GetValue(result.Document);
            Assert.False(Equals(property.GetValue(fresh), before), property.Name + " is as every document has it, and so says nothing here.");
            if (before is System.Collections.IEnumerable and not string)
                Assert.Equal(((System.Collections.IEnumerable)before).Cast<object>(), ((System.Collections.IEnumerable)after!).Cast<object>());
            else
                Assert.Equal(before, after);
        }
    }

    [Fact]
    public void A_Search_Nobody_Waits_For_Any_More_Stops()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            WriterTextSearch.Find(RichTextDocument.FromPlainText("harbour"), new WriterSearchQuery("harbour"), OnPages, cancelled.Token));
    }

    [Theory]
    [InlineData("x")]
    [InlineData("a longer one")]
    [InlineData("")]
    public void A_Paragraph_With_Very_Many_Places_Comes_Out_As_One_With_Few(string replacement)
    {
        // Each style, field and mark of a page has to end up where changing one place at a time puts it.
        InlineStyle number = InlineStyle.Default with { PageField = new PageField(PageFieldKind.PageNumber) };
        RichTextParagraph paragraph = RichTextParagraph.Plain(string.Concat(Enumerable.Repeat("a cat and a dog. ", 90)))
            .ApplyInlineStyle(3, 40, new InlineStyleDelta { Bold = true })
            .ApplyInlineStyle(700, 333, new InlineStyleDelta { Italic = true })
            .InsertText(400, "cat", number)
            .WithMarkStyle(InlineStyle.Default with { Bold = true });
        paragraph = paragraph.WithParagraphStyle(paragraph.Style with
        {
            PageBreakBefore = true,
            SoftPageMarkerOffsets = [5, 300, 301, 402, 900, 1500],
        });
        RichTextDocument document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("cat"), paragraph, RichTextParagraph.Plain("cat")]);
        List<WriterMatch> matches = Search(document, new WriterSearchQuery("cat"), OnPages);
        Assert.Equal(93, matches.Count);

        RichTextParagraph expected = paragraph;
        foreach (WriterMatch match in matches.Where(match => match.Paragraph == 1 && !match.IsProtected).Reverse())
            expected = expected.RemoveRange(match.Start, 3).InsertText(match.Start, replacement, expected.StyleAt(match.Start));
        WriterReplacement result = WriterReplacement.Apply(document, matches, replacement, RichTextRange.Caret(RichTextDocument.Start));
        RichTextParagraph actual = result.Document.Paragraphs[1];

        Assert.Equal((92, 1), (result.Replaced, result.Skipped));
        Assert.Equal(expected.Text, actual.Text);
        Assert.Equal(expected.Runs, actual.Runs);
        Assert.Equal(expected.MarkStyle, actual.MarkStyle);
        Assert.Equal(expected.Style.SoftPageMarkerOffsets, actual.Style.SoftPageMarkerOffsets.AsEnumerable());
        Assert.Equal(expected.Style with { SoftPageMarkerOffsets = default }, actual.Style with { SoftPageMarkerOffsets = default });
    }

    private static List<WriterMatch> Find(string text, string query, bool matchCase = false, bool wholeWords = false) =>
        Search(RichTextDocument.FromPlainText(text), new WriterSearchQuery(query, matchCase, wholeWords), OnPages);

    private static List<WriterMatch> Search(RichTextDocument document, WriterSearchQuery query, WriterSearchedView view) =>
        WriterTextSearch.Find(document, query, view, TestContext.Current.CancellationToken);

    private static string Places(string text, string query, bool matchCase = false, bool wholeWords = false) =>
        string.Join(' ', Find(text, query, matchCase, wholeWords).Select(match => $"{match.Start}+{match.Length}"));

    private static string TextOf(RichTextDocument document, WriterMatch match) =>
        document.Paragraphs[match.Paragraph].Text.Substring(match.Start, match.Length);

    private static RichTextParagraph Runs(params (string Text, InlineStyle Style)[] runs) =>
        runs.Aggregate(RichTextParagraph.Empty, (paragraph, run) => paragraph.InsertText(paragraph.Length, run.Text, run.Style));

    private static (string Text, InlineStyle Style)[] RunsOf(RichTextParagraph paragraph)
    {
        int at = 0;
        return [.. paragraph.Runs.Select(run => (paragraph.Text.Substring((at += run.Length) - run.Length, run.Length), run.Style))];
    }

    private static InlineImage Picture()
    {
        using var pixels = new BBitmap(4, 4);
        pixels.Clear(BColor.FromArgb(0xFF2F6FB0));
        return new InlineImage(pixels.Encode(), "image/png", 12, 12, "Sample", "Sample");
    }
}
