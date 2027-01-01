using System.Text;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What stands out in the window. The page should, and everything around it only as far as it has to
/// be read or found. Measured as contrast, which is what an eye goes by, and on the picture itself
/// where a colour could be set and then painted over.
/// </summary>
public sealed class WriterLookTests
{
    /// <summary>What WCAG 2 asks of small text, and of the parts of a control that have to be seen.</summary>
    private const double TextContrast = 4.5;
    private const double PartContrast = 3;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_Page_Lies_On_The_Window_And_Is_The_Brightest_Thing_In_It(bool paginated)
    {
        using var session = new WriterSession(1120, 780);
        session.App.Editor.Document = WriterFixtures.Letter.WithPageGeometry(PageGeometry.A4);
        if (!paginated)
            session.Command("view.pagination");
        session.App.RenderFrame();
        BRect surface = session.App.EditorSurface.Bounds;
        BRect pane = Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>()).Bounds;
        using BBitmap picture = session.Picture();

        BColor paper = picture.GetPixel((int)(surface.Left + surface.Width / 2), (int)(surface.Top + 60));
        BColor beside = picture.GetPixel((int)surface.Left + 6, (int)surface.Top + 60);
        BColor outside = picture.GetPixel((int)surface.Left - 6, (int)surface.Top + 60);
        BColor codes = picture.GetPixel((int)pane.Right - 30, (int)pane.Bottom - 6);

