using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.PrintPreview.Standard;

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
