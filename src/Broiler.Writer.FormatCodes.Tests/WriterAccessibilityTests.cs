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
/// What the window says about itself to a screen reader. The Windows, Android and browser heads all
/// read these nodes, so a control without a name here has none anywhere. That a native client can
/// read them as well is something only the platform can show.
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
        Assert.Equal(["New document", "Open", "Save", "Save as", "Undo", "Redo", "Zoom out", "Zoom: 100%", "Zoom in", "Font",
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
        using var session = new WriterSession(printHost: new PrintHost());
        session.Press("P", KeyboardModifierState.Control);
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

    [Fact]
    public void The_Arrows_Say_Which_Menu_Entry_They_Reach()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        List<string> said = Announcements(session);

        session.Press("F6");
        session.Press("F6");
        Assert.Equal("Menu bar", session.App.Session.FocusedElement!.GetSemanticNode().Name);
        session.Press("Down");
        session.Press("Down");
        session.Press("Right");
        session.Press("Right");
        session.Press("Down");
        session.Press("Shift");
        session.Press("Escape");
        Assert.Equal(["File menu", "New document, Ctrl+N", "Edit menu", "Format menu", "Font"], said);

        session.Press("F6", KeyboardModifierState.Shift);
        session.Press("Down");
        Assert.Equal("File menu", said[^1]);
        Assert.Equal(6, said.Count);
    }

    [Fact]
    public void A_Menu_Entry_Says_What_Is_Drawn_Beside_It()
    {
        var zoom = new UiMenuItem("zoom", "Zoom") { Children = { new UiMenuItem("in", "Zoom in") } };
        Assert.Equal("View menu", WriterAccessibleNames.Describe(new UiMenuItem("view", "View") { Children = { zoom } }, isTopLevel: true));
        Assert.Equal("Zoom, submenu", WriterAccessibleNames.Describe(zoom, isTopLevel: false));
        Assert.Equal("Pagination, checked", WriterAccessibleNames.Describe(
            new UiMenuItem("pages", "Pagination") { IsCheckable = true, IsChecked = true }, isTopLevel: false));
        Assert.Equal("Save as, unavailable, Ctrl+Shift+S", WriterAccessibleNames.Describe(
            new UiMenuItem("save-as", "Save as...") { IsEnabled = false, Accelerator = "Ctrl+Shift+S" }, isTopLevel: false));
    }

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
            element is UiButton or UiComboBox or UiEdit or UiListView or UiSpinBox or UiMenu or IUiTextEditor &&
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

    private sealed class PrintHost : IUiPrintHost
    {
        public bool ShowsSystemPrintDialog => false;

        public IReadOnlyList<UiPrinterInfo> GetPrinters() => [new("Office printer", IsDefault: true)];

        public UiPrinterCapabilities GetCapabilities(string printerName) => UiPrinterCapabilities.Unknown;

        public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
            Task.FromResult(UiPrintResult.Cancelled);
    }
}
