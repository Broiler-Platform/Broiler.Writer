using Broiler.Documents.Model;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.ComboBox;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.ListView;
using Broiler.UI.Menu;
using Broiler.UI.PrintDialog;
using Broiler.UI.PrintDialog.Standard;
using Broiler.UI.SpinBox;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What the window says about itself to a screen reader. The Windows head hands these nodes on, and any
/// other would, so a control without a name here has none anywhere. That a native client can read them as
/// well is something only the platform can show, and the checks from outside do that for Windows.
/// </summary>
public sealed class WriterAccessibilityTests
{
    [Fact]
    public void The_Window_Names_Every_Control_In_Words()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.ThreePages;
        session.App.RenderFrame();

        AssertNamed(session.App.Session.Roots[0], "the window");
        Assert.Equal(["New document", "Open", "Save", "Save as", "Undo", "Redo", "Zoom out", "Zoom: 100%", "Zoom in", "Font: Segoe UI", "Font size: 12",
            "Bold", "Italic", "Underline", "Strikethrough", "Clear formatting",
            "Align left", "Align center", "Align right", "Justify", "Bullet list", "Numbered list", "Indent", "Outdent"],
            session.App.Toolbar.Children.Select(child => child.GetSemanticNode().Name));

        session.Command("view.zoom.150");
        Assert.NotNull(session.Find<UiComboBox>("Zoom: 150%"));
    }

    [Theory]
    [InlineData("file.open")]
    [InlineData("file.save-as")]
    [InlineData("format.font")]
    [InlineData("format.text-color")]
    [InlineData("format.link")]
    [InlineData("format.language")]
    [InlineData("page.setup")]
    [InlineData("page.section")]
    [InlineData("paragraph.properties")]
    [InlineData("paragraph.named-styles")]
    [InlineData("view.page-layout")]
    [InlineData("view.notes")]
    [InlineData("help.about")]
    public void A_Dialog_Names_Every_Control_In_Words(string command)
    {
        using var session = new WriterSession();
        session.Command(command);
        session.App.RenderFrame();
        Assert.IsAssignableFrom<UiElement>(session.Modal);

        AssertNamed(session.Modal!, command);
    }

    /// <summary>
    /// A screen reader says "unavailable" after everything that does not say it can be used, and that is also what an
    /// element says that has never thought of it. Windows showed the status line that way.
    /// </summary>
    [Fact]
    public void Only_What_Cannot_Be_Used_Is_Said_To_Be_Unavailable()
    {
        using (var session = new WriterSession())
        {
            session.App.Editor.Document = WriterFixtures.ThreePages;
            session.Command("edit.replace");
            Assert.False(session.App.InsertPicture("no such picture.png"));
            session.App.RenderFrame();
            AssertAvailable(session.App.Session.Roots[0], "the window");
        }

        foreach ((string name, WriterSession session) in WriterForms.All())
        {
            using (session)
                AssertAvailable(session.Modal!, name);
        }

        // The Writer's own. Broiler.UI's labels say so as well, and only Broiler.UI can change that.
        static void AssertAvailable(UiElement root, string where) => Assert.Empty(WriterSession.Visible([root])
            .Where(element => !element.IsHiddenFromAccessibility && element.GetType().Assembly == typeof(WriterApp).Assembly)
            .Select(element => (Element: element, Node: element.GetSemanticNode()))
            .Where(one => one.Node.Name.Length > 0 && !one.Node.State.HasFlag(UiSemanticState.Enabled)
                && one.Element.GetType().GetProperty("IsEnabled")?.GetValue(one.Element) is not false)
            .Select(one => $"{where}: {one.Node.Role} '{one.Node.Name}' ({one.Element.GetType().Name})"));
    }

    [Fact]
    public void A_Name_Keeps_Up_With_The_Value_It_Carries()
    {
        using var session = new WriterSession();
        session.Command("format.font");
        var font = Assert.IsType<StandardFontDialog>(session.Modal);
        Assert.Equal("Weight: Normal", font.WeightCombo.GetSemanticNode().Name);

        font.SizeSpin.Value = 24;
        font.WeightCombo.SelectIndex(font.WeightCombo.Items.ToList().FindIndex(item => item.Text == "Bold"));

        Assert.Equal("Size in points: 24", font.SizeSpin.GetSemanticNode().Name);
        UiSemanticNode field = Assert.Single(font.SizeSpin.Children.OfType<UiEdit>()).GetSemanticNode();
        Assert.Equal("Size in points", field.Name);
        Assert.Equal("24", field.TextInfo?.Value);
        Assert.Equal("Weight: Bold", font.WeightCombo.GetSemanticNode().Name);
    }

    [Fact]
    public void The_Print_Dialog_Names_Every_Control_In_Words()
    {
        using var session = new WriterSession(printHost: new WriterFixtures.IdlePrinter());
        session.Press("P", KeyboardModifierState.Control);
        session.WaitForPrinters();
        session.App.RenderFrame();
        Assert.IsType<StandardPrintDialog>(session.Modal);

        AssertNamed(session.Modal!, "print");
        Assert.NotNull(session.Find<UiComboBox>("Printer: Office printer (default)"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void There_Is_One_Document_And_It_Is_Read_Once(bool paginated)
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Type("Read me once");
        if (!paginated)
            session.Command("view.pagination");
        session.App.RenderFrame();

        UiElement[] exposed = [.. WriterSession.Visible(session.App.Session.Roots)
            .Where(element => !element.IsHiddenFromAccessibility)];
        UiElement document = Assert.Single(exposed, element => element.GetSemanticNode().Role == UiSemanticRole.RichEdit);
        UiSemanticNode node = document.GetSemanticNode();
        Assert.Equal("Document", node.Name);
        Assert.Equal("Read me once", node.TextInfo?.Value);
        Assert.Equal(12, node.TextInfo?.CaretIndex);
        Assert.Same(document, session.App.Session.FocusedElement);

        // Neither the picture of the page nor the words on it, which are the same words.
        Assert.DoesNotContain(Nodes(node).Skip(1), child => child.Role is UiSemanticRole.ImageView or UiSemanticRole.Menu ||
            child.Name.Contains("Read me once", StringComparison.Ordinal));
    }

    [Fact]
    public void What_Surrounds_The_Text_On_A_Page_Is_Still_Offered()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromPlainText("Body text").WithRunningContent(RunningContent.Empty
            .WithHeader(PageSelection.Default, [WriterFormattingDialog.ParseRunningBand("Draft for the board")]));
        session.App.RenderFrame();

        UiSemanticNode[] nodes = [.. Nodes(session.App.EditorSurface.GetSemanticNode())];
        Assert.Contains(nodes, node => node.Name == "Draft for the board" && node.Description == "Page header");
        Assert.DoesNotContain(nodes, node => node.Description == "Page body");
    }

    /// <summary>With NVDA there was nothing to hear after Ctrl+B, nor when the codes opened.</summary>
    [Fact]
    public void What_A_Command_Has_Done_Is_Said_Once()
    {
        using var session = new WriterSession(codes: false);
        session.Type("some words");
        List<string> said = Announcements(session);

        session.Press("A", KeyboardModifierState.Control);
        session.Press("B", KeyboardModifierState.Control);
        session.Press("B", KeyboardModifierState.Control);
        session.Press("E", KeyboardModifierState.Control);
        session.Command("format.small-caps");
        session.Command("paragraph.bullets");
        session.Command("format.clear");
        session.Press("F3", KeyboardModifierState.Control | KeyboardModifierState.Shift);
        session.Press("F3", KeyboardModifierState.Control | KeyboardModifierState.Shift);
        Assert.Equal(["Bold on", "Bold off", "Centered", "Small caps on", "Bullet list on", "Formatting cleared",
            "Formatting Codes shown", "Formatting Codes hidden"], said);

        // Also for what is typed next, and nothing is selected.
        said.Clear();
        session.Press("End");
        session.Command("format.all-caps");
        session.Press("I", KeyboardModifierState.Control);
        Assert.Equal(["All caps on", "Italic on"], said);

        // Neither what is typed nor where the caret comes to.
        said.Clear();
        session.Press("B", KeyboardModifierState.Control);
        session.Press("End");
        session.Type(" more");
        session.Press("Home");
        session.Press("Z", KeyboardModifierState.Control);
        Assert.Equal(["Bold on"], said);
    }

    [Fact]
    public void The_Keyboard_Goes_From_One_Menu_Entry_To_The_Next()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        List<string> said = Announcements(session);
        var reached = new List<string>();
        session.App.Session.SemanticChanged += (_, e) =>
        {
            if (e.Change == UiSemanticChangeKind.FocusChanged && session.App.Session.FocusedElement is { } focused)
                reached.Add(focused.GetSemanticNode().Name);
        };

        session.Press("F6");
        session.Press("F6");
        Assert.Equal("Menu bar", reached[^1]);
        reached.Clear();
        session.Press("Down");
        session.Press("Down");
        session.Press("Right");
        session.Press("Right");
        session.Press("Down");
        session.Press("Shift");
        session.Press("Escape");

        // The text has it in between, so that it is the text that gets it back at the end.
        Assert.Equal(["Document", "File", "New document, Ctrl+N", "Edit", "Format", "Font", "Document"], reached);

        // The keyboard being there is what a screen reader goes by. Told it as well, it would say it twice.
        Assert.Empty(said);
    }

    [Fact]
    public void A_Menu_Entry_Says_What_Is_Drawn_Beside_It()
    {
        using var session = new WriterSession();
        session.Click(Title(session, "View"));
        Assert.Equal("Formatting Codes, checked, Ctrl+Shift+F3", Entry(session, "Formatting Codes").GetSemanticNode().Name);
        session.Click(Title(session, "View"));
        session.Press("F3", KeyboardModifierState.Control | KeyboardModifierState.Shift);
        session.Click(Title(session, "View"));
        Assert.Equal("Formatting Codes, not checked, Ctrl+Shift+F3", Entry(session, "Formatting Codes").GetSemanticNode().Name);

        UiSemanticNode zoom = Entry(session, "Zoom: 100%").GetSemanticNode();
        Assert.Equal((UiSemanticRole.MenuItem, "Zoom: 100%"), (zoom.Role, zoom.Name));
        Assert.True(zoom.State.HasFlag(UiSemanticState.Collapsed | UiSemanticState.Enabled));
        Assert.False(Entry(session, "Fit selection").GetSemanticNode().State.HasFlag(UiSemanticState.Enabled));
        Assert.True(Title(session, "View").GetSemanticNode().State.HasFlag(UiSemanticState.Expanded));
        Assert.True(Title(session, "File").GetSemanticNode().State.HasFlag(UiSemanticState.Collapsed));
        UiSemanticNode popup = Assert.Single(session.App.Menu.Popups).GetSemanticNode();
        Assert.Equal((UiSemanticRole.Menu, "View", 11), (popup.Role, popup.Name, popup.Children.Count));
        Assert.True(popup.State.HasFlag(UiSemanticState.Enabled));
    }

    [Fact]
    public void A_Menu_Can_Be_Worked_Without_Keys_Or_A_Mouse()
    {
        // As a screen reader does it, which finds an element and presses it or opens it.
        using var session = new WriterSession();
        Title(session, "View").Click();
        Assert.True(((IUiExpandable)Entry(session, "Zoom: 100%")).Expand());
        Entry(session, "150%").Click();
        Assert.Equal(1.5, session.App.Zoom);
        Assert.False(session.App.Menu.IsOpen);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        var help = (IUiExpandable)Title(session, "Help");
        Assert.True(help.Expand());
        Assert.False(help.Expand());
        Entry(session, "Notes for this document...").Click();
        Assert.True(session.App.Menu.IsOpen);
        Assert.Null(session.Modal);
        Assert.True(help.Collapse());
        Assert.False(session.App.Menu.IsOpen);
        Title(session, "Help").Click();
        Entry(session, "About Broiler Writer").Click();
        Assert.NotNull(session.Modal);
    }

    private static WriterMenuEntry Title(WriterSession session, string text) =>
        Assert.Single(session.App.Menu.Titles, title => title.Text == text);

    private static WriterMenuEntry Entry(WriterSession session, string text) =>
        Assert.Single(session.App.Menu.Popups.SelectMany(popup => popup.Entries), entry => entry.Text == text);

    [Fact]
    public void Pointing_At_A_Menu_Says_Nothing()
    {
        using var session = new WriterSession();
        List<string> said = Announcements(session);

        session.ClickText("File");

        Assert.Empty(said);
    }

    private static List<string> Announcements(WriterSession session)
    {
        var said = new List<string>();
        session.App.Session.SemanticChanged += (_, e) =>
        {
            if (e.Change == UiSemanticChangeKind.StatusAnnounced)
                said.Add(e.Message!);
        };
        return said;
    }

    /// <summary>Every control that can be operated has a name that is words: not a number, a sign or a single letter.</summary>
    private static void AssertNamed(UiElement root, string where)
    {
        UiElement[] controls = [.. WriterSession.Visible([root]).Where(element => !element.IsHiddenFromAccessibility &&
            element is UiButton or UiComboBox or UiEdit or UiListView or UiSpinBox or UiMenu or IUiTextEditor or WriterValueBox &&
            !element.IsHiddenFromAccessibility)];
        Assert.NotEmpty(controls);
        Assert.All(controls, control =>
        {
            string name = control.GetSemanticNode().Name;
            Assert.True(name.Count(char.IsLetter) > 1 && char.IsLetter(name[0]),
                where + ": a " + control.GetType().Name + " is called '" + name + "'.");
        });
    }

    private static IEnumerable<UiSemanticNode> Nodes(UiSemanticNode node) => node.Children.SelectMany(Nodes).Prepend(node);
}
