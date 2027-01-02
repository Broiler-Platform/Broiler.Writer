using Broiler.Documents.Model;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What the Writer shows before anybody has done anything, which used to be 307 characters to delete,
/// and the sample that took their place under Help.
/// </summary>
public sealed class WriterStartTests
{
    /// <summary>A file as Android names it, which is no path.</summary>
    private const string Letter = "content://files/document/primary%3ADownload%2Fletter.rtf";

    [Fact]
    public void The_First_Key_Lands_On_An_Empty_Page_With_Nothing_To_Undo_Or_Save()
    {
        int closes = 0;
        using var session = new WriterSession(requestClose: () => closes++);
        AssertUntouched(session, string.Empty);

        session.Type("Dear");
        Assert.Equal("Dear", session.App.Document.PlainText);
        Assert.True(session.App.IsModified);

        while (session.App.Editor.GetCommandState(RichEditCommand.Undo).IsEnabled)
            session.Press("Z", KeyboardModifierState.Control);
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.False(session.App.IsModified);

        session.Command("file.exit");
        Assert.Null(session.Modal);
        Assert.Equal(1, closes);
    }

    [Fact]
    public void Starting_And_Choosing_New_Come_To_The_Same_Thing()
    {
        using var session = new WriterSession();
        string[] started = session.DrawnText();
        session.Command("help.sample");
        session.Command("file.new");

        AssertUntouched(session, string.Empty);
        Assert.Equal(started, session.DrawnText());
    }

