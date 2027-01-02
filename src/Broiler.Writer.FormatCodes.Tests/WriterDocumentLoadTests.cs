using System.IO.Compression;
using System.Text;
using Broiler.Documents;
using Broiler.Documents.Model;
using Broiler.Graphics;
using Broiler.Graphics.Geometry;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// End-to-end cover for opening a document in the Writer. The regression this
/// guards is a DOCX whose whole body is one layout table — the shape CV and
/// letterhead templates use — which opened as a blank page with no explanation.
/// </summary>
public sealed class WriterDocumentLoadTests
{
    [Fact]
    public void Opens_A_Docx_Whose_Body_Is_A_Layout_Table()
    {
        using WriterApp app = CreateApp();
        byte[] bytes = TableDocx("Elene Bartky", "Berufserfahrung");

        using var stream = new MemoryStream(bytes, writable: false);
        Assert.True(app.LoadDocument(stream, "Lebenslauf.docx"));

        string text = app.Document.PlainText;
        Assert.Contains("Elene Bartky", text, StringComparison.Ordinal);
        Assert.Contains("Berufserfahrung", text, StringComparison.Ordinal);
        Assert.DoesNotContain(
            app.LastReadDiagnostics,
            diagnostic => diagnostic.Code == "docx.document.empty");
    }

    [Fact]
    public void Keeps_The_Read_Diagnostics_Of_The_Last_Open()
    {
        using WriterApp app = CreateApp();
        using var stream = new MemoryStream(TableDocx("cell"), writable: false);
        app.LoadDocument(stream, "table.docx");

        Assert.Contains(app.LastReadDiagnostics, diagnostic => diagnostic.Code == "docx.read.summary");
    }

    [Fact]
    public void A_Table_Opens_As_A_Table()
    {
        using WriterApp app = CreateApp();
        using var stream = new MemoryStream(TableDocx("cell"), writable: false);
        app.LoadDocument(stream, "table.docx");

        // It used to open as the cell's paragraphs and a note saying the grid
        // around them had been thrown away.
        Assert.NotEmpty(app.Document.Tables);
        Assert.DoesNotContain(app.LastReadDiagnostics, diagnostic => diagnostic.Code == "docx.table.flattened");
    }

    [Fact]
    public void Open_Status_Ignores_Info_Notes()
    {
        var result = new DocumentReadResult(
            RichTextDocument.FromPlainText("text"),
            [DocumentDiagnostic.Info("docx.read.summary", "summary")]);

        Assert.Equal("Opened file.docx", WriterApp.DescribeOpen("file.docx", result));
    }

    [Fact]
    public void Open_Status_Counts_Warnings_And_Errors()
    {
        var result = new DocumentReadResult(
            RichTextDocument.FromPlainText("text"),
            [
                DocumentDiagnostic.Info("docx.read.summary", "summary"),
                DocumentDiagnostic.Warning("docx.table.flattened", "flattened"),
                DocumentDiagnostic.Warning("docx.skip.embedded", "skipped"),
            ]);

        Assert.Equal("Opened file.docx with 2 note(s)", WriterApp.DescribeOpen("file.docx", result));
    }

    [Fact]
    public void Open_Status_Calls_Out_A_Document_With_No_Readable_Content()
    {
        var result = new DocumentReadResult(
            RichTextDocument.Empty,
            [DocumentDiagnostic.Warning("docx.document.empty", "empty")]);

        Assert.Equal(
            "Opened file.docx (no readable content) with 1 note(s)",
            WriterApp.DescribeOpen("file.docx", result));
    }

    [Fact]
    public void DocAppearsInFileDialogsAndRoundTripsThroughWriter()
    {
        var formats = WriterDocumentFormats.CreateDefault();
        Assert.Contains(formats.CreateOpenFilters(), filter => filter.Pattern == "*.doc");
        Assert.Contains(formats.CreateSaveFilters(), filter => filter.Pattern == "*.doc");

        using WriterApp app = WriterPdfFormatTests.CreateApp(formats);
        using var source = new MemoryStream(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1 Legacy DOC round trip}"));
        Assert.True(app.LoadDocument(source, "source.rtf"));

        using var output = new MemoryStream();
        Assert.True(app.WriteDocument(output, "report.doc", updateIdentity: false));
        output.Position = 0;
        using WriterApp reopened = WriterPdfFormatTests.CreateApp(formats);
        Assert.True(reopened.LoadDocument(output, "report.doc"));
        Assert.Equal("Legacy DOC round trip", reopened.Document.PlainText);
    }

