using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.Label.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Finding and replacing as somebody does it, with keys and clicks in the strip over the document.
/// What counts as finding something is in <see cref="WriterTextSearchTests"/>.
/// </summary>
public sealed class WriterSearchTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const KeyboardModifierState Shift = KeyboardModifierState.Shift;
    private static readonly BColor SelectionOnPages = BColor.FromArgb(0x55377BD1);

    // --- The strip -----------------------------------------------------------------------------

    [Theory]
    [InlineData("keys")]
    [InlineData("menu")]
    public void Ctrl_F_Opens_A_Strip_That_Takes_What_Is_Typed_Until_Escape(string way)
    {
        using WriterSession session = Open("one harbour, two harbours");
        RichTextDocument document = session.App.Document;
        if (way == "keys")
        {
            session.Press("F", Ctrl);
        }
        else
        {
            session.ClickText("Edit");
            session.ClickText("Find...");
        }

        Assert.Same(Field(session, "Find"), session.App.Session.FocusedElement);
        session.Type("harbour");
        Assert.Equal("harbour", Field(session, "Find").Text);
        Assert.Equal("1 of 2", session.App.Search.Message);
        Assert.Equal("harbour", Selected(session));

        session.Press("Escape");
        Assert.False(session.App.SearchBar.IsOpen);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        Assert.Equal("harbour", Selected(session));
        Assert.Same(document, session.App.Document);
        Assert.False(session.App.IsModified);
        Assert.False(session.App.Editor.GetCommandState(RichEditCommand.Undo).IsEnabled);

        // What was found last is selected, as if by hand.
        session.Type("port");
        Assert.Equal("one port, two harbours", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Short_Selection_Is_What_To_Look_For()
    {
        using WriterSession session = Open("harbour and harbour\nanother harbour");
        Select(session, 0, 12, 0, 19);
        session.Press("F", Ctrl);
        Assert.Equal("harbour", Field(session, "Find").Text);
        Assert.Equal("2 of 3", session.App.Search.Message);

        // Typing replaces it, because all of it is selected in the field.
        session.Type("and");
        Assert.Equal("and", Field(session, "Find").Text);

        // A selection for some other purpose is not. What was looked for last is there instead.
        session.Press("Escape");
        Select(session, 0, 0, 1, 5);
        session.Press("F", Ctrl);
        Assert.Equal("and", Field(session, "Find").Text);
    }

    [Fact]
    public void Ctrl_H_Adds_The_Second_Row_And_Goes_To_The_Field_That_Is_Missing()
    {
        using WriterSession session = Open("one harbour");
        session.Press("H", Ctrl);
        Assert.Same(Field(session, "Find"), session.App.Session.FocusedElement);
        Assert.True(Field(session, "Replace with").IsEnabled);

        session.Type("harbour");
        session.Press("H", Ctrl);
        Assert.Same(Field(session, "Replace with"), session.App.Session.FocusedElement);
        session.Press("F", Ctrl);
        Assert.Same(Field(session, "Find"), session.App.Session.FocusedElement);
        Assert.NotNull(Button(session, "Replace all"));

        session.Press("Escape");
        session.Press("F", Ctrl);
        Assert.DoesNotContain("Replace all", session.DrawnText());
        session.Press("Escape");

        Select(session, 0, 4, 0, 11);
        session.Press("H", Ctrl);
        Assert.Same(Field(session, "Replace with"), session.App.Session.FocusedElement);
    }

    [Fact]
    public void Tab_Goes_Round_The_Strip_And_F6_In_And_Out_Of_It()
    {
        using WriterSession session = Open("one harbour");
        session.Press("H", Ctrl);
        session.Type("harbour");
        var visited = new List<string>();
        for (int i = 0; i < 10; i++)
        {
            session.Press("Tab");
            visited.Add(session.App.Session.FocusedElement!.GetSemanticNode().Name);
        }

        Assert.Equal(["Previous result", "Next result", "Match case", "Whole words", "Search in: Text and tables",
            "Replace with", "Replace", "Replace all", "Close", "Find"], visited.Select(name => name.Split('\n')[0]));
        session.Press("Tab", Shift);
        Assert.Equal("Close", session.App.Session.FocusedElement!.GetSemanticNode().Name);

        session.Press("F6");
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        session.Press("F6", Shift);
        Assert.True(session.App.SearchBar.HasFocus);
    }

    [Theory]
    [InlineData(1120, 780, false)]
    [InlineData(651, 511, false)]
    [InlineData(635, 472, false)]
    [InlineData(420, 780, true)]
    [InlineData(360, 640, true)]
    public void Every_Control_Of_The_Strip_Is_Whole_And_In_The_Window(double width, double height, bool compact)
    {
        foreach (bool replace in new[] { false, true })
        {
            using var session = new WriterSession(width, height, compactMode: compact, codes: false);
            session.App.Editor.Document = RichTextDocument.FromPlainText(string.Join('\n', Enumerable.Repeat("harbour", 888)));
            session.Press(replace ? "H" : "F", Ctrl);
            session.Type("harbour");
            session.App.RenderFrame();
            BRect strip = session.App.SearchBar.Bounds;
            Assert.True(strip.Top >= session.App.Toolbar.Bounds.Bottom && session.App.EditorSurface.Bounds.Top >= strip.Bottom);
            Assert.True(session.App.EditorSurface.Bounds.Height >= WriterFormatCodesLayout.MinimumEditorHeight);

            UiElement[] shown = [.. session.App.SearchBar.Children.Where(child => child.Visibility == UiVisibility.Visible && !child.Bounds.IsEmpty)];
            Assert.Equal(replace ? 11 : 8, shown.Count(child => child is not StandardLabel || child.GetSemanticNode().Name.Contains("888")));
            foreach (UiElement control in shown)
            {
                BRect bounds = control.Bounds;
                Assert.True(bounds.Left >= 0 && bounds.Right <= width && bounds.Top >= strip.Top && bounds.Bottom <= strip.Bottom, $"{control} at {bounds}");
                Assert.All(shown.Where(other => other != control), other => Assert.True(bounds.Intersect(other.Bounds).IsEmpty, $"{control} lies on {other}."));
                (string Text, BFontStyle Font)? words = control switch
                {
                    StandardButton { IconPainter: null } button => (button.Text, button.Font),
                    StandardToggleButton button => (button.Text, button.Font),
                    StandardLabel label => (label.Text, label.Font),
                    _ => null,
                };
                if (words is { } said)
                    Assert.True(BTextMeasurer.MeasureAdvance(said.Text, said.Font) <= bounds.Width + 0.5, said.Text + " is cut off.");
            }

            Assert.True(Field(session, "Find").Bounds.Width >= 88);
        }
    }

    [Fact]
    public void Keys_For_The_Document_Do_Nothing_To_It_From_The_Strip()
    {
        using WriterSession session = Open("one harbour");
        session.Press("F", Ctrl);
        session.Type("harbour");
        RichTextDocument document = session.App.Document;
        foreach (string key in new[] { "L", "E", "R", "J", "B", "I", "U", "Z" })
            session.Press(key, Ctrl);
        Assert.Same(document, session.App.Document);

        // Those of the application are still its own.
        session.Press("O", Ctrl);
        Assert.NotNull(session.Modal);
        session.Press("F", Ctrl);
        session.Press("F3");
        session.Press("Escape");
        Assert.Null(session.Modal);
        Assert.True(session.App.SearchBar.IsOpen);
    }

    [Fact]
    public void Somebody_With_A_Mouse_Goes_On_Typing_In_The_Field()
    {
        using WriterSession session = Open("one harbour, two Harbours");
        session.Press("F", Ctrl);
        session.Type("harbour");
        session.Click(Button(session, "Next result"));
        Assert.Equal("2 of 2", session.App.Search.Message);
        session.Click(Assert.Single(session.App.SearchBar.Children.OfType<StandardToggleButton>(), button => button.Text == "Match case"));
        Assert.Equal("1 of 1", session.App.Search.Message);
        Assert.Same(Field(session, "Find"), session.App.Session.FocusedElement);

        session.Type("x");
        Assert.Equal("harbourx", Field(session, "Find").Text);
        session.Click(Button(session, "Close"));
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Fact]
    public void An_Input_Method_Keeps_Its_Keys()
    {
        using WriterSession session = Open("one harbour");
        session.Press("F", Ctrl);
        session.Compose("ha", TextCompositionState.Started);
        session.Press("Enter");
        session.Press("Escape");
        Assert.True(session.App.SearchBar.IsOpen);
        Assert.True(session.App.SearchBar.IsComposing);
        Assert.False(session.App.SearchBar.HandleKey(session.Key("Escape")));
        session.Compose("harbour", TextCompositionState.Committed);
        Assert.Equal("1 of 1", session.App.Search.Message);
    }

    // --- Going from one to the next ------------------------------------------------------------

    [Fact]
    public void Next_And_Previous_Go_Round_And_Say_So()
    {
        using WriterSession session = Open("a1 a2 a3");
        session.Press("F", Ctrl);
        session.Type("a");
        Assert.Equal(("1 of 3", 0), (session.App.Search.Message, Caret(session)));

        session.Press("Enter");
        session.Press("F3");
        Assert.Equal(("3 of 3", 6), (session.App.Search.Message, Caret(session)));
        session.Press("Enter");
        Assert.Equal(("1 of 3 · from the top", 0), (session.App.Search.Message, Caret(session)));
        session.Press("Enter", Shift);
        Assert.Equal(("3 of 3 · from the end", 6), (session.App.Search.Message, Caret(session)));
        session.Press("F3", Shift);
        Assert.Equal(("2 of 3", 3), (session.App.Search.Message, Caret(session)));

        // Closed or not, and from wherever the caret has gone since.
        session.Press("Escape");
        session.Press("F3");
        Assert.Equal(6, Caret(session));
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("F3");
        Assert.Equal(0, Caret(session));
        Assert.False(session.App.SearchBar.IsOpen);
    }

    [Fact]
    public void Opening_And_Closing_The_Strip_Takes_Nobody_Anywhere()
    {
        using WriterSession session = Open(string.Join('\n', Enumerable.Repeat("a line", 200)) + "\nthe harbour");
        session.Press("F", Ctrl);
        session.Type("harbour");
        Assert.Equal("1 of 1", session.App.Search.Message);
        session.Press("Escape");

        // What was looked for last is there again, and how often it is found. The caret has not moved.
        session.Press("Home", Ctrl);
        RichTextRange caret = session.App.Editor.Selection;
        string page = session.PageShown();
        session.Press("F", Ctrl);
        Assert.Equal("1 result", session.App.Search.Message);
        Assert.Equal(caret, session.App.Editor.Selection);
        session.Press("Escape");
        Assert.Equal((caret, page), (session.App.Editor.Selection, session.PageShown()));
    }

    [Fact]
    public void Another_Letter_Looks_From_The_Result_Somebody_Went_On_To()
    {
        using WriterSession session = Open("has had harbour hat harbour");
        session.Press("F", Ctrl);
        session.Type("ha");
        session.Press("Enter");
        session.Press("Enter");
        session.Press("Enter");
        Assert.Equal(("4 of 5", 16), (session.App.Search.Message, Caret(session)));
        session.Type("r");
        Assert.Equal(("2 of 2", 20), (session.App.Search.Message, Caret(session)));
    }

    [Fact]
    public void Without_The_Strip_The_Line_At_The_Bottom_Says_What_Came_Of_It()
    {
        using WriterSession session = Open("one harbour, two harbours");
        session.Press("F", Ctrl);
        session.Type("harbour");
        Assert.DoesNotContain(session.DrawnText(), text => text.Contains("\"harbour\""));
        session.Press("Escape");
        Assert.DoesNotContain(session.DrawnText(), text => text.Contains("harbour\""));

        session.Press("F3");
        session.Press("F3");
        Assert.Contains("\"harbour\": 1 of 2 · from the top", session.DrawnText());

        // It holds for as long as nothing else has been done.
        session.Press("Right");
        Assert.DoesNotContain(session.DrawnText(), text => text.Contains("harbour\""));
        session.App.Editor.Document = RichTextDocument.FromPlainText("nothing of the kind");
        session.Press("F3");
        Assert.Contains("\"harbour\": No results", session.DrawnText());
        session.Type("x");
        Assert.DoesNotContain(session.DrawnText(), text => text.Contains("harbour\""));
    }

    [Fact]
    public void F3_Without_Anything_To_Look_For_Asks_For_It()
    {
        using WriterSession session = Open("text");
        session.Press("F3");
        Assert.True(session.App.SearchBar.IsOpen);
        Assert.Same(Field(session, "Find"), session.App.Session.FocusedElement);
    }

    [Fact]
    public void Each_Letter_Looks_Again_From_Where_The_Search_Began()
    {
        using WriterSession session = Open("has had harbour hat");
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 4));
        session.Press("F", Ctrl);
        session.Type("ha");
        Assert.Equal(4, Caret(session));
        session.Type("r");
        Assert.Equal(8, Caret(session));

        // Nothing is no reason to be left somewhere else, and a letter less finds it again.
        session.Type("z");
        Assert.Equal("No results", session.App.Search.Message);
        Assert.Equal(RichTextRange.Caret(session.App.Document.PositionAt(0, 4)), session.App.Editor.Selection);
        session.Press("Backspace");
        session.Press("Backspace");
        Assert.Equal(("2 of 4", 4), (session.App.Search.Message, Caret(session)));
        for (int i = 0; i < 2; i++)
            session.Press("Backspace");
        Assert.Equal(string.Empty, session.App.Search.Message);
        Assert.Equal(RichTextRange.Caret(session.App.Document.PositionAt(0, 4)), session.App.Editor.Selection);
    }

    [Theory]
    [InlineData(true, 1120, 780)]
    [InlineData(true, 651, 511)]
    [InlineData(false, 1120, 780)]
    [InlineData(false, 651, 511)]
    public void Every_Result_Comes_Into_View_With_Something_Around_It(bool paginated, double width, double height)
    {
        using var session = new WriterSession(width, height);
        if (!paginated)
            session.Command("view.pagination");
        session.App.Editor.Document = RichTextDocument.FromPlainText(string.Join('\n', Enumerable.Range(1, 200)
            .Select(line => line % 23 == 0 ? $"Line {line} has the harbour in it" : $"Line {line}")));
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("F", Ctrl);
        session.Type("harbour");
        Assert.Equal("1 of 8", session.App.Search.Message);
        for (int result = 1; result <= 9; result++)
        {
            BRenderList frame = session.App.RenderFrame();
            BRect view = session.App.EditorSurface.Bounds;
            BRect shown = Assert.Single(Filled(frame, paginated ? SelectionOnPages : session.App.Editor.SelectionBackground));
            Assert.True(shown.Top > view.Top + 20 && shown.Bottom < view.Bottom - 20 && shown.Left >= view.Left && shown.Right <= view.Right,
                $"Result {result} at {shown} in {view}.");
            session.Press("Enter");
        }
    }

    // --- What is marked ------------------------------------------------------------------------

    [Theory]
    [InlineData(true, "100")]
    [InlineData(true, "150")]
    [InlineData(false, "100")]
    [InlineData(false, "75")]
    public void Every_Result_Is_Marked_Where_Selecting_It_Would_And_The_Shown_One_Framed(bool paginated, string zoom)
    {
        using var session = new WriterSession(1120, 900, codes: false);
        if (!paginated)
            session.Command("view.pagination");
        session.Command("view.zoom." + zoom);
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
            [.. WriterFixtures.RepeatedWordAcrossRuns.Paragraphs, .. RichTextDocument.FromPlainText(string.Concat(Enumerable.Repeat("words and the harbour again, ", 20))).Paragraphs,
                RichTextParagraph.Create("a harbour in a list", InlineStyle.Default, ParagraphStyle.Default with { ListKind = ListKind.Bullet })]);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("F", Ctrl);
        session.Type("harbour");
        int count = session.App.Search.Matches.Count;
        Assert.Equal(24, count);

        // Each is selected once, which says where it is, and marked while another is.
        BColor selection = paginated ? SelectionOnPages : session.App.Editor.SelectionBackground;
        var selected = new List<BRect>();
        BRect[] marked = [];
        for (int result = 0; result < count; result++)
        {
            BRenderList frame = session.App.RenderFrame();
            BRect[] own = Filled(frame, selection);
            BRect[] others = Filled(frame, WriterPalette.Match);
            Assert.DoesNotContain(others, other => own.Any(box => !other.Intersect(box).IsEmpty));
            BRenderCommand.StrokeRect[] frames = [.. frame.Commands.OfType<BRenderCommand.StrokeRect>()
                .Where(stroke => stroke.Color == WriterPalette.Accent && own.Any(box => Math.Abs(stroke.Rect.Left + 1 - box.Left) < 0.1 && Math.Abs(stroke.Rect.Top - box.Top) < 0.1))];
            Assert.NotEmpty(frames);
            selected.AddRange(own);
            marked = [.. marked, .. others];
            session.Press("Enter");
        }

        foreach (BRect mark in marked)
            Assert.Contains(selected, box => Math.Abs(box.Top - mark.Top) < 0.1 && box.Left <= mark.Left + 0.1 && box.Right >= mark.Right - 0.1);
        foreach (BRect box in selected)
            Assert.Contains(marked, mark => Math.Abs(box.Top - mark.Top) < 0.1 && mark.Left <= box.Left + 0.1 && mark.Right > box.Left + 0.1);

        session.Press("Escape");
        Assert.Empty(Filled(session.App.RenderFrame(), WriterPalette.Match));
    }

    [Fact]
    public void Marks_Scroll_With_The_Continuous_View()
    {
        using var session = new WriterSession(651, 511, codes: false);
        session.Command("view.pagination");
        session.App.Editor.Document = RichTextDocument.FromPlainText(string.Join('\n', Enumerable.Repeat("harbour", 100)));
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("F", Ctrl);
        session.Type("harbour");
        session.App.RenderFrame();
        BRect view = session.App.Editor.Bounds;
        foreach (double notches in new double[] { -3, -1, -20, 7 })
        {
            double before = session.App.Editor.VerticalScrollOffset;
            session.Wheel(new BPoint(view.Left + 100, view.Top + 50), notches);
            Assert.NotEqual(before, session.App.Editor.VerticalScrollOffset);
            BRenderList frame = session.App.RenderFrame();
            BRenderCommand.DrawText[] words = [.. frame.Commands.OfType<BRenderCommand.DrawText>()
                .Where(text => text.Text.Text == "harbour" && text.Origin.Y > view.Top && text.Origin.Y < view.Bottom - 30)];
            BRect[] marks = Filled(frame, WriterPalette.Match);
            Assert.True(words.Length > 4);
            Assert.All(words, word => Assert.Contains(marks, mark => Math.Abs(mark.Left - word.Origin.X) < 1 && Math.Abs(mark.Top - word.Origin.Y) < 2));
        }
    }

    [Fact]
    public void What_Came_Of_It_Is_Said_Aloud_Once()
    {
        using WriterSession session = Open("one harbour, two harbours");
        var said = new List<string>();
        session.App.Session.SemanticChanged += (_, change) =>
        {
            if (change.Change == UiSemanticChangeKind.StatusAnnounced)
                said.Add(change.Message!);
        };
        session.Press("F", Ctrl);

        // Three letters, and the same two places each time.
        session.Type("har");
        session.Press("Enter");
        session.Press("Enter");
        for (int i = 0; i < 5; i++)
            session.App.RenderFrame();
        session.Type("x");

        // Opened again, it says what it found of what is selected, before anybody goes anywhere.
        session.Press("Escape");
        session.Press("F", Ctrl);
        Assert.Equal(["1 of 2", "2 of 2", "1 of 2 · from the top", "No results", "1 of 2"], said);

        // Whoever asks for the next one gets an answer, and be it the same.
        session.Press("Escape");
        session.Press("End");
        session.Press("F", Ctrl);
        session.Type("two");
        said.Clear();
        session.Press("Enter");
        session.Press("Enter");
        Assert.Equal(["1 of 1 · from the top", "1 of 1 · from the top"], said);
    }

    [Fact]
    public void Nothing_Found_Says_Where_It_Was_Not_Looked_For()
    {
        using WriterSession session = Open("one harbour");
        session.Press("F", Ctrl);
        session.Type("nowhere");
        StandardLabel message = Assert.Single(session.App.SearchBar.Children.OfType<StandardLabel>(), label => label.Text == "No results");
        Assert.Contains("Headers, footers, notes", message.ToolTipText);
        Assert.Contains("Headers, footers, notes", Assert.Single(session.App.SearchBar.Children.OfType<UiComboBox>()).ToolTipText);
    }

    // --- Replacing -----------------------------------------------------------------------------

    [Fact]
    public void A_Word_Across_Styles_And_Pages_Is_Found_Replaced_Once_Then_Everywhere_And_Taken_Back()
    {
        // The roadmap's exit check for M5, in one go.
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(1120, 780);
        RichTextParagraph[] first = [.. WriterFixtures.RepeatedWordAcrossRuns.Paragraphs];
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
            [.. first, RichTextParagraph.Plain("The next page has a harbour as well").WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true })]);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        RichTextDocument original = session.App.Document;
        session.Press("H", Ctrl);
        session.Type("harbour");
        Assert.Equal("1 of 4", session.App.Search.Message);

        // The second starts bold and ends plain.
        session.Press("Enter");
        Assert.True(session.App.Document.Paragraphs[0].StyleAt(Caret(session)).Bold);
        session.Press("Enter");
        session.Press("Enter");
        Assert.Equal("4 of 4", session.App.Search.Message);
        Assert.Equal("Page 2 of 2", session.PageShown());
        session.Press("Enter");
        session.Press("Enter");
        Assert.Equal("2 of 4", session.App.Search.Message);

        session.Press("Tab");
        for (int i = 0; i < 5; i++)
            session.Press("Tab");
        Assert.Same(Field(session, "Replace with"), session.App.Session.FocusedElement);
        session.Type("port");
        session.Press("Enter");
        Assert.Equal("The harbour was quiet. The port lights. A harbour.\nThe next page has a harbour as well", session.App.Document.PlainText);
        Assert.Equal("Replaced 1 · 2 of 3", session.App.Search.Message);
        int port = session.App.Document.Paragraphs[0].Text.IndexOf("port", StringComparison.Ordinal);
        Assert.True(Enumerable.Range(port, 4).All(at => session.App.Document.Paragraphs[0].StyleAt(at).Bold));
        Assert.False(session.App.Document.Paragraphs[0].StyleAt(port + 4).Bold);
        RichTextDocument afterOne = session.App.Document;

        session.Click(Button(session, "Replace all"));
        RichTextDocument afterAll = session.App.Document;
        Assert.Equal("The port was quiet. The port lights. A port.\nThe next page has a port as well", afterAll.PlainText);
        Assert.StartsWith("Replaced 3", session.App.Search.Message);
        session.App.RenderFrame();
        Assert.Contains("The [Bold ON]", Codes(session).Text.Replace("[Bold ON]The ", "The [Bold ON]"));
        Assert.DoesNotContain("harbour", Codes(session).Text);

        // One step back and forth for the whole batch, and another for the one before it.
        session.Press("Escape");
        session.Press("Z", Ctrl);
        Assert.Same(afterOne, session.App.Document);
        session.Press("Y", Ctrl);
        Assert.Same(afterAll, session.App.Document);
        session.Press("Z", Ctrl);
        session.Press("Z", Ctrl);
        Assert.Same(original, session.App.Document);
        session.Press("Y", Ctrl);
        session.Press("Y", Ctrl);

        using var file = new MemoryStream();
        Assert.True(session.App.WriteDocument(file, "ports.rtf"));
        file.Position = 0;
        Assert.True(session.App.LoadDocument(file, "ports.rtf"));
        Assert.Equal(afterAll.PlainText, session.App.Document.PlainText);
    }

    [Fact]
    public void Replace_Shows_What_It_Would_Replace_First()
    {
        using WriterSession session = Open("one harbour, two harbours");
        session.Press("H", Ctrl);
        session.Type("harbour");

        // Somebody clicks somewhere else in the meantime.
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 14));
        Assert.Equal("2 results", session.App.Search.Message);
        session.Click(Button(session, "Replace"));
        Assert.Equal("one harbour, two harbours", session.App.Document.PlainText);
        Assert.Equal(17, Caret(session));

        session.Click(Button(session, "Replace"));
        Assert.Equal("one harbour, two s", session.App.Document.PlainText);
        Assert.Equal("Replaced 1 · 1 of 1 · from the top", session.App.Search.Message);
    }

    [Fact]
    public void After_Replacing_Everything_The_Next_Search_Starts_Where_The_Caret_Is()
    {
        using WriterSession session = Open("harbour harbour harbour one two\none");
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 24));
        session.Press("H", Ctrl);
        session.Type("harbour");
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 24));
        session.Click(Button(session, "Replace all"));
        Assert.Equal("   one two\none", session.App.Document.PlainText);
        Assert.Equal(3, Caret(session));

        session.Press("F", Ctrl);
        session.Type("one");
        Assert.Equal(("1 of 2", 3), (session.App.Search.Message, Caret(session)));
    }

    [Fact]
    public void A_Replacement_That_Contains_The_Word_Is_Not_Replaced_Again()
    {
        using WriterSession session = Open("cat cat cat");
        session.Press("H", Ctrl);
        session.Type("cat");
        session.Press("H", Ctrl);
        session.Type("catfish");
        session.Press("Enter");
        session.Press("Enter");
        Assert.Equal("catfish catfish cat", session.App.Document.PlainText);
        Assert.Equal(16, Caret(session));

        session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
        session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
        session.Click(Button(session, "Replace all"));
        Assert.Equal("catfish catfish catfish", session.App.Document.PlainText);
        Assert.Equal("Replaced 3", session.App.Search.Message);
    }

    [Fact]
    public void What_Cannot_Be_Replaced_Is_Passed_Over_And_Counted()
    {
        InlineStyle field = InlineStyle.Default with { PageField = new PageField(PageFieldKind.PageNumber) };
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Plain("3 and ").InsertText(6, "3", field).InsertText(7, " and 3", InlineStyle.Default)]);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("H", Ctrl);
        session.Type("3");
        session.Press("H", Ctrl);
        session.Type("4");

        session.Press("Enter");
        Assert.Equal("Replaced 1 · 1 of 2", session.App.Search.Message);
        session.Press("Enter");
        Assert.Equal("1 left as it is · 2 of 2", session.App.Search.Message);
        session.Press("Enter");
        Assert.Equal("4 and 3 and 4", session.App.Document.PlainText);

        session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
        session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
        session.Click(Button(session, "Replace all"));
        Assert.Equal("4 and 3 and 4", session.App.Document.PlainText);
        Assert.Equal("Replaced 2 · 1 left as it is", session.App.Search.Message);
    }

    [Fact]
    public void Nothing_To_Change_Changes_Nothing()
    {
        using WriterSession session = Open("cat cat");
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        RichTextDocument document = session.App.Document;
        bool modified = session.App.IsModified;
        session.Press("H", Ctrl);
        session.Type("cat");
        session.Press("H", Ctrl);
        session.Type("cat");
        session.Click(Button(session, "Replace all"));
        Assert.Equal("Nothing to change", session.App.Search.Message);
        session.Click(Button(session, "Replace"));
        Assert.Equal("2 of 2", session.App.Search.Message.Split(" · ")[^1]);
        Assert.Same(document, session.App.Document);
        Assert.Equal(modified, session.App.IsModified);

        // And an empty field takes the words out.
        Field(session, "Replace with").Text = string.Empty;
        session.Click(Button(session, "Replace all"));
        Assert.Equal(" ", session.App.Document.PlainText);
        session.Click(Button(session, "Replace all"));
        Assert.Equal("No results", session.App.Search.Message);
    }

    [Fact]
    public void A_Document_That_May_Not_Be_Changed_Is_Searched_And_Not_Replaced_In()
    {
        using WriterSession session = Open("one harbour");
        session.App.Editor.IsReadOnly = true;
        session.Press("H", Ctrl);
        session.Type("harbour");
        Assert.Equal("1 of 1", session.App.Search.Message);
        Assert.False(Field(session, "Replace with").IsEnabled);
        Assert.False(Button(session, "Replace").IsEnabled);
        Assert.False(Button(session, "Replace all").IsEnabled);
        session.App.Search.Replace("port");
        session.App.Search.ReplaceAll("port");
        Assert.Equal("one harbour", session.App.Document.PlainText);
    }

    // --- While the text changes ----------------------------------------------------------------

    [Fact]
    public void Results_Follow_The_Text_While_It_Is_Edited()
    {
        using WriterSession session = Open("one harbour, two harbours");
        session.Press("F", Ctrl);
        session.Type("harbour");
        session.Click(new BPoint(session.App.EditorSurface.Bounds.Left + 300, session.App.EditorSurface.Bounds.Top + 130));
        session.Press("End", Ctrl);
        session.Type(" and a harbour");
        Assert.Equal("3 results", session.App.Search.Message);
        Assert.Equal(3, Filled(session.App.RenderFrame(), WriterPalette.Match).Length);
        session.Press("Backspace");
        Assert.Equal("2 results", session.App.Search.Message);

        // Another document has other results, and the strip does not move anybody about in it.
        session.App.Editor.Document = RichTextDocument.FromPlainText("no such word\nharbour");
        Assert.Equal("1 result", session.App.Search.Message);
        session.Press("F3");
        Assert.Equal("1 of 1", session.App.Search.Message);
    }

    [Fact]
    public void Hidden_Text_Is_Searched_Where_It_Is_Shown()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("harbour", InlineStyle.Default with { Hidden = true }), RichTextParagraph.Plain("harbour")]);
        session.Press("F", Ctrl);
        session.Type("harbour");
        Assert.Single(session.App.Search.Matches);

        session.Command("view.pagination");
        Assert.Equal(session.App.Editor.ShowHiddenText ? 2 : 1, session.App.Search.Matches.Count);
        session.Command("view.hidden-text");
        Assert.Equal(session.App.Editor.ShowHiddenText ? 2 : 1, session.App.Search.Matches.Count);
    }

    [Fact]
    public void A_Long_Document_Is_Searched_While_The_Typing_Goes_On()
    {
        var scheduler = new HeldScheduler();
        using var session = new WriterSession(searchScheduler: scheduler);
        string line = "a line without it ";
        session.App.Editor.Document = RichTextDocument.FromPlainText(
            string.Join('\n', Enumerable.Range(0, 400).Select(index => index % 100 == 50 ? "the harbour" : string.Concat(Enumerable.Repeat(line, 40)))));
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.Press("F", Ctrl);
        session.Type("har");
        Assert.Equal("Searching...", session.App.Search.Message);
        Assert.Equal([true, true, false], scheduler.Waiting.Select(search => search.Cancellation.IsCancellationRequested));
        Assert.Empty(session.App.Search.Matches);

        // The ones nobody waits for any more say nothing, whenever they come back.
        scheduler.Finish(0);
        session.App.RenderFrame();
        Assert.True(session.App.Search.IsSearching);

        // And a key that came too early is not lost.
        session.Press("Enter", Shift);
        scheduler.Finish(2);
        session.App.RenderFrame();
        Assert.Equal("4 of 4 · from the end", session.App.Search.Message);
        session.Press("Enter");
        Assert.Equal("1 of 4 · from the top", session.App.Search.Message);

        // One can also be overtaken after it has found everything, on its way back to the window.
        session.App.Search.SetQuery(new WriterSearchQuery("harb"));
        scheduler.Finish(3);
        session.App.Search.SetQuery(new WriterSearchQuery("line"));
        session.App.RenderFrame();
        Assert.True(session.App.Search.IsSearching);
        Assert.Empty(session.App.Search.Matches);
        session.App.Search.SetQuery(new WriterSearchQuery("harbour"));

        // Replacing does not wait, because nobody should have to guess whether it was done.
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.Search.ReplaceAll("port");
        Assert.DoesNotContain("harbour", session.App.Document.PlainText);
        session.Press("Escape");
        int waiting = scheduler.Waiting.Count;
        scheduler.Finish(waiting - 1);
        session.App.RenderFrame();
        Assert.False(session.App.Search.IsSearching);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Text_Without_Line_Breaks_Does_Not_Keep_Anybody_Waiting(bool paginated)
    {
        using var session = new WriterSession(codes: false);
        if (!paginated)
            session.Command("view.pagination");
        session.App.Editor.Document = RichTextDocument.FromPlainText(string.Concat(Enumerable.Repeat("every evening the harbour ", 2200)));
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);

        // Thousands of places in one paragraph. Every one is counted and can be gone to and replaced.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        session.Press("F", Ctrl);
        session.Type("e");
        session.App.RenderFrame();
        session.Press("Enter");
        BRenderList frame = session.App.RenderFrame();
        Assert.Equal("2 of 11,000", session.App.Search.Message);

        // The pages can mark them. The continuous view has no quick way to, and still shows the one it is at.
        Assert.Equal(paginated, Filled(frame, WriterPalette.Match).Length > 0);
        Assert.NotEmpty(Filled(frame, paginated ? SelectionOnPages : session.App.Editor.SelectionBackground));
        session.Type("v");
        session.App.RenderFrame();
        Assert.Equal("2 of 4,400", session.App.Search.Message);

        session.App.Search.ReplaceAll("EV");
        session.App.RenderFrame();
        Assert.Equal("Replaced 4,400", session.App.Search.Message);
        Assert.StartsWith("EVery EVening the harbour EVery EVening", session.App.Document.PlainText);
        Assert.Equal(2200 * 26, session.App.Document.PlainText.Length);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"That took {watch.Elapsed}.");
    }

    // --- In the Formatting Codes ---------------------------------------------------------------

    [Fact]
    public void Ctrl_F_In_The_Codes_Looks_In_The_Codes_And_Says_So()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.RepeatedWordAcrossRuns;
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        session.Press("F6");
        session.Press("F", Ctrl);
        UiComboBox scope = Assert.Single(session.App.SearchBar.Children.OfType<UiComboBox>());
        Assert.Equal("Formatting Codes", scope.SelectedItem!.Text);

        session.Type("[bold");
        Assert.Equal("1 of 2", session.App.Search.Message);
        StandardFormatCodeView codes = Codes(session);
        Assert.Equal("[Bold", codes.GetSelectedText());
        int bold = codes.Text.IndexOf("[Bold ON]", StringComparison.Ordinal);
        Assert.Equal(bold, codes.SelectionStart);

        // The document goes along to where the formatting starts.
        Assert.Equal("The harbour was quiet. ".Length, session.App.Document.OffsetAt(session.App.Editor.Selection.Start));
        Assert.False(session.App.Search.CanReplace);
        session.Press("H", Ctrl);
        Assert.False(Button(session, "Replace all").IsEnabled && session.App.Search.Scope == WriterSearchScope.FormattingCodes);

        session.Press("Escape");
        Assert.Same(codes, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData("o")]
    [InlineData("[")]
    [InlineData("harbour")]
    [InlineData("]")]
    public void Every_Result_In_The_Codes_Is_Visited_In_Its_Turn(string query)
    {
        using var session = new WriterSession();
        RichTextParagraph line = RichTextParagraph.Plain("a harbour or another harbour")
            .ApplyInlineStyle(2, 4, new InlineStyleDelta { Bold = true })
            .ApplyInlineStyle(10, 2, new InlineStyleDelta { Italic = true });
        session.App.Editor.Document = RichTextDocument.FromParagraphs([line, line.WithParagraphStyle(line.Style with { ListKind = ListKind.Bullet }), line]);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        session.Press("F6");
        session.Press("F", Ctrl);
        session.Type(query);
        StandardFormatCodeView codes = Codes(session);
        int count = Enumerable.Range(0, codes.Text.Length).Count(at => codes.Text.AsSpan(at).StartsWith(query, StringComparison.OrdinalIgnoreCase));
        Assert.True(count > 2, codes.Text);

        int last = -1;
        for (int result = 1; result <= count; result++)
        {
            Assert.StartsWith($"{result} of {count}", session.App.Search.Message);
            Assert.Equal(query, codes.GetSelectedText(), ignoreCase: true);
            Assert.True(codes.SelectionStart > last);
            last = codes.SelectionStart;
            session.Press("Enter");
        }

        Assert.Equal($"1 of {count} · from the top", session.App.Search.Message);

        // Somebody clicks elsewhere in the codes, which need not be elsewhere in the document.
        codes.SetSelection(0, 0);
        session.Press("F3");
        Assert.StartsWith($"1 of {count}", session.App.Search.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Putting_The_Codes_Away_Takes_Nobody_Anywhere(bool isOpen)
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromPlainText("on and on and on");
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 4));
        session.App.RenderFrame();
        session.Press("F6");
        session.Press("F", Ctrl);
        session.Type("on");
        if (!isOpen)
            session.Press("Escape");
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 8));
        session.Press("F3", Ctrl | Shift);
        Assert.Equal(WriterSearchScope.Document, session.App.Search.Scope);
        Assert.Equal(8, Caret(session));
        Assert.Equal(isOpen ? "3 results" : "", session.App.Search.Message);
    }

    [Fact]
    public void The_Scope_Opens_The_Codes_And_Leaves_Them_When_They_Go()
    {
        using var session = new WriterSession(codes: false);
        session.App.Editor.Document = WriterFixtures.RepeatedWordAcrossRuns;
        session.Press("F", Ctrl);
        session.Type("bold");
        Assert.Equal("No results", session.App.Search.Message);

        session.ClickText("Text and tables");
        session.ClickText("Formatting Codes");
        Assert.Contains("Hide", session.DrawnText());
        Assert.Equal("1 of 2", session.App.Search.Message);

        session.Press("F3", Ctrl | Shift);
        Assert.Equal(WriterSearchScope.Document, session.App.Search.Scope);
        Assert.Equal("No results", session.App.Search.Message);
    }

    // --- Harness -------------------------------------------------------------------------------

    /// <summary>A session with a text that counts as saved.</summary>
    private static WriterSession Open(string text)
    {
        var session = new WriterSession();
        using var file = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text.Replace("\n", "\n\n")));
        Assert.True(session.App.LoadDocument(file, "text.md"));
        Assert.Equal(text, session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
        return session;
    }

    private static void Select(WriterSession session, int paragraph, int offset, int toParagraph, int toOffset) =>
        session.App.Editor.Selection = new RichTextRange(
            session.App.Document.PositionAt(paragraph, offset), session.App.Document.PositionAt(toParagraph, toOffset));

    private static string Selected(WriterSession session) =>
        session.App.Document.Slice(session.App.Editor.Selection).PlainText;

    /// <summary>Where the selection starts in its paragraph.</summary>
    private static int Caret(WriterSession session) => session.App.Document.OffsetAt(session.App.Editor.Selection.Start);

    private static StandardEdit Field(WriterSession session, string name) =>
        Assert.Single(session.App.SearchBar.Children.OfType<StandardEdit>(), field => field.AccessibleName == name);

    private static StandardButton Button(WriterSession session, string name) =>
        Assert.Single(session.App.SearchBar.Children.OfType<StandardButton>(), button => button.AccessibleName == name);

    private static StandardFormatCodeView Codes(WriterSession session) =>
        Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>());

    private static BRect[] Filled(BRenderList frame, BColor color) =>
        [.. frame.Commands.OfType<BRenderCommand.FillRect>().Where(fill => fill.Color == color).Select(fill => fill.Rect)];

    /// <summary>Keeps every search until the test lets it finish.</summary>
    private sealed class HeldScheduler : IWriterSearchScheduler
    {
        private readonly List<(Func<List<WriterMatch>> Search, TaskCompletionSource<List<WriterMatch>> Result)> _searches = [];

        public List<(int Number, CancellationToken Cancellation)> Waiting { get; } = [];

        public Task<List<WriterMatch>> Schedule(Func<List<WriterMatch>> search, CancellationToken cancellation)
        {
            var result = new TaskCompletionSource<List<WriterMatch>>();
            _searches.Add((search, result));
            Waiting.Add((Waiting.Count, cancellation));
            return result.Task;
        }

        public void Finish(int number)
        {
            try
            {
                _searches[number].Result.TrySetResult(_searches[number].Search());
            }
            catch (OperationCanceledException)
            {
                _searches[number].Result.TrySetCanceled();
            }
        }
    }
}
