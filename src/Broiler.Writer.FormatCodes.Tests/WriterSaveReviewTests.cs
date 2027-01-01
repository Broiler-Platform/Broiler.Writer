using Broiler.Documents;
using Broiler.Documents.Docx;
using Broiler.Documents.Model;
using Broiler.Documents.Rtf;
using Broiler.Graphics.Geometry;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;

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
