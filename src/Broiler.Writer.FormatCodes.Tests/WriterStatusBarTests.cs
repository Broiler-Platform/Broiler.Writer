using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The line along the bottom when there is not room for all of it. In the window the review
/// measured the counts were cut off beside two page buttons with no page to turn to, and on a
/// phone the zoom was.
/// </summary>
public sealed class WriterStatusBarTests
{
    public static TheoryData<double, double, bool> Windows => new()
    {
        { 1120, 780, false },
        { 651, 511, false },
        { 635, 472, false },
        { 420, 780, true },
        { 360, 640, true },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void Counts_Page_And_Zoom_Are_Whole_Whatever_The_Window(double width, double height, bool compact)
    {
        foreach (RichTextDocument document in new[] { WriterFixtures.Blank, WriterFixtures.SingleLongLine, ManyPages() })
        {
            foreach (bool selected in new[] { false, document.PlainText.Length > 0 }.Distinct())
            {
                using var session = new WriterSession(width, height, compactMode: compact);
                session.App.Editor.Document = document;
                session.Command("view.zoom.400");
                if (selected)
                    session.Command("edit.select-all");

                string[] said = Said(session);
                Assert.Contains(said, text => text.Contains(" word", StringComparison.Ordinal) && text.Contains(" of ", StringComparison.Ordinal) == selected);
                Assert.Contains(said, text => text == "400%" || text.EndsWith(" · 400%", StringComparison.Ordinal));
                if (document.ParagraphCount > 100)
                    Assert.NotEqual(0, PageShown(session, said));
            }
        }
    }

    [Fact]
    public void The_Page_Buttons_Leave_Before_Anything_Is_Cut_When_There_Is_One_Page()
    {
        using var session = new WriterSession(compactMode: true);
        session.Command("file.new");
        session.Type("One page");
        Assert.Contains("Page 1 of 1", Said(session));
        Assert.Contains("Previous", Said(session));

        session.Resize(360, 640);
        Assert.Equal(["2 words · 8 characters", "plain · 100%"], Said(session));
        Assert.DoesNotContain(WriterSession.Visible(session.App.Session.Roots).OfType<StandardButton>(),
            button => !button.IsHiddenFromAccessibility && button.Text is "Previous" or "Next" && !button.IsHiddenFromAccessibility);

        session.Resize(1120, 780);
        Assert.Contains("Page 1 of 1", Said(session));
    }

    [Fact]
    public void Arrows_Stand_In_For_The_Words_And_Still_Turn_The_Page()
    {
        using var session = new WriterSession(360, 640, compactMode: true);
        session.App.Editor.Document = ManyPages();
        string[] said = Said(session);
        Assert.Equal(1, PageShown(session, said));
        Assert.DoesNotContain("Next", said);

        StandardButton next = session.Find<StandardButton>("Next page");
        Assert.NotNull(next.IconPainter);
        BRect before = next.Bounds;
        session.Click(next);

        Assert.Equal(2, PageShown(session, Said(session)));

        // The button is still under the pointer, so a second press turns to the third page.
        Assert.Equal(before, next.Bounds);
        session.Click(next);
        Assert.Equal(3, PageShown(session, Said(session)));
    }

    [Theory]
    [InlineData(1120)]
    [InlineData(360)]
    public void What_The_Line_Leaves_Out_Is_In_Its_Tooltip_And_What_It_Tells_A_Screen_Reader(double width)
    {
        using var session = new WriterSession(width, 640, compactMode: true);
        session.Command("file.new");
        session.Type("Bold words");
        session.Press("A", KeyboardModifierState.Control);
        session.Press("B", KeyboardModifierState.Control);
        session.App.RenderFrame();

        // A line that has room for all of it has nothing to add.
        const string everything = "2 of 2 words · 10 of 10 characters selected · 1 paragraph · bold · 100%";
        Assert.Equal(width > 1000 ? "" : everything, session.App.StatusBar.ToolTipText);
        UiSemanticNode node = session.App.StatusBar.GetSemanticNode();
        Assert.Equal("Status", node.Name);
        Assert.Equal(everything, node.Description);
    }

    [Theory]
    [InlineData(1120, 780)]
    [InlineData(651, 511)]
    [InlineData(360, 640)]
    public void A_Long_File_Name_Gives_Way_To_The_Zoom(double width, double height)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(width, height);
        session.App.Editor.Document = ManyPages();
        const string name = "quarterly-report-for-the-board-with-every-appendix-and-the-covering-letter.rtf";
        session.Press("S", KeyboardModifierState.Control | KeyboardModifierState.Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File(name));

        string[] drawn = Drawn(session);
        string outcome = Assert.Single(drawn, text => text.StartsWith("Saved ", StringComparison.Ordinal));
        Assert.Contains(drawn, text => text.EndsWith("100%", StringComparison.Ordinal));
        Assert.Equal(1, PageShown(session, drawn));
        if (width > 1000)
            Assert.Equal("Saved " + name, outcome);
        else
            Assert.EndsWith("...", outcome);
        Assert.Contains("Saved " + name, session.App.StatusBar.GetSemanticNode().Description);
        AssertPlaced(session);
    }

