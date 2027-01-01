using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What is still on screen after the zoom or the window has changed. In a small window, 200% used
/// to show the page's top margin and nothing else until the next key was pressed.
/// </summary>
public sealed class WriterReadingPlaceTests
{
    public enum Place { EndOfFirstLine, LastPage, Selection }

    public static TheoryData<double, double, bool, Place> Windows()
    {
        var data = new TheoryData<double, double, bool, Place>();

        // The review's 651 x 511 was the window with its frame, so the client size inside one is here too.
        foreach ((double width, double height) in new[] { (651d, 511d), (635d, 472d), (1120d, 780d) })
        {
            foreach (bool paginated in new[] { true, false })
            {
                foreach (Place place in Enum.GetValues<Place>())
                    data.Add(width, height, paginated, place);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void The_Caret_And_Its_Text_Are_In_View_At_Every_Zoom(double width, double height, bool paginated, Place place)
    {
        using WriterSession session = Open(width, height, paginated, place);
        AssertCaretInView(session, "at the start");

        // Up and down the ladder and across it, because each step starts from what the last one left.
        foreach (double level in new[] { 2, 4, 0.25, 1.5, 3, 1, 0.5, 4, 1.25, 0.75, 2 })
        {
            session.Command("view.zoom." + (level * 100).ToString("0"));
            Assert.Equal(level, session.App.Zoom);
            AssertCaretInView(session, WriterZoom.Describe(level));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Choosing_200_From_The_View_Menu_Keeps_The_Caret_In_View(bool paginated)
    {
        // The menu takes the keyboard while it is open, and the caret is put away with it.
        using WriterSession session = Open(651, 511, paginated, Place.EndOfFirstLine);

        session.ClickText("View");
        session.ClickText("Zoom >");
        session.ClickText("  200%");

        Assert.Equal(2, session.App.Zoom);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        AssertCaretInView(session, "200%");
    }

    [Theory]
    [InlineData(true, Place.EndOfFirstLine)]
    [InlineData(true, Place.LastPage)]
    [InlineData(true, Place.Selection)]
    [InlineData(false, Place.EndOfFirstLine)]
    [InlineData(false, Place.LastPage)]
    [InlineData(false, Place.Selection)]
    public void Resizing_And_Toggling_The_Codes_Keep_The_Caret_In_View(bool paginated, Place place)
    {
        using WriterSession session = Open(1120, 780, paginated, place);
        foreach (double level in new[] { 1, 2 })
        {
            session.Command("view.zoom." + (level * 100).ToString("0"));
            session.Command("view.formatting-codes");
            AssertCaretInView(session, "without the codes");
            session.Resize(651, 511);
            AssertCaretInView(session, "in a small window");
            session.Command("view.formatting-codes");
            AssertCaretInView(session, "with the codes in a small window");
            session.Resize(1400, 420);
            AssertCaretInView(session, "in a low window");
            session.Resize(480, 900);
            AssertCaretInView(session, "in a narrow window");
            session.Resize(1120, 780);
            AssertCaretInView(session, "back in the first window");
        }
    }

    [Fact]
    public void A_Message_That_Takes_Room_Does_Not_Push_The_Caret_Out()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(651, 511);
        session.App.Editor.Document = Numbered(40);
        session.App.RenderFrame();

        // The last line that fits is the first to go when the row under the toolbar appears.
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(39, 0));
        AssertCaretInView(session, "before the message");
        Assert.False(session.App.InsertPicture(folder.File("missing.png")));
        AssertCaretInView(session, "beside the message");
    }

    [Theory]
    [InlineData(651, 511)]
    [InlineData(1120, 780)]
    public void Someone_Who_Scrolled_Away_Stays_Where_They_Were_Reading(double width, double height)
    {
        using var session = new WriterSession(width, height);
        session.App.Editor.Document = Numbered(150);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        BRect view = session.App.EditorSurface.Bounds;
        var middle = new BPoint(view.Left + view.Width / 2, view.Top + view.Height / 2);
        for (int notch = 0; notch < 40; notch++)
            session.Wheel(middle, -1);

        string reading = LineAt(session, middle.Y);
        string page = Caption(session);
        Assert.NotEqual("Page 1 of 4", page);

        foreach (string level in new[] { "150", "200", "125", "300", "100" })
        {
            session.Command("view.zoom." + level);
            Assert.Equal(reading, LineAt(session, middle.Y));
            Assert.Equal(page, Caption(session));
        }

        session.Resize(width - 40, height);
        Assert.Equal(page, Caption(session));
        Assert.Contains(reading, InView(session));
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), session.App.Editor.Selection);
    }

    [Fact]
    public void The_Continuous_View_Does_Not_Fetch_Back_A_Caret_That_Was_Scrolled_Away()
    {
        using var session = new WriterSession(651, 511);
        session.Command("view.pagination");
        session.App.Editor.Document = Numbered(150);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        BRect view = session.App.EditorSurface.Bounds;
        for (int notch = 0; notch < 20; notch++)
            session.Wheel(new BPoint(view.Left + 100, view.Top + 50), -1);
        session.App.RenderFrame();
        double scrolled = session.App.Editor.VerticalScrollOffset;
        Assert.True(scrolled > view.Height);

        session.Command("view.zoom.200");
        session.App.RenderFrame();

        Assert.Equal(scrolled * 2, session.App.Editor.VerticalScrollOffset, 3);
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), session.App.Editor.Selection);
    }

    [Fact]
    public void Zooming_And_Resizing_Leave_The_Document_Its_History_And_Its_Pages_Alone()
    {
        using var session = new WriterSession(651, 511);
        session.Command("file.new");
        session.Type("Two words");
        session.Press("A", Broiler.Input.Keyboard.KeyboardModifierState.Control);
        RichTextDocument document = session.App.Document;
        RichTextRange selection = session.App.Editor.Selection;
        var preview = session.App.EditorSurface.Children.OfType<StandardPrintPreview>().Single();
        object? pages = preview.Pages;

        session.Command("view.zoom.200");
        session.Resize(1120, 780);
        session.Command("view.zoom.reset");

        Assert.Equal(WriterZoom.Default, session.App.Zoom);
        Assert.Same(document, session.App.Document);
        Assert.Equal(selection, session.App.Editor.Selection);
        Assert.Same(pages, preview.Pages);
        Assert.True(session.App.IsModified);
        Assert.False(session.App.Editor.GetCommandState(RichEditCommand.Redo).IsEnabled);
        session.Command("edit.undo");
        session.Command("edit.undo");
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
    }

    private static WriterSession Open(double width, double height, bool paginated, Place place)
    {
        var session = new WriterSession(width, height);
        if (!paginated)
            session.Command("view.pagination");
        RichTextDocument document = place == Place.LastPage ? WriterFixtures.ThreePages : WriterFixtures.SingleLongLine;
        session.App.Editor.Document = document;
        session.App.Editor.Selection = place switch
        {
            // Near the end of the line, as a hand on the mouse would leave it.
            Place.EndOfFirstLine => RichTextRange.Caret(document.PositionAt(0, WriterFixtures.LongLine.Length - 24)),
            Place.LastPage => RichTextRange.Caret(document.End),
            _ => new RichTextRange(document.PositionAt(0, 9), document.PositionAt(0, WriterFixtures.LongLine.Length - 30)),
        };
        session.App.RenderFrame();
        return session;
    }

    /// <summary>
    /// The caret as the host was told of it in the frame that was just drawn, inside the surface it
    /// belongs to, with some of its line in front of it.
    /// </summary>
    private static void AssertCaretInView(WriterSession session, string when)
    {
        (string Text, BRect Bounds)[] text = WriterRenderCoordinates.ScreenTextBounds(session.App.RenderFrame());
        BRect view = session.App.EditorSurface.Bounds;
        BRect caret = Assert.IsType<UiTextCaretInfo>(session.Host.LastCaret).Bounds;
        Assert.True(caret.Left >= view.Left && caret.Right <= view.Right + 0.5 && caret.Top >= view.Top - 0.5 && caret.Bottom <= view.Bottom + 0.5,
            $"The caret at {caret} is outside the document at {view} {when}.");

        double line = caret.Top + caret.Height / 2;
        bool beside = text.Any(run => !string.IsNullOrWhiteSpace(run.Text) &&
            run.Bounds.Top <= line && run.Bounds.Bottom >= line &&
            run.Bounds.Left < caret.Left + 1 && run.Bounds.Right > view.Left + 8);
        Assert.True(beside, $"None of the caret's line is in view {when}.");
    }

    private static RichTextDocument Numbered(int count) =>
        RichTextDocument.FromPlainText(string.Join("\n", Enumerable.Range(1, count).Select(number => $"Line{number}")));

    /// <summary>The numbered line drawn across a height of the window.</summary>
    private static string LineAt(WriterSession session, double y) =>
        NumberedLines(session).MinBy(line => Math.Abs(line.Middle - y)).Text;

    private static string[] InView(WriterSession session)
    {
        BRect view = session.App.EditorSurface.Bounds;
        return [.. NumberedLines(session).Where(line => line.Middle > view.Top && line.Middle < view.Bottom).Select(line => line.Text)];
    }

    private static (string Text, double Middle)[] NumberedLines(WriterSession session) =>
        [.. WriterRenderCoordinates.ScreenTextBounds(session.App.RenderFrame())
            .Where(run => run.Text.StartsWith("Line", StringComparison.Ordinal) && !session.App.EditorSurface.Bounds.Intersect(run.Bounds).IsEmpty)
            .Select(run => (run.Text, run.Bounds.Top + run.Bounds.Height / 2))];

    private static string Caption(WriterSession session) =>
        Assert.Single(session.DrawnText(), text => text.StartsWith("Page ", StringComparison.Ordinal));
}
