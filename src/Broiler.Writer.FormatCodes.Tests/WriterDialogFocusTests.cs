using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Dialogs without a mouse. They opened with the focus on their own frame, and with nothing in the
/// Writer answering Tab that is where it stayed: Ctrl+S led to a picker nothing could be typed in.
/// </summary>
public sealed class WriterDialogFocusTests
{
    /// <summary>
    /// A dialog that has the keyboard itself does nothing with it, and a screen reader says no more than its title.
    /// Font, Print and the colors began that way.
    /// </summary>
    [Fact]
    public void Every_Dialog_Opens_With_The_Keyboard_At_One_Of_Its_Controls() => Assert.Empty(WriterForms.All()
        .Where(one => one.Session.Front.FocusedElement is not { } focused || focused == one.Session.Modal)
        .Select(one => one.Name));

    /// <summary>A color is taken with Enter, and only the one that the keyboard is at.</summary>
    [Theory]
    [InlineData("format.highlight", 0, 0xFFFFFF00)]
    [InlineData("format.highlight", 1, 0xFF00FF00)]
    [InlineData("format.text-color", 0, 0xFF000000)]
    [InlineData("format.text-color", 8, 0xFFFF0000)]
    public void Enter_Takes_The_Color_The_Keyboard_Is_At(string command, int tabs, uint expected)
    {
        using var session = new WriterSession();
        session.Type("words");
        session.Press("A", KeyboardModifierState.Control);
        session.Command(command);
        for (int index = 0; index < tabs; index++)
            session.Press("Tab");

        session.Press("Enter");

        Assert.Null(session.Modal);
        InlineStyle style = session.App.Document.Paragraphs[0].StyleAt(0);
        Assert.Equal(BColor.FromArgb(expected), command == "format.highlight" ? style.Background : style.Foreground);
    }