    [Fact]
    public void A_Document_Asked_For_At_The_Start_Is_The_One_Shown()
    {
        using var written = new WriterSession();
        written.App.Editor.Document = WriterFixtures.Letter;
        using var file = new MemoryStream();
        Assert.True(written.App.WriteDocument(file, "letter.rtf"));

        file.Position = 0;
        using var session = new WriterSession();
        Assert.True(session.App.LoadDocument(file, "letter.rtf"));

        Assert.Equal(WriterFixtures.Letter.PlainText, session.App.Document.PlainText);
        Assert.Equal("letter.rtf", session.App.DocumentName);
        Assert.False(session.App.IsModified);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Draft_Comes_Back_As_One_And_An_Untouched_Page_Does_Not(bool written)
    {
        // Android keeps a checkpoint whenever the application is left, whatever is on the page.
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft");
        using (var left = new WriterSession(compactMode: true))
        {
            if (written)
                left.Type("Not finished");
            left.App.WriteRecoveryCheckpoint(checkpoint);
        }

        using var session = new WriterSession(compactMode: true);
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);

        if (written)
        {
            Assert.Equal("Not finished", session.App.Document.PlainText);
            Assert.Equal("Recovered draft", session.App.DocumentName);
            Assert.True(session.App.IsModified);
        }
        else
        {
            AssertUntouched(session, string.Empty);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Document_With_A_File_Comes_Back_With_It(bool changed)
    {
        // It came back as a draft, and was saved beside its file as a second copy.
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft");
        using (var left = new WriterSession(compactMode: true))
        {
            left.Type("Kept");
            SaveTo(left, "letter.rtf", Letter);
            if (changed)
                left.Type(" and more");
            left.App.WriteRecoveryCheckpoint(checkpoint);
        }

        (string Name, bool Asks)? saved = null;
        using var session = new WriterSession(compactMode: true, requestSaveDocument: (name, asks, _) => saved = (name, asks));
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);

        Assert.Equal(changed ? "Kept and more" : "Kept", session.App.Document.PlainText);
        Assert.Equal((changed ? "• " : "") + "letter.rtf — Broiler Writer", session.App.WindowTitle);
        Assert.Equal(changed, session.App.IsModified);
        Assert.Equal(Letter, session.App.DocumentLocation);

        session.Type("Now ");
        Assert.True(session.App.IsModified);
        session.Press("S", KeyboardModifierState.Control);
        Assert.Equal(("letter.rtf", false), saved);

        // Back to what was brought back, which is what the file has only where nothing was changed.
        session.Press("Z", KeyboardModifierState.Control);
        Assert.Equal(changed, session.App.IsModified);
        session.Command("file.new");
        Assert.Equal(changed, session.Modal is StandardDialog { Title: "Unsaved changes" });
    }

    [Fact]
    public void An_Emptied_Document_Comes_Back_Empty_And_Not_As_A_New_One()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft");
        using (var left = new WriterSession())
        {
            left.Type("x");
            SaveTo(left, "letter.rtf", Letter);
            left.Press("Backspace");
            left.App.WriteRecoveryCheckpoint(checkpoint);
        }

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);

        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.Equal("• letter.rtf — Broiler Writer", session.App.WindowTitle);
        Assert.Equal(Letter, session.App.DocumentLocation);
    }

    [Fact]
    public void A_New_Document_Has_Nothing_To_Do_With_The_File_Before()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft");
        using (var left = new WriterSession())
        {
            left.Type("Kept");
            SaveTo(left, "letter.rtf", Letter);
            left.App.WriteRecoveryCheckpoint(checkpoint);
            left.Command("file.new");
            Assert.Null(left.App.DocumentLocation);
            left.Type("Another");
            left.App.WriteRecoveryCheckpoint(checkpoint);
        }

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);

        Assert.Equal("Another", session.App.Document.PlainText);
        Assert.Equal("• Recovered draft — Broiler Writer", session.App.WindowTitle);
        Assert.Null(session.App.DocumentLocation);
    }

    [Fact]
    public void A_File_That_May_No_Longer_Be_Written_Says_So_Until_The_Document_Is_Saved()
    {
        using var session = new WriterSession(compactMode: true);
        session.Type("Kept");
        SaveTo(session, "letter.rtf", Letter);
        session.Type("!");

        session.App.ReportSaveRefused("Nobody may write to letter.rtf.");

        Assert.Equal("Save failed: Nobody may write to letter.rtf.", session.App.Problem);
        Assert.True(session.App.IsModified);

        // The file was not touched, so it still has what was saved to it.
        session.Press("Z", KeyboardModifierState.Control);
        Assert.False(session.App.IsModified);

        SaveTo(session, "letter (1).rtf", "content://files/2");
        Assert.Null(session.App.Problem);
        Assert.Equal("content://files/2", session.App.DocumentLocation);
    }

    [Fact]
    public void An_Empty_Page_That_Was_Turned_On_Its_Side_Is_A_Draft()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft");
        PageGeometry a4 = PageGeometry.A4;
        using (var left = new WriterSession())
        {
            left.App.Editor.ApplyPageStructure(new PageGeometry(a4.Height, a4.Width, 72, 72, 72, 72, 36, 36),
                left.App.Document.Sections, left.App.Document.RunningContent);
            left.App.WriteRecoveryCheckpoint(checkpoint);
        }

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);

        Assert.True(session.App.Document.PageGeometry is { IsLandscape: true });
        Assert.True(session.App.IsModified);
    }

    [Fact]
    public void New_Leaves_Nothing_Of_The_Document_Before_Behind()
    {
        // The notes on a file that is no longer open were still under Help, as notes "for this document".
        using var session = new WriterSession();
        using var file = new MemoryStream();
        session.Type("A document that is read with a summary of what was in it");
        Assert.True(session.App.WriteDocument(file, "letter.docx"));
        file.Position = 0;
        Assert.True(session.App.LoadDocument(file, "letter.docx"));
        Assert.NotEmpty(session.App.LastReadDiagnostics);

        session.Command("file.new");

        Assert.Empty(session.App.LastReadDiagnostics);
        Assert.False(session.App.Menu.CommandDispatcher!.TryExecute("help.notes"));
    }

    [Fact]
    public void The_Sample_Is_An_Untitled_Copy_That_Can_Be_Edited()
    {
        using var session = new WriterSession();
        session.ClickText("Help");
        session.ClickText("Open sample document");

        AssertUntouched(session, WriterSampleDocument.Create(canPrint: false).PlainText);
        session.Type("My ");
        Assert.StartsWith("My Welcome to Broiler Writer", session.App.Document.PlainText, StringComparison.Ordinal);
        Assert.True(session.App.IsModified);

        // Nothing it was made from is the file, so saving asks for one.
        session.Press("S", KeyboardModifierState.Control);
        Assert.IsType<StandardFileDialog>(session.Modal);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("discard")]
    [InlineData("save")]
    public void The_Sample_Waits_For_A_Draft_To_Be_Saved_Or_Given_Up(string answer)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Type("A draft");
        RichTextDocument draft = session.App.Document;

        session.Command("help.sample");
        var question = Assert.IsType<StandardDialog>(session.Modal);
        Assert.Equal("Unsaved changes", question.Title);
        switch (answer)
        {
            case "cancel":
                session.Press("Escape");
                Assert.Same(draft, session.App.Document);
                Assert.True(session.App.IsModified);
                return;
            case "discard":
                question.Reject();
                break;
            default:
                question.Accept();
                Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("draft.rtf"));
                Assert.Contains("A draft", File.ReadAllText(folder.File("draft.rtf")));
                break;
        }

        AssertUntouched(session, WriterSampleDocument.Create(canPrint: false).PlainText);
    }

    [Theory]
    [InlineData("rtf")]
    [InlineData("docx")]
    [InlineData("odt")]
    [InlineData("html")]
    public void The_Sample_Can_Be_Kept_Without_Losing_Anything(string extension)
    {
        using var session = new WriterSession();
        session.Command("help.sample");
        using var file = new MemoryStream();
        Assert.True(session.App.WriteDocument(file, "sample." + extension));
        Assert.False(session.App.IsModified);

        file.Position = 0;
        Assert.True(session.App.LoadDocument(file, "sample." + extension));
        Assert.Equal(WriterSampleDocument.Create(canPrint: false).PlainText, session.App.Document.PlainText);
        Assert.Single(session.App.Document.Tables);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Every_Key_The_Sample_Names_Does_Something(bool inBrowser)
    {
        string[] keys = [.. NamedKeys(WriterSampleDocument.Create(inBrowser))];
        foreach (string key in new[] { "Ctrl+O", "Ctrl+S", "Ctrl+Z", "Ctrl+B", "Ctrl+0", "Ctrl+Shift+F3", "F6" })
            Assert.Contains(key, keys);

        // Those a browser answers itself, whatever the page would like.
        Assert.Equal(!inBrowser, keys.Contains("Ctrl+N"));
        Assert.Equal(!inBrowser, keys.Contains("Ctrl+P"));
        Assert.Equal(!inBrowser, keys.Contains("Ctrl+L"));

        foreach (string key in keys)
        {
            using var session = new WriterSession(printHost: new WriterFixtures.IdlePrinter());
            session.Command("help.sample");
            session.Type("New ");
            session.App.Editor.Selection = new RichTextRange(session.App.Document.PositionAt(1, 0), session.App.Document.PositionAt(1, 4));
            session.Command("paragraph.center");
            if (key is "Ctrl+L")
                session.Command("paragraph.right");
            if (key is "Ctrl+Y")
                session.Press("Z", KeyboardModifierState.Control);
            if (key is "Ctrl+0")
                session.Command("view.zoom.200");
            if (key is "Ctrl+E")
                session.Command("paragraph.left");
            object before = State(session);

            Press(session, key);

            Assert.True(!before.Equals(State(session)), key + " did nothing.");
        }
    }

    [Fact]
    public void The_Steps_In_The_Sample_Work_As_Written()
    {
        using var session = new WriterSession();
        session.Command("help.sample");
        session.App.RenderFrame();
        StandardFormatCodeView view = Assert.Single(
            WriterSession.Visible(session.App.Session.Roots).OfType<StandardFormatCodeView>());
        RichTextDocument document = session.App.Document;
        int paragraph = document.Paragraphs.Select((text, index) => (text.Text, Index: index))
            .Single(item => item.Text.Contains("This sentence has a bold word", StringComparison.Ordinal)).Index;
        int word = document.Paragraphs[paragraph].Text.IndexOf("bold word", StringComparison.Ordinal);
        Assert.Contains("a [Bold ON]bold[Bold OFF] word and an [Italic ON]italic[Italic OFF] one", view.Text);

        // Click a code to see on the page what it applies to.
        int code = view.Text.IndexOf("[Bold ON]bold[Bold OFF]", StringComparison.Ordinal);
        view.SetSelection(code, code);
        session.App.Session.SetFocus(view);
        session.Press("Enter");
        Assert.Equal(document.PositionAt(paragraph, word), session.App.Editor.Selection.Focus);
        Assert.Equal(new RichTextRange(document.PositionAt(paragraph, word), document.PositionAt(paragraph, word + 4)),
            session.App.Editor.SecondarySelection);

        // With the caret in front of a code, press Delete to take that formatting away. Ctrl+Z brings it back.
        view.SetSelection(code, code);
        session.Press("Delete");
        Assert.Contains("a bold word and an [Italic ON]italic", view.Text);
        Assert.Equal(document.PlainText, session.App.Document.PlainText);
        session.Press("Z", KeyboardModifierState.Control);
        Assert.Contains("a [Bold ON]bold[Bold OFF] word", view.Text);

        // Press Escape to go back to the page.
        session.App.Session.SetFocus(view);
        session.Press("Escape");
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    /// <summary>Saves as the Android head does, which writes the file itself.</summary>
    private static void SaveTo(WriterSession session, string name, string location) => session.App.ReviewSave(name,
        save => session.App.FinishReviewedSave(save, location),
        () => Assert.Fail("Another name was asked for."), () => Assert.Fail("The save was given up."));

    private static void AssertUntouched(WriterSession session, string text)
    {
        session.App.RenderFrame();
        Assert.Equal(text, session.App.Document.PlainText);
        Assert.Equal("Untitled document — Broiler Writer", session.App.WindowTitle);
        Assert.False(session.App.IsModified);
        Assert.False(session.App.Editor.GetCommandState(RichEditCommand.Undo).IsEnabled);
        Assert.False(session.App.Editor.GetCommandState(RichEditCommand.Redo).IsEnabled);
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), session.App.Editor.Selection);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        // The caret can be seen where the first letter will go.
        UiTextCaretInfo caret = Assert.IsType<UiTextCaretInfo>(session.Host.LastCaret);
        Assert.Same(session.App.EditorSurface, caret.Owner);
        Assert.False(caret.Bounds.Intersect(session.App.EditorSurface.Bounds).IsEmpty);
    }

    /// <summary>The keys in the first column of the sample's table.</summary>
    private static IEnumerable<string> NamedKeys(RichTextDocument document)
    {
        DocumentTable table = Assert.Single(document.Tables);
        return table.Rows.Where(row => !row.IsHeader)
            .SelectMany(row => document.Paragraphs[row.Cells[0].ParagraphIndex].Text.Split(", "));
    }

    private static void Press(WriterSession session, string key)
    {
        var modifiers = KeyboardModifierState.None;
        string[] parts = key.Split('+');
        foreach (string part in parts[..^1])
            modifiers |= part == "Ctrl" ? KeyboardModifierState.Control : KeyboardModifierState.Shift;
        session.Press(parts[^1] switch { "plus" => "+", "minus" => "-", var name => name }, modifiers);
    }

    private static object State(WriterSession session)
    {
        session.App.RenderFrame();
        return (session.App.Document, session.App.Zoom, session.Modal, session.App.Session.FocusedElement,
            string.Join('|', WriterSession.Visible(session.App.Session.Roots).Select(element => element.GetType().Name)));
    }
}
