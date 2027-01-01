using Broiler.Documents;
using Broiler.Documents.Docx;
using Broiler.Documents.Model;
using Broiler.Documents.Rtf;
using Broiler.Graphics.Geometry;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

public sealed class WriterSaveReviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Review_Precedes_Replacement_And_Keeps_Editing_State(bool approve)
    {
        using var host = CreateHost();
        using var app = new WriterApp(host, () => { });
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "target.md");
            File.WriteAllText(path, "previous file");
            RichTextDocument source = SetStyledDocument(app);

            OpenSavePicker(app).Accept(path);
            Assert.Equal("previous file", File.ReadAllText(path));
            WriterForms.ConfirmReplacing(app.Session.ModalElement);
            var review = Assert.IsType<StandardDialog>(app.Session.ModalElement);
            Assert.Contains("target.md", review.Title);
            Assert.Equal("previous file", File.ReadAllText(path));
            if (approve)
                review.Accept();
            else
                review.Cancel();

            Assert.Contains(approve ? "Styled document" : "previous file", File.ReadAllText(path));
            Assert.Same(source, app.Document);
            Assert.True(app.IsModified);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
            Assert.True(app.Menu.CommandDispatcher!.TryExecute("help.save-notes"));
            Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Save_As_From_Review_Can_Complete_A_Guarded_Close()
    {
        using var host = CreateHost();
        int closes = 0;
        using var app = new WriterApp(host, () => closes++);
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string markdown = Path.Combine(directory.FullName, "target.md");
            string rtf = Path.Combine(directory.FullName, "target.rtf");
            SetStyledDocument(app);
            app.RequestClose();
            Assert.IsType<StandardDialog>(app.Session.ModalElement).Accept();
            Assert.IsType<StandardFileDialog>(app.Session.ModalElement).Accept(markdown);

            Assert.IsType<StandardDialog>(app.Session.ModalElement).Reject();
            Assert.Equal(0, closes);
            Assert.False(File.Exists(markdown));
            Assert.IsType<StandardFileDialog>(app.Session.ModalElement).Accept(rtf);

            Assert.True(File.Exists(rtf));
            Assert.False(app.IsModified);
            Assert.Equal(1, closes);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("Replace", "taken.rtf")]
    [InlineData("Cancel", "taken.rtf")]
    [InlineData("Replace", "taken")]
    public void Another_File_Is_Replaced_Only_When_That_Is_Said(string answer, string name)
    {
        using var session = new WriterSession();
        using var folder = new WriterFixtures.TemporaryFolder();
        File.WriteAllText(folder.File("taken.rtf"), "somebody else's");
        session.Type("Mine");

        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File(name));
        Assert.Equal("somebody else's", File.ReadAllText(folder.File("taken.rtf")));
        Assert.Contains(WriterSession.Visible([session.Modal!]).OfType<StandardLabel>(),
            label => label.Text.Contains(Path.GetFileName(folder.Path), StringComparison.Ordinal));
        WriterForms.Button(session.Modal, answer).Click();

        Assert.Null(session.Modal);
        bool isReplaced = answer == "Replace";
        Assert.Equal(isReplaced, !session.App.IsModified);
        Assert.Equal(!isReplaced, File.ReadAllText(folder.File("taken.rtf")) == "somebody else's");
        Assert.Equal(folder.File("taken.rtf"), Assert.Single(Directory.GetFiles(folder.Path)));
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Fact]
    public void Enter_Leaves_The_Other_File_Alone_And_Asks_For_Another_Name()
    {
        using var session = new WriterSession();
        using var folder = new WriterFixtures.TemporaryFolder();
        File.WriteAllText(folder.File("taken.md"), "somebody else's");
        session.Type("Mine");
        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("taken.md"));

        session.Press("Enter");

        // It goes on from where the first one was, with the format that was chosen there.
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(folder.Path, picker.CurrentDirectory);
        Assert.Equal("taken.md", picker.FileName);
        Assert.Contains("Markdown", picker.FileTypeComboBox.SelectedItem!.Text);
        Assert.Equal("somebody else's", File.ReadAllText(folder.File("taken.md")));

        picker.Accept(folder.File("free.md"));
        Assert.Null(session.Modal);
        Assert.True(File.Exists(folder.File("free.md")));
        Assert.Equal("somebody else's", File.ReadAllText(folder.File("taken.md")));
    }

    [Fact]
    public void The_File_The_Document_Is_In_Is_Saved_Without_A_Question()
    {
        using var session = new WriterSession();
        using var folder = new WriterFixtures.TemporaryFolder();
        session.Type("Mine");
        SaveAs();
        session.Type(" and more");
        SaveAs();
        session.Type(" of it");
        session.Press("S", Broiler.Input.Keyboard.KeyboardModifierState.Control);

        Assert.Null(session.Modal);
        Assert.False(session.App.IsModified);
        Assert.Contains("Mine and more of it", File.ReadAllText(folder.File("mine.rtf")));

        void SaveAs()
        {
            session.Command("file.save-as");
            Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("mine.rtf"));
            Assert.Null(session.Modal);
            Assert.False(session.App.IsModified);
        }
    }

    [Theory]
    [InlineData("Cancel", 0)]
    [InlineData("Replace", 1)]
    public void A_Window_Closes_Only_After_Its_Document_Took_A_Files_Place(string answer, int expected)
    {
        int closes = 0;
        using var session = new WriterSession(requestClose: () => closes++);
        using var folder = new WriterFixtures.TemporaryFolder();
        File.WriteAllText(folder.File("taken.rtf"), "somebody else's");
        session.Type("Mine");
        session.App.RequestClose();
        WriterForms.Button(session.Modal, "Save").Click();
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("taken.rtf"));
        Assert.Equal(0, closes);

        WriterForms.Button(session.Modal, answer).Click();

        Assert.Equal(expected, closes);
        Assert.Equal(expected == 0, session.App.IsModified);

        // It can be asked again.
        session.App.RequestClose();
        Assert.Equal(expected == 0 ? "Unsaved changes" : null, (session.Modal as StandardDialog)?.Title);
    }

    [Fact]
    public void Save_Policy_Rejects_Incomplete_Bytes_And_Reviews_Partial_Results()
    {
        var incomplete = new DocumentWriteResult(4, status: DocumentResultStatus.Partial,
            destinationState: DocumentDestinationState.PartialDestination);
        Assert.Throws<IOException>(() => WriterSavePolicy.EnsureComplete(incomplete));

        var partial = new DocumentWriteResult(4, status: DocumentResultStatus.Partial);
        WriterSavePolicy.EnsureComplete(partial);
        Assert.True(WriterSavePolicy.RequiresReview(partial));
        Assert.False(WriterSavePolicy.RequiresReview(new DocumentWriteResult(4,
            [DocumentDiagnostic.Info("test.summary", "Written")])));
    }

    [Theory]
    [InlineData(ListKind.Bullet)]
    [InlineData(ListKind.Numbered)]
    public void Silent_Rtf_List_Loss_Gets_A_Writer_Diagnostic(ListKind listKind)
    {
        RichTextDocument document = ListDocument(listKind);
        using var stream = new MemoryStream();
        DocumentWriteResult codecWrite = RtfWriter.Write(RichTextDocument.FromPlainText(document.PlainText), stream);
        Assert.Equal(DocumentResultStatus.Success, codecWrite.Status);

        DocumentWriteResult reviewed = WriterSavePolicy.ReviewRtfLists(document, stream.ToArray(), codecWrite);

        Assert.Equal(DocumentResultStatus.Partial, reviewed.Status);
        Assert.Contains(reviewed.Diagnostics, note => note.Code == "writer.save.rtf.list-changed");
        Assert.Equal(codecWrite.BytesWritten, reviewed.BytesWritten);
        Assert.Equal(codecWrite.DestinationState, reviewed.DestinationState);
    }

    [Fact]
    public void Rtf_Save_Preserves_The_List_Or_Offers_Docx_Before_Replacement()
    {
        using var host = CreateHost();
        using var app = new WriterApp(host, () => { });
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string rtf = Path.Combine(directory.FullName, "target.rtf");
            string docx = Path.Combine(directory.FullName, "target.docx");
            File.WriteAllText(rtf, "previous contents");
            app.Editor.Document = ListDocument(ListKind.Numbered);
            using var probe = new MemoryStream();
            RtfWriter.Write(app.Document, probe);
            bool codecPreservesList = RtfReader.Read(probe.ToArray()).Document.Paragraphs[0].Style.ListKind == ListKind.Numbered;

            OpenSavePicker(app).Accept(rtf);
            WriterForms.ConfirmReplacing(app.Session.ModalElement);
            if (codecPreservesList)
            {
                Assert.Null(app.Session.ModalElement);
                Assert.Equal(ListKind.Numbered, RtfReader.Read(File.ReadAllBytes(rtf)).Document.Paragraphs[0].Style.ListKind);
                Assert.False(app.IsModified);
                return;
            }

            var review = Assert.IsType<StandardDialog>(app.Session.ModalElement);
            Assert.Equal("previous contents", File.ReadAllText(rtf));

            review.Reject();
            Assert.IsType<StandardFileDialog>(app.Session.ModalElement).Accept(docx);

            Assert.Equal("previous contents", File.ReadAllText(rtf));
            Assert.False(app.IsModified);
            using FileStream saved = File.OpenRead(docx);
            var restored = new DocxDocumentCodec().Read(saved).Document;
            Assert.Equal(ListKind.Numbered, restored.Paragraphs[0].Style.ListKind);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void Saving_Rtf_To_A_Stream_Keeps_Modified_State_When_The_List_Is_Lost()
    {
        using var host = CreateHost();
        using var app = new WriterApp(host, () => { });
        app.Editor.Document = ListDocument(ListKind.Bullet);
        using var output = new MemoryStream();

        Assert.True(app.WriteDocument(output, "list.rtf"));
        Assert.Equal(ListKind.Bullet, app.Document.Paragraphs[0].Style.ListKind);
        ListKind savedKind = RtfReader.Read(output.ToArray()).Document.Paragraphs[0].Style.ListKind;
        Assert.Equal(savedKind != ListKind.Bullet, app.IsModified);
    }

    [Theory]
    [InlineData(".rtf", 2, 1)]
    [InlineData(".docx", 2, 1)]
    [InlineData(".odt", 2, 1)]
    [InlineData(".rtf", 2, 2)]
    [InlineData(".docx", 2, 2)]
    [InlineData(".odt", 2, 2)]
    public void Cells_Merged_Downwards_Save_Without_A_Review(string extension, int rows, int columns)
    {
        using var host = CreateHost();
        using var app = new WriterApp(host, () => { });
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "merged" + extension);
            app.Editor.Document = WriterTableTests.MergedDocument(rows, columns);

            OpenSavePicker(app).Accept(path);

            Assert.Null(app.Session.ModalElement);
            Assert.False(app.IsModified);
            Assert.True(File.Exists(path));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData(".rtf")]
    [InlineData(".docx")]
    [InlineData(".odt")]
    public void A_Paragraph_Really_Lost_Or_Gained_Beside_A_Merge_Is_Still_Reviewed(string extension)
    {
        RichTextDocument document = WriterTableTests.MergedDocument(2, 1);
        int lastCell = document.Tables[0].ParagraphEnd - 1;
        RichTextDocument[] changed =
        [
            document.MergeParagraphs(1).Document,
            document.SplitParagraph(RichTextDocument.Start).Document,
            document.SplitParagraph(document.PositionAt(lastCell, 0)).Document,
            document.SplitParagraph(document.End).Document,
        ];

        Assert.All(changed, other => Assert.Contains(Review(other).Diagnostics,
            note => note.Message.StartsWith("The paragraph structure changed", StringComparison.Ordinal)));
        Assert.Equal(DocumentResultStatus.Success, Review(document).Status);

        DocumentWriteResult Review(RichTextDocument written)
        {
            DocumentCodec codec = WriterTableTests.Codec(extension);
            using var stream = new MemoryStream();
            DocumentWriteResult result = codec.Write(written, stream);
            return WriterSavePolicy.ReviewParagraphFormatting(codec, document, stream.ToArray(), result);
        }
    }

    [Fact]
    public void Docx_Review_Accepts_A_Nested_Merge_Without_Continuation_Cells()
    {
        // ODT and HTML give a merge this way. The DOCX writer adds the cells, each with a paragraph.
        var nested = new DocumentTable(1, 3, [
            new TableRow([new TableCell(1, 1, 0, rowSpan: 2), new TableCell(2, 1, 1)]),
            new TableRow([new TableCell(3, 1, 1)]),
        ], [40, 40]);
        var document = RichTextDocument.FromParagraphs(new[] { "Outer", "Top", "Right", "Low", "End", "After" }.Select(RichTextParagraph.Plain))
            .WithTables([new DocumentTable(0, 5, [new TableRow([new TableCell(0, 5, 0, tables: [nested])])], [120])]);
        DocumentCodec codec = WriterTableTests.Codec(".docx");
        using var stream = new MemoryStream();
        DocumentWriteResult result = codec.Write(document, stream);

        Assert.Equal(DocumentResultStatus.Success,
            WriterSavePolicy.ReviewParagraphFormatting(codec, document, stream.ToArray(), result).Status);
    }

    [Fact]
    public void Text_Lost_From_A_Continuation_Cell_Is_Reviewed()
    {
        // ODT does not write the cells that a merge covers.
        var document = RichTextDocument.FromParagraphs(new[] { "Top", "Right", "covered", "Low", "After" }.Select(RichTextParagraph.Plain))
            .WithTables([new DocumentTable(0, 4, [
                new TableRow([new TableCell(0, 1, 0, rowSpan: 2), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0, isRowSpanContinuation: true), new TableCell(3, 1, 1)]),
            ], [60, 60])]);
        DocumentCodec codec = WriterTableTests.Codec(".odt");
        using var stream = new MemoryStream();
        DocumentWriteResult result = codec.Write(document, stream);

        Assert.Equal(DocumentResultStatus.Partial,
            WriterSavePolicy.ReviewParagraphFormatting(codec, document, stream.ToArray(), result).Status);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    public void Rtf_List_Review_Accepts_Cells_Merged_Downwards(int rows, int columns)
    {
        RichTextDocument document = WriterTableTests.MergedDocument(rows, columns);
        document = document.ApplyParagraphStyle(new RichTextRange(RichTextDocument.Start, document.End),
            ParagraphStyleDelta.WithListKind(ListKind.Bullet));
        using var stream = new MemoryStream();
        DocumentWriteResult result = RtfWriter.Write(document, stream);

        Assert.Equal(DocumentResultStatus.Success,
            WriterSavePolicy.ReviewRtfLists(document, stream.ToArray(), result).Status);
    }

    private static RichTextDocument ListDocument(ListKind listKind) =>
        RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("Item").WithParagraphStyle(ParagraphStyle.Default with { ListKind = listKind }),
        ]);

    private static WriterUiHost CreateHost() =>
        new(() => new BSize(1200, 800), () => 1, () => { }, _ => { });

    private static RichTextDocument SetStyledDocument(WriterApp app)
    {
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Create("Styled document", InlineStyle.Default with { Underline = true }),
        ]);
        app.Editor.Document = document;
        return document;
    }

    private static StandardFileDialog OpenSavePicker(WriterApp app)
    {
        app.Menu.CommandDispatcher!.TryExecute("file.save-as");
        return Assert.IsType<StandardFileDialog>(app.Session.ModalElement);
    }
}
