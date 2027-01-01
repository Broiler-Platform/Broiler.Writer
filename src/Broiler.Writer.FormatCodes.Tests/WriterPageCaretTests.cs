using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Input.Keyboard;
using Broiler.UI;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The caret of the page view behind what a page does not show. Paper has no spaces at the end of a line, so the
/// pages have none either, and after each space that was typed there the caret was gone until the next letter.
/// </summary>
public sealed class WriterPageCaretTests
{
    private const string Tab = "\t";
    private const string LineBreak = "\u2028";

    /// <summary>
    /// The next letter begins where the caret was. Nothing else says so well what is right behind spaces, tabs, and
    /// the two together, in any font.
    /// </summary>
    [Theory]
    [InlineData("word ")]
    [InlineData("word    ")]
    [InlineData("two words ")]
    [InlineData(" ")]
    [InlineData("   ")]
    [InlineData(Tab)]
    [InlineData(Tab + Tab)]
    [InlineData("word" + Tab)]
    [InlineData("word " + Tab + " ")]
    [InlineData("word" + LineBreak)]
    [InlineData("word " + LineBreak)]
    [InlineData("word" + LineBreak + "  ")]
    [InlineData("word" + LineBreak + LineBreak)]
    [InlineData(LineBreak)]
    [InlineData("first" + LineBreak + "second ")]
    public void The_Next_Letter_Comes_Where_The_Caret_Is(string text)
    {
        foreach (InlineStyle style in new[] { InlineStyle.Default, InlineStyle.Default with { FontSize = 30, Bold = true } })
        {
            using var session = Open(RichTextParagraph.Create(text, style));

            BRect before = Caret(session);
            session.Type("i");
            BRect after = Caret(session);
            session.Press("Left");
            BRect again = Caret(session);

            Assert.Equal(before.Left, again.Left, 0.6);
            Assert.Equal(before.Top, again.Top, 0.6);
            Assert.True(after.Left > before.Left, $"The caret was at {before} and is at {after} behind the letter.");
        }
    }

    [Fact]
    public void A_Space_Moves_The_Caret_In_A_List_And_In_A_Cell()
    {
        using var session = new WriterSession();
        session.Command("paragraph.bullets");
        Each(session);

        session.App.Editor.Document = WriterFixtures.ThreePages;
        foreach (TableCell cell in Assert.Single(session.App.Document.Tables).Rows[0].Cells)
        {
            session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.ParagraphEnd(session.App.Document.PositionAt(cell.ParagraphIndex, 0)));
            Each(session);
        }

