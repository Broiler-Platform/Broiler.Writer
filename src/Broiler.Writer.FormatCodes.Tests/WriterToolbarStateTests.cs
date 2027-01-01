using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.ToggleButton;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>What the toolbar says about the text, how it looks when it does, and what pressing it then does.</summary>
public sealed class WriterToolbarStateTests
{
    private static readonly RichTextParagraph Bullet = RichTextParagraph.Create("listed", InlineStyle.Default, ParagraphStyle.Default with { ListKind = ListKind.Bullet });
    private static readonly RichTextParagraph Centred = RichTextParagraph.Create("centred", InlineStyle.Default, ParagraphStyle.Default with { Alignment = TextAlignment.Center });

    // --- On for all, some or none of it --------------------------------------------------------

    [Theory]
    [InlineData("Bold", "bold")]
    [InlineData("Italic", "italic")]
    [InlineData("Underline", "underline")]
    [InlineData("Strikethrough", "strike")]
    public void A_Button_Says_Whether_All_Some_Or_None_Of_It_Has_The_Formatting(string name, string menuId)
    {
        using WriterSession session = Open(name);

        // one [two] three, with only the two in it formatted.
        Assert.Equal((UiToggleState.Off, false), State(0, 3));
        Assert.Equal((UiToggleState.On, true), State(4, 7));
        Assert.Equal((UiToggleState.Indeterminate, false), State(2, 6));
        Assert.Equal((UiToggleState.Indeterminate, false), State(5, 9));
        Assert.Equal((UiToggleState.Indeterminate, false), State(0, 13));
        Assert.Equal((UiToggleState.Off, false), State(2, 2));
        Assert.Equal((UiToggleState.On, true), State(6, 6));

        (UiToggleState, bool) State(int from, int to)
        {
            Select(session, 0, from, 0, to);
            StandardToggleButton button = Button(session, name);
            Assert.Equal(button.ToggleState == UiToggleState.Indeterminate, button.GetSemanticNode().State.HasFlag(UiSemanticState.Indeterminate));
            Assert.Equal(button.ToggleState == UiToggleState.On, button.GetSemanticNode().State.HasFlag(UiSemanticState.Checked));
            return (button.ToggleState, Item(session, menuId).IsChecked);
        }
    }