        // One step from the window to the paper, with nothing in between.
        Assert.Equal(BColor.FromArgb(0xFF, 0xFF, 0xFF, 0xFF), paper);
        Assert.Equal(WriterPalette.Canvas, outside);
        Assert.Equal(WriterPalette.Canvas, beside);
        Assert.Equal(WriterPalette.FormatCodesSurface, codes);
        Assert.True(Contrast(paper, outside) > 1.15, $"The page has {Contrast(paper, outside):0.00}.");
        Assert.True(Contrast(codes, outside) < Contrast(paper, outside) - 0.05, $"The pane has {Contrast(codes, outside):0.00}.");
        Assert.True(Contrast(WriterPalette.FormatCodesBorder, codes) < Contrast(WriterPalette.EditorBorder, paper));
    }

    /// <summary>A color that lets the text through is darker where it is laid on twice, which was between all words.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    public void Several_Selected_Words_Are_Marked_In_One_Piece(double zoom)
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Create("One two three four five",
            InlineStyle.Default with { FontSize = 20.5f }).InsertText(13, " bold", InlineStyle.Default with { FontSize = 20.5f, Bold = true })]);
        session.Command("view.zoom." + (zoom == 1 ? "100" : "125"));
        session.Press("A", KeyboardModifierState.Control);
        using BBitmap picture = session.Picture();

        // Under the line the words stand on, where there is nothing of them but the mark.
        (string Text, BRect Bounds)[] words = [.. WriterRenderCoordinates.ScreenTextBounds(session.App.RenderFrame())
            .Where(word => session.App.EditorSurface.Bounds.Contains(new BPoint(word.Bounds.Left, word.Bounds.Top)) &&
                (word.Text.Trim() is "One" or "two" or "three" or "bold" or "four" or "five"))];
        int y = (int)(words[0].Bounds.Top + (words[0].Bounds.Height * 0.82));
        int left = (int)words.Min(word => word.Bounds.Left) + 2;
        int right = (int)words.Max(word => word.Bounds.Right) - 2;
        Assert.Equal(6, words.Length);
        Assert.True(right - left > 200);

        BColor mark = Assert.Single(Enumerable.Range(left, right - left).Select(x => picture.GetPixel(x, y)).Distinct());
        Assert.NotEqual(BColor.White, mark);
    }

    /// <summary>
    /// A caption in the middle of its own ink is higher with a letter that reaches down than without. "Graphics" and
    /// "Help" jumped out of the menu bar that way, and the font's name out of the toolbar.
    /// </summary>
    [Fact]
    public void Words_In_A_Row_Stand_On_One_Line()
    {
        using var session = new WriterSession();
        session.Press("F6");
        session.Press("F6");
        session.Press("Down");
        session.Press("Right");
        session.Press("Right");
        Dictionary<string, double> lines = Lines(session);

        Assert.Single(new[] { "File", "Edit", "Format", "View", "Table", "Graphics", "Help" }.Select(title => lines[title]).Distinct());
        Assert.Single(new[] { "100%", "Segoe UI", "12" }.Select(value => lines[value]).Distinct());
        Assert.Equal(lines["Bold"], lines["Ctrl+B"]);
        double row = lines["Italic"] - lines["Bold"];
        Assert.Equal(lines["Bold"] + (3 * row), lines["Strikethrough"]);
        Assert.Equal(lines["Bold"] + (4 * row), lines["All caps"]);
        Assert.Equal(lines["Bold"] + (8 * row), lines["Hidden text"]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void A_Caption_Stands_On_A_Whole_Pixel(double scale)
    {
        var font = new BFontStyle("Segoe UI", 13);
        foreach (double top in new[] { 10, 10.3, 11.5 })
        {
            double[] lines = [.. new[] { "File", "Help", "¶" }.Select(text =>
            {
                var list = new BRenderList();
                WriterCaption.Draw(list, text, font, BColor.Black, new BPoint(7, top), scale);
                BRenderCommand.DrawText drawn = Assert.IsType<BRenderCommand.DrawText>(Assert.Single(list.Commands));
                return (drawn.Origin.Y + drawn.Text.Baseline!.Value) * scale;
            })];

            Assert.Equal(lines[0], lines[1]);
            Assert.Equal(lines[0], lines[2]);
            Assert.Equal(Math.Round(lines[0]), lines[0], 0.0001);
        }
    }

    [Fact]
    public void A_Long_Value_Is_Cut_To_The_Box()
    {
        var font = new BFontStyle("Segoe UI", 13);
        double width = BTextMeasurer.MeasureAdvance("Bookman Old", font);

        Assert.Equal("Arial", WriterCaption.Fit("Arial", font, width));
        string cut = WriterCaption.Fit("Bookman Old Style", font, width);
        Assert.StartsWith("Bookman", cut);
        Assert.EndsWith("…", cut);
        Assert.InRange(BTextMeasurer.MeasureAdvance(cut, font), width * 0.7, width);
        Assert.Equal(string.Empty, WriterCaption.Fit("Arial", font, 1));

        // Half an emoji is none, whatever the room.
        for (double room = 1; room < 60; room++)
            Assert.DoesNotContain(Rune.ReplacementChar, WriterCaption.Fit("a😀😀😀", font, room).EnumerateRunes());

        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Create("words",
            InlineStyle.Default with { FontFamily = "A font with a name that is far too long for it" })]);
        session.App.RenderFrame();
        BRect box = session.App.Fonts.Family.Bounds;
        BRenderCommand.DrawText value = Assert.Single(WriterRenderCoordinates.ScreenText(session.App.RenderFrame()),
            command => box.Contains(command.Origin) && command.Text.Text.StartsWith("A font", StringComparison.Ordinal));
        Assert.EndsWith("…", value.Text.Text);
        Assert.InRange(value.Origin.X + BTextMeasurer.MeasureAdvance(value.Text.Text, value.Text.Font), box.Left + (box.Width / 2), box.Right - 20);
    }

    /// <summary>Windows draws text lower than it is measured unless it is told its line. The letters were five pixels too low there.</summary>
    [Fact]
    public void The_Letters_On_The_Toolbar_Are_In_The_Middle_Of_Their_Buttons()
    {
        using var session = new WriterSession();
        BRenderCommand.DrawText[] drawn = [.. WriterRenderCoordinates.ScreenText(session.App.RenderFrame())];

        foreach ((string letter, string name) in new[] { ("B", "Bold"), ("I", "Italic"), ("U", "Underline"), ("S", "Strikethrough") })
        {
            BRect button = session.Find<StandardToggleButton>(name).Bounds;
            BRenderCommand.DrawText text = Assert.Single(drawn, command => command.Text.Text == letter && button.Contains(command.Origin));
            double capital = text.Text.Font.Size * 0.7;
            Assert.Equal(button.Top + (button.Height / 2), text.Origin.Y + Assert.NotNull(text.Text.Baseline) - (capital / 2), 0.75);
        }

        // The digits of the numbered list as well.
        Assert.All(drawn.Where(command => session.App.Toolbar.Bounds.Contains(command.Origin)), command => Assert.NotNull(command.Text.Baseline));
    }

    private static Dictionary<string, double> Lines(WriterSession session) =>
        WriterRenderCoordinates.ScreenText(session.App.RenderFrame()).Where(command => command.Text.Baseline is not null)
            .GroupBy(command => command.Text.Text).ToDictionary(same => same.Key, same => same.First().Origin.Y + same.First().Text.Baseline!.Value);

    [Fact]
    public void Everything_That_Is_Read_Can_Be_Read()
    {
        foreach (BColor text in new[] { WriterPalette.Title, WriterPalette.Muted })
            Assert.InRange(Contrast(text, WriterPalette.Canvas), TextContrast, 21);

        // The colour of a code says what kind it is, and its words still have to be legible.
        foreach (BColor code in new[]
        {
            WriterPalette.Title, WriterPalette.FormatCodesInline, WriterPalette.FormatCodesParagraph,
            WriterPalette.FormatCodesStructure, WriterPalette.FormatCodesEscape, WriterPalette.FormatCodesPending,
        })
        {
            Assert.InRange(Contrast(code, WriterPalette.FormatCodesSurface), TextContrast, 21);
        }

        foreach (BColor ground in new[] { WriterPalette.Canvas, WriterPalette.Page, WriterPalette.FormatCodesSurface, WriterPalette.ToolbarSurface })
            Assert.InRange(Contrast(WriterPalette.Accent, ground), PartContrast, 21);
    }

    [Fact]
    public void What_Cannot_Be_Used_Just_Now_Steps_Back_Behind_What_Is_Only_Unimportant()
    {
        Assert.True(Contrast(WriterPalette.Disabled, WriterPalette.Canvas) < Contrast(WriterPalette.Muted, WriterPalette.Canvas) - 1.5);

        using var session = new WriterSession();
        foreach (string name in new[] { "Previous page", "Next page" })
        {
            var button = session.Find<StandardButton>(name);
            Assert.False(button.IsEnabled);
            Assert.Equal(WriterPalette.Disabled, button.DisabledForeground);
            Assert.Equal(0, button.BorderColor.A);
        }
    }

    [Theory]
    [InlineData(1120, 780)]
    [InlineData(651, 511)]
    public void The_Page_Is_The_Same_Whether_The_Pane_Is_Open_Or_Not(double width, double height)
    {
        using var session = new WriterSession(width, height, codes: false);
        session.App.Editor.Document = WriterFixtures.Letter;
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        StandardPrintPreview preview = Assert.Single(session.App.EditorSurface.Children.OfType<StandardPrintPreview>());
        BRect alone = preview.PageBounds;
        double room = session.App.EditorSurface.Bounds.Height;

        session.Command("view.formatting-codes");
        session.App.RenderFrame();

        // It neither moves nor changes size. There is only less of it to see, and still most of the window.
        Assert.Equal(alone, preview.PageBounds);
        double left = session.App.EditorSurface.Bounds.Height;
        double pane = Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>()).Bounds.Height;
        Assert.True(left < room && left > pane, $"{left} of {room} beside a pane of {pane}.");
    }

    [Fact]
    public void The_Keyboards_Place_Is_Marked_On_The_Buttons_Without_A_Frame()
    {
        using var session = new WriterSession();
        var hide = session.Find<StandardButton>("Hide Formatting Codes");
        session.App.RenderFrame();
        BColor[] before = Colors(session, hide.Bounds);
        session.App.Session.SetFocus(hide);
        session.Press("Shift");
        BColor[] focused = Colors(session, hide.Bounds);

        Assert.DoesNotContain(WriterPalette.Accent, before);
        Assert.Contains(WriterPalette.Accent, focused);
    }

    private static BColor[] Colors(WriterSession session, BRect area)
    {
        using BBitmap picture = session.Picture();
        return [.. Enumerable.Range((int)area.Left, (int)area.Width)
            .SelectMany(x => Enumerable.Range((int)area.Top, (int)area.Height).Select(y => picture.GetPixel(x, y))).Distinct()];
    }

    private static double Contrast(BColor one, BColor other)
    {
        double first = Luminance(one) + 0.05;
        double second = Luminance(other) + 0.05;
        return Math.Max(first, second) / Math.Min(first, second);
    }

    private static double Luminance(BColor color)
    {
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}