        static void Each(WriterSession session)
        {
            BRect start = Caret(session);
            session.Type(" ");
            BRect one = Caret(session);
            session.Type(" ");
            BRect two = Caret(session);

            Assert.True(start.Left < one.Left && one.Left < two.Left, $"{start}, {one}, {two}");
            Assert.Equal(one.Left - start.Left, two.Left - one.Left, 1);
        }
    }

    [Fact]
    public void Spaces_That_Fill_The_Line_Leave_The_Caret_At_The_Margin()
    {
        using var session = Open(RichTextParagraph.Plain("word"));
        BRect word = Caret(session);

        session.Type(new string(' ', 400));
        BRect margin = Caret(session);
        session.Type(new string(' ', 400));

        Assert.Equal(margin, Caret(session));
        Assert.Equal(word.Top, margin.Top);
        Assert.True(margin.Left > word.Left);

        // A click in the margin goes behind all of them, and one on the line to the one that is there.
        session.Press("Home");
        session.Click(new BPoint(margin.Left + 20, margin.Top + (margin.Height / 2)));
        Assert.Equal(804, Offset(session));
        session.Click(new BPoint(word.Left + ((margin.Left - word.Left) / 2), margin.Top + (margin.Height / 2)));
        Assert.InRange(Offset(session), 20, 200);
        Assert.Equal(word.Left + ((margin.Left - word.Left) / 2), Caret(session).Left, 3.0);
    }

    [Fact]
    public void Spaces_Nobody_Is_To_See_Take_No_Room()
    {
        // A letter behind them is not to be seen either, and measured nothing.
        RichTextParagraph word = RichTextParagraph.Plain("word");
        using var session = Open(word.InsertText(4, "  ", InlineStyle.Default with { Hidden = true }));
        BRect behind = Caret(session);

        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 4));

        Assert.Equal(Caret(session), behind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_End_Of_A_Line_Is_Behind_Its_Spaces(bool withMouse)
    {
        // A click beside the text put the caret in front of the last space, and the next word was glued to the one before.
        using var session = Open(RichTextParagraph.Plain("word "));
        BRect end = Caret(session);
        session.Press("Home");
        Assert.NotEqual(end, Caret(session));

        if (withMouse)
            session.Click(new BPoint(end.Left + 60, end.Top + (end.Height / 2)));
        else
            session.Press("End");

        Assert.Equal(end, Caret(session));
        session.Type("next");
        Assert.Equal("word next", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Click_Among_The_Last_Spaces_Goes_To_The_Nearest_Place()
    {
        using var session = Open(RichTextParagraph.Create("word   ", InlineStyle.Default with { FontSize = 40 }));
        BRect[] places = [.. Enumerable.Range(4, 4).Select(offset =>
        {
            session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, offset));
            return Caret(session);
        })];
        Assert.Equal(4, places.Select(place => place.Left).Distinct().Count());

        for (int i = 0; i < places.Length; i++)
        {
            session.Click(new BPoint(places[i].Left + 2, places[i].Top + (places[i].Height / 2)));
            Assert.Equal(4 + i, Offset(session));
        }
    }

    [Fact]
    public void A_Line_That_Goes_On_Ends_At_Its_Last_Word()
    {
        // The spaces between it and the next word are on neither line.
        using var session = Open(RichTextParagraph.Plain(string.Join("  ", Enumerable.Repeat("words", 60))));
        session.Press("Home", KeyboardModifierState.Control);
        BRect first = Caret(session);
        session.Press("Down");
        int second = Offset(session);
        session.Press("Up");
        session.Press("End");

        Assert.Equal(first.Top, Caret(session).Top);
        Assert.Equal(second - 2, Offset(session));

        // One of the two can still be stepped over, and the caret is to be seen there.
        session.Press("Right");
        Assert.Equal(second - 1, Offset(session));
        Assert.Equal(first.Top, Caret(session).Top);
    }

    [Fact]
    public void The_Arrows_And_The_Mouse_Find_A_Line_With_Nothing_On_It()
    {
        using var session = Open(RichTextParagraph.Plain("above" + LineBreak + LineBreak + "below"));
        BRect below = Caret(session);

        session.Press("Up");
        BRect empty = Caret(session);
        Assert.Equal("above".Length + 1, Offset(session));
        Assert.True(empty.Top < below.Top);

        session.Press("Up");
        Assert.True(Caret(session).Top < empty.Top);
        session.Click(new BPoint(empty.Left + 3, empty.Top + (empty.Height / 2)));
        Assert.Equal("above".Length + 1, Offset(session));
        Assert.Equal(empty, Caret(session));
    }

    private static WriterSession Open(RichTextParagraph paragraph)
    {
        var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([paragraph]);
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.End);
        return session;
    }

    /// <summary>Where the caret is drawn, which is also what the host is told for an input method.</summary>
    private static BRect Caret(WriterSession session)
    {
        BRect[] thin = [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.FillRect>()
            .Where(fill => fill.Rect.Width == 1 && fill.Color == WriterPalette.Accent).Select(fill => fill.Rect)];
        BRect drawn = Assert.Single(thin);
        Assert.Equal(drawn, Assert.IsType<UiTextCaretInfo>(session.Host.LastCaret).Bounds);
        return drawn;
    }

    private static int Offset(WriterSession session) => session.App.Document.OffsetAt(session.App.Editor.Selection.Focus);
}
