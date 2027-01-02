using System.IO.Compression;
using Broiler.Documents;
using Broiler.Documents.Model;
using Broiler.Documents.Resources;
using Broiler.Documents.Rtf;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;

namespace Broiler.Writer.FormatCodes.Tests;

public sealed class WriterRecoveryCheckpointTests
{
    private static readonly string LongListItem = new('x', 16384);
    private static readonly DocumentLimits FallbackLimits = new(maxDocumentBytes: 8192);

    [Theory]
    [InlineData(ListKind.Bullet)]
    [InlineData(ListKind.Numbered)]
    public void Checkpoint_Falls_Back_To_Docx_And_Restores_Simple_Lists(ListKind listKind)
    {
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain(LongListItem).WithParagraphStyle(ParagraphStyle.Default with { ListKind = listKind }),
            RichTextParagraph.Plain("Second item").WithParagraphStyle(ParagraphStyle.Default with { ListKind = listKind }),
        ]);
        // The repeated text exceeds the RTF byte budget but fits compressed DOCX.
        var options = new DocumentReadOptions(limits: FallbackLimits);
        var checkpoint = WriterRecoveryCheckpoint.Capture(document, new DocumentWriteOptions(), options);
        Assert.Equal(WriterRecoveryCheckpoint.DocxV1, checkpoint.Format);
        DocumentReadResult read = WriterRecoveryCheckpoint.Read(checkpoint.Format, checkpoint.Bytes, options);

        Assert.Equal(document.PlainText, read.Document.PlainText);
        Assert.All(read.Document.Paragraphs, paragraph => Assert.Equal(listKind, paragraph.Style.ListKind));
    }

    [Theory]
    [InlineData(2, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, true)]
    public void Checkpoint_Restores_Cells_Merged_Downwards(int rows, int columns, bool docx)
    {
        RichTextDocument document = WriterTableTests.MergedDocument(rows, columns);
        if (docx)
            document = document.InsertText(document.End, LongListItem).Document;
        var options = docx ? new DocumentReadOptions(limits: FallbackLimits) : new DocumentReadOptions();

        var checkpoint = WriterRecoveryCheckpoint.Capture(document, new DocumentWriteOptions(), options);
        Assert.Equal(docx ? WriterRecoveryCheckpoint.DocxV1 : WriterRecoveryCheckpoint.Rtf, checkpoint.Format);
        RichTextDocument restored = WriterRecoveryCheckpoint.Read(checkpoint.Format, checkpoint.Bytes, options).Document;

        Assert.Equal(document.PlainText, restored.PlainText);
        Assert.Null(WriterTables.DescribeFirstSaveChange(document, restored));
        Assert.True(WriterTables.CanEdit(restored, WriterTables.At(restored, restored.PositionAt(1, 0))!));
    }

    [Theory]
    [InlineData(".rtf")]
    [InlineData(".docx")]
    public void Checkpoint_Validation_Rejects_A_Paragraph_Lost_Or_Gained_Beside_A_Merge(string extension)
    {
        RichTextDocument document = WriterTableTests.MergedDocument(2, 1);
        Validate(document);
        Assert.Throws<InvalidDataException>(() => Validate(document.MergeParagraphs(1).Document));
        Assert.Throws<InvalidDataException>(() => Validate(document.SplitParagraph(document.PositionAt(4, 0)).Document));
        Assert.Throws<InvalidDataException>(() => Validate(document.SplitParagraph(document.End).Document));

        void Validate(RichTextDocument written)
        {
            DocumentCodec codec = WriterTableTests.Codec(extension);
            using var stream = new MemoryStream();
            DocumentWriteResult write = codec.Write(written, stream);
            stream.Position = 0;
            WriterRecoveryCheckpoint.Validate(document, write, codec.Read(stream));
        }
    }

    [Fact]
    public void Legacy_Rtf_And_Corrupt_Or_Mislabeled_Payloads_Are_Distinguished()
    {
        byte[] legacy = "{\\rtf1\\ansi earlier draft}"u8.ToArray();
        var options = new DocumentReadOptions();
        Assert.Equal("earlier draft", WriterRecoveryCheckpoint.Read(WriterRecoveryCheckpoint.Rtf, legacy, options).Document.PlainText);
        Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Read(WriterRecoveryCheckpoint.DocxV1, legacy, options));
        Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Read(WriterRecoveryCheckpoint.DocxV1, "PK\u0003\u0004"u8.ToArray(), options));
        Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Read("docx-v2", legacy, options));
    }

    [Fact]
    public void Docx_Fallback_Restores_Embedded_Pixels_And_Their_Resource_Grant()
    {
        byte[] samples = [255, 0, 0, 255];
        using var bitmap = new BBitmap(1, 1, samples);
        var resources = new DocumentConversionContextBuilder(DocumentResourcePolicy.AllowOwnDocuments);
        InlineImage image = resources.AdmitImage(
            new InlineImage(BImageResource.FromEncoded(bitmap.Encode(), "image/png", 1, 1), width: 12, height: 12),
            DocumentResourceProvenance.CallerSupplied, DocumentResourceDisposition.Embedded);
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain(LongListItem).WithParagraphStyle(ParagraphStyle.Default with { ListKind = ListKind.Bullet }),
            RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image }),
        ]);
        var options = new DocumentReadOptions(limits: FallbackLimits, resourcePolicy: DocumentResourcePolicy.AllowOwnDocuments);

        var checkpoint = WriterRecoveryCheckpoint.Capture(document, new DocumentWriteOptions(resources: resources.Build()), options);
        Assert.Equal(WriterRecoveryCheckpoint.DocxV1, checkpoint.Format);
        DocumentReadResult read = WriterRecoveryCheckpoint.Read(checkpoint.Format, checkpoint.Bytes, options);
        InlineImage restored = Assert.IsType<InlineImage>(read.Document.Paragraphs[1].StyleAt(0).Image);
        Assert.True(read.Resources.IsAllowed(restored.ResourceId, DocumentResourceOperations.ByteTransfer, restored.Resource));
        using BBitmap decoded = BBitmap.Decode(restored.Data.Span);
        Assert.Equal(samples, decoded.ToPixelBuffer().Rgba);
    }

    [Fact]
    public void Docx_Recovery_Rejects_Packages_That_Exceed_The_Expansion_Budget()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        using (Stream entry = archive.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open())
            entry.Write(new byte[16384]);
        byte[] bytes = stream.ToArray();
        var options = new DocumentReadOptions(limits: new DocumentLimits(maxDocumentBytes: bytes.Length));

        var error = Assert.Throws<InvalidDataException>(() =>
            WriterRecoveryCheckpoint.Read(WriterRecoveryCheckpoint.DocxV1, bytes, options));
        Assert.Contains("expansion limit", error.Message);
    }

    [Fact]
    public void Rtf_Checkpoint_Accepts_Styled_Text_And_Paragraphs()
    {
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Create("Styled café", InlineStyle.Default with { Bold = true, Underline = true },
                ParagraphStyle.Default with { Alignment = TextAlignment.Center, PageBreakBefore = true }),
            RichTextParagraph.Plain("Another paragraph"),
        ]);
        using var stream = new MemoryStream();
        DocumentWriteResult write = RtfWriter.Write(document, stream);
        DocumentReadResult read = RtfReader.Read(stream.ToArray());

        WriterRecoveryCheckpoint.Validate(document, write, read);
    }

    [Theory]
    [InlineData(ListKind.Bullet)]
    [InlineData(ListKind.Numbered)]
    public void Rtf_Checkpoint_Rejects_List_Loss_With_Identical_Text(ListKind listKind)
    {
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("List item").WithParagraphStyle(ParagraphStyle.Default with { ListKind = listKind }),
        ]);
        using var stream = new MemoryStream();
        DocumentWriteResult write = RtfWriter.Write(RichTextDocument.FromPlainText(document.PlainText), stream);
        DocumentReadResult read = RtfReader.Read(stream.ToArray());

        Assert.Equal(document.PlainText, read.Document.PlainText);
        Assert.Equal(ListKind.None, read.Document.Paragraphs[0].Style.ListKind);
        Assert.Contains("list formatting in paragraph 1",
            Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Validate(document, write, read)).Message);
    }

    [Fact]
    public void Rtf_Checkpoint_Rejects_Format_Changes_With_Identical_Text()
    {
        var document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Create("Styled café", InlineStyle.Default with { Italic = true }),
        ]);
        using var stream = new MemoryStream();
        DocumentWriteResult write = RtfWriter.Write(RichTextDocument.FromPlainText(document.PlainText), stream);
        DocumentReadResult read = RtfReader.Read(stream.ToArray());

        Assert.Equal(document.PlainText, read.Document.PlainText);
        Assert.Contains("paragraph 1",
            Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Validate(document, write, read)).Message);
    }

    [Fact]
    public void Checkpoint_Validation_Rejects_Partial_Writes()
    {
        var document = RichTextDocument.FromPlainText("Draft");
        byte[] validRtf = "{\\rtf1\\ansi Draft}"u8.ToArray();
        DocumentReadResult read = RtfReader.Read(validRtf);
        var partial = new DocumentWriteResult(validRtf.Length,
            [DocumentDiagnostic.Warning("rtf.test.loss", "A property was lost.")], DocumentResultStatus.Partial,
            DocumentDestinationState.Committed);
        Assert.Contains("A property was lost.",
            Assert.Throws<InvalidDataException>(() => WriterRecoveryCheckpoint.Validate(document, partial, read)).Message);
    }

    [Fact]
    public void Writer_Recovers_Cells_Merged_Downwards_And_Can_Split_Them()
    {
        var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "checkpoint-v1");
            RichTextDocument document = WriterTableTests.MergedDocument(2, 1);
            app.Editor.Document = document;
            app.WriteRecoveryCheckpoint(path);
            app.RestoreRecoveryCheckpoint(path, legacyRtf: false);

            Assert.Equal(document.PlainText, app.Document.PlainText);
            app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(1, 0));
            Assert.True(app.Menu.CommandDispatcher!.TryExecute("table.split"));
            Assert.Equal("Before\ncell1\ncell3\ncell2\n\ncell4\nAfter", app.Document.PlainText);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("only the text")]
    [InlineData("the text of another document")]
    [InlineData("the file of another document")]
    [InlineData("cut short")]
    [InlineData("something else")]
    [InlineData("no place")]
    public void A_Draft_Without_A_File_Is_What_Comes_Back_When_The_Two_Parts_Do_Not_Match(string state)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string path = folder.File("checkpoint-v1");
        string beside = WriterRecoveryFile.PathBeside(path);
        Keep("Kept", "letter.rtf", path);
        switch (state)
        {
            case "only the text":
                File.Delete(beside);
                break;
            case "the text of another document":
                Keep("Another", "another.rtf", folder.File("another"));
                File.Copy(folder.File("another"), path, overwrite: true);
                break;
            case "the file of another document":
                Keep("Another", "another.rtf", folder.File("another"));
                File.Copy(WriterRecoveryFile.PathBeside(folder.File("another")), beside, overwrite: true);
                break;
            case "cut short":
                File.WriteAllText(beside, File.ReadAllText(beside)[..^20]);
                break;
            case "something else":
                File.WriteAllText(beside, "[1]");
                break;
            default:
                File.WriteAllText(beside, File.ReadAllText(beside).Replace("\"location\"", "\"place\"", StringComparison.Ordinal));
                break;
        }

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(path, legacyRtf: false);

        Assert.Equal(state == "the text of another document" ? "Another" : "Kept", session.App.Document.PlainText);
        Assert.Equal("Recovered draft", session.App.DocumentName);
        Assert.True(session.App.IsModified);
        Assert.Null(session.App.DocumentLocation);
    }

    [Fact]
    public void A_File_That_Does_Not_Say_Whether_It_Has_The_Changes_Has_Them_Not()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        string path = folder.File("checkpoint-v1");
        string beside = WriterRecoveryFile.PathBeside(path);
        Keep("Kept", "letter.rtf", path);
        File.WriteAllText(beside, File.ReadAllText(beside).Replace("\"modified\"", "\"changed\"", StringComparison.Ordinal));

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(path, legacyRtf: false);

        Assert.Equal("letter.rtf", session.App.DocumentName);
        Assert.True(session.App.IsModified);
    }

    [Fact]
    public void An_Earlier_Checkpoint_That_Has_To_Stay_Is_No_Longer_That_Of_The_File()
    {
        // The file may have been saved since. The earlier text would come back as the same as it, and take its place.
        using var folder = new WriterFixtures.TemporaryFolder();
        string path = folder.File("checkpoint-v1");
        using (var left = new WriterSession())
        {
            left.Type("Earlier");
            Save(left, "letter.rtf");
            left.App.WriteRecoveryCheckpoint(path);
            Assert.True(File.Exists(WriterRecoveryFile.PathBeside(path)));

            var image = new InlineImage(BImageResource.FromEncoded(new byte[] { 1, 2, 3 }, "image/png", 1, 1));
            left.App.Editor.Document = RichTextDocument.FromParagraphs([RichTextParagraph.Create(
                InlineImage.PlaceholderText, InlineStyle.Default with { Image = image })]);
            Assert.Throws<InvalidDataException>(() => left.App.WriteRecoveryCheckpoint(path));
        }

        using var session = new WriterSession();
        session.App.RestoreRecoveryCheckpoint(path, legacyRtf: false);

        Assert.Equal("Earlier", session.App.Document.PlainText);
        Assert.Equal("Recovered draft", session.App.DocumentName);
        Assert.True(session.App.IsModified);
        Assert.Null(session.App.DocumentLocation);
    }

    /// <summary>Leaves a document that was saved.</summary>
    private static void Keep(string text, string name, string path)
    {
        using var session = new WriterSession();
        session.Type(text);
        Save(session, name);
        session.App.WriteRecoveryCheckpoint(path);
    }

    private static void Save(WriterSession session, string name) => session.App.ReviewSave(name,
        save => session.App.FinishReviewedSave(save, "content://files/" + name),
        () => Assert.Fail("Another name was asked for."), () => Assert.Fail("The save was given up."));

    [Fact]
    public void Writer_Keeps_Last_Good_Checkpoint_When_A_New_Revision_Loses_Formatting()
    {
        var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        DirectoryInfo directory = Directory.CreateTempSubdirectory();
        try
        {
            string path = Path.Combine(directory.FullName, "checkpoint-v1");
            app.Editor.Document = RichTextDocument.FromPlainText("Earlier draft");
            app.WriteRecoveryCheckpoint(path);
            byte[] earlier = File.ReadAllBytes(path);
            Assert.Equal("Earlier draft", RtfReader.Read(earlier).Document.PlainText);
            app.RestoreRecoveryCheckpoint(path, legacyRtf: true);
            Assert.Equal("Earlier draft", app.Document.PlainText);

            var image = new InlineImage(BImageResource.FromEncoded(new byte[] { 1, 2, 3 }, "image/png", 1, 1));
            var revised = RichTextDocument.FromParagraphs([RichTextParagraph.Create(
                InlineImage.PlaceholderText, InlineStyle.Default with { Image = image })]);
            app.Editor.Document = revised;
            Assert.Throws<InvalidDataException>(() => app.WriteRecoveryCheckpoint(path));
            Assert.Equal(earlier, File.ReadAllBytes(path));
            Assert.Same(revised, app.Document);

            app.Editor.Document = RichTextDocument.FromParagraphs([
                RichTextParagraph.Plain("List item").WithParagraphStyle(ParagraphStyle.Default with { ListKind = ListKind.Bullet }),
            ]);
            app.WriteRecoveryCheckpoint(path);
            app.RestoreRecoveryCheckpoint(path, legacyRtf: false);
            Assert.Equal("List item", app.Document.PlainText);
            Assert.Equal(ListKind.Bullet, app.Document.Paragraphs[0].Style.ListKind);
            Assert.True(app.IsModified);
            Assert.Equal(path, Assert.Single(Directory.GetFiles(directory.FullName)));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }
}
