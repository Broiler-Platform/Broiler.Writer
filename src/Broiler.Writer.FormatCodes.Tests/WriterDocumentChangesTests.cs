using System.Text;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

public sealed class WriterDocumentChangesTests
{
    [Theory]
    [InlineData("file.new")]
    [InlineData("file.open")]
    [InlineData("file.exit")]
    public void Clean_Documents_Continue_Without_A_Prompt(string command)
    {
        int requests = 0;
        using var host = CreateHost();
        using var app = new WriterApp(host, () => requests++, () => requests++);
        app.Menu.CommandDispatcher!.TryExecute(command);
        Assert.Null(app.Session.ModalElement);
        Assert.Equal(command == "file.new" ? 0 : 1, requests);
    }

    [Theory]
    [InlineData("file.new", false)]
    [InlineData("file.open", false)]
    [InlineData("file.exit", false)]
    [InlineData("file.new", true)]
    [InlineData("file.open", true)]
    [InlineData("file.exit", true)]
    public void Cancel_And_Title_Close_Preserve_Document(string command, bool closeChrome)
    {
        int requests = 0;
        using var host = CreateHost();
        using var app = new WriterApp(host, () => requests++, () => requests++);
        app.Editor.SetPlainText("Keep this text");
        app.Menu.CommandDispatcher!.TryExecute(command);
        var dialog = Assert.IsType<StandardDialog>(app.Session.ModalElement);
        Assert.Equal("Unsaved changes", dialog.Title);
        if (closeChrome) dialog.Close(); else dialog.Cancel();
        Assert.Equal("Keep this text", app.Document.PlainText);
        Assert.True(app.IsModified);
        Assert.Equal(0, requests);
        Assert.Same(app.EditorSurface, app.Session.FocusedElement);
    }

    [Theory]
    [InlineData("file.new")]
    [InlineData("file.open")]
    [InlineData("file.exit")]
    public void Discard_Continues_The_Requested_Action_Once(string command)
    {
        int requests = 0;
        using var host = CreateHost();
        using var app = new WriterApp(host, () => requests++, () => requests++);
        app.Editor.SetPlainText("Discard this text");
        app.Menu.CommandDispatcher!.TryExecute(command);
        var dialog = Assert.IsType<StandardDialog>(app.Session.ModalElement);
        // Repeated requests while the prompt is open cannot replace the pending action.
        app.RequestClose();
        Assert.Same(dialog, app.Session.ModalElement);
        dialog.Reject();
        if (command == "file.new")
        {
            Assert.Equal(string.Empty, app.Document.PlainText);
            Assert.False(app.IsModified);
        }
        Assert.Equal(command == "file.new" ? 0 : 1, requests);
    }

    [Fact]
    public void Cancelling_Save_As_Aborts_New_And_Allows_Another_Request()
    {
        using var host = CreateHost();
        using var app = new WriterApp(host, () => { });
        app.Editor.SetPlainText("Keep this text");
        app.Menu.CommandDispatcher!.TryExecute("file.new");
        Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
        Assert.IsType<StandardFileDialog>(app.Session.ModalElement).Cancel();
        Assert.Equal("Keep this text", app.Document.PlainText);
        Assert.True(app.IsModified);
        app.Menu.CommandDispatcher.TryExecute("file.new");
        Assert.IsType<StandardDialog>(app.Session.ModalElement).Reject();
        Assert.Equal(string.Empty, app.Document.PlainText);
    }

