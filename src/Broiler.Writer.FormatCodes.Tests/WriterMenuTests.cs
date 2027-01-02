using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.Edit;
using Broiler.UI.FileDialog;
using Broiler.UI.FormatCodeView;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>The menus: what stands where in them, and that all of it can be reached in every window.</summary>
public sealed class WriterMenuTests
{
    private static readonly string[] Menus = ["File", "Edit", "Format", "View", "Table", "Graphics", "Help"];

    public static TheoryData<double, double, bool> Windows => new()
    {
        { 1120, 780, false },
        { 651, 511, false },
        { 635, 472, false },
        { 420, 780, true },
        { 360, 640, true },
    };

    // --- What is drawn -------------------------------------------------------------------------

    [Fact]
    public void Words_Keys_And_Arrows_Each_Have_Their_Column()
    {
        using var session = new WriterSession();
        foreach (string menu in Menus)
        {
            session.Click(Title(session, menu));
            BRenderCommand.DrawText[] drawn = Texts(session);
            WriterMenuPopup popup = Assert.Single(session.App.Menu.Popups);
            WriterMenuEntry[] entries = [.. popup.Entries];
            BRenderCommand.DrawText[] labels = [.. entries.Select(entry => Single(drawn, entry, entry.Text))];
            Assert.Single(labels.Select(label => Math.Round(label.Origin.X, 1)).Distinct());

            // No letters that stand for a mark or an arrow.
            Assert.DoesNotContain(drawn, text => popup.Bounds.Contains(text.Origin) && (text.Text.Text.StartsWith("x ", StringComparison.Ordinal) || text.Text.Text.Contains('>')));

            BRenderCommand.DrawText[] keys = [.. entries.Where(entry => entry.Keys.Length > 0).Select(entry => Single(drawn, entry, entry.Keys))];
            if (keys.Length > 0)
            {
                Assert.Single(keys.Select(key => Math.Round(key.Origin.X, 1)).Distinct());
                Assert.True(keys[0].Origin.X >= labels.Max(End) + 20, menu + ": the keys run into the words.");
                Assert.All(keys, key => Assert.True(End(key) <= popup.Bounds.Right - 8));
            }

            session.Press("Escape");
        }

        static double End(BRenderCommand.DrawText text) => text.Origin.X + BTextMeasurer.MeasureAdvance(text.Text.Text, text.Text.Font);

        static BRenderCommand.DrawText Single(BRenderCommand.DrawText[] drawn, WriterMenuEntry entry, string words) =>
            Assert.Single(drawn, text => text.Text.Text == words && entry.Bounds.Contains(text.Origin));
    }

