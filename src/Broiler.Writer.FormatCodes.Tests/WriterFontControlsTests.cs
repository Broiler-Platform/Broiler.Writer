using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>The font and the size on the toolbar: what they say, and what can be done with them.</summary>
public sealed class WriterFontControlsTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const KeyboardModifierState Shift = KeyboardModifierState.Shift;
    private const KeyboardModifierState CtrlShift = Ctrl | Shift;

    // --- What they say -------------------------------------------------------------------------

    [Fact]
    public void They_Say_What_The_Caret_Has_And_What_The_Selection_Has_In_Common()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Plain("one two three").ApplyInlineStyle(4, 3, new InlineStyleDelta { SetFontFamily = true, FontFamily = "Arial" })
                .ApplyInlineStyle(4, 9, new InlineStyleDelta { SetFontSize = true, FontSize = 20 }),
            RichTextParagraph.Empty,
            RichTextParagraph.Plain("four"),
        ]);

        Assert.Equal(("Segoe UI", "12"), At(0, 2, 0, 2));
        Assert.Equal(("Arial", "20"), At(0, 5, 0, 5));
        Assert.Equal(("Arial", "20"), At(0, 4, 0, 7));
        Assert.Equal((null, "20"), At(0, 4, 0, 13));
        Assert.Equal((null, null), At(0, 2, 0, 9));
        Assert.Equal(("Segoe UI", null), At(0, 8, 2, 2));

        // An empty line in between has nothing in it that could look different.
        session.App.Editor.Document = RichTextDocument.FromParagraphs(
            [Styled("one", 20), RichTextParagraph.Create("", InlineStyle.Default), Styled("two", 20)]);
        Assert.Equal(("Segoe UI", "20"), At(0, 0, 2, 3));
        Assert.Equal(("Segoe UI", "12"), At(1, 0, 1, 0));
        session.App.RenderFrame();
        Assert.DoesNotContain("Mixed", session.DrawnText());

        (string?, string?) At(int paragraph, int offset, int toParagraph, int toOffset)
        {
            Select(session, paragraph, offset, toParagraph, toOffset);
            return (session.App.Fonts.Family.Value, session.App.Fonts.Size.Value);
        }
    }

    [Fact]
    public void Several_Values_Are_Said_To_Be_Mixed()
    {
        using WriterSession session = Open("one two", (4, 3, 20));
        Select(session, 0, 0, 0, 7);
        Assert.Contains("Mixed", session.DrawnText());
        WriterValueBox size = session.App.Fonts.Size;
        Assert.Equal("Font size: mixed", size.GetSemanticNode().Name);
        Assert.Equal("Font size: mixed (Ctrl+Shift+P)", size.ToolTipText);

        // The word has to fit, or it says nothing.
        BRenderCommand.DrawText word = Assert.Single(session.App.RenderFrame().Commands.OfType<BRenderCommand.DrawText>(), text => text.Text.Text == "Mixed");
        Assert.True(word.Origin.X + BTextMeasurer.MeasureAdvance("Mixed", word.Text.Font) <= size.Bounds.Right - 16);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Text_That_States_No_Size_Is_Said_To_Have_The_One_It_Is_Drawn_In(bool paginated)
    {
        using var session = new WriterSession(codes: false);
        if (!paginated)
            session.Command("view.pagination");
        session.App.Editor.Document = RichTextDocument.FromPlainText("plain words of no size").WithStyleDefaults(
            DocumentStyleDefaults.Default with { FontSizePoints = 17, FontFamily = "Arial" });
        Assert.Equal(("Arial", "17"), (session.App.Fonts.Family.Value, session.App.Fonts.Size.Value));

        // Stating both changes nothing about what there is to see.
        BRect before = WhereDrawn(session, "plain");
        Select(session, 0, 0, 0, 22);
        session.App.Editor.ExecuteCommand(RichEditCommand.SetFontSize, 17);
        session.App.Editor.ExecuteCommand(RichEditCommand.SetFontFamily, "Arial");
        Assert.Equal(before, WhereDrawn(session, "plain"));

        session.Command("format.font");
        StandardFontDialog dialog = Assert.IsType<StandardFontDialog>(session.Modal);
        Assert.Equal(("Arial", 17d), (dialog.SelectedFont.FamilyName, dialog.SelectedFont.Size));
    }

    /// <summary>
    /// The editor answers for the letter before the caret. A word that was selected from its end back to its
    /// beginning was said to have the font of the one in front of it, and OK gave it that font.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Dialog_Begins_With_What_Is_Selected(bool backwards)
    {
        string family = WriterFonts.Families(null)[^1];
        InlineStyle own = InlineStyle.Default with { FontFamily = family, FontSize = 20, Bold = true, Underline = true, Strikethrough = true };
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Create("One two ", InlineStyle.Default with { Italic = true })
            .InsertText(8, "three", own).InsertText(13, " four", InlineStyle.Default)]);
        RichTextDocument before = session.App.Document;
        session.Press("Home");
        for (int index = 0; index < (backwards ? 13 : 8); index++)
            session.Press("Right");
        for (int index = 0; index < 5; index++)
            session.Press(backwards ? "Left" : "Right", KeyboardModifierState.Shift);
        Assert.Equal("three", before.Slice(session.App.Editor.Selection).PlainText);

        session.Command("format.font");
        StandardFontDialog dialog = Assert.IsType<StandardFontDialog>(session.Modal);
        Assert.Equal(new BFontStyle(family, 20, BFontWeight.Bold), dialog.SelectedFont);
        Assert.Equal((true, true), (dialog.Underline, dialog.Strikethrough));
        session.Click(WriterDialogs.MainButton(dialog)!);

        Assert.Null(session.Modal);
        Assert.Equal(before.Paragraphs[0].Runs, session.App.Document.Paragraphs[0].Runs);
    }

    // --- Choosing ------------------------------------------------------------------------------

    [Fact]
    public void Font_And_Size_Are_Changed_By_Keyboard_Alone_And_Everything_Agrees()
    {
        // The roadmap's exit check for M6, in the small window of the review.
        using var session = new WriterSession(651, 511);
        string family = WriterFonts.Families(null).First(name => name.Contains(' ') || name.Length > 5);
        session.Type("The quiet harbour lights");
        Select(session, 0, 4, 0, 9);
        session.Press("B", Ctrl);
        RichTextDocument before = session.App.Document;

        session.Press("F", CtrlShift);
        Assert.Same(Field(session.App.Fonts.Family), session.App.Session.FocusedElement);
        session.Type(family);
        session.Press("Tab");
        Assert.Same(Field(session.App.Fonts.Size), session.App.Session.FocusedElement);
        session.Type("20.5");
        session.Press("Enter");

        // The toolbar, the selection, and the dialog.
        Assert.Equal((family, "20.5"), (session.App.Fonts.Family.Value, session.App.Fonts.Size.Value));
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        Assert.Equal("quiet", session.App.Document.Slice(session.App.Editor.Selection).PlainText);
        InlineStyle style = session.App.Document.Paragraphs[0].StyleAt(5);
        Assert.Equal((family, 20.5f, true), (style.FontFamily, style.FontSize, style.Bold));
        Assert.Equal(InlineStyle.Default, session.App.Document.Paragraphs[0].StyleAt(10));
        session.Command("format.font");
        StandardFontDialog dialog = Assert.IsType<StandardFontDialog>(session.Modal);
        Assert.Equal((family, 20.5), (dialog.SelectedFont.FamilyName, dialog.SelectedFont.Size));
        session.Press("Escape");

        // What is saved, in every format that has fonts.
        foreach (string extension in new[] { "rtf", "docx", "doc", "odt", "html" })
        {
            using var file = new MemoryStream();
            Assert.True(session.App.WriteDocument(file, "quiet." + extension));
            file.Position = 0;
            using var other = new WriterSession();
            Assert.True(other.App.LoadDocument(file, "quiet." + extension));
            Select(other, 0, 4, 0, 9);
            Assert.Equal((family, "20.5"), (other.App.Fonts.Family.Value, other.App.Fonts.Size.Value));
        }

        // One step for each of the two.
        session.Press("Z", Ctrl);
        Assert.Equal((family, "12"), (session.App.Fonts.Family.Value, session.App.Fonts.Size.Value));
        session.Press("Z", Ctrl);
        Assert.Same(before, session.App.Document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Font_Is_Chosen_From_The_List_With_The_Mouse(bool isFarDown)
    {
        using WriterSession session = Open("one two", (0, 7, 20));
        // The list opens where the font is that the text has, as Segoe UI is far down in it on Windows.
        string? before = isFarDown ? WriterFonts.Families(null)[^3] : null;
        if (before is not null)
            session.App.Editor.Document = RichTextDocument.FromParagraphs([session.App.Document.Paragraphs[0].ApplyInlineStyle(0, 7, InlineStyleDelta.WithFontFamily(before))]);
        Select(session, 0, 0, 0, 3);
        WriterValueBox box = session.App.Fonts.Family;
        session.Click(box);
        Assert.True(box.IsOpen);
        session.App.RenderFrame();
        BPoint secondRow = new(box.OverlayBounds.Left + 20, box.OverlayBounds.Top + 26 + 13);
        session.Wheel(secondRow, notches: 1000);
        string second = box.Choices[1];
        session.Click(secondRow);

        Assert.False(box.IsOpen);
        Assert.Equal(second, box.Value);
        Assert.Equal((second, 20f), (session.App.Document.Paragraphs[0].StyleAt(1).FontFamily, session.App.Document.Paragraphs[0].StyleAt(1).FontSize));
        Assert.Equal(before, session.App.Document.Paragraphs[0].StyleAt(5).FontFamily);
        session.Type("1");
        Assert.Equal("1 two", session.App.Document.PlainText);
    }

    [Fact]
    public void Without_A_Selection_The_Next_Letters_Have_It()
    {
        using var session = new WriterSession();
        session.Type("small ");
        session.Press("P", CtrlShift);
        session.Type("28");
        session.Press("Enter");
        Assert.Equal("28", session.App.Fonts.Size.Value);
        session.Type("large");
        Assert.Equal("small large", session.App.Document.PlainText);
        Assert.Null(session.App.Document.Paragraphs[0].StyleAt(2).FontSize);
        Assert.Equal(28, session.App.Document.Paragraphs[0].StyleAt(8).FontSize);
    }

    [Theory]
    [InlineData("14", "14")]
    [InlineData(" 9 ", "9")]
    [InlineData("10.5", "10.5")]
    [InlineData("10,5", "10.5")]
    [InlineData("10.3", "10.5")]
    [InlineData("10.2", "10")]
    [InlineData("16pt", "16")]
    [InlineData("16 PT", "16")]
    [InlineData("1", "1")]
    [InlineData("512", "512")]
    [InlineData("0", null)]
    [InlineData("0.9", null)]
    [InlineData("513", null)]
    [InlineData("-12", null)]
    [InlineData("1e2", null)]
    [InlineData("12 13", null)]
    [InlineData("large", null)]
    public void A_Typed_Size_Is_Taken_Or_Refused(string typed, string? taken)
    {
        using WriterSession session = Open("one two");
        Select(session, 0, 0, 0, 3);
        RichTextDocument document = session.App.Document;
        var said = new List<string>();
        session.App.Session.SemanticChanged += (_, change) =>
        {
            if (change.Change == UiSemanticChangeKind.StatusAnnounced)
                said.Add(change.Message!);
        };
        WriterValueBox box = session.App.Fonts.Size;
        session.Press("P", CtrlShift);
        session.Type(typed);
        session.Press("Enter");
        if (taken is not null)
        {
            Assert.False(box.IsOpen);
            Assert.Equal(taken, box.Value);
            Assert.Equal(float.Parse(taken, System.Globalization.CultureInfo.InvariantCulture), session.App.Document.Paragraphs[0].StyleAt(0).FontSize);
            Assert.Empty(said);
            return;
        }

        // It says why, does nothing, and the next thing typed is another try.
        Assert.True(box.IsOpen);
        Assert.Same(document, session.App.Document);
        Assert.Equal(["Type a size from 1 to 512 points."], said);
        Assert.Equal(said[0], box.GetSemanticNode().Description);
        Assert.Contains(said[0], session.DrawnText());
        session.Type("18");
        Assert.DoesNotContain(said[0], session.DrawnText());
        session.Press("Enter");
        Assert.Equal("18", box.Value);
    }

    [Fact]
    public void A_Font_That_Is_Not_There_Is_Refused_And_A_Beginning_Is_Enough()
    {
        using WriterSession session = Open("one two");
        Select(session, 0, 0, 0, 3);
        RichTextDocument document = session.App.Document;
        WriterValueBox box = session.App.Fonts.Family;
        session.Press("F", CtrlShift);
        session.Type("Nonesuch");
        session.Press("Tab");
        Assert.True(box.IsOpen);
        Assert.Contains("There is no font \"Nonesuch\" here.", session.DrawnText());
        Assert.Same(document, session.App.Document);

        string family = box.Choices[^1];
        session.Press("A", Ctrl);
        session.Type(family[..^1].ToUpperInvariant());
        string first = box.Choices.First(choice => choice.StartsWith(family[..^1], StringComparison.OrdinalIgnoreCase));
        Assert.Equal(first, box.Choices[box.MarkedIndex]);
        session.Press("Enter");
        Assert.Equal(first, box.Value);
        Assert.Equal(first, session.App.Document.Paragraphs[0].StyleAt(0).FontFamily);
    }

    [Fact]
    public void The_Arrow_Keys_Go_Through_The_List_From_Where_It_Is()
    {
        using WriterSession session = Open("one two", (0, 7, 13));
        Select(session, 0, 0, 0, 3);
        WriterValueBox box = session.App.Fonts.Size;
        session.Press("P", CtrlShift);

        // 13 is none of the usual sizes. It has its place among them while the text has it.
        Assert.Equal(["12", "13", "14"], box.Choices.Skip(4).Take(3));
        session.Press("Down");
        Assert.Equal("14", box.Typed);
        session.Press("Up");
        session.Press("Up");
        Assert.Equal("12", box.Typed);

        // And from a typed one to the next larger and the next smaller.
        session.Type("19");
        session.Press("Down");
        Assert.Equal("20", box.Typed);
        session.Type("19");
        session.Press("Up");
        Assert.Equal("18", box.Typed);
        for (int i = 0; i < 20; i++)
            session.Press("Down");
        Assert.Equal("72", box.Typed);
        session.Press("PageUp");
        session.Press("PageUp");
        session.Press("PageUp");
        Assert.Equal("8", box.Typed);
        session.Press("Enter");
        Assert.Equal("8", box.Value);
    }

    // --- Giving up -----------------------------------------------------------------------------

    [Theory]
    [InlineData("escape")]
    [InlineData("click on the page")]
    [InlineData("click on the box")]
    [InlineData("search")]
    [InlineData("menu")]
    public void Leaving_A_Box_Without_Choosing_Changes_Nothing(string way)
    {
        using WriterSession session = Open("one two");
        Select(session, 0, 0, 0, 3);
        RichTextDocument document = session.App.Document;
        WriterValueBox box = session.App.Fonts.Size;
        session.Press("P", CtrlShift);
        session.Type("40");
        switch (way)
        {
            case "escape":
                session.Press("Escape");
                break;
            case "click on the page":
                session.Click(new BPoint(session.App.EditorSurface.Bounds.Left + 300, session.App.EditorSurface.Bounds.Bottom - 20));
                break;
            case "click on the box":
                session.Click(new BPoint(box.Bounds.Right - 6, box.Bounds.Top + 10));
                break;
            case "search":
                session.Press("F", Ctrl);
                break;
            case "menu":
                session.Press("F6");
                break;
        }

        session.App.RenderFrame();
        Assert.False(box.IsOpen);
        Assert.Equal("12", box.Value);
        Assert.Same(document, session.App.Document);
        Assert.Equal("one", session.App.Document.Slice(session.App.Editor.Selection).PlainText);
        if (way is not ("search" or "menu"))
            Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        // And what was typed is not there the next time.
        session.App.Session.SetFocus(session.App.EditorSurface);
        session.Press("P", CtrlShift);
        Assert.Equal("12", box.Typed);
    }

    [Fact]
    public void Enter_Without_Anything_New_Is_No_Edit()
    {
        using WriterSession session = Open("one two", (0, 3, 20));
        RichTextDocument document = session.App.Document;
        foreach (((int, int) selected, string typed) in new[] { ((0, 7), ""), ((0, 3), ""), ((0, 3), "20"), ((4, 7), "12") })
        {
            Select(session, 0, selected.Item1, 0, selected.Item2);
            foreach ((string key, string text) in new[] { ("P", typed), ("F", "") })
            {
                session.Press(key, CtrlShift);
                if (text.Length > 0)
                    session.Type(text);
                session.Press("Enter");
                Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
            }
        }

        Assert.Same(document, session.App.Document);
    }

    [Fact]
    public void Keys_For_The_Document_Stay_Away_From_It_While_A_Size_Is_Typed()
    {
        using WriterSession session = Open("one two");
        Select(session, 0, 0, 0, 3);
        RichTextDocument document = session.App.Document;
        session.Press("P", CtrlShift);
        foreach (string key in new[] { "E", "R", "B", "U", "Z" })
            session.Press(key, Ctrl);
        session.Press("Delete");
        Assert.Same(document, session.App.Document);
        Assert.Equal(string.Empty, session.App.Fonts.Size.Typed);

        session.Compose("2", TextCompositionState.Started);
        session.Press("Enter");
        Assert.True(session.App.Fonts.Size.IsOpen);
        session.Compose("24", TextCompositionState.Committed);
        session.Press("Enter");
        Assert.Equal("24", session.App.Fonts.Size.Value);
    }

    // --- On the toolbar ------------------------------------------------------------------------

    [Fact]
    public void The_Arrow_Keys_Of_The_Toolbar_Go_Past_The_Boxes()
    {
        using WriterSession session = Open("one two");
        StandardToggleButton bold = Assert.Single(session.App.Toolbar.Children.OfType<StandardToggleButton>(), button => button.AccessibleName == "Bold");
        session.App.Session.SetFocus(bold);
        session.Press("Left");
        Assert.Same(session.App.Fonts.Size, session.App.Session.FocusedElement);
        session.Press("Left");
        Assert.Same(session.App.Fonts.Family, session.App.Session.FocusedElement);
        Assert.False(session.App.Fonts.Family.IsOpen);
        session.Press("Right");
        session.Press("Down");
        Assert.True(session.App.Fonts.Size.IsOpen);
        session.Press("Escape");

        // Typing at one that is only selected starts on a new value.
        session.App.Session.SetFocus(session.App.Fonts.Size);
        session.Type("36");
        Assert.Equal("36", session.App.Fonts.Size.Typed);
        session.Press("Escape");
        session.App.Session.SetFocus(session.App.Fonts.Size);
        session.Press("Escape");
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void They_Work_Behind_The_Chevron_As_On_The_Bar(bool byKeyboard)
    {
        using var session = new WriterSession(360, 700, codes: false);
        session.Type("one two");
        Select(session, 0, 0, 0, 3);
        session.App.RenderFrame();
        WriterValueBox box = session.App.Fonts.Size;
        Assert.Contains(box, session.App.Toolbar.OverflowItems);

        if (byKeyboard)
        {
            session.Press("P", CtrlShift);
        }
        else
        {
            BRect chevron = session.App.Toolbar.OverflowButtonBounds;
            session.Click(new BPoint(chevron.Left + 8, chevron.Top + 8));
            session.Click(box);
        }

        session.App.RenderFrame();
        Assert.True(session.App.Toolbar.IsOverflowOpen && box.IsOpen && !box.Bounds.IsEmpty && !box.OverlayBounds.IsEmpty);
        session.Type("2");
        session.Type("6");
        session.App.RenderFrame();
        Assert.Equal("26", box.Typed);
        session.Press("Enter");
        session.App.RenderFrame();
        Assert.Equal("26", box.Value);
        Assert.False(session.App.Toolbar.IsOverflowOpen);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        // And given up with a click beside all of it.
        session.Press("P", CtrlShift);
        session.App.RenderFrame();
        session.Type("40");
        session.Click(new BPoint(30, 500));
        session.App.RenderFrame();
        Assert.False(box.IsOpen || session.App.Toolbar.IsOverflowOpen);
        Assert.Equal("26", box.Value);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData(1120, true)]
    [InlineData(651, false)]
    public void The_Steps_Of_The_Zoom_Give_Way_Before_Bold_Does(double width, bool hasSteps)
    {
        using var session = new WriterSession(width, 511);
        session.App.RenderFrame();
        string[] onTheBar = [.. session.App.Toolbar.Children
            .Where(child => child.Visibility == UiVisibility.Visible && !session.App.Toolbar.OverflowItems.Contains(child))
            .Select(child => child.GetSemanticNode().Name)];
        foreach (string name in new[] { "New document", "Undo", "Zoom: 100%", "Font: Segoe UI", "Font size: 12", "Bold", "Italic", "Underline" })
            Assert.Contains(name, onTheBar);
        Assert.Equal(hasSteps, onTheBar.Contains("Zoom out"));
        Assert.Equal(hasSteps, onTheBar.Contains("Zoom in"));

        // The groups are as far apart whether the first of one is there or not.
        UiElement redo = Assert.Single(session.App.Toolbar.Children, child => child.GetSemanticNode().Name == "Redo");
        UiElement zoom = Assert.Single(session.App.Toolbar.Children, child => child.GetSemanticNode().Name == (hasSteps ? "Zoom out" : "Zoom: 100%"));
        Assert.Equal(12, zoom.Bounds.Left - redo.Bounds.Right, 3);
    }

    [Fact]
    public void A_Document_That_May_Not_Be_Changed_Has_Nothing_To_Choose()
    {
        using WriterSession session = Open("one two");
        session.App.Editor.IsReadOnly = true;
        session.Press("Right");
        session.Click(session.App.Fonts.Size);
        session.Press("F", CtrlShift);
        Assert.False(session.App.Fonts.Size.IsOpen || session.App.Fonts.Family.IsOpen);
        Assert.Null(session.Modal);
    }

    [Fact]
    public void A_Phone_Has_The_Dialog_Instead()
    {
        using var session = new WriterSession(360, 640, compactMode: true);
        session.Press("P", CtrlShift);
        Assert.IsType<StandardFontDialog>(session.Modal);
    }

    [Fact]
    public void A_Screen_Reader_Is_Told_What_A_Box_Is_And_What_It_Is_Passing()
    {
        using WriterSession session = Open("one two");
        WriterValueBox box = session.App.Fonts.Size;
        UiSemanticNode node = box.GetSemanticNode();
        Assert.Equal((UiSemanticRole.ComboBox, "Font size: 12"), (node.Role, node.Name));
        Assert.True(node.State.HasFlag(UiSemanticState.Collapsed | UiSemanticState.Enabled));
        Assert.Empty(node.Children);

        Assert.True(((IUiExpandable)box).Expand());
        node = box.GetSemanticNode();
        Assert.True(node.State.HasFlag(UiSemanticState.Expanded));
        UiSemanticNode field = Assert.Single(node.Children);
        Assert.Equal((UiSemanticRole.Edit, "Font size"), (field.Role, field.Name));
        var said = new List<string>();
        session.App.Session.SemanticChanged += (_, change) =>
        {
            if (change.Change == UiSemanticChangeKind.StatusAnnounced)
                said.Add(change.Message!);
        };
        session.Press("Down");
        session.Press("Down");
        Assert.Equal(["14", "16"], said);
        Assert.True(((IUiExpandable)box).Collapse());
        Assert.Equal("12", box.Value);
    }

    // --- Harness -------------------------------------------------------------------------------

    private static WriterSession Open(string text, params (int Start, int Length, float Size)[] sizes)
    {
        var session = new WriterSession();
        RichTextParagraph paragraph = sizes.Aggregate(RichTextParagraph.Plain(text), (styled, range) =>
            styled.ApplyInlineStyle(range.Start, range.Length, InlineStyleDelta.WithFontSize(range.Size)));
        session.App.Editor.Document = RichTextDocument.FromParagraphs([paragraph]);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        return session;
    }

    private static RichTextParagraph Styled(string text, float size) =>
        RichTextParagraph.Create(text, InlineStyle.Default with { FontSize = size });

    private static StandardEdit Field(WriterValueBox box) => Assert.Single(box.Children.OfType<StandardEdit>());

    private static void Select(WriterSession session, int paragraph, int offset, int toParagraph, int toOffset) =>
        session.App.Editor.Selection = new RichTextRange(
            session.App.Document.PositionAt(paragraph, offset), session.App.Document.PositionAt(toParagraph, toOffset));

    private static BRect WhereDrawn(WriterSession session, string word)
    {
        BRenderCommand.DrawText[] drawn = [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.DrawText>()
            .Where(text => text.Text.Text.StartsWith(word, StringComparison.Ordinal))];
        BRenderCommand.DrawText first = drawn[0];
        return new BRect(first.Origin.X, first.Origin.Y, BTextMeasurer.MeasureAdvance(word, first.Text.Font), first.Text.Font.Size);
    }
}
