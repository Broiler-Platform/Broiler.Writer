using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.ComboBox;
using Broiler.UI.Menu;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The zooms that follow something: the page, its width and the selection. Each has to show all of
/// what it is named after, to be the largest whole percentage that does, and to be what the View
/// menu, the toolbar's picker and the status line say it is.
/// </summary>
public sealed class WriterZoomFitTests
{
    /// <summary>The colours the selection is drawn in, on the pages and by the editor of the continuous view.</summary>
    private static readonly BColor OnPages = BColor.FromArgb(0x55377BD1);

    /// <summary>The margin the page surface keeps around a page.</summary>
    private const double Margin = 16;

    public static TheoryData<double, double, bool> Windows()
    {
        var data = new TheoryData<double, double, bool>();
        foreach ((double width, double height) in new[] { (651d, 511d), (635d, 472d), (1120d, 780d), (1900d, 1000d), (700d, 1300d) })
        {
            data.Add(width, height, true);
            data.Add(width, height, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Fit_Page_Shows_A_Whole_Page_As_Large_As_It_Goes(double width, double height, bool codes)
    {
        using WriterSession session = Open(width, height, WriterFixtures.ThreePages, codes);
        foreach (RichTextPosition caret in new[] { RichTextDocument.Start, session.App.Document.End })
        {
            session.Command("view.zoom.reset");
            session.App.Editor.Selection = RichTextRange.Caret(caret);
            session.Command("view.fit.page");
            session.App.RenderFrame();

            (BRect view, BRect paper) = PageShown(session);
            Assert.Equal(WriterZoomFit.Page, session.App.ZoomFit);
            AssertCaretIn(session, paper);
            if (session.App.Zoom > WriterZoom.Minimum)
            {
                AssertInside(paper, view);
                double larger = (session.App.Zoom + 0.0101) / session.App.Zoom;
                Assert.True(paper.Width * larger + (2 * Margin) > view.Width || paper.Height * larger + (2 * Margin) > view.Height,
                    $"{paper} leaves room in {view}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Fit_Width_Shows_Both_Edges_Of_The_Page_As_Large_As_It_Goes(double width, double height, bool codes)
    {
        using WriterSession session = Open(width, height, WriterFixtures.SingleLongLine, codes);
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.End);
        session.Command("view.fit.width");
        session.App.RenderFrame();

        (BRect view, BRect paper) = PageShown(session);
        Assert.Equal(WriterZoomFit.Width, session.App.ZoomFit);
        Assert.InRange(paper.Left, view.Left + Margin - 0.01, view.Right);
        Assert.InRange(paper.Right, view.Left, view.Right - Margin + 0.01);
        Assert.True(paper.Width * (session.App.Zoom + 0.0101) / session.App.Zoom > view.Width - (2 * Margin),
            $"{paper} leaves room in {view}.");
        AssertCaretIn(session, view);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("width")]
    public void A_Fit_Follows_The_Window_And_Everything_That_Takes_Room_In_It(string fit)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(1120, 780);
        session.App.Editor.Document = WriterFixtures.ThreePages;
        session.Command("view.fit." + fit);

        var zooms = new List<double>();
        Check("at first");
        session.Resize(651, 511);
        Check("in a small window");
        session.Command("view.formatting-codes");
        Check("without the codes");
        Assert.False(session.App.InsertPicture(folder.File("missing.png")));
        Check("beside a message");
        session.Resize(1700, 1000);
        Check("in a large window");
        session.Resize(820, 1000);
        Check("in a narrow window");
        Assert.True(zooms.Distinct().Count() >= 4, string.Join(", ", zooms));

        void Check(string when)
        {
            session.App.RenderFrame();
            (BRect view, BRect paper) = PageShown(session);
            zooms.Add(session.App.Zoom);
            bool page = fit == "page";
            double across = (view.Width - (2 * Margin)) / (paper.Width / session.App.Zoom);
            double down = (view.Height - (2 * Margin)) / (paper.Height / session.App.Zoom);
            Assert.Equal(WriterZoom.Within(page ? Math.Min(across, down) : across), session.App.Zoom, 6);
            Assert.True(page == (session.App.ZoomFit == WriterZoomFit.Page), when);
            Assert.True(session.App.Editor.Zoom == session.App.Zoom, when);

            // Said in the same frame, not in the one after.
            Assert.Contains(WriterZoom.Describe(session.App.Zoom), session.App.StatusBar.Status.Everything);
            Assert.EndsWith("Fit " + fit + " · " + WriterZoom.Describe(session.App.Zoom), Picker(session).SelectedItem!.Text);
        }
    }

    [Fact]
    public void A_Percentage_Stays_Where_It_Was_Put_When_The_Window_Changes()
    {
        using var session = new WriterSession(1120, 780);
        session.Command("view.fit.width");
        session.Command("view.zoom.75");
        session.Resize(651, 511);

        Assert.Equal(0.75, session.App.Zoom);
        Assert.Equal(WriterZoomFit.None, session.App.ZoomFit);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("width")]
    public void A_Fit_Keeps_Within_The_Levels(string fit)
    {
        using var session = new WriterSession(1120, 780);
        session.App.Editor.Document = WriterFixtures.SingleLongLine;
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.End);
        session.Command("view.formatting-codes");
        session.Command("view.fit." + fit);

        session.Resize(190, 240);
        Assert.Equal(WriterZoom.Minimum, session.App.Zoom);
        AssertCaretIn(session, session.App.EditorSurface.Bounds);

        session.Resize(9000, 9000);
        Assert.Equal(WriterZoom.Maximum, session.App.Zoom);
        AssertCaretIn(session, session.App.EditorSurface.Bounds);
    }

    [Fact]
    public void Scrolling_To_A_Page_Of_Another_Size_Does_Not_Change_The_Zoom_Under_The_Reader()
    {
        using var session = new WriterSession(900, 700);
        session.App.Editor.Document = PortraitThenLandscape();
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Command("view.fit.width");
        session.App.RenderFrame();
        double portrait = session.App.Zoom;
        BRect view = session.App.EditorSurface.Bounds;
        for (int notch = 0; notch < 60; notch++)
            session.Wheel(new BPoint(view.Left + 100, view.Top + 50), -1);
        Assert.Equal("Page 2 of 2", session.PageShown());
        Assert.Equal(portrait, session.App.Zoom);

        // A window of another size is a reason, and then it is the page on screen that has to fit.
        session.Resize(880, 700);
        Assert.True(session.App.Zoom < portrait * 0.8, $"{session.App.Zoom} after {portrait}");
        (view, BRect paper) = PageShown(session);
        AssertInside(new BRect(paper.Left, view.Top, paper.Width, 1), view);
        Assert.Equal("Page 2 of 2", session.PageShown());
    }

    [Fact]
    public void A_Page_Of_Another_Size_Is_Fitted_When_The_Document_Gets_One()
    {
        using var session = new WriterSession(1120, 780);
        session.App.Editor.Document = WriterFixtures.SingleLongLine.WithPageGeometry(PageGeometry.A4);
        session.Command("view.fit.width");
        session.App.RenderFrame();
        double portrait = session.App.Zoom;

        RichTextDocument document = session.App.Document;
        PageGeometry a4 = PageGeometry.A4;
        Assert.True(session.App.Editor.ApplyPageStructure(new PageGeometry(a4.Height, a4.Width, 72, 72, 72, 72, 36, 36),
            document.Sections, document.RunningContent));
        session.App.RenderFrame();

        Assert.Equal(WriterZoomFit.Width, session.App.ZoomFit);
        Assert.Equal(portrait * a4.Width / a4.Height, session.App.Zoom, 1);
        Assert.Contains(WriterZoom.Describe(session.App.Zoom), session.App.StatusBar.Status.Everything);
    }

    [Fact]
    public void Typing_Does_Not_Move_A_Fitted_Page_About()
    {
        using var session = new WriterSession(651, 511);
        session.App.Editor.Document = WriterFixtures.ThreePages;
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Command("view.fit.width");
        session.App.RenderFrame();
        BRect view = session.App.EditorSurface.Bounds;
        session.Wheel(new BPoint(view.Left + 100, view.Top + 50), -1);
        BRect before = PageShown(session).Paper;

        session.Type("More");

        Assert.Equal(before, PageShown(session).Paper);
        Assert.Equal(WriterZoomFit.Width, session.App.ZoomFit);
    }

    public static TheoryData<bool, string> Selections()
    {
        var data = new TheoryData<bool, string>();
        foreach (bool paginated in new[] { true, false })
        {
            foreach (string part in new[] { "word", "line", "lines", "backwards", "letter", "cells", "picture", "pages" })
                data.Add(paginated, part);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Selections))]
    public void Fit_Selection_Fills_The_Window_With_It(bool paginated, string part)
    {
        // A selection that goes on across pages is at least as tall as one of them.
        foreach ((double width, double height) in part == "pages" ? [(1120d, 780d), (900d, 1500d)] : new[] { (651d, 511d), (1120d, 780d) })
        {
            using var session = new WriterSession(width, height);
            if (!paginated)
                session.Command("view.pagination");
            RichTextDocument document = part is "cells" or "picture" or "pages" ? WriterFixtures.ThreePages : Paragraphs(12);
            session.App.Editor.Document = document;
            RichTextRange Range(int paragraph, int offset, int toParagraph, int toOffset) =>
                new(document.PositionAt(paragraph, offset), document.PositionAt(toParagraph, toOffset));
            RichTextRange selection = part switch
            {
                "word" => Range(3, 10, 3, 17),
                "line" => Range(3, 0, 3, 30),
                "lines" => Range(3, 12, 5, 40),
                "backwards" => Range(5, 40, 3, 12),
                "letter" => Range(3, 10, 3, 11),
                "cells" => Range(2, 0, 5, 2),
                "picture" => Range(7, 0, 7, 1),
                _ => Range(0, 2, 1, 6),
            };
            session.App.Editor.Selection = selection;
            session.App.RenderFrame();
            Assert.True(session.App.Menu.CommandDispatcher!.TryExecute("view.fit.selection"));

            BRect view = session.App.EditorSurface.Bounds;
            BRect selected = SelectionShown(session, paginated);
            string what = $"{part} at {selected} in {view} at {WriterZoom.Describe(session.App.Zoom)}";
            AssertInside(selected, view);
            bool full = selected.Width > (view.Width - 60) * 0.9 || selected.Height > (view.Height - 60) * 0.9;
            bool wraps = !paginated && part is not "letter" and not "word" and not "picture";
            Assert.True(full || session.App.Zoom == WriterZoom.Maximum || wraps && NextDoesNotFit(session, document, selection, view), what);

            // In the middle, unless the document starts before it can get there.
            if (session.App.Zoom > 1.3 && part != "pages")
                Assert.InRange(selected.Top + (selected.Height / 2), view.Top + (view.Height * 0.3), view.Top + (view.Height * 0.7));
            Assert.Equal(WriterZoomFit.Selection, session.App.ZoomFit);
            Assert.Equal(selection, session.App.Editor.Selection);
            Assert.Same(document, session.App.Document);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void A_Selection_Too_Large_For_Any_Zoom_Shows_The_End_That_Moves(bool paginated, bool backwards)
    {
        using var session = new WriterSession(651, 511);
        if (!paginated)
            session.Command("view.pagination");
        RichTextDocument document = Paragraphs(400);
        session.App.Editor.Document = document;
        session.App.Editor.Selection = backwards
            ? new RichTextRange(document.End, document.PositionAt(2, 5))
            : new RichTextRange(document.PositionAt(2, 5), document.End);
        session.App.RenderFrame();
        session.Command("view.zoom.50");

        // Away from that end, which is where somebody is after looking at the other one.
        BRect view = session.App.EditorSurface.Bounds;
        for (int notch = 0; notch < 600; notch++)
            session.Wheel(new BPoint(view.Left + 100, view.Top + 50), backwards ? -1 : 1);
        session.App.RenderFrame();
        Assert.True(session.Host.LastCaret is not { } caret || caret.Bounds.Intersect(view).IsEmpty,
            $"{session.Host.LastCaret?.Bounds} is still in {view}.");

        session.Command("view.fit.selection");

        Assert.Equal(WriterZoom.Minimum, session.App.Zoom);
        AssertCaretIn(session, view);
    }

    [Fact]
    public void The_Continuous_View_Has_No_Page_To_Fit_And_Nothing_Selected_Is_Nothing_To_Fit()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.SingleLongLine;
        Assert.True(Entry(session, "fit-page").IsEnabled);
        Assert.True(Entry(session, "fit-width").IsEnabled);
        Assert.False(Entry(session, "fit-selection").IsEnabled);
        Assert.False(session.App.Menu.CommandDispatcher!.TryExecute("view.fit.selection"));
        Assert.Equal(["Fit page", "Fit width"], FitsOffered(session));

        session.App.Editor.Selection = new RichTextRange(RichTextDocument.Start, session.App.Document.End);
        Assert.True(Entry(session, "fit-selection").IsEnabled);
        Assert.Equal(["Fit page", "Fit width", "Fit selection"], FitsOffered(session));

        session.Command("view.pagination");
        Assert.False(Entry(session, "fit-page").IsEnabled);
        Assert.True(Entry(session, "fit-width").IsEnabled);
        Assert.False(session.App.Menu.CommandDispatcher!.TryExecute("view.fit.page"));
        Assert.Equal(["Fit width", "Fit selection"], FitsOffered(session));
    }

    [Fact]
    public void Leaving_The_Pages_Ends_A_Page_Fit_And_Keeps_A_Width_Fit()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.SingleLongLine.WithPageGeometry(PageGeometry.A4);
        session.Command("view.fit.page");
        double zoom = session.App.Zoom;
        session.Command("view.pagination");
        session.App.RenderFrame();
        Assert.Equal(WriterZoomFit.None, session.App.ZoomFit);
        Assert.Equal(zoom, session.App.Zoom);
        Assert.Equal(WriterZoom.Describe(zoom), Picker(session).SelectedItem!.Text);

        // The sheet of the continuous view, from one side of the window to the other.
        session.Command("view.fit.width");
        session.App.RenderFrame();
        BRect view = session.App.Editor.Bounds;
        double sheet = PageGeometry.A4.Width * session.App.Zoom;
        Assert.InRange(sheet, view.Width - (2 * session.App.Editor.PaddingX) - (PageGeometry.A4.Width * 0.01), view.Width - (2 * session.App.Editor.PaddingX));
        Assert.False(session.App.Editor.HasHorizontalScrollbar);

        session.Command("view.pagination");
        session.App.RenderFrame();
        Assert.Equal(WriterZoomFit.Width, session.App.ZoomFit);
        (view, BRect paper) = PageShown(session);
        Assert.InRange(paper.Width, view.Width - (2 * Margin) - 8, view.Width - (2 * Margin));
    }

    [Fact]
    public void A_Fitted_Width_In_The_Continuous_View_Has_Lines_As_Long_As_On_Paper()
    {
        using var session = new WriterSession();
        session.Command("view.pagination");
        session.App.Editor.Document = Paragraphs(3);
        session.Command("view.fit.width");
        session.App.RenderFrame();

        // What the default page leaves between its margins, in points.
        double column = (session.App.Editor.Bounds.Width - (2 * session.App.Editor.PaddingX)) / session.App.Zoom;
        Assert.InRange(column, PageGeometry.A4.ContentWidth, PageGeometry.A4.ContentWidth * 1.01);
    }

    [Fact]
    public void The_Menu_The_Picker_And_The_Status_Line_Say_The_Same()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.SingleLongLine;
        AssertSaid("100%", checkedEntry: "100%");

        session.Command("view.fit.width");
        session.App.RenderFrame();
        string percentage = WriterZoom.Describe(session.App.Zoom);
        Assert.Equal(-1, WriterZoom.IndexOf(session.App.Zoom));
        AssertSaid("Fit width · " + percentage, checkedEntry: "Fit width");
        Assert.Equal("Zoom: " + percentage, Entry(session, "zoom").Text);

        // From the keyboard, and from between two levels to the next of them.
        session.Press("+", KeyboardModifierState.Control);
        Assert.Contains(session.App.Zoom, WriterZoom.Levels);
        AssertSaid(WriterZoom.Describe(session.App.Zoom), checkedEntry: WriterZoom.Describe(session.App.Zoom));

        session.Command("view.fit.page");
        session.Press("0", KeyboardModifierState.Control);
        AssertSaid("100%", checkedEntry: "100%");

        void AssertSaid(string said, string checkedEntry)
        {
            string[] drawn = session.DrawnText();
            Assert.Contains(said, drawn);
            Assert.Contains(drawn, text => text.EndsWith(" · " + said, StringComparison.Ordinal));
            Assert.Equal(said, Picker(session).SelectedItem!.Text);
            Assert.Equal("Zoom: " + said, Picker(session).GetSemanticNode().Name);
            UiMenuItem view = Assert.Single(session.App.Menu.Items, item => item.Id == "view");
            Assert.Equal(checkedEntry, Assert.Single(view.Children.Concat(Entry(session, "zoom").Children),
                item => item.IsChecked && (item.Id.StartsWith("fit-", StringComparison.Ordinal) || item.Id.StartsWith("zoom-", StringComparison.Ordinal))).Text);
        }
    }

    [Fact]
    public void The_Picker_Fits_And_Lets_Go_Again()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.SingleLongLine;

        session.ClickText("100%");
        session.ClickText("Fit width");
        Assert.Equal(WriterZoomFit.Width, session.App.ZoomFit);
        double fitted = session.App.Zoom;
        Assert.NotEqual(1, fitted);

        session.ClickText("Fit width · " + WriterZoom.Describe(fitted));
        session.ClickText("150%");
        Assert.Equal(WriterZoomFit.None, session.App.ZoomFit);
        Assert.Equal(1.5, session.App.Zoom);
    }

    [Fact]
    public void A_Fitted_Selection_Is_A_Percentage_Once_Something_Else_Is_Selected()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = Paragraphs(12);
        session.App.Editor.Selection = new RichTextRange(session.App.Document.PositionAt(3, 0), session.App.Document.PositionAt(3, 40));
        session.Command("view.fit.selection");
        double fitted = session.App.Zoom;
        Assert.Equal(-1, WriterZoom.IndexOf(fitted));
        Assert.Equal("Fit selection · " + WriterZoom.Describe(fitted), Picker(session).SelectedItem!.Text);

        session.Press("ArrowRight");

        Assert.Equal(fitted, session.App.Zoom);
        Assert.Equal(WriterZoomFit.None, session.App.ZoomFit);
        Assert.Equal(WriterZoom.Describe(fitted), Picker(session).SelectedItem!.Text);
        double[] levels = [.. Picker(session).Items.Select(item => item.Text).Where(text => text.EndsWith('%'))
            .Select(text => WriterZoom.TryParse(text, out double level) ? level : throw new InvalidOperationException(text))];
        Assert.Equal(levels.Order(), levels);
        Assert.Equal(WriterZoom.Levels.Count + 1, levels.Length);

        session.Press("-", KeyboardModifierState.Control);
        Assert.Equal(WriterZoom.Out(fitted), session.App.Zoom);
        Assert.Equal(WriterZoom.Levels.Count, Picker(session).Items.Count(item => item.Text.EndsWith('%')));
    }

