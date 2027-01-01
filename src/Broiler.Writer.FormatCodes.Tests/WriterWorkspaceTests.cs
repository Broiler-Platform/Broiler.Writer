using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.Menu;
using Broiler.UI.Splitter.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The Formatting Codes pane as a guest in the window: put away until somebody asks for it, with a
/// button to open it and one to put it away, and left the way it was left. It used to take a quarter
/// of the window from the first start and had no button at all.
/// </summary>
public sealed class WriterWorkspaceTests
{
    private const KeyboardModifierState CtrlShift = KeyboardModifierState.Control | KeyboardModifierState.Shift;

    [Theory]
    [InlineData(1120, 780, false)]
    [InlineData(651, 511, false)]
    [InlineData(399, 640, true)]
    [InlineData(360, 640, true)]
    [InlineData(240, 640, true)]
    public void A_First_Start_Shows_The_Page_And_Where_The_Codes_Are(double width, double height, bool compact)
    {
        using var session = new WriterSession(width, height, compactMode: compact, codes: false);
        AssertPane(session, shown: false);

        var show = session.Find<StandardButton>("Show Formatting Codes");
        Assert.Contains("Ctrl+Shift+F3", show.ToolTipText);
        AssertInside(show.Bounds, session.App.StatusBar.Bounds);

        // Words where there is room for them, and the picture of a code where there is not. On a phone that
        // depends on the font: in Segoe UI the words fit into 360, and in wider letters they do not.
        bool hasWords = show.IconPainter is null;
        Assert.Equal(hasWords, session.DrawnText().Contains("Show codes"));
        if (width is > 400 or < 300)
            Assert.Equal(width > 400, hasWords);

        session.Click(show);
        AssertPane(session, shown: true);
    }

    [Theory]
    [InlineData("button")]
    [InlineData("menu")]
    [InlineData("keys")]
    public void Every_Way_To_Open_The_Pane_Agrees_With_Every_Way_To_Put_It_Away(string way)
    {
        using var session = new WriterSession(codes: false);
        foreach (bool shown in new[] { true, false, true })
        {
            switch (way)
            {
                case "button":
                    session.Click(session.Find<StandardButton>(shown ? "Show Formatting Codes" : "Hide Formatting Codes"));
                    break;
                case "menu":
                    session.Choose("View", "Formatting Codes");
                    break;
                default:
                    session.Press("F3", CtrlShift);
                    break;
            }

            AssertPane(session, shown);
        }

        // And whichever way it was opened, any other puts it away.
        session.Press("F3", CtrlShift);
        AssertPane(session, shown: false);
        session.Command("view.formatting-codes");
        session.Click(session.Find<StandardButton>("Hide Formatting Codes"));
        AssertPane(session, shown: false);
    }

    [Theory]
    [InlineData("codes")]
    [InlineData("splitter")]
    [InlineData("button")]
    public void Putting_The_Pane_Away_Gives_The_Keyboard_Back_To_The_Document(string focused)
    {
        using var session = new WriterSession();
        session.Type("word");
        UiElement part = focused switch
        {
            "codes" => Pane(session),
            "splitter" => Splitter(session),
            _ => session.Find<StandardButton>("Hide Formatting Codes"),
        };
        session.App.Session.SetFocus(part);

        if (focused == "button")
            session.Press("Enter");
        else
            session.Press("F3", CtrlShift);

        AssertPane(session, shown: false);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        session.Type("s");
        Assert.Equal("words", session.App.Document.PlainText);
    }

    /// <summary>
    /// The pane counts in characters, so all of them have to be equally wide. The font it asked for comes with
    /// Windows 11. Elsewhere another stood in for it, and the caret, the selection and the mouse were beside the text.
    /// </summary>
    [Theory]
    [InlineData("Cascadia Mono", "Cascadia Mono", "Consolas", "Liberation Mono")]
    [InlineData("Consolas", "Consolas", "Courier New")]
    [InlineData("DejaVu Sans Mono", "DejaVu Sans Mono")]
    [InlineData("Some Mono", "Some Mono")]
    [InlineData("monospace")]
    public void The_Codes_Are_In_A_Font_Whose_Letters_Are_Equally_Wide(string expected, params string[] equallyWide)
    {
        // One that is missing is answered with one that is there, and one is equally wide as long as it is not bold.
        BFontStyle font = WriterFonts.OneWidth(14,
            (text, style) => equallyWide.Contains(style.FamilyName) ? 60 : style.FamilyName == "Liberation Mono" && style.Weight == BFontWeight.Normal ? 60 : text == "M" ? 86 : 28,
            () => ["Arial", "Monotype Corsiva", "Some Mono"]);

        Assert.Equal(new BFontStyle(expected, 14), font);
    }

