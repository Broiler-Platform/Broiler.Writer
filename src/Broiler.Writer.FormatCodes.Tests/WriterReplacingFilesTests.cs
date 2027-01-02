using Broiler.Graphics.Geometry;
using Broiler.Input.Keyboard;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.Label.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What a save does where a file of that name is already: it asks about somebody else's, and not about the
/// document's own.
/// </summary>
public sealed class WriterReplacingFilesTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const string Theirs = "somebody else's";

    // --- The question ------------------------------------------------------------------

    /// <summary>With and without the extension, which the save adds.</summary>
    [Theory]
    [InlineData("taken.rtf")]
    [InlineData("taken")]
    public void Another_File_Is_Replaced_Once_That_Is_Said(string name)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(folder, "taken.rtf");

        SaveAs(session, folder.File(name));

        string[] said = [.. WriterSession.Visible([session.Modal!]).OfType<StandardLabel>().Select(label => label.Text)];
        Assert.Contains("taken.rtf", said);
        Assert.Contains(said, text => text.Contains(Path.GetFileName(folder.Path), StringComparison.Ordinal));
        Assert.Equal(["Replace", "Cancel"], WriterSession.Visible([session.Modal!]).OfType<StandardButton>().Select(button => button.Text));
        Assert.Equal(Theirs, File.ReadAllText(taken));

        WriterForms.ConfirmReplacing(session.Modal);

        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);
        Assert.Contains("Mine", File.ReadAllText(taken));
        Assert.Equal(taken, Assert.Single(Directory.GetFiles(folder.Path)));
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData("Enter", false)]
    [InlineData("Space", false)]
    [InlineData("Enter", true)]
    public void Replace_Is_One_Tab_Away(string key, bool dialogWindows)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine", new WriterSession(dialogWindows: dialogWindows));
        string taken = Put(folder, "taken.rtf");
        SaveAs(session, taken);
        Assert.Equal("Cancel", session.Front.FocusedElement!.GetSemanticNode().Name);

        session.Press("Tab");
        Assert.Equal("Replace", session.Front.FocusedElement!.GetSemanticNode().Name);
        session.Press(key);

        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);
        Assert.Contains("Mine", File.ReadAllText(taken));
    }

    /// <summary>With the dialogs in the window, and in windows of their own as on Windows.</summary>
    [Theory]
    [InlineData("Cancel", false)]
    [InlineData("Cancel", true)]
    [InlineData("Enter", false)]
    [InlineData("Enter", true)]
    [InlineData("Escape", false)]
    [InlineData("Escape", true)]
    [InlineData("the close button", false)]
    [InlineData("the close button", true)]
    [InlineData("a click on the title, and Enter", false)]
    [InlineData("a click on the title, and Enter", true)]
    public void Every_Other_Answer_Goes_Back_To_Choosing_A_Name(string answer, bool dialogWindows)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine", new WriterSession(dialogWindows: dialogWindows));
        string taken = Put(folder, "taken.md");
        SaveAs(session, taken);
        var question = Assert.IsType<StandardDialog>(session.Modal);
        WriterForms.Draw(session);

        switch (answer)
        {
            case "Cancel":
                WriterForms.Button(question, "Cancel").Click();
                break;
            case "the close button":
                question.Close(UiWindowCloseReason.User);
                break;
            case "a click on the title, and Enter":
                // The frame takes Enter for a yes, so the keyboard must not stay there.
                session.Click(new BPoint(question.Bounds.Left + (question.Bounds.Width / 2), question.Bounds.Top + 10));
                session.Press("Enter");
                break;
            default:
                session.Press(answer);
                break;
        }

        // It goes on from where the first one was, with the format that was chosen there.
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(folder.Path, picker.CurrentDirectory);
        Assert.Equal("taken.md", picker.FileName);
        Assert.Contains("Markdown", picker.FileTypeComboBox.SelectedItem!.Text);
        Assert.Equal(Theirs, File.ReadAllText(taken));
        Assert.Equal(taken, Assert.Single(Directory.GetFiles(folder.Path)));
        Assert.True(session.App.IsModified);

        // What is typed next is the other name.
        session.Type("free");
        session.Press("Enter");

        Assert.Null(session.Modal);
        Assert.Equal("free.md", session.App.DocumentName);
        Assert.Contains("Mine", File.ReadAllText(folder.File("free.md")));
        Assert.Equal(Theirs, File.ReadAllText(taken));
    }

    [Fact]
    public void Enter_Replaces_Nothing_However_Often_It_Is_Pressed()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(folder, "taken.rtf");
        SaveAs(session, taken);

        for (int press = 0; press < 9; press++)
            session.Press("Enter");

        Assert.Equal(Theirs, File.ReadAllText(taken));
        Assert.True(session.App.IsModified);
    }

    /// <summary>Through the picker itself, which puts the extension of the chosen format behind the name.</summary>
    [Theory]
    [InlineData("taken.md", true)]
    [InlineData("taken.rtf", false)]
    public void The_Question_Is_About_The_File_Of_The_Chosen_Format(string there, bool isAsked)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(folder, there);
        session.Command("file.save-as");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        picker.CurrentDirectory = folder.Path;
        ChooseFormat(picker, ".md");

        session.Type("taken");
        session.Press("Enter");

        Assert.Equal(Theirs, File.ReadAllText(taken));
        if (isAsked)
            WriterForms.ConfirmReplacing(session.Modal);
        Assert.Null(session.Modal);
        Assert.Contains("Mine", File.ReadAllText(folder.File("taken.md")));
    }

    [Fact]
    public void A_Format_That_Cannot_Be_Written_Is_Refused_Without_A_Question()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(folder, "notes.txt");

        SaveAs(session, taken);

        Assert.Null(session.Modal);
        Assert.StartsWith("Save failed: Unsupported save format '.txt'", session.App.Problem);
        Assert.Equal(Theirs, File.ReadAllText(taken));
    }

    // --- The document's own file -------------------------------------------------------

    [Fact]
    public void The_File_The_Document_Is_In_Is_Saved_Without_A_Question()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        SaveMine();
        session.Type(" and more");
        SaveMine();
        session.Type(" of it");
        session.Press("S", Ctrl);

        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);
        Assert.Contains("Mine and more of it", File.ReadAllText(folder.File("mine.rtf")));

        void SaveMine()
        {
            SaveAs(session, folder.File("mine.rtf"));
            Assert.Null(session.Modal);
            Assert.False(session.App.IsModified);
        }
    }

    [Fact]
    public void The_File_The_Document_Was_Opened_From_Is_Saved_Without_A_Question()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        File.WriteAllText(folder.File("mine.rtf"), @"{\rtf1 Mine}");
        session.Command("file.open");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("mine.rtf"));

        session.Type("1");
        session.Press("S", Ctrl);
        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);

        // As the picker suggests it.
        session.Type("2");
        session.Press("S", Ctrl | KeyboardModifierState.Shift);
        Assert.Equal("mine.rtf", Assert.IsType<StandardFileDialog>(session.Modal).FileName);
        session.Press("Enter");

        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);
        Assert.Contains("12Mine", File.ReadAllText(folder.File("mine.rtf")));
    }

    [Fact]
    public void A_File_The_Document_Has_Left_Is_Asked_About()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("First version");
        SaveAs(session, folder.File("first.rtf"));
        session.Type(", and the second");
        SaveAs(session, folder.File("second.rtf"));
        Assert.Null(session.Modal);

        SaveAs(session, folder.File("first.rtf"));

        Assert.Equal("Replace a file", Assert.IsType<StandardDialog>(session.Modal).Title);
        Assert.DoesNotContain("second", File.ReadAllText(folder.File("first.rtf")));
    }

    /// <summary>The document is not in such a copy, but it was last saved there, and the review asks already.</summary>
    [Fact]
    public void A_Copy_With_Format_Changes_Is_Saved_Again_With_One_Question()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = WriteUnderlined("Mine");
        string copy = folder.File("copy.md");
        SaveAs(session, copy);
        SaveAnyway(session);
        session.Press("End");
        session.Type(" and more");

        SaveAs(session, copy);
        SaveAnyway(session);

        Assert.Null(session.Modal);
        Assert.Contains("Mine and more", File.ReadAllText(copy));

        // The next document has nothing to do with it.
        session.Command("file.new");
        WriterForms.Button(session.Modal, "Discard").Click();
        session.Type("Another one");
        SaveAs(session, copy);
        Assert.Equal("Replace a file", Assert.IsType<StandardDialog>(session.Modal).Title);
    }

    // --- What waits for the save -------------------------------------------------------

    [Theory]
    [InlineData("file.new", "Replace")]
    [InlineData("file.open", "Replace")]
    [InlineData("file.exit", "Replace")]
    [InlineData("file.new", "another name")]
    [InlineData("file.open", "another name")]
    [InlineData("file.exit", "another name")]
    [InlineData("file.new", "Cancel")]
    [InlineData("file.open", "Cancel")]
    [InlineData("file.exit", "Cancel")]
    public void What_Waits_For_A_Save_Goes_On_Once_It_Is_Done_And_Not_Before(string command, string answer)
    {
        int left = 0;
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine", new WriterSession(requestClose: () => left++, requestOpenDocument: () => left++));
        string taken = Put(folder, "taken.rtf");
        session.Command(command);
        WriterForms.Button(session.Modal, "Save").Click();
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(taken);
        AssertStillOpen();

        if (answer == "Replace")
        {
            WriterForms.ConfirmReplacing(session.Modal);
        }
        else
        {
            WriterForms.Button(session.Modal, "Cancel").Click();
            AssertStillOpen();
            var picker = Assert.IsType<StandardFileDialog>(session.Modal);
            if (answer == "Cancel")
                picker.Cancel();
            else
                picker.Accept(folder.File("free.rtf"));
        }

        Assert.Equal(answer == "Replace", File.ReadAllText(taken) != Theirs);
        Assert.Null(session.Modal);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        if (answer == "Cancel")
        {
            AssertStillOpen();

            // It can be asked for again.
            session.Command(command);
            Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
            return;
        }

        Assert.Contains("Mine", File.ReadAllText(answer == "Replace" ? taken : folder.File("free.rtf")));
        Assert.False(session.App.IsModified);
        Assert.Equal(command == "file.new" ? 0 : 1, left);
        Assert.Equal(command == "file.new" ? string.Empty : "Mine", session.App.Document.PlainText);

        void AssertStillOpen()
        {
            Assert.Equal(0, left);
            Assert.Equal("Mine", session.App.Document.PlainText);
            Assert.True(session.App.IsModified);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Writer_Can_Go_Away_With_The_Question_Open(bool dialogWindows)
    {
        int left = 0;
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine", new WriterSession(requestClose: () => left++, dialogWindows: dialogWindows));
        string taken = Put(folder, "taken.rtf");
        session.App.RequestClose();
        WriterForms.Button(session.Modal, "Save").Click();
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(taken);
        var question = Assert.IsType<StandardDialog>(session.Modal);

        // The window that is in front, which is the question's own on Windows. No picker opens in it any more.
        session.Front.Dispose();

        Assert.True(question.IsResultCompleted);
        Assert.Null(session.Modal);
        Assert.Equal(0, left);
        Assert.Equal(Theirs, File.ReadAllText(taken));
    }

    // --- The platform's own pickers ----------------------------------------------------

    /// <summary>As the Android head saves: the picker of the system has asked already, and returns what may be written.</summary>
    [Theory]
    [InlineData("file.save")]
    [InlineData("file.save-as")]
    public void A_File_From_The_Platforms_Picker_Is_Not_Asked_About_Again(string command)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string taken = Put(folder, "taken.rtf");
        WriterApp? app = null;
        using var session = new WriterSession(requestSaveDocument: (_, _, completed) => app!.ReviewSave(taken, save =>
        {
            File.WriteAllBytes(taken, save.Bytes);
            app.FinishReviewedSave(save);
            completed(true);
        }, () => Assert.Fail("Another name was asked for."), () => completed(false)));
        app = session.App;
        session.Type("Mine");

        session.Command(command);

        Assert.Null(session.Modal);
        Assert.False(app.IsModified);
        Assert.Contains("Mine", File.ReadAllText(taken));
    }

    // --- Files that turn up later ------------------------------------------------------

    /// <summary>A save to a drive that is not there cannot know what is on it.</summary>
    [Fact]
    public void Trying_Again_Asks_About_A_File_That_Has_Turned_Up()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        SaveAs(session, folder.BlockedFile("report.rtf"));
        Assert.StartsWith("Save failed:", session.App.Problem);
        string there = BringBack(folder);

        session.Click(session.Find<StandardButton>("Try again"));

        Assert.Equal(Theirs, File.ReadAllText(there));
        WriterForms.ConfirmReplacing(session.Modal);
        Assert.Null(session.App.Problem);
        Assert.False(session.App.IsModified);
        Assert.Contains("Mine", File.ReadAllText(there));
    }

    [Fact]
    public void Trying_Again_Does_Not_Ask_What_Was_Answered_Already()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string there = BringBack(folder);
        SaveAs(session, there);
        Directory.Delete(Path.GetDirectoryName(there)!, recursive: true);
        folder.BlockedFile("report.rtf");
        WriterForms.ConfirmReplacing(session.Modal);
        Assert.StartsWith("Save failed:", session.App.Problem);
        BringBack(folder);

        session.Click(session.Find<StandardButton>("Try again"));

        Assert.Null(session.Modal);
        Assert.Null(session.App.Problem);
        Assert.Contains("Mine", File.ReadAllText(there));
    }

    [Fact]
    public void A_File_That_Turns_Up_During_The_Review_Is_Not_Replaced()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = WriteUnderlined("Mine");
        SaveAs(session, folder.File("copy.md"));
        string copy = Put(folder, "copy.md");

        SaveAnyway(session);

        Assert.Equal(Theirs, File.ReadAllText(copy));
        Assert.Equal(copy, Assert.Single(Directory.GetFiles(folder.Path)));
        Assert.StartsWith("Save failed:", session.App.Problem);

        session.Click(session.Find<StandardButton>("Try again"));
        WriterForms.ConfirmReplacing(session.Modal);
        SaveAnyway(session);
        Assert.Null(session.App.Problem);
        Assert.Contains("Mine", File.ReadAllText(copy));
    }

    // --- The picker it goes back to ----------------------------------------------------

    /// <summary>The list completes a name with the extension of the file that is there, which has to give way again.</summary>
    [Fact]
    public void Another_Format_Can_Be_Chosen_Instead_Of_Another_Name()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(folder, "taken.md");
        SaveAs(session, taken);
        WriterForms.Button(session.Modal, "Cancel").Click();

        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        ChooseFormat(picker, ".rtf");
        Assert.Equal("taken.rtf", picker.FileNameEdit.Text);
        session.Press("Enter");

        Assert.Null(session.Modal);
        Assert.Contains(@"{\rtf", File.ReadAllText(folder.File("taken.rtf")));
        Assert.Equal(Theirs, File.ReadAllText(taken));
    }

    /// <summary>The end of a date looks like an extension, and was suggested as the last part of the name.</summary>
    [Theory]
    [InlineData("report.rtf", "report.docx")]
    [InlineData("Report 31.12.rtf", "Report 31.12.docx")]
    public void Another_Format_For_The_Documents_Own_Name_Is_Another_File(string own, string converted)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        SaveAs(session, folder.File(own));
        string taken = Put(folder, converted);
        byte[] before = File.ReadAllBytes(folder.File(own));
        session.Type(" and more");

        session.Command("file.save-as");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(own, picker.FileName);
        ChooseFormat(picker, ".docx");
        Assert.Equal(converted, picker.FileNameEdit.Text);
        session.Press("Enter");

        Assert.Equal(Theirs, File.ReadAllText(taken));
        WriterForms.ConfirmReplacing(session.Modal);
        Assert.Equal(converted, session.App.DocumentName);
        Assert.Equal("PK"u8.ToArray(), File.ReadAllBytes(taken)[..2]);
        Assert.Equal(before, File.ReadAllBytes(folder.File(own)));
    }

    /// <summary>The picker makes a name of a typed path, and that is not all there is to it. Explorer copies one in quotes.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("\"")]
    public void Another_Format_And_Another_Answer_Keep_The_Folder_That_Was_Typed(string quote)
    {
        using var shown = new WriterFixtures.TemporaryFolder();
        using var other = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Write("Mine");
        string taken = Put(other, "June.docx");
        session.Command("file.save-as");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        picker.CurrentDirectory = shown.Path;
        session.Type(quote + other.File("June.rtf") + quote);

        ChooseFormat(picker, ".docx");
        session.Press("Enter");

        WriterForms.Button(session.Modal, "Cancel").Click();
        picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal((other.Path, "June.docx"), (picker.CurrentDirectory, picker.FileName));
        Assert.Equal(Theirs, File.ReadAllText(taken));

        session.Press("Enter");
        WriterForms.ConfirmReplacing(session.Modal);
        Assert.Equal("PK"u8.ToArray(), File.ReadAllBytes(taken)[..2]);
        Assert.Equal(taken, Assert.Single(Directory.GetFiles(other.Path)));
        Assert.Empty(Directory.GetFiles(shown.Path));
    }

    /// <summary>The picker completes the first by itself, and the second is refused with the formats there are.</summary>
    [Theory]
    [InlineData("letter")]
    [InlineData("letter.txt")]
    public void A_Format_Leaves_A_Name_Alone_That_Has_None_Of_The_Extensions(string typed)
    {
        using WriterSession session = Write("Mine");
        session.Command("file.save-as");
        session.Type(typed);
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);

        ChooseFormat(picker, ".md");

        Assert.Equal(typed, picker.FileNameEdit.Text);
    }

    private static WriterSession Write(string text, WriterSession? session = null)
    {
        session ??= new WriterSession();
        session.Type(text);
        return session;
    }

    /// <summary>A document that Markdown cannot hold all of.</summary>
    private static WriterSession WriteUnderlined(string text)
    {
        WriterSession session = Write(text);
        session.Press("A", Ctrl);
        session.Press("U", Ctrl);
        return session;
    }

    /// <summary>A file that the document has nothing to do with.</summary>
    private static string Put(WriterFixtures.TemporaryFolder folder, string name)
    {
        File.WriteAllText(folder.File(name), Theirs);
        return folder.File(name);
    }

    /// <summary>Takes the obstacle of <see cref="WriterFixtures.TemporaryFolder.BlockedFile"/> away, and there is another file behind it.</summary>
    private static string BringBack(WriterFixtures.TemporaryFolder folder)
    {
        folder.Unblock();
        string there = folder.BlockedFileAfterUnblocking("report.rtf");
        Directory.CreateDirectory(Path.GetDirectoryName(there)!);
        File.WriteAllText(there, Theirs);
        return there;
    }

    private static void SaveAs(WriterSession session, string path)
    {
        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(path);
    }

    private static void SaveAnyway(WriterSession session)
    {
        Assert.StartsWith("Review format changes for ", Assert.IsType<StandardDialog>(session.Modal).Title);
        WriterForms.Button(session.Modal, "Save anyway").Click();
    }

    private static void ChooseFormat(StandardFileDialog picker, string extension) =>
        picker.FileTypeComboBox.SelectIndex(picker.FileTypeFilters.ToList().FindIndex(filter => filter.DefaultExtension == extension));
}