    [Fact]
    public void What_Is_On_Has_A_Check_Mark_And_What_Is_Partly_On_A_Dash()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("one two three")
            .ApplyInlineStyle(4, 9, InlineStyleDelta.ToggleBold(true)).ApplyInlineStyle(8, 5, InlineStyleDelta.ToggleItalic(true))]);
        session.App.Editor.Selection = new RichTextRange(session.App.Document.PositionAt(0, 5), session.App.Document.PositionAt(0, 13));
        session.Click(Title(session, "Format"));

        Assert.Equal((true, false, "Bold, checked, Ctrl+B"), Mark("Bold"));
        Assert.Equal((false, true, "Italic, partly checked, Ctrl+I"), Mark("Italic"));
        Assert.Equal((false, false, "Underline, not checked, Ctrl+U"), Mark("Underline"));
        Assert.Equal((false, false, "Font"), Mark("Font..."));

        (bool HasCheck, bool HasDash, string Name) Mark(string text)
        {
            WriterMenuEntry entry = Entry(session, text);
            BRect column = new(entry.Bounds.Left, entry.Bounds.Top, 28, entry.Bounds.Height);

            // What the menu draws, and not what the toolbar has in the same place under it.
            BRenderCommand[] commands = [.. session.App.RenderFrame().Commands
                .SkipWhile(command => command is not BRenderCommand.FillRoundedRect surface || surface.Rect != session.App.Menu.Popups[0].Bounds)];

            // A check mark is two slanted strokes, which are drawn as triangles, and a dash is a bar.
            return (commands.OfType<BRenderCommand.FillTriangle>().Any(stroke => column.Contains(stroke.A)),
                commands.OfType<BRenderCommand.FillRect>().Any(bar => bar.Rect.Width is > 5 and < 12 && column.Contains(new BPoint(bar.Rect.Left, bar.Rect.Top)) && bar.Color == WriterPalette.Title),
                entry.GetSemanticNode().Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Keys_Are_Shown_Where_There_Is_A_Keyboard(bool compact)
    {
        using var session = new WriterSession(420, 780, compactMode: compact);
        session.Click(Title(session, "Edit"));
        Assert.Equal(!compact, session.DrawnText().Contains("Ctrl+Z"));
        Assert.Equal(!compact, Entry(session, "Undo").GetSemanticNode().Name.Contains("Ctrl", StringComparison.Ordinal));
    }

    /// <summary>The keys of one host, as the menus of a window with a printer show them.</summary>
    public static TheoryData<string, string, string> EntriesWithKeys
    {
        get
        {
            var entries = new TheoryData<string, string, string>();
            using var session = new WriterSession(printHost: new WriterFixtures.IdlePrinter());
            foreach (UiMenuItem menu in session.App.Menu.Items)
            {
                foreach (UiMenuItem entry in menu.Children)
                {
                    foreach (UiMenuItem item in entry.Children.Prepend(entry).Where(item => item.Accelerator is { Length: > 0 }))
                        entries.Add(item == entry ? menu.Text : menu.Text + "/" + entry.Text, item.Text, item.Accelerator!);
                }
            }

            return entries;
        }
    }

    [Theory]
    [MemberData(nameof(EntriesWithKeys))]
    public void The_Keys_Beside_An_Entry_Do_What_The_Entry_Does(string path, string entry, string keys)
    {
        using WriterSession chosen = Prepared();
        using WriterSession pressed = Prepared();
        string before = State(chosen);
        Assert.Equal(before, State(pressed));

        string[] menus = path.Split('/');
        chosen.Choose(menus[0], [.. menus.Skip(1), entry]);
        string[] parts = keys.Split('+');
        KeyboardModifierState modifiers = parts.SkipLast(1).Aggregate(KeyboardModifierState.None, (all, name) =>
            all | (name == "Ctrl" ? KeyboardModifierState.Control : Enum.Parse<KeyboardModifierState>(name)));
        pressed.Press(parts[^1] switch { "plus" => "+", "minus" => "-", string name => name }, modifiers);
        chosen.WaitForPrinters();
        pressed.WaitForPrinters();

        Assert.NotEqual(before, State(chosen));
        Assert.Equal(State(chosen), State(pressed));

        // Something to undo and something to redo, something selected, something copied and something to find again.
        WriterSession Prepared()
        {
            var session = new WriterSession(printHost: new WriterFixtures.IdlePrinter());
            session.App.Editor.Document = RichTextDocument.FromPlainText("one two three two");
            session.App.Editor.ExecuteCommand(entry == "Align left" ? RichEditCommand.AlignRight : RichEditCommand.AlignLeft);
            session.Press("F", KeyboardModifierState.Control);
            session.Type("two");
            session.Press("Escape");
            Select(0, 3);
            session.Command("edit.copy");
            session.App.Editor.ExecuteCommand(RichEditCommand.Strikethrough);
            session.App.Editor.ExecuteCommand(RichEditCommand.AlignCenter);
            session.App.Editor.ExecuteCommand(RichEditCommand.Undo);
            Select(4, 7);
            session.Command("view.zoom.200");
            session.App.RenderFrame();
            return session;

            void Select(int from, int to) => session.App.Editor.Selection =
                new RichTextRange(session.App.Document.PositionAt(0, from), session.App.Document.PositionAt(0, to));
        }

        static string State(WriterSession session)
        {
            WriterApp app = session.App;
            string styles = string.Join("; ", app.Document.Paragraphs.Select(paragraph => paragraph.Style.Alignment + " " +
                paragraph.Text + " " + string.Join(", ", paragraph.Runs.Select(run => $"{run.Length}:{run.Style.Bold}{run.Style.Italic}{run.Style.Underline}{run.Style.Strikethrough}"))));
            string dialog = session.Modal is { } modal ? modal.GetType().Name + " " + modal.GetSemanticNode().Name : "no dialog";
            string panes = string.Join(", ", WriterSession.Visible(app.Session.Roots)
                .Where(element => element is UiEdit or UiFormatCodeView).Select(element => element.GetSemanticNode().Name));
            return string.Join(" | ", styles, app.Editor.Selection, app.Zoom, dialog, panes, session.Clipboard,
                app.Session.FocusedElement?.GetSemanticNode().Name);
        }
    }

    // --- In every window -----------------------------------------------------------------------

    [Theory]
    [MemberData(nameof(Windows))]
    public void Every_Title_Is_In_The_Window_And_Stays_There_When_A_Menu_Opens(double width, double height, bool compact)
    {
        using var session = new WriterSession(width, height, compactMode: compact);
        session.App.RenderFrame();
        foreach (WriterMenuEntry title in session.App.Menu.Titles)
        {
            Assert.True(title.Bounds.Left >= 0 && title.Bounds.Right <= width + 0.01, title.Text + " ends at " + title.Bounds.Right);
            Assert.True(title.Bounds.Width >= title.LabelWidth);
            session.Click(title);
            session.App.RenderFrame();
            BRect popup = Assert.Single(session.App.Menu.Popups).Bounds;
            Assert.True(popup.Top >= session.App.Menu.Bounds.Bottom && popup.Bottom <= height && popup.Left >= 0 && popup.Right <= width, $"{title.Text}: {popup}");
            Assert.All(session.App.Menu.Popups[0].Entries, entry => Assert.True(entry.Bounds.Left >= popup.Left && entry.Bounds.Right <= popup.Right));
        }
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Every_Entry_Can_Be_Scrolled_To_And_Is_Clear_Of_The_Arrows(double width, double height, bool compact)
    {
        foreach (string menu in Menus)
        {
            using var session = new WriterSession(width, height, compactMode: compact);
            session.Click(Title(session, menu));
            WriterMenuPopup popup = Assert.Single(session.App.Menu.Popups);
            string[] all = [.. popup.Entries.Select(entry => entry.Text)];
            Assert.Equal(popup.Wanted.Height > popup.Bounds.Height, popup.IsScrollable);

            var seen = new List<string>();
            for (int turn = 0; turn < 40 && seen.Count < all.Length; turn++)
            {
                session.App.RenderFrame();
                foreach (WriterMenuEntry entry in popup.Entries)
                {
                    var middle = new BPoint(entry.Bounds.Left + 40, entry.Bounds.Top + (entry.Bounds.Height / 2));
                    if (popup.IndexAt(middle) is >= 0 and int index && popup.EntryAt(index) == entry && !seen.Contains(entry.Text))
                        seen.Add(entry.Text);
                }

                session.Wheel(new BPoint(popup.Bounds.Left + 40, popup.Bounds.Top + 60), -1);
            }

            Assert.Equal(all, seen);
        }
    }

    /// <summary>
    /// Windows reports a mouse that lies still, too, whenever something has changed under it. In a menu that opened
    /// there, the arrows got no further than the entry under the mouse.
    /// </summary>
    [Fact]
    public void A_Mouse_That_Lies_Still_Leaves_The_Arrows_Alone()
    {
        using var session = new WriterSession();
        session.Type("words");
        session.Press("F6");
        if (session.App.Session.FocusedElement != session.App.Menu)
            session.Press("F6");
        session.Press("Down");
        session.Press("Right");
        session.Press("Right");
        BPoint mouse = Middle(Entry(session, "Underline"));
        session.PointAt(mouse);
        foreach (string expected in new[] { "Font...", "Bold", "Italic", "Underline", "Strikethrough" })
        {
            session.Press("Down");
            session.PointAt(mouse);
            Assert.Equal(expected, session.App.Menu.Highlighted!.Text);
        }

        // Once it is moved it is meant, and the arrows go on from there.
        session.PointAt(new BPoint(mouse.X + 1, mouse.Y));
        Assert.Equal("Underline", session.App.Menu.Highlighted!.Text);
        session.Press("Down");
        session.PointAt(new BPoint(mouse.X + 1, mouse.Y));
        Assert.Equal("Strikethrough", session.App.Menu.Highlighted!.Text);

        // After a click on a title, the first movement counts.
        session.Press("Escape");
        session.Click(Title(session, "Format"));
        session.PointAt(mouse);
        Assert.Equal("Underline", session.App.Menu.Highlighted!.Text);

        // It has been somewhere else since, and lies there when the keys open the menu over it.
        BPoint elsewhere = Middle(Entry(session, "Strikethrough"));
        session.Press("Escape");
        session.PointAt(elsewhere);
        session.Press("F6");
        if (session.App.Session.FocusedElement != session.App.Menu)
            session.Press("F6");
        session.Press("Down");
        session.Press("Right");
        session.Press("Right");
        session.Press("Down");
        session.PointAt(elsewhere);
        Assert.Equal("Font...", session.App.Menu.Highlighted!.Text);
    }

    [Fact]
    public void The_Last_Entry_Of_A_Long_Menu_Works_In_A_Low_Window()
    {
        using var session = new WriterSession(651, 511);
        session.Type("words");
        session.Click(Title(session, "Format"));
        WriterMenuPopup format = Assert.Single(session.App.Menu.Popups);
        Assert.True(format.IsScrollable);

        // The arrow at the bottom goes on, and is not taken for what lies under it.
        session.PointAt(Middle(Entry(session, "Bold")));
        session.PointAt(Foot(format));
        Assert.Equal("Bold", session.App.Menu.Highlighted!.Text);
        for (int press = 0; press < 3 && format.ArrowAt(Foot(format)) == 1; press++)
            session.Click(Foot(format));
        Assert.True(session.App.Menu.IsOpen);
        Assert.Equal(0, format.ArrowAt(Foot(format)));
        session.Click(Entry(session, "Paragraph"));
        session.Click(Entry(session, "Align center"));
        Assert.Equal(TextAlignment.Center, session.App.Document.Paragraphs[0].Style.Alignment);

        // And with the keyboard, which scrolls along.
        session.Click(Title(session, "Format"));
        session.Press("End");
        Assert.Equal("Paragraph", session.App.Menu.Highlighted!.Text);
        session.App.RenderFrame();
        Assert.True(session.App.Menu.Highlighted!.Bounds.Bottom <= session.App.Menu.Popups[0].Bounds.Bottom);
        session.Press("Home");
        Assert.Equal("Font...", session.App.Menu.Highlighted!.Text);
        Assert.True(session.App.Menu.Highlighted!.Bounds.Top >= session.App.Menu.Popups[0].Bounds.Top);

        static BPoint Foot(WriterMenuPopup popup) => new(popup.Bounds.Left + 60, popup.Bounds.Bottom - 8);
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Every_Submenu_Is_In_The_Window_And_Leaves_Its_Own_Entry_In_Sight(double width, double height, bool compact)
    {
        foreach (string menu in Menus)
        {
            using var session = new WriterSession(width, height, compactMode: compact);
            session.Click(Title(session, menu));
            foreach (string parent in session.App.Menu.Popups[0].Entries.Where(entry => entry.HasMore).Select(entry => entry.Text).ToArray())
            {
                while (session.App.Menu.Highlighted?.Text != parent)
                    session.Press("Down");
                session.Press("Right");
                session.App.RenderFrame();
                Assert.Equal(2, session.App.Menu.Popups.Count);
                BRect bounds = session.App.Menu.Popups[1].Bounds;
                Assert.True(bounds.Left >= 0 && bounds.Right <= width && bounds.Top >= session.App.Menu.Bounds.Bottom && bounds.Bottom <= height, $"{parent}: {bounds}");
                BRect row = Entry(session, parent).Bounds;
                Assert.True(bounds.Intersect(row).Width < row.Width * 0.9 || bounds.Intersect(row).Height < 1, parent + " is covered by its own entries.");
                session.Press("Left");
                Assert.Equal(parent, session.App.Menu.Highlighted!.Text);
                Assert.Single(session.App.Menu.Popups);
            }
        }
    }

    // --- With the keyboard ---------------------------------------------------------------------

    [Fact]
    public void The_Keys_Go_In_And_Out_Of_A_Submenu_And_Give_The_Keyboard_Back()
    {
        using var session = new WriterSession();
        session.Press("F6");
        session.Press("F6");
        session.Press("Down");
        foreach (string key in new[] { "Right", "Right", "Right" })
            session.Press(key);
        Assert.Equal("View", session.App.Menu.Popups[0].Item.Text);

        // The letter of the entry, the arrow into it, and back out with Escape, one step at a time.
        session.Type("z");
        session.Type("z");
        session.Type("z");
        Assert.Equal("Zoom: 100%", session.App.Menu.Highlighted!.Text);
        Assert.Single(session.App.Menu.Popups);
        session.Press("Right");
        Assert.Equal("25%", session.App.Menu.Highlighted!.Text);
        session.Press("Escape");
        Assert.Equal("Zoom: 100%", session.App.Menu.Highlighted!.Text);
        session.Press("Enter");
        session.Press("End");
        Assert.Equal("400%", session.App.Menu.Highlighted!.Text);
        session.Press("Enter");
        Assert.Equal(4, session.App.Zoom);
        Assert.False(session.App.Menu.IsOpen);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        // From the last title round to the first and back.
        session.Click(Title(session, "Help"));
        session.Press("Right");
        Assert.Equal("File", session.App.Menu.Popups[0].Item.Text);
        session.Press("Left");
        Assert.Equal("Help", session.App.Menu.Popups[0].Item.Text);
        session.Press("Escape");
        Assert.False(session.App.Menu.IsOpen);
        session.Type("typed");
        Assert.Equal("typed", session.App.Document.PlainText);
    }

    // --- With the mouse ------------------------------------------------------------------------

    [Fact]
    public void A_Press_Can_Be_Held_From_The_Title_Down_To_The_Entry()
    {
        using var session = new WriterSession();
        session.App.RenderFrame();
        WriterMenuEntry view = Title(session, "View");
        session.Hold(view);
        Assert.True(session.App.Menu.IsOpen);
        WriterMenuEntry entry = Entry(session, "Zoom in");
        session.PointAt(Middle(entry));
        Assert.Same(entry, session.App.Menu.Highlighted);
        Assert.Equal(1, session.App.Zoom);
        session.Release(entry);
        Assert.Equal(WriterZoom.In(1), session.App.Zoom);
        Assert.False(session.App.Menu.IsOpen);

        // Let go on the title, it stays open. Pressed again there, it closes.
        session.Click(Title(session, "View"));
        Assert.True(session.App.Menu.IsOpen);
        session.Click(Title(session, "View"));
        Assert.False(session.App.Menu.IsOpen);
    }

    [Fact]
    public void Pointing_Opens_A_Submenu_And_The_Way_Into_It_Keeps_It_Open()
    {
        using var session = new WriterSession();
        session.Click(Title(session, "Format"));
        WriterMenuEntry parent = Entry(session, "Paragraph");
        session.PointAt(Middle(parent));
        Assert.Equal(2, session.App.Menu.Popups.Count);
        WriterMenuEntry first = session.App.Menu.Popups[1].Entries.First();
        session.PointAt(Middle(first));
        Assert.Same(first, session.App.Menu.Highlighted);
        Assert.True(parent.IsHighlighted && parent.IsExpanded);
        session.PointAt(Middle(parent));
        Assert.Equal(2, session.App.Menu.Popups.Count);

        // Another entry has no use for it, and another title none for the menu.
        session.PointAt(Middle(Entry(session, "Clear formatting")));
        Assert.Single(session.App.Menu.Popups);
        session.PointAt(Middle(Title(session, "Edit")));
        Assert.Equal("Edit", Assert.Single(session.App.Menu.Popups).Item.Text);

        // A press beside all of it closes it, and does nothing else.
        session.App.Editor.Document = RichTextDocument.FromPlainText("some text");
        RichTextRange before = session.App.Editor.Selection;
        session.Click(new BPoint(800, 400));
        Assert.False(session.App.Menu.IsOpen);
        Assert.Equal(before, session.App.Editor.Selection);
    }

    [Fact]
    public void A_Finger_Drags_A_Long_Menu_And_Taps_An_Entry()
    {
        using var session = new WriterSession(360, 640, compactMode: true);
        session.Type("words");
        session.Click(Title(session, "Format"));
        WriterMenuPopup popup = Assert.Single(session.App.Menu.Popups);
        Assert.True(popup.IsScrollable);
        WriterMenuEntry bold = Entry(session, "Bold");
        double top = bold.Bounds.Top;

        // Dragged, it moves along and nothing is chosen.
        session.Touch(Middle(bold), TouchContactState.Pressed);
        session.Touch(new BPoint(Middle(bold).X, Middle(bold).Y - 60), TouchContactState.Moved);
        session.Touch(new BPoint(Middle(bold).X, top - 40), TouchContactState.Moved);
        session.Touch(new BPoint(Middle(bold).X, top - 40), TouchContactState.Released);
        Assert.True(bold.Bounds.Top < top - 20);
        Assert.True(session.App.Menu.IsOpen);

        // Tapped, an entry is.
        session.App.Editor.Selection = new RichTextRange(RichTextDocument.Start, session.App.Document.End);
        session.Wheel(Middle(popup), 9);
        session.Touch(Middle(Entry(session, "Italic")), TouchContactState.Pressed);
        session.Touch(Middle(Entry(session, "Italic")), TouchContactState.Released);
        Assert.False(session.App.Menu.IsOpen);
        Assert.True(session.App.Document.Paragraphs[0].StyleAt(0).Italic);
    }

    [Fact]
    public void Pointing_At_What_Is_Unavailable_Keeps_The_Menu_It_Is_In()
    {
        using var session = new WriterSession();
        session.Click(Title(session, "Table"));
        WriterMenu menu = session.App.Menu;
        UiMenuItem more = menu.Items[4].Children[0];
        more.Children.Add(new UiMenuItem("no", "Not now") { IsEnabled = false });
        more.Children.Add(new UiMenuItem("yes", "By all means"));
        session.PointAt(new BPoint(800, 400));
        session.PointAt(Middle(Entry(session, more.Text)));
        Assert.Equal(2, menu.Popups.Count);
        session.PointAt(Middle(Entry(session, "Not now")));
        Assert.Equal(2, menu.Popups.Count);
        Assert.Equal(more.Text, menu.Highlighted!.Text);
        session.PointAt(Middle(Entry(session, "By all means")));
        Assert.Equal("By all means", menu.Highlighted!.Text);
        session.PointAt(Middle(Entry(session, "Not now")));
        Assert.Equal(2, menu.Popups.Count);
        Assert.Equal(more.Text, menu.Highlighted!.Text);

        // In the menu itself too, where it takes the mark from the entry before.
        session.PointAt(Middle(Entry(session, "Delete row")));
        Assert.Null(menu.Highlighted);
        Assert.Single(menu.Popups);
    }

    // --- While it is open ----------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Nothing_That_Is_Typed_Or_Turned_Reaches_The_Page_Behind_A_Menu(bool onThePage)
    {
        using var session = new WriterSession();
        session.Type("some words");
        session.App.Editor.Selection = new RichTextRange(RichTextDocument.Start, session.App.Document.End);
        RichTextDocument before = session.App.Document;
        session.App.RenderFrame();
        if (onThePage)
            session.Press("F10", KeyboardModifierState.Shift);
        else
            session.Click(Title(session, "Edit"));

        session.Press("Delete");
        session.Type("q");
        session.Press("B", KeyboardModifierState.Control);
        session.Press("N", KeyboardModifierState.Control);
        session.Press("+", KeyboardModifierState.Control);
        session.Press("F3");
        session.Press("F6");
        Assert.Same(before, session.App.Document);
        Assert.Equal(1, session.App.Zoom);
        Assert.Null(session.Modal);
        Assert.True(onThePage ? session.App.PageEditor.IsContextMenuOpen : session.App.Menu.IsOpen);

        // And once it is closed they do what they always do.
        session.Press("Escape");
        session.Press("Delete");
        Assert.Equal("", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Selected_Object_Stays_Selected_While_A_Menu_Is_Used()
    {
        using var session = new WriterSession();
        session.Type("words");
        session.Command("graphics.insert-shape");
        session.Click(Assert.Single(WriterSession.Visible([session.Modal!]).OfType<UiButton>(), button => button.Text == "Apply"));
        DocumentShape shape = Assert.Single(session.App.Document.Shapes);
        WriterGraphics.Select(session.App.Editor, shape);
        session.App.Session.SetFocus(session.App.EditorSurface);
        session.Press("F10", KeyboardModifierState.Shift);
        Assert.True(session.App.PageEditor.IsContextMenuOpen);
        session.Press("F2");
        session.Type("z");
        Assert.NotNull(WriterGraphics.Selected(session.App.Editor));
        session.Press("Escape");
        Assert.NotNull(WriterGraphics.Selected(session.App.Editor));
    }

    [Fact]
    public void A_Menu_Closes_When_Something_Else_Takes_The_Keyboard()
    {
        using var session = new WriterSession();
        session.Type("not saved");
        session.Click(Title(session, "Format"));
        session.App.Session.SetFocus(session.App.Toolbar.Children[0]);
        Assert.False(session.App.Menu.IsOpen);
        Assert.Same(session.App.Toolbar.Children[0], session.App.Session.FocusedElement);
        Assert.Null(session.App.Session.CapturedElement);

        // The close button of the window is pressed beside the menu too, and asks with the menu out of the way.
        session.App.Session.SetFocus(session.App.EditorSurface);
        session.Click(Title(session, "Format"));
        session.App.RequestClose();
        Assert.False(session.App.Menu.IsOpen);
        Assert.NotNull(session.Modal);
        session.Press("Escape");
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

#if !BROILER_UI_HOSTED_RICH_EDIT_MENU
    [Fact]
    public void A_Right_Click_Elsewhere_Opens_The_Menu_There()
    {
        using var session = new WriterSession(codes: false);
        session.Type("some words on the page");
        session.App.RenderFrame();
        BRect page = session.App.PageEditor.Bounds;
        var first = new BPoint(page.Left + 300, page.Top + 200);
        session.RightClick(first);
        Assert.Equal(first, Corner());
        session.RightClick(new BPoint(first.X + 20, page.Bottom - 10));
        BRect second = session.App.PageEditor.ContextMenu!.Popups[0].Bounds;
        Assert.Equal(first.X + 20, second.Left);

        // There is no room under this one, so it goes up from the mouse.
        Assert.Equal(page.Bottom - 10, second.Bottom);

        // Beside the page there is no such menu, and the one that is open closes.
        session.RightClick(new BPoint(5, page.Bottom + 20));
        Assert.False(session.App.PageEditor.IsContextMenuOpen);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        BPoint Corner() => session.App.PageEditor.ContextMenu!.Popups[0].Bounds.Location;
    }
#endif

    // --- What can be done ----------------------------------------------------------------------

    [Fact]
    public void Paste_Is_There_For_When_Something_Was_Copied()
    {
        using var session = new WriterSession();
        session.Click(Title(session, "Edit"));
        Assert.DoesNotContain("Paste", Available(session));
        session.Press("Escape");
        session.Type("words");
        session.App.Editor.Selection = new RichTextRange(RichTextDocument.Start, session.App.Document.End);
        session.Choose("Edit", "Copy");
        session.Click(Title(session, "Edit"));
        Assert.Contains("Paste", Available(session));
        session.Click(Entry(session, "Paste"));
        Assert.Equal("words", session.App.Document.PlainText);
    }

    [Fact]
    public void An_Entry_That_Would_Do_Nothing_Says_So()
    {
        using var session = new WriterSession();
        session.Click(Title(session, "Table"));
        Assert.Equal(["Insert table..."], Available(session));
        session.Click(Entry(session, "Delete table"));
        Assert.True(session.App.Menu.IsOpen);
        session.Press("Down");
        session.Press("Down");
        Assert.Equal("Insert table...", session.App.Menu.Highlighted!.Text);
        Assert.Equal(WriterPalette.Disabled, Assert.Single(Texts(session), text => text.Text.Text == "Delete table").Text.Color);
        session.Press("Escape");

        // In a table it is the other way round.
        session.App.Editor.Document = RichTextDocument.FromPlainText("cell\nbeside").WithTables([new DocumentTable(0, 2,
            [new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)])], [90, 90])]);
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, 1));
        session.Click(Title(session, "Table"));
        Assert.DoesNotContain("Insert table...", Available(session));
        Assert.Contains("Delete table", Available(session));
        session.Press("Escape");

        session.Click(Title(session, "Help"));
        Assert.Equal(["Open sample document", "About Broiler Writer"], Available(session));
    }

    [Fact]
    public void An_Entry_Without_A_Command_Is_Found_Out_At_Once()
    {
        var commands = new WriterCommands();
        commands.Add(new StandardCommand("there.is", () => { }));
        var menu = new UiMenuItem("menu", "Menu") { Children = { new UiMenuItem("one", "One") { CommandName = "there.is" } } };
        Assert.Single(new WriterMenu(commands, [menu], compactMode: false).Titles);

        menu.Children[0].Children.Add(new UiMenuItem("two", "Two") { CommandName = "there.is.not" });
        Assert.Contains("'Two'", Assert.Throws<InvalidOperationException>(() => new WriterMenu(commands, [menu], compactMode: false)).Message);
        Assert.Throws<InvalidOperationException>(() => commands.Add(new StandardCommand("there.is", () => { })));
    }

    [Fact]
    public void A_Command_Runs_Once_The_Menu_Is_Gone_And_The_Keyboard_Is_Back()
    {
        using var session = new WriterSession();
        session.Type("words");
        session.Click(Title(session, "File"));
        session.Click(Entry(session, "Save as..."));
        Assert.False(session.App.Menu.IsOpen);
        Assert.IsAssignableFrom<UiFileDialog>(session.Modal);
        session.Press("Escape");
        Assert.Null(session.Modal);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        Assert.Null(session.App.Session.CapturedElement);
    }

    [Fact]
    public void Exit_May_Take_The_Window_Away_At_Once()
    {
        WriterSession? session = null;
        bool isClosed = false;
        session = new WriterSession(requestClose: () =>
        {
            isClosed = true;
            session!.App.Dispose();
        });
        session.Choose("File", "Exit");
        Assert.True(isClosed);
    }

    // --- Harness -------------------------------------------------------------------------------

    private static WriterMenuEntry Title(WriterSession session, string text) =>
        Assert.Single(session.App.Menu.Titles, title => title.Text == text);

    private static WriterMenuEntry Entry(WriterSession session, string text) =>
        Assert.Single(session.App.Menu.Popups.SelectMany(popup => popup.Entries), entry => entry.Text == text);

    private static string[] Available(WriterSession session) =>
        [.. session.App.Menu.Popups[^1].Entries.Where(entry => entry.IsEnabled).Select(entry => entry.Text)];

    private static BRenderCommand.DrawText[] Texts(WriterSession session) =>
        [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.DrawText>()];

    private static BPoint Middle(UiElement element) =>
        new(element.Bounds.Left + (element.Bounds.Width / 2), element.Bounds.Top + (element.Bounds.Height / 2));
}