    [Theory]
    [InlineData("Cancel", true)]
    [InlineData("Reset", false)]
    public void Enter_On_Another_Button_Of_The_Color_Dialog_Takes_No_Color(string button, bool closes)
    {
        // A color of its own, which is none of those to choose from: Enter alone would leave it.
        BColor own = BColor.FromArgb(0xFF123456);
        using var session = new WriterSession();
        session.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Create("words", InlineStyle.Default with { Foreground = own })]);
        session.Press("A", KeyboardModifierState.Control);
        session.Command("format.text-color");
        Assert.Same(WriterDialogs.MainButton(session.Modal!), session.App.Session.FocusedElement);

        session.App.Session.SetFocus(session.Find<StandardButton>(button));
        session.Press("Enter");

        Assert.Equal(closes, session.Modal is null);
        Assert.Equal(own, session.App.Document.Paragraphs[0].StyleAt(0).Foreground);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Document_Can_Be_Saved_And_Reopened_From_The_Keyboard(bool dialogWindows)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(dialogWindows: dialogWindows);
        session.Press("N", KeyboardModifierState.Control);
        session.Type("Written without a mouse");

        session.Press("S", KeyboardModifierState.Control);
        var save = Assert.IsType<StandardFileDialog>(session.Modal);
        save.CurrentDirectory = folder.Path;
        session.Type("letter");
        session.Press("Enter");

        Assert.Null(session.Modal);
        Assert.Equal("letter.rtf", session.App.DocumentName);
        Assert.False(session.App.IsModified);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        session.Press("N", KeyboardModifierState.Control);
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        session.Press("O", KeyboardModifierState.Control);
        Assert.Equal(folder.Path, Assert.IsType<StandardFileDialog>(session.Modal).CurrentDirectory);
        session.Type("letter.rtf");
        session.Press("Enter");

        Assert.Equal("Written without a mouse", session.App.Document.PlainText);
    }

    [Fact]
    public void Typing_Replaces_The_Suggested_Name()
    {
        using var session = new WriterSession();
        session.Command("file.save-as");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal("Untitled", picker.FileNameEdit.Text);
        Assert.Same(picker.FileNameEdit, session.App.Session.FocusedElement);
        Assert.Equal("File name", picker.FileNameEdit.GetSemanticNode().Name);

        session.Type("minutes");

        Assert.Equal("minutes", picker.FileNameEdit.Text);
        session.Press("Escape");
        Assert.Equal(UiDialogResultKind.Cancelled, picker.CompletedResult.Kind);
    }

    [Theory]
    [InlineData("file.open")]
    [InlineData("file.save-as")]
    [InlineData("format.font")]
    [InlineData("format.link")]
    [InlineData("view.page-layout")]
    [InlineData("view.notes")]
    public void Tab_Visits_Every_Control_And_Shift_Tab_Goes_Back(string command)
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command(command);
        session.App.RenderFrame();
        UiElement dialog = Assert.IsAssignableFrom<UiElement>(session.Modal);
        UiElement[] stops = [.. WriterSession.Visible(dialog.Children).Where(element => element.CanFocus && element.IsTabStop)];
        Assert.NotEmpty(stops);

        session.Press("Tab");
        UiElement first = session.App.Session.FocusedElement!;
        var visited = new List<UiElement>();
        do
        {
            visited.Add(session.App.Session.FocusedElement!);
            session.Press("Tab");
        }
        while (!ReferenceEquals(first, session.App.Session.FocusedElement) && visited.Count <= stops.Length);

        Assert.Equal(stops.ToHashSet(), visited.ToHashSet());
        Assert.DoesNotContain(dialog, visited);

        session.Press("Tab", KeyboardModifierState.Shift);
        Assert.Same(visited[^1], session.App.Session.FocusedElement);
        Assert.Same(dialog, session.Modal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Unsaved_Changes_Prompt_Can_Be_Answered_Without_A_Mouse(bool dialogWindows)
    {
        int closes = 0;
        using var session = new WriterSession(requestClose: () => closes++, dialogWindows: dialogWindows);
        session.Type("!");
        session.App.RequestClose();
        Assert.IsType<StandardDialog>(session.Modal);

        Assert.Equal("Save", session.Front.FocusedElement!.GetSemanticNode().Name);

        // As numbers, which is how the keys reach a dialog's own window on Windows.
        const int tab = 0x09, enter = 0x0D;
        session.PressWindows(tab);
        Assert.Equal("Discard", session.Front.FocusedElement!.GetSemanticNode().Name);
        session.PressWindows(enter);

        Assert.Equal(1, closes);
    }

    [Fact]
    public void Nothing_Reaches_Past_A_Dialog_To_The_Window_Behind_It()
    {
        using var session = new WriterSession();
        session.Command("file.save-as");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);

        // F6 used to take the focus out of the dialog, and Ctrl+plus to zoom what it covered.
        session.Press("F6");
        Assert.Same(picker.FileNameEdit, session.App.Session.FocusedElement);
        session.Press("F3", KeyboardModifierState.Control | KeyboardModifierState.Shift);
        session.Press("+", KeyboardModifierState.Control);
        picker.Cancel();

        Assert.Equal(WriterZoom.Default, session.App.Zoom);
        Assert.Contains("Formatting Codes", session.DrawnText());
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Fact]
    public void Tab_Types_A_Tab_Where_A_Dialog_Edits_Text()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        session.Find<Broiler.UI.Button.Standard.StandardButton>("Edit text").Click();
        var draft = Assert.IsAssignableFrom<UiRichEdit>(session.App.Session.FocusedElement);

        session.Press("Tab");

        Assert.Same(draft, session.App.Session.FocusedElement);
        Assert.Equal("\t", draft.GetPlainText());
    }

    [Fact]
    public void Tab_In_The_Document_Is_Still_The_Documents()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Press("Tab");
        Assert.Equal("\t", session.App.Document.PlainText);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }
}
