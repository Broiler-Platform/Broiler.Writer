using Broiler.Documents.Model;
using Broiler.Graphics;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.Input.Keyboard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>How many words and characters there are, and that saying so costs next to nothing.</summary>
public sealed class WriterTextCounterTests
{
    // --- What a word is ------------------------------------------------------------------------

    [Theory]
    [InlineData("", 0, 0)]
    [InlineData("   ", 0, 3)]
    [InlineData("one", 1, 3)]
    [InlineData("  one   two  ", 2, 13)]
    [InlineData("one\ttwo\u00A0three\u3000four", 4, 18)]
    [InlineData("one\ntwo\vthree\u2028four", 4, 15)]
    // What joins a word, and what does not.
    [InlineData("don't well-known e.g. 3.14 user@example.com and/or", 6, 50)]
    [InlineData("yes—no 1990–2000", 4, 16)]
    [InlineData("555\u20121234", 1, 8)]
    [InlineData("the har\u00ADbour", 2, 11)]
    // Punctuation by itself is no word.
    [InlineData("wait ... & — * 7", 2, 16)]
    [InlineData("\"Quoted,\" (she) said!", 3, 21)]
    [InlineData("½ cup", 2, 5)]
    [InlineData("C++ #1", 2, 6)]
    // A mark belongs to its letter, and an emoji is one character however it is put together.
    [InlineData("cafe\u0301 nai\u0308ve", 2, 10)]
    [InlineData("\u0301", 0, 1)]
    [InlineData("👍 well 👩‍👩‍👧", 1, 8)]
    // No spaces between the words: each character counts, a kana with its voicing mark as one.
    [InlineData("日本語", 3, 3)]
    [InlineData("東京は、大きい。", 6, 8)]
    [InlineData("か\u3099", 1, 1)]
    [InlineData("iPhone用のケース", 6, 11)]
    [InlineData("𠮷野家", 3, 3)]
    // Korean has spaces. Thai has none, and says where a word ends or does not.
    [InlineData("안녕하세요 세계", 2, 8)]
    [InlineData("สวัสดีชาวโลก", 1, 10)]
    [InlineData("สวัสดี\u200Bชาวโลก", 2, 10)]
    [InlineData("שלום עולם", 2, 9)]
    public void Words_And_Characters_Are_Counted_As_A_Reader_Would(string text, int words, int characters) =>
        Assert.Equal(new WriterCounts(words, characters), WriterWords.Count(text));

