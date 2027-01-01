using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.ComboBox;
using Broiler.UI.FormatCodeView;
using Broiler.UI.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>When a tooltip comes, where it goes, what it says, and what sends it away.</summary>
public sealed class WriterTooltipTests
{
    private static readonly BPoint Nowhere = new(-1, -1);

    // --- When ----------------------------------------------------------------------------------

    [Fact]
    public void A_Tooltip_Comes_Once_The_Mouse_Has_Stayed_And_Nothing_Ticks_After_That()
    {
        var ticking = new List<bool>();
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock, setTicking: ticking.Add);
        session.PointAt(Middle(Button(session, "Save")));
        Assert.Null(After(499));
        Assert.True(session.App.WantsTick);
        Assert.Equal("Save (Ctrl+S)", After(1));
        Assert.False(session.App.WantsTick);
        Assert.Equal([true, false], ticking);

        // It stays for as long as the mouse does, and asks for nothing while it does.
        Assert.Equal("Save (Ctrl+S)", After(60_000));
        Assert.Equal([true, false], ticking);

        session.PointAt(Nowhere);
        Assert.Null(After(0));
        Assert.False(session.App.WantsTick);
        Assert.Equal([true, false], ticking);

        string? After(double milliseconds) => Shown(session, clock, milliseconds);
    }

    [Fact]
    public void On_The_Way_Along_The_Toolbar_The_Next_One_Comes_Sooner()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.PointAt(Middle(Button(session, "Undo")));
        Assert.NotNull(Shown(session, clock, 500));

        // Over the space between the two, which has nothing to say.
        session.PointAt(Nowhere);
        clock.Advance(150);
        session.PointAt(Middle(Button(session, "Redo")));
        Assert.Null(Shown(session, clock, 99));
        Assert.Equal("Redo (Ctrl+Y)", Shown(session, clock, 1));

        // After a press one is working, and not reading along the bar.
        session.Click(Middle(Button(session, "Redo")));
        session.PointAt(Middle(Button(session, "Undo")));
        Assert.Null(Shown(session, clock, 499));
        Assert.NotNull(Shown(session, clock, 1));

        // Who comes back later starts from the beginning.
        session.PointAt(Nowhere);
        clock.Advance(1000);
        session.PointAt(Middle(Button(session, "Undo")));
        Assert.Null(Shown(session, clock, 499));
        Assert.NotNull(Shown(session, clock, 1));
    }

    public static TheoryData<string> Actions => ["letter", "zoom key", "codes key", "search key", "click", "wheel", "zoom wheel", "focus", "menu", "dialog", "close"];

    [Theory]
    [MemberData(nameof(Actions))]
    public void Whatever_Is_Done_Ends_It_Until_The_Mouse_Has_Been_Elsewhere(string action)
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.Type("words");
        UiElement bold = Button(session, "Bold");
        foreach (bool isWaiting in new[] { false, true })
        {
            session.PointAt(Nowhere);
            clock.Advance(5000);
            session.PointAt(Middle(bold));
            Assert.Equal(isWaiting ? null : "Bold (Ctrl+B)", Shown(session, clock, isWaiting ? 400 : 500));
            Act();
            Assert.Null(Shown(session, clock, 0));

            // A hand that only shakes a little does not ask for it again.
            session.PointAt(new BPoint(Middle(bold).X + 2, Middle(bold).Y + 1));
            Assert.Null(Shown(session, clock, 5000));
            while (session.Modal is not null)
                session.Press("Escape");
            if (session.App.Menu.IsOpen)
                session.Press("Escape");
            session.PointAt(new BPoint(Middle(bold).X + 1, Middle(bold).Y));
            Assert.Null(Shown(session, clock, 5000));
        }

        session.PointAt(Nowhere);
        session.PointAt(Middle(bold));
        Assert.Equal("Bold (Ctrl+B)", Shown(session, clock, 500));

        void Act()
        {
            switch (action)
            {
                case "letter": session.Type("x"); break;
                case "zoom key": session.Press("+", KeyboardModifierState.Control); break;
                case "codes key": session.Press("F3", KeyboardModifierState.Control | KeyboardModifierState.Shift); break;
                case "search key": session.Press("F", KeyboardModifierState.Control); break;
                case "click": session.Click(Middle(bold)); break;
                case "wheel": session.Wheel(Middle(bold), 1); break;
                case "zoom wheel": session.Wheel(Middle(bold), 1, withControl: true); break;
                case "focus": session.App.Session.SetFocus(session.App.Session.FocusedElement == session.App.EditorSurface ? session.App.Menu : session.App.EditorSurface); break;
                case "menu": Assert.Single(session.App.Menu.Titles, title => title.Text == "Edit").Click(); break;
                case "dialog": session.Command("format.font"); break;
                case "close": session.App.RequestClose(); break;
            }
        }
    }

    [Fact]
    public void Nothing_Is_Said_About_What_Is_Held_Or_Dragged()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        UiElement bold = Button(session, "Bold");
        session.Hold(bold);
        session.PointAt(new BPoint(Middle(bold).X + 1, Middle(bold).Y));
        Assert.Null(Shown(session, clock, 5000));
        session.Release(bold);

        UiElement splitter = Assert.Single(WriterSession.Visible(session.App.Session.Roots), element => element.ToolTipText == "Drag to resize the Formatting Codes");
        session.Hold(splitter);
        for (int move = 1; move <= 3; move++)
        {
            session.PointAt(new BPoint(300, Middle(splitter).Y - 10));
            session.App.RenderFrame();
        }

        // It is under the mouse now, and still held.
        session.PointAt(new BPoint(300, Middle(splitter).Y));
        Assert.Null(Shown(session, clock, 5000));
        session.Release(splitter);
        session.App.RenderFrame();
        session.PointAt(Nowhere);
        session.PointAt(new BPoint(300, Middle(splitter).Y));
        Assert.Equal("Drag to resize the Formatting Codes", Shown(session, clock, 500));

        // As wide as the window, it has its tooltip where the mouse is.
        Assert.Equal(300, session.App.Tooltip.Bounds.Left);
    }

    [Fact]
    public void It_Goes_When_Its_Control_Is_No_Longer_There()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(codes: false, clock: clock);
        session.App.RenderFrame();
        UiElement codes = Assert.Single(session.App.StatusBar.Children.OfType<UiButton>());
        session.PointAt(Middle(codes));
        Assert.Equal("Show the Formatting Codes (Ctrl+Shift+F3)", Shown(session, clock, 500));
        session.Resize(900, 700);
        session.App.RenderFrame();
        Assert.Null(session.App.Tooltip.Text);

        // And does not come at all when that happens while it is still awaited.
        session.PointAt(Middle(codes));
        Assert.Null(Shown(session, clock, 400));
        session.Resize(1120, 780);
        session.App.RenderFrame();
        Assert.Null(Shown(session, clock, 400));
        Assert.False(session.App.WantsTick);
    }

    [Fact]
    public void Nothing_Looks_Pointed_At_Once_The_Mouse_Has_Left_The_Window()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        string[] before = Drawn();
        UiElement save = Button(session, "Save");
        session.PointAt(Middle(save));
        Assert.NotEqual(before, Drawn());
        session.App.PointerLeft();
        Assert.Equal(before, Drawn());
        Assert.Null(Shown(session, clock, 5000));
        session.PointAt(Middle(save));
        Assert.NotNull(Shown(session, clock, 500));
        session.App.PointerLeft();
        Assert.Null(Shown(session, clock, 0));

        // A selection that is being dragged goes on, and is not sent to the corner of the window.
        session.Type("some words");
        session.App.RenderFrame();
        BRect caret = session.Host.LastCaret!.Bounds;
        session.PointAt(new BPoint(caret.Left - 1, caret.Top + 5));
        session.Hold(new BPoint(caret.Left - 1, caret.Top + 5));
        session.PointAt(new BPoint(caret.Left - 30, caret.Top + 5));
        RichTextRange dragged = session.App.Editor.Selection;
        Assert.False(dragged.IsEmpty);
        session.App.PointerLeft();
        Assert.Equal(dragged, session.App.Editor.Selection);

        string[] Drawn() => [.. session.App.RenderFrame().Commands.Select(command => command.ToString() ?? "")];
    }

    // --- Where ---------------------------------------------------------------------------------

    public static TheoryData<double, double, bool, bool> Windows => new()
    {
        { 1120, 780, true, true },
        { 1120, 780, false, false },
        { 651, 511, true, false },
        { 651, 511, false, true },
        { 360, 640, true, true },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void It_Is_Clear_Of_The_Control_The_Line_Being_Written_And_The_Footer(double width, double height, bool paginated, bool codes)
    {
        var clock = new ManualClock();
        using var session = new WriterSession(width, height, compactMode: width < 400, codes: codes, clock: clock);
        if (session.App.IsPaginationEnabled != paginated)
            session.Command("view.pagination");
        session.Press("F", KeyboardModifierState.Control);
        session.Press("Escape");
        session.Type("The first line");
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        BRect footer = session.App.StatusBar.Bounds;
        int seen = 0;
        foreach (UiElement control in WriterSession.Visible(session.App.Session.Roots).Where(element => element.ToolTipText.Length > 0 && !element.Bounds.IsEmpty).ToArray())
        {
            session.PointAt(Nowhere);
            clock.Advance(5000);
            BPoint middle = Middle(control);
            session.PointAt(middle);
            if (Shown(session, clock, 500) is not { } said || said != control.ToolTipText)
                continue;

            seen++;
            BRect tip = session.App.Tooltip.Bounds;
            Assert.True(tip.Left >= 0 && tip.Top >= 0 && tip.Right <= width && tip.Bottom <= height, said + ": " + tip);
            Assert.False(tip.Contains(middle), said + " lies under the mouse.");
            if (control.Bounds.Height <= 100)
                Assert.True(tip.Intersect(control.Bounds).IsEmpty, said + " covers its control.");
            BRect caret = session.Host.LastCaret!.Bounds;
            Assert.True(tip.Intersect(new BRect(caret.Left, caret.Top, 60, caret.Height)).IsEmpty, said + " covers the line that is being written.");
            if (control.Bounds.Intersect(footer).IsEmpty)
                Assert.True(tip.Intersect(footer).IsEmpty, said + " covers the footer.");
        }

        Assert.True(seen >= (width < 400 ? 6 : width < 700 ? 14 : 20), "Only " + seen + " were seen.");
    }

    [Fact]
    public void It_Goes_Over_The_Control_Where_The_Line_Is_Under_It()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(codes: false, clock: clock);
        session.Command("view.pagination");
        session.Type("The first line");
        session.Press("F", KeyboardModifierState.Control);
        session.App.Session.SetFocus(session.App.EditorSurface);
        session.App.RenderFrame();

        // The two lines of this one reach down to the first of the text.
        UiElement scope = Assert.Single(session.App.SearchBar.Children.OfType<UiComboBox>());
        session.PointAt(Middle(scope));
        Assert.NotNull(Shown(session, clock, 500));
        Assert.True(session.App.Tooltip.Bounds.Bottom <= scope.Bounds.Top);

        // With the caret further down it goes under its control, where one looks for it.
        session.App.Editor.Document = RichTextDocument.FromParagraphs([.. Enumerable.Range(1, 9).Select(line => RichTextParagraph.Plain("Line " + line))]);
        session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.End);
        session.App.RenderFrame();
        session.PointAt(Nowhere);
        session.PointAt(Middle(scope));
        Assert.NotNull(Shown(session, clock, 500));
        Assert.True(session.App.Tooltip.Bounds.Top >= scope.Bounds.Bottom);
    }

    [Fact]
    public void In_A_Tall_Area_It_Goes_Next_To_The_Mouse_And_Not_Onto_The_Footer()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.App.RenderFrame();
        UiElement area = Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<UiFormatCodeView>());
        area.ToolTipText = "Something about a code";
        session.PointAt(new BPoint(500, area.Bounds.Top + 20));
        Assert.NotNull(Shown(session, clock, 500));
        Assert.Equal((500, area.Bounds.Top + 20 + 18 + 6), (session.App.Tooltip.Bounds.Left, session.App.Tooltip.Bounds.Top));

        session.PointAt(Nowhere);
        session.PointAt(new BPoint(500, area.Bounds.Bottom - 10));
        Assert.NotNull(Shown(session, clock, 500));
        Assert.True(session.App.Tooltip.Bounds.Intersect(session.App.StatusBar.Bounds).IsEmpty);
        Assert.True(session.App.Tooltip.Bounds.Bottom <= area.Bounds.Bottom - 10);
    }

    [Fact]
    public void A_Long_One_Has_Several_Lines_And_All_Of_Them_In_The_Window()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(360, 640, compactMode: true, codes: false, clock: clock);
        session.Type("Words enough to have something to count here");
        session.App.RenderFrame();
        session.PointAt(new BPoint(session.App.StatusBar.Bounds.Left + 20, session.App.StatusBar.Bounds.Top + 15));
        Assert.Equal("8 words · 44 characters · 1 paragraph · plain · 100%", Shown(session, clock, 500));
        BRect box = session.App.Tooltip.Bounds;
        Assert.True(box.Left >= 0 && box.Right <= 360, box.ToString());

        // A path has no spaces to break it at.
        string path = "C:/" + string.Concat(Enumerable.Repeat("a-folder-with-a-name/", 9)) + "report.rtf";
        session.App.StatusBar.Children[0].ToolTipText = "Cannot open " + path;
        session.PointAt(Nowhere);
        session.PointAt(Middle(session.App.StatusBar.Children[0]));
        Assert.NotNull(Shown(session, clock, 500));
        box = session.App.Tooltip.Bounds;
        BRenderCommand.DrawText[] lines = [.. session.App.RenderFrame().Commands.OfType<BRenderCommand.DrawText>().Where(text => text.Text.Font.Size == 12 && box.Contains(text.Origin))];
        Assert.True(lines.Length > 2);
        Assert.Equal("Cannotopen" + path, string.Concat(lines.Select(line => line.Text.Text)).Replace(" ", ""));
        Assert.All(lines, line => Assert.True(line.Origin.X + BTextMeasurer.MeasureAdvance(line.Text.Text, line.Text.Font) <= box.Right - 7));
        Assert.True(box.Right <= 360 && box.Top >= 0);
    }

    // --- What ----------------------------------------------------------------------------------

    [Fact]
    public void A_Large_Area_Says_Nothing_And_The_Arrow_To_More_Tools_Does()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(651, 511, clock: clock);
        session.Command("view.pagination");
        session.App.RenderFrame();
        BRect bar = session.App.Toolbar.Bounds;
        foreach (BPoint point in new[]
        {
            Middle(session.App.Editor),
            Middle(Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<UiFormatCodeView>())),
            new BPoint(bar.Left + 2, bar.Top + 2),
            new BPoint(300, 15),
        })
        {
            session.PointAt(point);
            Assert.Null(Shown(session, clock, 2000));
        }

        BRect arrow = session.App.Toolbar.OverflowButtonBounds;
        session.PointAt(new BPoint(arrow.Left + (arrow.Width / 2), arrow.Top + (arrow.Height / 2)));
        Assert.Equal("More tools", Shown(session, clock, 500));
        Assert.True(session.App.Tooltip.Bounds.Top >= arrow.Bottom && session.App.Tooltip.Bounds.Right > arrow.Left);

        // What comes down from there says what it does as it does on the bar.
        session.Click(new BPoint(arrow.Left + (arrow.Width / 2), arrow.Top + (arrow.Height / 2)));
        session.App.RenderFrame();
        session.PointAt(Middle(Button(session, "Align right")));
        Assert.Equal("Align right (Ctrl+R)", Shown(session, clock, 500));
    }

    [Fact]
    public void What_Can_Be_Read_Is_Not_Said_Again()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.App.RenderFrame();
        UiElement heading = Assert.Single(WriterSession.Visible(session.App.Session.Roots), element => element.ToolTipText == "Formatting Codes");
        session.PointAt(new BPoint(heading.Bounds.Left + 10, heading.Bounds.Top + 5));
        Assert.Null(Shown(session, clock, 2000));
        session.PointAt(new BPoint(session.App.StatusBar.Bounds.Left + 20, session.App.StatusBar.Bounds.Top + 15));
        Assert.Null(Shown(session, clock, 2000));
    }

    // --- In front of a dialog ------------------------------------------------------------------

    [Fact]
    public void A_Dialog_Has_Its_Own_And_What_Is_Behind_It_None()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.Type("words");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiButton type = Assert.Single(WriterSession.Visible([session.Modal!]).OfType<UiButton>(), button => button.Text == "Type on page");
        session.PointAt(Middle(type));
        Assert.Equal("Edit the text where it is printed. Ctrl+Tab moves from the page to the buttons.", Shown(session, clock, 500));

        // Over the dialog, which is the last thing the window itself draws.
        BRect box = session.App.Tooltip.Bounds;
        BRenderCommand[] frame = [.. session.App.RenderFrame().Commands];
        int drawn = Array.FindIndex(frame, command => command is BRenderCommand.FillRoundedRect fill && fill.Rect == box);
        Assert.True(drawn > Array.FindLastIndex(frame, command => command is BRenderCommand.DrawText { Text.Text: "Type on page" }));

        // This one leaves the toolbar in sight, where nothing can be pressed for now.
        session.Press("Escape");
        session.Command("format.link");
        session.App.RenderFrame();
        session.PointAt(Nowhere);
        session.PointAt(Middle(Button(session, "Save")));
        Assert.Same(Button(session, "Save"), session.App.Session.HitTest(Middle(Button(session, "Save"))));
        Assert.Null(Shown(session, clock, 2000));
        session.Press("Escape");
        session.PointAt(Nowhere);
        session.PointAt(Middle(Button(session, "Save")));
        Assert.NotNull(Shown(session, clock, 500));
    }

    [Fact]
    public void The_Colours_To_Choose_From_Are_Told_By_Name()
    {
        var clock = new ManualClock();
        using var session = new WriterSession(clock: clock);
        session.Type("words");
        session.Command("format.text-color");
        session.App.RenderFrame();
        session.PointAt(Middle(Assert.Single(WriterSession.Visible([session.Modal!]), element => element.ToolTipText.StartsWith("Teal", StringComparison.Ordinal))));
        Assert.StartsWith("Teal", Shown(session, clock, 500));
    }

    [Fact]
    public void A_Window_Behind_A_Dialog_In_A_Window_Of_Its_Own_Is_Silent()
    {
        // As on Windows, where the mouse can still rest on the window the dialog blocks.
        var clock = new ManualClock();
        using var session = new WriterSession(dialogWindows: true, clock: clock);
        UiElement save = Button(session, "Save");
        session.PointAt(Middle(save));
        Assert.NotNull(Shown(session, clock, 500));
        session.Command("format.font");
        Assert.True(session.App.Session.IsBlockedByExternalModal);
        Assert.DoesNotContain("Save (Ctrl+S)", session.DrawnText());
        session.App.Dispatch(UiInputEvent.FromMouseMove(new MouseMoveEvent(new InputEventHeader(InputDeviceId.FromOpaqueValue("mouse"), new InputTimestamp(1, 1000, "test"), 1),
            InputPoint.ClientDeviceIndependentPixels(700, 300), MouseButtons.None)));
        session.App.Dispatch(UiInputEvent.FromMouseMove(new MouseMoveEvent(new InputEventHeader(InputDeviceId.FromOpaqueValue("mouse"), new InputTimestamp(2, 1000, "test"), 2),
            InputPoint.ClientDeviceIndependentPixels(Middle(save).X, Middle(save).Y), MouseButtons.None)));
        Assert.Null(Shown(session, clock, 5000));
    }

    // --- Harness -------------------------------------------------------------------------------

    /// <summary>What the tooltip says once some time has gone by, as it is drawn.</summary>
    private static string? Shown(WriterSession session, ManualClock clock, double milliseconds)
    {
        clock.Advance(milliseconds);
        session.App.AnimationTick();
        BRenderCommand[] frame = [.. session.App.RenderFrame().Commands];
        string? text = session.App.Tooltip.Text;
        if (text is null)
            return null;

        // The box is the last that is drawn, and all that comes after it are the lines in it.
        int box = Array.FindLastIndex(frame, command => command is BRenderCommand.FillRoundedRect fill && fill.Rect == session.App.Tooltip.Bounds);
        Assert.True(box >= 0, text + " has no box.");
        string drawn = string.Concat(frame.Skip(box).OfType<BRenderCommand.DrawText>().Select(line => line.Text.Text));
        Assert.Equal(text.Replace(" ", ""), drawn.Replace(" ", ""));
        return text;
    }

    private static UiElement Button(WriterSession session, string name) =>
        Assert.Single(session.App.Toolbar.Children, control => control.GetSemanticNode().Name == name);

    private static BPoint Middle(UiElement element) =>
        new(element.Bounds.Left + (element.Bounds.Width / 2), element.Bounds.Top + (element.Bounds.Height / 2));

    private sealed class ManualClock : IUiClock
    {
        private TimeSpan _now = TimeSpan.FromMinutes(1);

        public UiTimestamp Now => new(_now);

        public void Advance(double milliseconds) => _now += TimeSpan.FromMilliseconds(milliseconds);
    }
}