    [Fact]
    public void The_Document_Keeps_Room_Beside_The_Pane_A_Problem_And_The_Footer()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(635, 472);
        session.App.RenderFrame();
        Assert.False(session.App.InsertPicture(folder.File("a-picture-with-a-long-name-that-is-not-there.png")));
        session.App.RenderFrame();

        Assert.Contains("Formatting Codes", session.DrawnText());
        Assert.True(session.App.EditorSurface.Bounds.Height >= 96,
            "The document was left " + session.App.EditorSurface.Bounds.Height + " pixels.");
        Assert.True(session.App.EditorSurface.Bounds.Bottom <= session.App.StatusBar.Bounds.Top);
        AssertPlaced(session);
    }

    private static RichTextDocument ManyPages() =>
        RichTextDocument.FromPlainText(string.Join("\n", Enumerable.Repeat("A line of a document that goes on for pages", 600)));

    /// <summary>What the line says, having checked that none of it is cut, covered or outside the window.</summary>
    private static string[] Said(WriterSession session)
    {
        string[] drawn = Drawn(session);
        Assert.DoesNotContain(drawn, text => text.EndsWith("...", StringComparison.Ordinal));
        AssertPlaced(session);
        return drawn;
    }

    /// <summary>The page the line shows, having checked that it is drawn in words or in numbers.</summary>
    private static int PageShown(WriterSession session, string[] said)
    {
        string page = session.PageShown();
        string[] words = page.Split(' ');
        Assert.Contains(said, text => text == page || text == words[1] + " / " + words[3]);
        return int.Parse(words[1], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>What is drawn for the parts of the line, as it is drawn.</summary>
    /// <remarks>
    /// A page is drawn past the bottom of the editor and clipped there, so text that only happens to
    /// be at the height of the line is not taken for a part of it.
    /// </remarks>
    private static string[] Drawn(WriterSession session)
    {
        var frame = session.App.RenderFrame();
        (string Text, BRect Bounds)[] parts = [.. WriterSession.Visible(session.App.StatusBar.Children)
            .Where(element => !element.IsHiddenFromAccessibility)
            .Select(element => element switch
            {
                StandardLabel label => (label.Text, label.Bounds),
                StandardButton { IconPainter: null } button => (button.Text, button.Bounds),
                _ => (string.Empty, default),
            })];
        return [.. WriterRenderCoordinates.ScreenText(frame)
            .Where(command => parts.Any(part => part.Text.Length > 0 && part.Bounds.Contains(command.Origin) &&
                part.Text.StartsWith(command.Text.Text.TrimEnd('.'), StringComparison.Ordinal)))
            .Select(command => command.Text.Text)];
    }

    private static void AssertPlaced(WriterSession session)
    {
        session.App.RenderFrame();
        WriterStatusBar bar = session.App.StatusBar;
        UiElement[] shown = [.. WriterSession.Visible(bar.Children)
            .Where(element => element is StandardLabel or StandardButton && !element.IsHiddenFromAccessibility)];
        Assert.NotEmpty(shown);
        for (int i = 0; i < shown.Length; i++)
        {
            BRect bounds = shown[i].Bounds;
            Assert.True(bounds.Left >= bar.Bounds.Left && bounds.Right <= bar.Bounds.Right + 0.01 &&
                bounds.Top >= bar.Bounds.Top && bounds.Bottom <= bar.Bounds.Bottom, bounds + " is outside " + bar.Bounds);
            if (shown[i] is StandardButton { IconPainter: null } button)
                Assert.True(BTextMeasurer.Measure(button.Text, button.Font).Size.Width + 4 <= bounds.Width);
            for (int other = 0; other < i; other++)
                Assert.True(bounds.Intersect(shown[other].Bounds).IsEmpty, bounds + " covers " + shown[other].Bounds);
        }
    }
}