    [Fact]
    public void Paragraphs_Of_Several_Kinds_Show_Each_Of_Them()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("plain"), Centred, Bullet]);

        Select(session, 0, 0, 0, 2);
        Assert.Equal(["Align left"], Shown(UiToggleState.On));
        Assert.Empty(Shown(UiToggleState.Indeterminate));
        Select(session, 0, 2, 1, 2);
        Assert.Empty(Shown(UiToggleState.On));
        Assert.Equal(["Align left", "Align center"], Shown(UiToggleState.Indeterminate));
        Select(session, 2, 0, 2, 2);
        Assert.Equal(["Align left", "Bullet list"], Shown(UiToggleState.On));
        Select(session, 0, 2, 2, 2);
        Assert.Equal(["Align left", "Align center", "Bullet list"], Shown(UiToggleState.Indeterminate));

        string[] Shown(UiToggleState state) => [.. session.App.Toolbar.Children.OfType<StandardToggleButton>()
            .Where(button => button.ToggleState == state).Select(button => button.AccessibleName!)];
    }

    [Fact]
    public void The_Line_At_The_Bottom_Says_The_Same_In_Words()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("one two three")
            .ApplyInlineStyle(4, 9, InlineStyleDelta.ToggleBold(true)).ApplyInlineStyle(8, 5, InlineStyleDelta.WithFontSize(20))
            .ApplyInlineStyle(8, 5, InlineStyleDelta.WithFontFamily("Arial")).ApplyInlineStyle(8, 5, InlineStyleDelta.WithCapitalization(TextCapitalization.SmallCaps))]);
        Assert.Equal("plain", Said(0, 3));
        Assert.Equal("bold", Said(4, 7));

        // Selected backwards, the caret is in front of the word, where the text is plain.
        Assert.Equal("bold", Said(7, 4));
        Assert.Equal("bold + small caps + Arial + 20", Said(8, 13));
        Assert.Equal("bold + mixed", Said(4, 13));
        Assert.Equal("mixed", Said(0, 7));

        // What the document itself has is nothing to speak of.
        session.App.Editor.Document = RichTextDocument.FromPlainText("plain").WithStyleDefaults(DocumentStyleDefaults.Default with { FontSizePoints = 9, FontFamily = "Arial" });
        Assert.Equal("plain", Said(0, 5));

        string Said(int from, int to)
        {
            Select(session, 0, from, 0, to);
            return session.App.StatusBar.Status.Style;
        }
    }

    [Theory]
    [InlineData("Bold", "bold", "B")]
    [InlineData("Italic", "italic", "I")]
    [InlineData("Underline", "underline", "U")]
    [InlineData("Strikethrough", "strike", null)]
    public void What_Only_Some_Of_It_Has_Is_Turned_On_For_All_Of_It(string name, string menuId, string? key)
    {
        // Whichever end was formatted, and however it is asked for, and then off for all of it.
        foreach ((int from, int to) in new[] { (0, 7), (4, 13), (0, 13) })
        {
            foreach (string way in key is null ? new[] { "button", "menu" } : ["button", "menu", "key"])
            {
                using WriterSession session = Open(name);
                Select(session, 0, from, 0, to);
                RichTextDocument before = session.App.Document;
                RichTextRange selection = session.App.Editor.Selection;
                Ask(way);
                Assert.Equal(UiToggleState.On, Button(session, name).ToggleState);
                Assert.Equal(selection, session.App.Editor.Selection);
                Assert.True(Item(session, menuId).IsChecked);

                Ask(way);
                Assert.Equal(UiToggleState.Off, Button(session, name).ToggleState);
                session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
                session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
                Assert.Same(before, session.App.Document);

                void Ask(string how)
                {
                    if (how == "button")
                        session.Click(Button(session, name));
                    else if (how == "key")
                        session.Press(key!, KeyboardModifierState.Control);
                    else
                        session.Command(Item(session, menuId).CommandName!);
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Paragraphs_That_Are_Partly_A_List_All_Become_One(bool listedLast)
    {
        using var session = new WriterSession();
        RichTextParagraph plain = RichTextParagraph.Plain("plain");
        session.App.Editor.Document = RichTextDocument.FromParagraphs(listedLast ? [plain, plain, Bullet] : [Bullet, plain, plain]);
        Select(session, 0, 1, 2, 2);
        session.Click(Button(session, "Bullet list"));
        Assert.All(session.App.Document.Paragraphs, paragraph => Assert.Equal(ListKind.Bullet, paragraph.Style.ListKind));
        session.Click(Button(session, "Bullet list"));
        Assert.All(session.App.Document.Paragraphs, paragraph => Assert.Equal(ListKind.None, paragraph.Style.ListKind));
    }

    // --- How it looks --------------------------------------------------------------------------

    [Theory]
    [InlineData(1120, false)]
    [InlineData(360, true)]
    public void Each_State_Has_A_Shape_Of_Its_Own(double width, bool compact)
    {
        using var session = new WriterSession(width, 640, compactMode: compact);
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("one two").ApplyInlineStyle(4, 3, new InlineStyleDelta { Bold = true })]);
        StandardToggleButton bold = Button(session, "Bold");

        Look off = At(0, 3);
        Assert.Equal((false, 0, false), (off.HasFrame, off.Bar, off.HasRing));
        Look on = At(4, 7);
        Assert.True(on.HasFrame && !on.HasRing);
        Look mixed = At(0, 7);
        Assert.True(mixed.HasFrame && !mixed.HasRing);
        Assert.True(mixed.Bar > 6 && on.Bar >= mixed.Bar * 1.8);

        // The keyboard is a ring, whatever else there is.
        session.App.Session.SetFocus(bold);
        session.KeyUp("Shift");
        Look focused = Seen(session, bold);
        Assert.Equal((mixed.HasFrame, mixed.Bar, true), (focused.HasFrame, focused.Bar, focused.HasRing));
        Select(session, 0, 0, 0, 2);
        session.KeyUp("Shift");
        focused = Seen(session, bold);
        Assert.Equal((false, 0, true), (focused.HasFrame, focused.Bar, focused.HasRing));

        // And what tells them apart can be seen: 3 to 1 is what a shape needs.
        Assert.True(Contrast(WriterPalette.Accent, WriterPalette.ToolbarSurface) >= 3);
        Assert.True(Contrast(WriterPalette.Accent, WriterPalette.ToolbarButtonActive) >= 3);

        Look At(int from, int to)
        {
            Select(session, 0, from, 0, to);
            return Seen(session, bold);
        }
    }

    [Fact]
    public void Pointing_Pressing_And_Having_Nothing_To_Do_Look_Different()
    {
        using var session = new WriterSession();
        session.Type("words");
        UiElement undo = Named(session, "Undo");
        UiElement redo = Named(session, "Redo");
        BColor atRest = Seen(session, undo).Fill;
        session.PointAt(new BPoint(undo.Bounds.Left + 4, undo.Bounds.Top + 4));
        BColor pointed = Seen(session, undo).Fill;
        session.Hold(undo);
        BColor pressed = Seen(session, undo).Fill;
        Assert.Equal(3, new[] { atRest, pointed, pressed }.Distinct().Count());
        Assert.True(Lightness(pointed) < Lightness(WriterPalette.ToolbarSurface) - 0.03, "What is pointed at does not stand out.");

        // Undone, there is nothing more to undo and something to redo.
        Assert.Equal(WriterPalette.Disabled, Seen(session, redo).Ink);
        Assert.Equal(WriterPalette.Title, Seen(session, undo).Ink);
        session.Release(undo);
        Assert.Equal(WriterPalette.Title, Seen(session, redo).Ink);
        Assert.Equal(WriterPalette.Disabled, Seen(session, undo).Ink);
        Assert.False(Seen(session, undo).HasFrame || Seen(session, redo).HasFrame);
    }

    [Fact]
    public void Only_What_Holds_A_Value_Is_Framed_All_The_Time()
    {
        using var session = new WriterSession();
        session.App.RenderFrame();
        string[] framed = [.. session.App.Toolbar.Children.Where(child => Seen(session, child).HasFrame).Select(child => child.GetSemanticNode().Name)];
        Assert.Equal(["Zoom: 100%", "Font: Segoe UI", "Font size: 12", "Align left"], framed);
    }

    [Fact]
    public void Groups_Are_As_Far_Apart_As_Each_Other_And_What_Is_In_One_Is_Closer()
    {
        using var session = new WriterSession();
        session.App.RenderFrame();
        UiElement[] children = [.. session.App.Toolbar.Children];
        string[] openers = [.. children.Zip(children.Skip(1))
            .Where(pair => Math.Abs(pair.Second.Bounds.Left - pair.First.Bounds.Right - 12) < 0.01)
            .Select(pair => pair.Second.GetSemanticNode().Name)];
        Assert.Equal(["Undo", "Zoom out", "Font: Segoe UI", "Align left", "Bullet list", "Indent"], openers);
        Assert.All(children.Zip(children.Skip(1)).Where(pair => !openers.Contains(pair.Second.GetSemanticNode().Name)),
            pair => Assert.Equal(3, pair.Second.Bounds.Left - pair.First.Bounds.Right, 3));
    }

    [Fact]
    public void A_Button_Behind_The_Chevron_Shows_Its_State_There()
    {
        using var session = new WriterSession(651, 511);
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("plain"), Centred]);
        Select(session, 0, 0, 1, 3);
        session.App.RenderFrame();
        StandardToggleButton left = Button(session, "Align left");
        Assert.Contains(left, session.App.Toolbar.OverflowItems);
        BRect chevron = session.App.Toolbar.OverflowButtonBounds;
        session.Click(new BPoint(chevron.Left + 8, chevron.Top + 8));
        Assert.True(Seen(session, left).HasFrame && Seen(session, left).Bar > 0);

        session.Click(left);
        Assert.Equal(TextAlignment.Left, session.App.Document.Paragraphs[1].Style.Alignment);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    // --- Harness -------------------------------------------------------------------------------

    private readonly record struct Look(bool HasFrame, double Bar, bool HasRing, BColor Fill, BColor Ink);

    /// <summary>What the next frame draws of a control: its frame, the bar at its foot, a ring inside, and its colours.</summary>
    private static Look Seen(WriterSession session, UiElement control)
    {
        BRenderCommand[] commands = [.. session.App.RenderFrame().Commands];
        BRect box = control.Bounds;
        bool frame = false;
        bool ring = false;
        double bar = 0;
        BColor fill = default;
        BColor? ink = null;
        foreach (BRenderCommand command in commands)
        {
            switch (command)
            {
                case BRenderCommand.StrokeRoundedRect stroke when stroke.Color.A > 0 && Within(stroke.Rect):
                    frame |= Math.Abs(stroke.Rect.Left - box.Left) < 1.1;
                    ring |= stroke.Rect.Left - box.Left is > 1.1 and < 4;
                    break;
                case BRenderCommand.FillRoundedRect filled when Math.Abs(filled.Rect.Left - box.Left) < 0.1 && Math.Abs(filled.Rect.Width - box.Width) < 0.1 && Within(filled.Rect):
                    fill = filled.Color;
                    break;
                case BRenderCommand.FillRect mark when Within(mark.Rect) && mark.Color == WriterPalette.Accent:
                    bar = Math.Max(bar, mark.Rect.Width);
                    break;
                case BRenderCommand.FillRect drawn when Within(drawn.Rect):
                    ink ??= drawn.Color;
                    break;
                case BRenderCommand.FillTriangle triangle when box.Contains(triangle.A):
                    ink ??= triangle.Color;
                    break;
            }
        }

        return new Look(frame, bar, ring, fill, ink ?? default);

        bool Within(BRect rect) => rect.Left >= box.Left - 0.1 && rect.Right <= box.Right + 0.1 && rect.Top >= box.Top - 0.1 && rect.Bottom <= box.Bottom + 0.1;
    }

    private static WriterSession Open(string formatting)
    {
        var session = new WriterSession();
        InlineStyleDelta delta = formatting switch
        {
            "Bold" => InlineStyleDelta.ToggleBold(true),
            "Italic" => InlineStyleDelta.ToggleItalic(true),
            "Underline" => InlineStyleDelta.ToggleUnderline(true),
            _ => InlineStyleDelta.ToggleStrikethrough(true),
        };
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("one two three").ApplyInlineStyle(4, 3, delta)]);
        session.App.RenderFrame();
        return session;
    }

    private static StandardToggleButton Button(WriterSession session, string name) =>
        Assert.Single(session.App.Toolbar.Children.OfType<StandardToggleButton>(), button => button.AccessibleName == name);

    private static UiElement Named(WriterSession session, string name) =>
        Assert.Single(session.App.Toolbar.Children, child => child.GetSemanticNode().Name == name);

    private static UiMenuItem Item(WriterSession session, string id) =>
        Assert.Single(Items(session.App.Menu.Items), item => item.Id == id);

    private static IEnumerable<UiMenuItem> Items(IEnumerable<UiMenuItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Items(item.Children)));

    private static void Select(WriterSession session, int paragraph, int offset, int toParagraph, int toOffset) =>
        session.App.Editor.Selection = new RichTextRange(
            session.App.Document.PositionAt(paragraph, offset), session.App.Document.PositionAt(toParagraph, toOffset));

    private static double Contrast(BColor one, BColor other)
    {
        (double light, double dark) = (Math.Max(Lightness(one), Lightness(other)), Math.Min(Lightness(one), Lightness(other)));
        return (light + 0.05) / (dark + 0.05);
    }

    private static double Lightness(BColor color)
    {
        return (0.2126 * Linear(color.R)) + (0.7152 * Linear(color.G)) + (0.0722 * Linear(color.B));

        static double Linear(byte channel)
        {
            double value = channel / 255d;
            return value <= 0.03928 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
    }
}
