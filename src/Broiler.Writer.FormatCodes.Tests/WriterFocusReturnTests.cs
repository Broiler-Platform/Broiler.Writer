using Broiler.Graphics.RenderList;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.FileDialog.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Where the keyboard is once a command has run. Writing goes on after it, so whichever way the
/// command was reached the next key belongs to the document, or to the dialog that came up.
/// </summary>
public sealed class WriterFocusReturnTests
{
    public enum Way
    {
        Key,
        Toolbar,
        MenuWithTheMouse,
        MenuWithTheKeyboard,
    }

    public static TheoryData<Way, bool> Ways => new MatrixTheoryData<Way, bool>(Enum.GetValues<Way>(), [false, true]);

    [Theory]
    [MemberData(nameof(Ways))]
    public void A_Picker_Takes_The_Keyboard_And_Gives_It_Back_To_The_Document(Way way, bool dialogWindows)
    {
        using var session = new WriterSession(dialogWindows: dialogWindows);
        session.Command("file.new");
        session.Type("Before");

        SaveAs(session, way);

        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        session.Type("name");
        Assert.Equal("name", picker.FileNameEdit.Text);
        session.Press("Escape");
        Assert.Null(session.Modal);

        session.Type(" and after");
        Assert.Equal("Before and after", session.App.Document.PlainText);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData(Way.Key)]
    [InlineData(Way.Toolbar)]
    [InlineData(Way.MenuWithTheMouse)]
    [InlineData(Way.MenuWithTheKeyboard)]
    public void Typing_Goes_On_After_A_Command_That_Shows_Nothing(Way way)
    {
        using var session = new WriterSession();
        session.Command("file.new");

        switch (way)
        {
            case Way.Key:
                session.Press("B", KeyboardModifierState.Control);
                break;
            case Way.Toolbar:
                session.Click(session.Find<UiButton>("Zoom in"));
                break;
            case Way.MenuWithTheMouse:
                session.ClickText("View");
                session.ClickText("Zoom in");
                break;
            default:
                FromTheMenuBar(session, "View", 'Z');
                break;
        }

        session.Type("Typed");
        Assert.Equal("Typed", session.App.Document.PlainText);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Escape_Leaves_The_Menu_For_The_Text_That_Was_Being_Worked_On(bool inTheCodes)
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Type("Some text");
        session.Press("F6");
        UiElement expected = session.App.EditorSurface;
        if (inTheCodes)
        {
            expected = session.App.Session.FocusedElement!;
            session.Press("Right");
        }

        // F6 stops at the Formatting Codes on its way to the menu. Passing by is not working there.
        session.Press("F6");
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
        session.Press("Escape");
        Assert.Same(expected, session.App.Session.FocusedElement);

        while (session.App.Session.FocusedElement != session.App.Menu)
            session.Press("F6");
        session.Press("Down");
        Assert.True(session.App.Menu.IsOpen);
        session.Press("Escape");
        Assert.False(session.App.Menu.IsOpen);
        Assert.Same(expected, session.App.Session.FocusedElement);
    }

    [Fact]
    public void The_Mouse_Leaves_The_Keyboard_With_The_Text()
    {
        using var session = new WriterSession();
        session.App.Editor.Document = WriterFixtures.ThreePages;
        session.App.RenderFrame();
        UiElement document = session.App.EditorSurface;

        session.Click(session.Find<UiButton>("Next page"));
        Assert.Same(document, session.App.Session.FocusedElement);

        UiElement splitter = Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<Broiler.UI.Splitter.UiSplitter>());
        session.Click(splitter);
        Assert.Same(document, session.App.Session.FocusedElement);

        // The list a picker drops down is still in use after the click that opened it.
        var zoom = session.Find<Broiler.UI.ComboBox.UiComboBox>("Zoom: 100%");
        session.Click(zoom);
        Assert.True(zoom.IsDropDownOpen);
        session.ClickText("150%");
        Assert.False(zoom.IsDropDownOpen);
        Assert.Equal(1.5, session.App.Zoom);
        Assert.Same(document, session.App.Session.FocusedElement);

        session.Click(Assert.Single(WriterSession.Visible(session.App.Session.Roots).OfType<Broiler.UI.FormatCodeView.UiFormatCodeView>()));
        UiElement codes = session.App.Session.FocusedElement!;
        Assert.NotSame(document, codes);
        session.Click(session.Find<UiButton>("Zoom in"));
        Assert.Same(codes, session.App.Session.FocusedElement);
    }

    [Fact]
    public void The_Menu_Bar_Shows_That_It_Has_The_Keyboard()
    {
        using var session = new WriterSession();
        Assert.False(Marked());

        session.Press("F6", KeyboardModifierState.Shift);
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
        Assert.True(Marked());

        session.Press("Down");
        Assert.False(Marked());
        session.Press("Escape");
        Assert.False(Marked());

        bool Marked() => session.App.RenderFrame().Commands.OfType<BRenderCommand.StrokeRect>().Any(stroke =>
            stroke.Color == WriterPalette.Accent && stroke.Rect.Bottom <= session.App.Menu.Bounds.Bottom && stroke.Rect.Width > 100);
    }

    private static void SaveAs(WriterSession session, Way way)
    {
        switch (way)
        {
            case Way.Key:
                session.Press("S", KeyboardModifierState.Control | KeyboardModifierState.Shift);
                break;
            case Way.Toolbar:
                session.Click(session.Find<UiButton>("Save as"));
                break;
            case Way.MenuWithTheMouse:
                session.ClickText("File");
                session.ClickText("Save as...");
                break;
            default:
                FromTheMenuBar(session, "File", 'A');
                break;
        }
    }

    /// <summary>F6 to the menu bar, the arrows to a menu, its letter to the entry, and Enter.</summary>
    private static void FromTheMenuBar(WriterSession session, string menu, char accessKey)
    {
        while (session.App.Session.FocusedElement != session.App.Menu)
            session.Press("F6");
        session.Press("Down");
        while (!Assert.Single(session.App.Menu.Titles, title => title.Text == menu).IsExpanded)
            session.Press("Right");
        session.Type(char.ToLowerInvariant(accessKey).ToString());
        session.Press("Enter");
    }
}