    [Fact]
    public void Fitting_Leaves_The_Document_Its_History_And_Its_Pages_Alone()
    {
        using var session = new WriterSession(651, 511);
        session.Command("file.new");
        session.Type("Two words");
        session.Press("A", KeyboardModifierState.Control);
        RichTextDocument document = session.App.Document;
        RichTextRange selection = session.App.Editor.Selection;
        object? pages = Preview(session).Pages;

        foreach (string fit in new[] { "page", "width", "selection" })
        {
            session.Command("view.fit." + fit);
            session.Resize(1120, 780);
            session.Resize(651, 511);
        }

        session.Command("view.pagination");
        session.Command("view.fit.selection");
        session.App.RenderFrame();
        session.Command("view.pagination");
        session.App.RenderFrame();

        Assert.Same(document, session.App.Document);
        Assert.Equal(selection, session.App.Editor.Selection);
        Assert.Same(pages, Preview(session).Pages);
        Assert.True(session.App.IsModified);
        Assert.False(session.App.Editor.GetCommandState(RichEditCommand.Redo).IsEnabled);
        session.Command("edit.undo");
        session.Command("edit.undo");
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
    }

    [Theory]
    [InlineData(1120, 780)]
    [InlineData(635, 472)]
    public void The_Unseen_Editor_Puts_Text_Where_The_Shown_One_Does(double width, double height)
    {
        using var session = new WriterSession(width, height);
        session.Command("view.pagination");
        foreach (RichTextDocument document in new[]
        {
            Paragraphs(4), WriterFixtures.ThreePages, WriterFixtures.Unicode, WriterFixtures.RepeatedWordAcrossRuns,
            WriterFixtures.ThreePages.WithPageGeometry(PageGeometry.A4),
        })
        {
            session.App.Editor.Document = document;
            session.App.Editor.Selection = new RichTextRange(RichTextDocument.Start, document.End);
            foreach (string zoom in new[] { "50", "100", "150" })
            {
                session.Command("view.zoom." + zoom);
                session.App.RenderFrame();
                session.App.Editor.ScrollToStart();
                StandardRichEdit editor = session.App.Editor;
                BRect[] shown = [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.FillRect>()
                    .Where(command => command.Color == editor.SelectionBackground).Select(command => command.Rect)];
                Assert.NotEmpty(shown);

                using var flow = new WriterFlowGeometry();
                BRect[] found = [.. flow.Locate(editor, editor.Selection, editor.Bounds.Width, editor.Zoom)
                    .Select(box => new BRect(box.Left + editor.Bounds.Left, box.Top + editor.Bounds.Top, box.Width, box.Height))];
                Assert.True(found.Length >= shown.Length);
                foreach ((BRect expected, BRect actual) in shown.Zip(found))
                {
                    Assert.Equal(expected.Left, actual.Left, 3);
                    Assert.Equal(expected.Top, actual.Top, 3);
                    Assert.Equal(expected.Width, actual.Width, 3);
                }
            }
        }
    }