    [Fact]
    public void Save_As_Writes_Changes_Before_Continuing_New()
    {
        string directory = Path.Combine(Path.GetTempPath(), "writer-changes-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            string path = Path.Combine(directory, "saved.rtf");
            using var host = CreateHost();
            using var app = new WriterApp(host, () => { });
            app.Editor.SetPlainText("Saved before replacement");
            app.Menu.CommandDispatcher!.TryExecute("file.new");
            Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
            Assert.IsType<StandardFileDialog>(app.Session.ModalElement).Accept(path);
            Assert.Contains("Saved before replacement", File.ReadAllText(path));
            Assert.Equal(string.Empty, app.Document.PlainText);
            Assert.False(app.IsModified);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Failed_Save_Does_Not_Close_Or_Clear_Changes()
    {
        int closes = 0;
        using var host = CreateHost();
        using var app = new WriterApp(host, () => closes++);
        using var source = new MemoryStream(Encoding.ASCII.GetBytes(@"{\rtf1 original}"));
        Assert.True(app.LoadDocument(source, "unsupported.writer-test-extension"));
        app.Editor.SetPlainText("Keep after failed save");
        app.RequestClose();
        Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
        Assert.Equal(0, closes);
        Assert.True(app.IsModified);
        Assert.Equal("Keep after failed save", app.Document.PlainText);
        Assert.StartsWith("Save failed:", app.LastAction);
        app.RequestClose();
        Assert.IsType<StandardDialog>(app.Session.ModalElement).Reject();
        Assert.Equal(1, closes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void External_Save_Waits_For_Explicit_Completion(bool success)
    {
        int closes = 0;
        Action<bool>? completed = null;
        using var host = CreateHost();
        using var app = new WriterApp(host, () => closes++, requestSaveDocument: (_, saveAs, done) =>
        {
            Assert.True(saveAs);
            completed = done;
        });
        app.Editor.SetPlainText("External save");
        app.RequestClose();
        Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
        Assert.Equal(0, closes);
        Assert.NotNull(completed);
        app.RequestClose();
        Assert.Null(app.Session.ModalElement);
        if (success)
        {
            using var output = new MemoryStream();
            Assert.True(app.WriteDocument(output, "saved.rtf"));
        }
        completed(success);
        completed(success); // A duplicated host callback must not repeat the action.
        Assert.Equal(success ? 1 : 0, closes);
        Assert.Equal(!success, app.IsModified);
    }

    [Theory]
    [InlineData(1120, 780)]
    [InlineData(320, 300)]
    public void Prompt_Buttons_Fit_And_Escape_From_A_Button_Cancels(int width, int height)
    {
        using var host = CreateHost(width, height);
        using var app = new WriterApp(host, () => { });
        app.Editor.SetPlainText("Keep this text");
        app.RequestClose();
        var dialog = Assert.IsType<StandardDialog>(app.Session.ModalElement);
        app.RenderFrame();
        var buttons = dialog.Children.Single().Children.OfType<StandardButton>().ToArray();
        Assert.Equal(new[] { "Save", "Discard", "Cancel" }, buttons.Select(b => b.Text));
        foreach (var button in buttons)
        {
            Assert.InRange(button.Bounds.Left, dialog.Bounds.Left, dialog.Bounds.Right);
            Assert.InRange(button.Bounds.Right, dialog.Bounds.Left, dialog.Bounds.Right);
            Assert.InRange(button.Bounds.Bottom, dialog.Bounds.Top, dialog.Bounds.Bottom);
        }
        app.Session.SetFocus(buttons[1]);
        var header = new InputEventHeader(InputDeviceId.FromOpaqueValue("document-change-test"),
            new InputTimestamp(1, 1000, "test"), 1);
        app.Dispatch(UiInputEvent.FromKeyboardKey(new KeyboardKeyEvent(header,
            KeyboardKey.FromName("Escape"), KeyboardKeyTransition.Down, KeyboardModifierState.None,
            NativeKeyCode: 0, ScanCode: 0, RepeatCount: 1, IsExtended: false, WasDown: false)));
        Assert.Equal(UiDialogResultKind.Cancelled, dialog.CompletedResult.Kind);
        Assert.True(app.IsModified);
    }

    // --- Which revision is the saved one ------------------------------------

    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;

    [Fact]
    public void Undoing_Every_Edit_Of_A_New_Document_Leaves_Nothing_To_Save()
    {
        int closes = 0;
        using var session = new WriterSession(requestClose: () => closes++);
        session.Press("N", Ctrl);
        session.Type("Two words");
        Assert.True(session.App.IsModified);

        UndoAll(session);

        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
        Assert.DoesNotContain("•", session.App.WindowTitle);
        session.App.RequestClose();
        Assert.Null(session.Modal);
        Assert.Equal(1, closes);
    }

    [Fact]
    public void Undo_And_Redo_Cross_The_Save_In_Both_Directions()
    {
        int closes = 0;
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(requestClose: () => closes++);
        session.Press("N", Ctrl);
        session.Type("First ");
        Save(session, folder.File("letter.rtf"));
        session.Type("second");
        Assert.Equal("• letter.rtf — Broiler Writer", session.App.WindowTitle);

        session.Press("Z", Ctrl);
        Assert.False(session.App.IsModified);
        Assert.Equal("letter.rtf — Broiler Writer", session.App.WindowTitle);

        // Before the save is as unsaved as after it: the file holds more than the document does.
        session.Press("Z", Ctrl);
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.True(session.App.IsModified);

        session.Press("Y", Ctrl);
        Assert.False(session.App.IsModified);
        session.App.RequestClose();
        Assert.Equal(1, closes);

        session.Press("Y", Ctrl);
        Assert.Equal("First second", session.App.Document.PlainText);
        Assert.True(session.App.IsModified);
        session.App.RequestClose();
        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
        Assert.Equal(1, closes);
    }

    [Fact]
    public void Another_Edit_From_The_Same_Point_Is_Not_The_Saved_One()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("tea");
        Save(session, folder.File("order.rtf"));
        Assert.False(session.App.IsModified);

        // One step back and one step on is the depth the save was made at, and another document.
        session.Press("Z", Ctrl);
        session.Type("rum");

        Assert.Equal("rum", session.App.Document.PlainText);
        Assert.True(session.App.IsModified);
        session.App.RequestClose();
        Assert.IsType<StandardDialog>(session.Modal);
    }

    [Fact]
    public void Typing_Straight_On_After_A_Save_Keeps_The_Save_Reachable()
    {
        // The editor folds a run of typing into one undo step. Without an end to the run at the
        // save, undo would go from "Saved word" to nothing and pass the saved document by.
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Sav");
        Save(session, folder.File("word.rtf"));
        session.Type("ed");
        Assert.Equal("Saved", session.App.Document.PlainText);

        session.Press("Z", Ctrl);

        Assert.Equal("Sav", session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
    }

    public enum Edit { Bold, Alignment, Table, Picture }

    [Theory]
    [InlineData(Edit.Bold)]
    [InlineData(Edit.Alignment)]
    [InlineData(Edit.Table)]
    [InlineData(Edit.Picture)]
    public void Every_Kind_Of_Edit_Is_An_Unsaved_Change_Until_It_Is_Undone(Edit edit)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Kept");
        Save(session, folder.File("kept.docx"));
        RichTextDocument saved = session.App.Document;

        switch (edit)
        {
            case Edit.Bold:
                session.Press("A", Ctrl);
                session.Press("B", Ctrl);
                break;
            case Edit.Alignment:
                session.Press("E", Ctrl);
                break;
            case Edit.Table:
                session.Command("table.insert");
                session.Find<StandardButton>("Apply").Click();
                Assert.Single(session.App.Document.Tables);
                break;
            case Edit.Picture:
                string picture = folder.File("sample.png");
                InlineImage image = WriterFixtures.ThreePages.Paragraphs.SelectMany(paragraph => paragraph.Runs)
                    .Select(run => run.Style.Image).OfType<InlineImage>().Single();
                File.WriteAllBytes(picture, image.Data.ToArray());
                Assert.True(session.App.InsertPicture(picture));
                break;
        }
        Assert.True(session.App.IsModified);

        session.Press("Z", Ctrl);

        Assert.Same(saved, session.App.Document);
        Assert.False(session.App.IsModified);
        session.Press("Y", Ctrl);
        Assert.True(session.App.IsModified);
    }

    [Fact]
    public void Moving_The_Caret_And_Changing_The_View_Are_Not_Edits()
    {
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("word");
        UndoAll(session);
        session.Press("Y", Ctrl);
        session.Press("Z", Ctrl);

        session.Press("A", Ctrl);
        session.Press("B", Ctrl);
        session.Command("view.zoom.150");
        session.Command("view.formatting-codes");
        session.Command("view.pagination");

        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void A_Save_That_Fails_Or_Is_Cancelled_Changes_Nothing_About_What_Is_Saved()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Kept");
        Save(session, folder.File("kept.rtf"));
        session.Type("!");

        session.Press("S", Ctrl | KeyboardModifierState.Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.BlockedFile("refused.rtf"));
        Assert.StartsWith("Save failed:", session.App.LastAction);
        Assert.True(session.App.IsModified);
        Assert.Equal("kept.rtf", session.App.DocumentName);

        session.Press("S", Ctrl | KeyboardModifierState.Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Cancel();
        Assert.True(session.App.IsModified);

        // The file is replaced whole or not at all, so it still holds what undo goes back to.
        session.Press("Z", Ctrl);
        Assert.Equal("Kept", session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
        Assert.Contains("Kept", File.ReadAllText(folder.File("kept.rtf")));
    }

    [Fact]
    public void A_Host_Save_That_Breaks_Off_Leaves_No_Revision_Known_To_Be_Saved()
    {
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Kept");
        using var file = new MemoryStream();
        Assert.True(session.App.WriteDocument(file, "kept.rtf"));
        Assert.False(session.App.IsModified);

        session.App.ReportSaveFailure("the provider went away");

        // It was writing into the file itself, so not even the document as it stands is safe there.
        Assert.True(session.App.IsModified);
        session.Type("!");
        session.Press("Z", Ctrl);
        Assert.True(session.App.IsModified);
    }

    [Fact]
    public void An_Export_That_Loses_Something_Is_Not_A_Save()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Plain");
        Save(session, folder.File("plain.rtf"));
        session.Press("A", Ctrl);
        session.Press("U", Ctrl);

        session.Press("S", Ctrl | KeyboardModifierState.Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("copy.md"));
        Assert.IsType<StandardDialog>(session.Modal).Accept();

        Assert.True(File.Exists(folder.File("copy.md")));
        Assert.True(session.App.IsModified);
        Assert.Equal("plain.rtf", session.App.DocumentName);
        session.Press("Z", Ctrl);
        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void A_Recovered_Draft_Is_Unsaved_Until_It_Is_Saved()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string checkpoint = folder.File("draft.checkpoint");
        using (var writer = new WriterSession())
        {
            writer.Type(" drafted");
            writer.App.WriteRecoveryCheckpoint(checkpoint);
        }
        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(checkpoint, legacyRtf: false);
        Assert.True(session.App.IsModified);

        session.Type("!");
        UndoAll(session);
        Assert.True(session.App.IsModified);

        Save(session, folder.File("draft.docx"));
        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void A_Slow_Save_Cleans_Only_The_Revision_It_Wrote()
    {
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Written ");
        WriterPreparedSave? inFlight = null;
        session.App.ReviewSave("slow.rtf", save => inFlight = save, () => { }, () => { });
        session.Type("meanwhile");

        session.App.FinishReviewedSave(inFlight!);

        Assert.Equal("slow.rtf", session.App.DocumentName);
        Assert.True(session.App.IsModified);
        session.Press("Z", Ctrl);
        Assert.Equal("Written ", session.App.Document.PlainText);
        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void A_Slow_Save_Says_Nothing_About_The_Document_Opened_Since()
    {
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Old");
        WriterPreparedSave? inFlight = null;
        session.App.ReviewSave("old.rtf", save => inFlight = save, () => { }, () => { });
        using var next = new MemoryStream(Encoding.ASCII.GetBytes(@"{\rtf1 next}"));
        Assert.True(session.App.LoadDocument(next, "next.rtf"));
        session.Type("!");

        session.App.FinishReviewedSave(inFlight!);

        Assert.Equal("next.rtf", session.App.DocumentName);
        Assert.True(session.App.IsModified);
        session.Press("Z", Ctrl);
        Assert.False(session.App.IsModified);
    }

    private static void UndoAll(WriterSession session)
    {
        while (session.App.Editor.GetCommandState(RichEditCommand.Undo).IsEnabled)
            session.Press("Z", Ctrl);
    }

    /// <summary>Saves under a name given to the picker, from the keyboard.</summary>
    private static void Save(WriterSession session, string path)
    {
        session.Press("S", Ctrl | KeyboardModifierState.Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(path);
        Assert.Null(session.Modal);
        Assert.Equal(Path.GetFileName(path), session.App.DocumentName);
    }

    private static WriterUiHost CreateHost(int width = 1120, int height = 780) =>
        new(() => new BSize(width, height), () => 1, () => { }, _ => { });
}
