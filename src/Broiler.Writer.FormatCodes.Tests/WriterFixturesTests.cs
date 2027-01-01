using System.Globalization;
using System.Text;
using Broiler.Documents.Model;
using Broiler.Documents.Pagination;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The shared documents are what their names say. A search or a zoom check built on one of them
/// would otherwise go on passing after the document had stopped being the hard case.
/// </summary>
public sealed class WriterFixturesTests
{
    [Fact]
    public void The_Three_Pages_Hold_A_Table_And_A_Picture()
    {
        RichTextDocument document = WriterFixtures.ThreePages;
        using PaginatedDocument pages = WriterPageLayout.Paginate(document, "Segoe UI");

        Assert.Equal(3, pages.PageCount);
        DocumentTable table = Assert.Single(document.Tables);
        Assert.Equal(1, PageOf(pages, table.ParagraphIndex));
        int picture = document.Paragraphs.ToList().FindIndex(paragraph => paragraph.Length > 0 && paragraph.StyleAt(0).Image is not null);
        Assert.Equal(2, PageOf(pages, picture));
    }

    [Fact]
    public void The_Long_Line_Is_One_Line_That_Passes_The_Middle_Of_The_Page()
    {
        using PaginatedDocument pages = WriterPageLayout.Paginate(WriterFixtures.SingleLongLine, "Segoe UI");
        LayoutPage page = Assert.Single(pages.Layout.Pages);
        LayoutLine line = Assert.Single(page.Lines);
        Assert.True(line.Pieces.Max(piece => piece.X + piece.Width) > page.WidthPoints / 2);
        Assert.Equal(0, WriterFixtures.Blank.PlainText.Length);
    }

    [Fact]
    public void The_Mixed_Scripts_Count_Differently_By_Code_Unit_And_By_Character()
    {
        string text = WriterFixtures.Unicode.PlainText;
        Assert.NotEqual(text.Length, new StringInfo(text).LengthInTextElements);
        Assert.NotEqual(text.Length, text.Normalize(NormalizationForm.FormC).Length);
        Assert.Contains(text.EnumerateRunes(), rune => rune.Value > 0xFFFF);
        Assert.Contains(text, character => character is >= '\u0590' and <= '\u05FF');
    }

    [Fact]
    public void The_Second_Of_Three_Equal_Words_Changes_Style_Inside()
    {
        RichTextParagraph paragraph = Assert.Single(WriterFixtures.RepeatedWordAcrossRuns.Paragraphs);
        var starts = new List<int>();
        for (int at = paragraph.Text.IndexOf(WriterFixtures.RepeatedWord, StringComparison.Ordinal); at >= 0;
             at = paragraph.Text.IndexOf(WriterFixtures.RepeatedWord, at + 1, StringComparison.Ordinal))
        {
            starts.Add(at);
        }

        Assert.Equal(3, starts.Count);
        bool[][] bold = [.. starts.Select(start => Enumerable.Range(start, WriterFixtures.RepeatedWord.Length)
            .Select(offset => paragraph.StyleAt(offset).Bold).Distinct().ToArray())];
        Assert.Equal([false], bold[0]);
        Assert.Equal([true, false], bold[1]);
        Assert.Equal([false], bold[2]);
    }

    [Fact]
    public void A_Disk_That_Fills_Up_Leaves_The_Document_Unsaved_And_Says_So()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Type("Longer than the room that is left");

        Assert.False(session.App.WriteDocument(new WriterFixtures.FailingStream(capacity: 16), "report.rtf"));

        Assert.True(session.App.IsModified);
        Assert.Equal("Longer than the room that is left", session.App.Document.PlainText);
        Assert.Contains("not enough space", session.App.Problem);
    }

    private static int PageOf(PaginatedDocument pages, int paragraph) =>
        pages.Layout.Pages.ToList().FindIndex(page => page.Lines.Any(line => line.ParagraphIndex == paragraph));
}