    private static WriterSession Open(double width, double height, RichTextDocument document, bool codes)
    {
        var session = new WriterSession(width, height);
        session.App.Editor.Document = document;
        if (!codes)
            session.Command("view.formatting-codes");
        session.App.RenderFrame();
        return session;
    }

    private static RichTextDocument Paragraphs(int count) => RichTextDocument.FromPlainText(string.Join("\n",
        Enumerable.Range(1, count).Select(number => $"Paragraph {number} has enough words in it to fill more than one line of an ordinary page, and then a few.")));

    private static RichTextDocument PortraitThenLandscape()
    {
        PageGeometry a4 = PageGeometry.A4;
        var wide = new PageGeometry(a4.Height, a4.Width, 72, 72, 72, 72, 36, 36);
        return RichTextDocument.FromPlainText("Upright\nLying").WithPageGeometry(a4).WithSections(
        [
            new DocumentSection(0, 1, 1, 0, page: a4),
            new DocumentSection(1, 1, 1, 0, page: wide, breakType: SectionBreakType.NextPage),
        ]);
    }

    private static StandardPrintPreview Preview(WriterSession session) => WriterSession.Visible(session.App.Session.Roots)
        .Concat(session.App.EditorSurface.Children).OfType<StandardPrintPreview>().First();