    [Fact]
    public void Words_End_With_Their_Paragraph_Cell_Or_Picture_And_Not_With_Their_Formatting()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Plain("harbour lights").ApplyInlineStyle(3, 8, new InlineStyleDelta { Bold = true }),
            RichTextParagraph.Plain("one"),
            RichTextParagraph.Plain("two"),
            RichTextParagraph.Plain("beforeafter").InsertText(6, InlineImage.Placeholder.ToString(), InlineStyle.Default with { Image = Picture() }),
        ]).WithTables([new DocumentTable(1, 2, [new TableRow([new TableCell(1, 1, 0), new TableCell(2, 1, 1)])], [90, 90])]);
        Assert.Equal(new WriterCounts(6, 14 + 3 + 3 + 11), new WriterTextCounter().Count(document));
    }

    [Fact]
    public void What_Is_Not_Printed_Is_Not_Counted()
    {
        InlineStyle hidden = InlineStyle.Default with { Hidden = true };
        InlineStyle deleted = InlineStyle.Default with { Revision = new TextRevision(RevisionKind.Deletion) };
        var document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Plain("one three").InsertText(4, "secret words ", hidden).InsertText(3, " gone", deleted),
            RichTextParagraph.Plain("harbour").InsertText(3, " in between ", hidden),
            RichTextParagraph.Create("nothing but this", hidden),
        ]);
        var counter = new WriterTextCounter();
        Assert.Equal(new WriterCounts(3, 16), counter.Count(document));

        // Nor is it when it is selected.
        Assert.Equal(new WriterCounts(3, 16), counter.Count(document, new RichTextRange(RichTextDocument.Start, document.End)));
        Assert.Equal(default, counter.Count(document, new RichTextRange(document.PositionAt(2, 0), document.PositionAt(2, 7))));
    }

    [Theory]
    [InlineData(0, 0, 0, 7, 1, 7)]
    [InlineData(0, 2, 0, 5, 1, 3)]
    [InlineData(0, 7, 0, 8, 0, 1)]
    [InlineData(0, 2, 0, 9, 2, 7)]
    [InlineData(0, 8, 2, 3, 2, 9)]
    [InlineData(1, 0, 2, 0, 0, 0)]
    public void A_Selection_Has_What_Is_In_It_And_Part_Of_A_Word_Is_A_Word(
        int paragraph, int offset, int toParagraph, int toOffset, int words, int characters)
    {
        RichTextDocument document = RichTextDocument.FromPlainText("harbour lights\n\none two");
        var range = new RichTextRange(document.PositionAt(paragraph, offset), document.PositionAt(toParagraph, toOffset));
        Assert.Equal(new WriterCounts(words, characters), new WriterTextCounter().Count(document, range));
    }

    // --- What it costs -------------------------------------------------------------------------

    [Fact]
    public void Moving_The_Caret_Reads_Nothing_And_A_Letter_Its_Own_Paragraph()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromPlainText(string.Join('\n', Enumerable.Repeat("a line of five words", 1000)));
        WriterTextCounter counter = session.App.TextCounter;
        session.App.RenderFrame();
        Assert.Contains(session.DrawnText(), text => text.StartsWith("5,000 words", StringComparison.Ordinal));
        int read = counter.ParagraphsRead;
        Assert.Equal(1000, read);

        for (int i = 0; i < 20; i++)
        {
            session.Press("Down");
            session.Press("Right");
        }

        session.App.RenderFrame();
        Assert.Equal(read, counter.ParagraphsRead);

        session.Type(" x");
        Assert.Equal(read + 2, counter.ParagraphsRead);
        Assert.Contains(session.DrawnText(), text => text.StartsWith("5,001 words", StringComparison.Ordinal));

        // Enter at the end of a line leaves the line, and one with nothing in it to read.
        session.Press("Enter");
        Assert.Equal(read + 3, counter.ParagraphsRead);
        session.Press("Z", KeyboardModifierState.Control);
        Assert.Equal(read + 4, counter.ParagraphsRead);

        // A selection reads its first and its last line, as far as it is in them.
        read = counter.ParagraphsRead;
        session.App.Editor.Selection = new RichTextRange(session.App.Document.PositionAt(3, 2), session.App.Document.PositionAt(900, 6));
        Assert.Equal(read + 2, counter.ParagraphsRead);
        Assert.Contains(session.DrawnText(), text => text.StartsWith("4,487 of 5,001 words", StringComparison.Ordinal));
        for (int i = 0; i < 5; i++)
            session.App.RenderFrame();
        Assert.Equal(read + 2, counter.ParagraphsRead);
    }

    [Fact]
    public void Any_Edit_Comes_To_The_Same_As_Counting_From_The_Start()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromPlainText(string.Join('\n', Enumerable.Range(1, 30).Select(line => "line " + line + (line % 3 == 0 ? " and more" : ""))));
        var random = new Random(7);
        for (int step = 0; step < 60; step++)
        {
            int from = random.Next(session.App.Document.ParagraphCount);
            int to = Math.Min(session.App.Document.ParagraphCount - 1, from + random.Next(4));
            session.App.Editor.Selection = new RichTextRange(
                session.App.Document.PositionAt(from, random.Next(5)), session.App.Document.PositionAt(to, 5 + random.Next(9)));
            switch (random.Next(5))
            {
                case 0: session.Type("some new words "); break;
                case 1: session.Press("Delete"); break;
                case 2: session.Press("Enter"); break;
                case 3: session.Press("Z", KeyboardModifierState.Control); break;
                case 4: session.Press("B", KeyboardModifierState.Control); break;
            }

            RichTextDocument document = session.App.Document;
            Assert.Equal(new WriterTextCounter().Count(document), session.App.TextCounter.Count(document));
            RichTextRange selection = session.App.Editor.Selection;
            if (!selection.IsEmpty)
                Assert.Equal(new WriterTextCounter().Count(document, selection), session.App.TextCounter.Count(document, selection));
        }
    }

    private static InlineImage Picture()
    {
        using var pixels = new BBitmap(4, 4);
        pixels.Clear(BColor.FromArgb(0xFF2F6FB0));
        return new InlineImage(pixels.Encode(), "image/png", 12, 12, "Sample", "Sample");
    }
}