    [Fact]
    public void The_Font_Of_The_Codes_Is_Chosen_When_They_Are_Laid_Out()
    {
        using var session = new WriterSession();

        Assert.Equal(WriterFonts.OneWidth(14), Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>()).Font);
    }

    [Fact]
    public void Opening_The_Pane_Leaves_The_Keyboard_With_The_Document()
    {
        using var session = new WriterSession(codes: false);
        session.Type("word");
        session.Click(session.Find<StandardButton>("Show Formatting Codes"));
        session.Type("s");

        Assert.Equal("words", session.App.Document.PlainText);

        // F6 goes there now, and did not while it was away.
        session.Press("F6");
        Assert.Same(Pane(session), session.App.Session.FocusedElement);
        session.Press("F3", CtrlShift);
        session.Press("F6");
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
    }

    [Fact]
    public void The_Window_Is_Set_Up_The_Way_It_Was_Left()
    {
        var settings = new WriterFixtures.Settings();
        double left;
        using (var session = new WriterSession(settings: settings))
        {
            AssertPane(session, shown: false);
            session.Click(session.Find<StandardButton>("Show Formatting Codes"));
            Drag(session, -120);
            left = Splitter(session).Value;
            Assert.InRange(left, WriterFormatCodesLayout.MinimumEditorFraction, WriterFormatCodesLayout.DefaultEditorFraction - 0.05);
            Assert.False(session.App.IsModified);
            Assert.Equal("Untitled document — Broiler Writer", session.App.WindowTitle);
        }

        using (var session = new WriterSession(settings: settings))
        {
            AssertPane(session, shown: true);
            Assert.Equal(left, Splitter(session).Value, 3);
            session.Press("F3", CtrlShift);
        }

        using (var session = new WriterSession(settings: settings))
        {
            // Put away, it still remembers how tall it was.
            AssertPane(session, shown: false);
            session.Press("F3", CtrlShift);
            Assert.Equal(left, Splitter(session).Value, 3);
        }
    }

    [Fact]
    public void A_Drag_Is_Written_Once_When_It_Ends()
    {
        var settings = new WriterFixtures.Settings(new WriterWorkspace(true, 0.6).WriteTo(null));
        using var session = new WriterSession(settings: settings);

        Drag(session, 60, steps: 30);
        Assert.Equal(1, settings.Writes);

        // From the keyboard every press is a place it was left at.
        session.App.Session.SetFocus(Splitter(session));
        session.Press("Up");
        Assert.Equal(2, settings.Writes);

        // A press that moves nothing is not.
        session.Click(Splitter(session));
        Assert.Equal(2, settings.Writes);
    }

    [Fact]
    public void A_Small_Window_Does_Not_Cost_The_Share_Chosen_In_A_Large_One()
    {
        var settings = new WriterFixtures.Settings(new WriterWorkspace(true, 0.8).WriteTo(null));
        using var session = new WriterSession(settings: settings);
        double tall = Pane(session).Bounds.Height;

        session.Resize(651, 420);
        double squeezed = Pane(session).Bounds.Height;
        double document = session.App.EditorSurface.Bounds.Height;
        Assert.True(squeezed > 0.25 * (squeezed + document), "The pane was expected to be held to its least here.");

        // Pulled about where nothing can move: what was chosen is not what this window can show.
        Drag(session, 40);
        Assert.Equal(squeezed, Pane(session).Bounds.Height, 3);
        Assert.Equal(0, settings.Writes);

        session.Resize(1120, 780);
        Assert.Equal(tall, Pane(session).Bounds.Height, 3);
        Assert.Equal(0.8, Splitter(session).Value, 6);
    }

    [Fact]
    public void A_Share_Chosen_In_A_Small_Window_Is_The_One_That_Was_Seen()
    {
        var settings = new WriterFixtures.Settings(new WriterWorkspace(true, 0.8).WriteTo(null));
        using var session = new WriterSession(1120, 480, settings: settings);

        // All the way up, which the document stops well before.
        Drag(session, -900);

        double document = session.App.EditorSurface.Bounds.Height;
        double seen = document / (document + Pane(session).Bounds.Height);
        Assert.Equal(WriterFormatCodesLayout.MinimumEditorHeight, document, 3);
        Assert.Equal(seen, Splitter(session).Value, 3);
        Assert.Equal(seen, WriterWorkspace.ReadFrom(settings.Text).EditorFraction, 3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{\"formattingCodes\": 4}")]
    [InlineData("{\"formattingCodes\": {\"visible\": \"yes\", \"documentShare\": \"half\"}}")]
    [InlineData("{\"formattingCodes\": {\"visible\": false, \"documentShare\": 7}}")]
    [InlineData("{\"formattingCodes\": {\"visible\": false, \"documentShare\": -0.5}}")]
    [InlineData("{\"formattingCodes\": {\"visible\": false, \"documentShare\": 1e999}}")]
    [InlineData("{\"formattingCodes\": {\"visible\": tru")]
    public void Settings_That_Make_No_Sense_Are_As_Good_As_None(string? text)
    {
        Assert.Equal(WriterWorkspace.Default, WriterWorkspace.ReadFrom(text));

        // And they do not stop the next ones from being kept.
        var workspace = new WriterWorkspace(true, 0.5);
        Assert.Equal(workspace, WriterWorkspace.ReadFrom(workspace.WriteTo(text)));
    }

    [Fact]
    public void What_Another_Version_Kept_Is_Left_Alone()
    {
        const string text = "{\"theme\": \"dark\", \"formattingCodes\": {\"visible\": false}, \"recent\": [\"a.rtf\"]}";

        string written = new WriterWorkspace(true, 0.5).WriteTo(text);

        Assert.Contains("\"theme\": \"dark\"", written);
        Assert.Contains("a.rtf", written);
        Assert.Equal(new WriterWorkspace(true, 0.5), WriterWorkspace.ReadFrom(written));
    }

    [Fact]
    public void A_File_Of_The_Users_Own_Keeps_The_Settings()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        var file = new WriterSettingsFile(Path.Combine(folder.Path, "Broiler", "writer.settings.json"));
        Assert.Null(file.Read());

        using (var session = new WriterSession(settings: file))
            session.Press("F3", CtrlShift);

        Assert.True(WriterWorkspace.ReadFrom(new WriterSettingsFile(file.Path).Read()).ShowsFormattingCodes);
        Assert.Equal([file.Path], Directory.GetFiles(folder.Path, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Nowhere_To_Keep_Settings_Costs_Nothing_But_The_Settings()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        var nowhere = new WriterSettingsFile(folder.BlockedFile("writer.settings.json"));
        using var session = new WriterSession(settings: nowhere);

        session.Press("F3", CtrlShift);
        AssertPane(session, shown: true);
        Drag(session, 30);

        Assert.Null(nowhere.Read());
        Assert.Null(session.App.Problem);
        Assert.Null(session.Modal);

        // A file that is far too large to be settings is not read into memory to find that out.
        File.WriteAllText(folder.File("large"), new string(' ', 100_000) + "{}");
        Assert.Null(new WriterSettingsFile(folder.File("large")).Read());
    }

    [Fact]
    public void Each_User_Has_Settings_Of_Their_Own()
    {
        string path = Assert.IsType<WriterSettingsFile>(WriterSettingsFile.ForUser()).Path;
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);

        Assert.Equal(Path.Combine(folder, "Broiler", "writer.settings.json"), path);
    }

    /// <summary>The pane, and everything that says whether it is open.</summary>
    private static void AssertPane(WriterSession session, bool shown)
    {
        string[] drawn = session.DrawnText();
        UiElement[] visible = [.. WriterSession.Visible(session.App.Session.Roots)];
        Assert.Equal(shown, visible.OfType<StandardFormatCodeView>().Any());
        Assert.Equal(shown, visible.OfType<StandardSplitter>().Any());
        Assert.Equal(shown, drawn.Contains("Formatting Codes"));
        Assert.Equal(shown, drawn.Contains("Hide"));
        Assert.Equal(!shown, session.App.StatusBar.OffersCodes);
        UiMenuItem view = Assert.Single(session.App.Menu.Items, item => item.Id == "view");
        Assert.Equal(shown, Assert.Single(view.Children, item => item.Id == "formatting-codes").IsChecked);

        string[] names = [.. visible.OfType<StandardButton>().Where(button => !button.Bounds.IsEmpty).Select(button => button.GetSemanticNode().Name)];
        Assert.Equal(shown, names.Contains("Hide Formatting Codes"));
        Assert.Equal(!shown, names.Contains("Show Formatting Codes"));
    }

    private static StandardFormatCodeView Pane(WriterSession session)
    {
        session.App.RenderFrame();
        return Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>());
    }

    private static StandardSplitter Splitter(WriterSession session)
    {
        session.App.RenderFrame();
        return Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<StandardSplitter>());
    }

    private static void Drag(WriterSession session, double distance, int steps = 4)
    {
        BRect bar = Splitter(session).Bounds;
        var start = new BPoint(bar.Left + (bar.Width / 2), bar.Top + (bar.Height / 2));
        session.Drag([start, .. Enumerable.Range(1, steps).Select(step => new BPoint(start.X, start.Y + (distance * step / steps)))]);
    }

    private static void AssertInside(BRect inner, BRect outer) => Assert.True(
        !inner.IsEmpty && inner.Left >= outer.Left - 0.5 && inner.Top >= outer.Top - 0.5 &&
        inner.Right <= outer.Right + 0.5 && inner.Bottom <= outer.Bottom + 0.5, $"{inner} is not inside {outer}.");
}