    private static UiComboBox Picker(WriterSession session) => Assert.Single(session.App.Toolbar.Children.OfType<UiComboBox>());

    private static UiMenuItem Entry(WriterSession session, string id) =>
        Assert.Single(Assert.Single(session.App.Menu.Items, item => item.Id == "view").Children, item => item.Id == id);

    private static string[] FitsOffered(WriterSession session) =>
        [.. Picker(session).Items.Select(item => item.Text).Where(text => text.StartsWith("Fit", StringComparison.Ordinal))];

    private static (BRect View, BRect Paper) PageShown(WriterSession session)
    {
        session.App.RenderFrame();
        return (session.App.EditorSurface.Bounds, Preview(session).PageBounds);
    }

    /// <summary>Everything the next frame draws the selection with, off the screen as well as on it.</summary>
    private static BRect SelectionShown(WriterSession session, bool paginated)
    {
        BColor color = paginated ? OnPages : session.App.Editor.SelectionBackground;
        BRect[] boxes = [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.FillRect>()
            .Where(command => command.Color == color).Select(command => command.Rect)];
        Assert.NotEmpty(boxes);
        double left = boxes.Min(box => box.Left);
        double top = boxes.Min(box => box.Top);
        return new BRect(left, top, boxes.Max(box => box.Right) - left, boxes.Max(box => box.Bottom) - top);
    }