    [Theory]
    [InlineData("DOC", ".doc", "DOCX", ".docx")]
    [InlineData("XLS", ".xls", "ODT", ".odt")]
    public void Legacy_Preview_Saves_Approved_Imports_And_Preserves_The_Document_On_Refusal(
        string name, string extension, string targetName, string targetExtension)
    {
        var reader = new TestLegacyCodec(name, extension);
        var defaults = WriterDocumentFormats.CreateDefault();
        var formats = new WriterDocumentFormats(defaults.Formats.Where(format => !format.MatchesExtension(extension)))
            .With(new WriterDocumentFormat(reader, name, WriterFormatCapabilities.Open) { ReviewPartialImport = true })
            .WithCompoundReader((catalog, request) =>
            {
                if (request.Input.Peek(1).Span[0] is not (1 or 2))
                    return null;
                var match = new DocumentCodecMatch(catalog.FindByName(name)!,
                    DocumentProbeResult.Match(DocumentProbeConfidence.High, name, "application/octet-stream"));
                return new DocumentCodecSelection(match, reader.Read(request));
            });
        using WriterApp app = WriterPdfFormatTests.CreateApp(formats);
        using var original = new MemoryStream(TableDocx("original"), writable: false);
        Assert.True(app.LoadDocument(original, "original.docx", "content://original"));
        Assert.Contains(formats.CreateOpenFilters(), filter => filter.Pattern == "*" + extension);
        Assert.DoesNotContain(formats.CreateSaveFilters(), filter => filter.Pattern == "*" + extension);

        using var rejected = new MemoryStream([2]);
        Assert.False(app.LoadDocument(rejected, "rejected" + extension));
        Assert.Contains("original", app.Document.PlainText, StringComparison.Ordinal);
        using var partial = new MemoryStream([1]);
        Assert.False(app.LoadDocument(partial, "partial" + extension, "content://partial"));
        Assert.Contains("original", app.Document.PlainText, StringComparison.Ordinal);
        app.ImportReviewDialog!.Cancel();
        Assert.Contains("original", app.Document.PlainText, StringComparison.Ordinal);
        Assert.Equal("content://original", app.DocumentLocation);

        partial.Position = 0;
        Assert.False(app.LoadDocument(partial, "renamed.txt", "content://renamed"));
        app.ImportReviewDialog!.Accept();
        Assert.Equal("imported", app.Document.PlainText);

        // Long after the head was told that nothing was opened. A save would have gone to the file before.
        Assert.Equal("content://renamed", app.DocumentLocation);
        using var output = new MemoryStream();
        Assert.True(app.WriteDocument(output, "saved" + targetExtension, updateIdentity: false));
        output.Position = 0;
        Assert.Equal("imported", formats.CreateOpenCatalog().FindByName(targetName)!.Read(output).Document.PlainText);
    }

    private sealed class TestLegacyCodec(string name, string extension)
        : DocumentCodec(new DocumentFormatDescriptor(name, ["application/octet-stream"], [extension]))
    {
        public override bool CanRead => true;
        public override bool CanWrite => false;
        public override DocumentProbeResult Probe(DocumentProbeRequest request) => DocumentProbeResult.NoMatch();

        public override DocumentReadResult Read(Stream source, DocumentReadOptions? options = null)
        {
            using var input = DocumentInput.FromStream(source);
            return Read(new DocumentReadRequest(input, options));
        }

        public override DocumentWriteResult Write(RichTextDocument document, Stream destination, DocumentWriteOptions? options = null) =>
            DocumentWriteResult.Rejected(DocumentDiagnosticCodes.CapabilityNotComposed, "Import only.");

        public override DocumentReadResult Read(DocumentReadRequest request) => request.Input.Peek(1).Span[0] == 1
            ? new DocumentReadResult(RichTextDocument.FromPlainText("imported"),
                [new DocumentDiagnostic(DocumentDiagnosticSeverity.Warning, "legacy.fixture.omitted", "Content was omitted.")],
                DocumentResultStatus.Partial)
            : DocumentReadResult.Rejected("legacy.fixture.rejected", "Input rejected.");
    }

    private static WriterApp CreateApp()
    {
        var host = new WriterUiHost(
            () => new BSize(1200, 800),
            () => 1,
            () => { },
            _ => { });
        return new WriterApp(host, () => { });
    }

    /// <summary>A DOCX package whose body holds nothing but a one-row table.</summary>
    private static byte[] TableDocx(params string[] cells)
    {
        var body = new StringBuilder("<w:tbl><w:tblPr/><w:tblGrid/><w:tr>");
        foreach (string cell in cells)
            body.Append("<w:tc><w:tcPr/><w:p><w:r><w:t>").Append(cell).Append("</w:t></w:r></w:p></w:tc>");
        body.Append("</w:tr></w:tbl><w:p/>");

        var parts = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["[Content_Types].xml"] =
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Override PartName=\"/word/document.xml\" ContentType=\"" +
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                "</Types>",
            ["_rels/.rels"] =
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                "<Relationship Id=\"rId1\" " +
                "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" " +
                "Target=\"word/document.xml\"/>" +
                "</Relationships>",
            ["word/document.xml"] =
                "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
                "<w:body>" + body + "</w:body></w:document>",
        };

        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (KeyValuePair<string, string> part in parts)
            {
                ZipArchiveEntry entry = archive.CreateEntry(part.Key, CompressionLevel.NoCompression);
                using Stream stream = entry.Open();
                byte[] encoded = Encoding.UTF8.GetBytes(part.Value);
                stream.Write(encoded, 0, encoded.Length);
            }
        }

        return buffer.ToArray();
    }

    [Fact]
    public void The_Notes_A_Read_Produced_Can_Be_Read_Back_Out()
    {
        using WriterApp app = CreateApp();
        using var stream = new MemoryStream(TableDocx("cell"), writable: false);
        app.LoadDocument(stream, "table.docx");

        // The status bar says how many notes there were. This is the path from
        // that count to what they actually said.
        string notes = WriterNotes.Describe(app.LastReadDiagnostics);

        Assert.Contains("docx.read.summary", notes, StringComparison.Ordinal);
        Assert.Contains("table(s)", notes, StringComparison.Ordinal);
    }

}