    /// <summary>
    /// Whether a zoom a little larger breaks the text into more lines than there is room for, which
    /// is why a selection can be fitted in the continuous view and not fill it.
    /// </summary>
    private static bool NextDoesNotFit(WriterSession session, RichTextDocument document, RichTextRange selection, BRect view)
    {
        using var flow = new WriterFlowGeometry();
        StandardRichEdit editor = session.App.Editor;
        IReadOnlyList<BRect> boxes = flow.Locate(editor, selection, view.Width, session.App.Zoom * 1.05);
        double width = boxes.Max(box => box.Right) - boxes.Min(box => box.Left);
        double height = boxes.Max(box => box.Bottom) - boxes.Min(box => box.Top);
        return ReferenceEquals(document, editor.Document) &&
            (width > view.Width - (2 * editor.PaddingX) || height > view.Height - (2 * editor.PaddingY));
    }

    private static void AssertInside(BRect inner, BRect outer) => Assert.True(
        inner.Left >= outer.Left - 0.5 && inner.Top >= outer.Top - 0.5 && inner.Right <= outer.Right + 0.5 && inner.Bottom <= outer.Bottom + 0.5,
        $"{inner} is not all inside {outer}.");

    private static void AssertCaretIn(WriterSession session, BRect place)
    {
        session.App.RenderFrame();
        AssertInside(Assert.IsType<UiTextCaretInfo>(session.Host.LastCaret).Bounds, place);
    }
}
