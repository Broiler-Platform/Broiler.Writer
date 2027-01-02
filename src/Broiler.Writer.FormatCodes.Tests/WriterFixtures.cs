using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.UI;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The disposable documents and failing storage the UI and UX roadmap's checks share, so that a
/// geometry check, a search check and a save check are talking about the same content.
/// </summary>
internal static class WriterFixtures
{
    /// <summary>A word that <see cref="RepeatedWordAcrossRuns"/> spells three times, once across a style change.</summary>
    public const string RepeatedWord = "harbour";

    /// <summary>
    /// One paragraph wide enough to pass the middle of an A4 page without wrapping, in the widest
    /// font a machine without Segoe UI falls back to as well.
    /// </summary>
    public const string LongLine = "One line that runs well past the middle of the page";

    /// <summary>
    /// Text whose characters, code units and glyphs do not count the same: an accent, a combining
    /// sequence, an emoji built from several code points, and a right-to-left word.
    /// </summary>
    public const string MixedScripts = "Crème brûlée, e\u0301te\u0301, \U0001F469\u200D\U0001F680 and שלום";

    public static RichTextDocument Blank => RichTextDocument.FromPlainText(string.Empty);

    public static RichTextDocument SingleLongLine => RichTextDocument.FromPlainText(LongLine);

    /// <summary>A bold heading and two paragraphs, for a check that only needs there to be something on the page.</summary>
    public static RichTextDocument Letter => RichTextDocument.FromParagraphs(
    [
        RichTextParagraph.Create("A letter", InlineStyle.Default with { Bold = true }),
        RichTextParagraph.Plain("Thank you for the chart, which arrived this morning."),
        RichTextParagraph.Plain("We sail on Friday if the weather holds."),
    ]);

    public static RichTextDocument Unicode => RichTextDocument.FromPlainText(MixedScripts);

    /// <summary>A paragraph whose second <see cref="RepeatedWord"/> starts bold and ends plain.</summary>
    public static RichTextDocument RepeatedWordAcrossRuns
    {
        get
        {
            InlineStyle bold = InlineStyle.Default with { Bold = true };
            const string first = "The " + RepeatedWord + " was quiet. ";
            RichTextParagraph paragraph = RichTextParagraph.Plain(first + "bour lights. A " + RepeatedWord + ".")
                .InsertText(first.Length, "The har", bold);
            return RichTextDocument.FromParagraphs([paragraph]);
        }
    }

    /// <summary>Three pages: text, then a table, then an inline picture with a closing line.</summary>
    public static RichTextDocument ThreePages
    {
        get
        {
            ParagraphStyle newPage = ParagraphStyle.Default with { PageBreakBefore = true };
            using var pixels = new BBitmap(30, 20);
            pixels.Clear(BColor.FromArgb(0xFF2F6FB0));
            var image = new InlineImage(pixels.Encode(), "image/png", 90, 60, "Blue sample", "Sample picture");
            var cells = new[] { "North", "12", "South", "30" };
            RichTextParagraph[] paragraphs =
            [
                RichTextParagraph.Plain("First page"),
                RichTextParagraph.Plain("Second page").WithParagraphStyle(newPage),
                .. cells.Select(RichTextParagraph.Plain),
                RichTextParagraph.Plain("Third page").WithParagraphStyle(newPage),
                RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image }),
                RichTextParagraph.Plain("The last line"),
            ];
            var table = new DocumentTable(2, cells.Length,
            [
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
                new TableRow([new TableCell(4, 1, 0), new TableCell(5, 1, 1)]),
            ]);
            return RichTextDocument.FromParagraphs(paragraphs).WithTables([table]);
        }
    }

    /// <summary>A folder of its own for one test, gone when the test is.</summary>
    internal sealed class TemporaryFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("writer-ux-").FullName;

        public string File(string name) => System.IO.Path.Combine(Path, name);

        /// <summary>
        /// A path no save can reach because a file sits where its folder should be. Unlike a
        /// permission, this refuses an administrator and the root user of a container as well.
        /// </summary>
        public string BlockedFile(string name)
        {
            string blocker = File("not-a-folder");
            if (!System.IO.File.Exists(blocker))
                System.IO.File.WriteAllText(blocker, "a file, not a folder");
            return System.IO.Path.Combine(blocker, name);
        }

        /// <summary>Clears the way for a save that <see cref="BlockedFile"/> refused.</summary>
        public void Unblock() => System.IO.File.Delete(File("not-a-folder"));

        /// <summary>The same path as <see cref="BlockedFile"/>, without putting the obstacle back.</summary>
        public string BlockedFileAfterUnblocking(string name) => System.IO.Path.Combine(File("not-a-folder"), name);

        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    /// <summary>Settings that last as long as a test does.</summary>
    internal sealed class Settings(string? text = null) : IWriterSettings
    {
        /// <summary>What was written last.</summary>
        public string? Text { get; private set; } = text;

        /// <summary>How often anything was.</summary>
        public int Writes { get; private set; }

        public string? Read() => Text;

        public void Write(string settings)
        {
            Text = settings;
            Writes++;
        }
    }

    /// <summary>A printer that is there to be chosen and never prints.</summary>
    internal sealed class IdlePrinter : IUiPrintHost
    {
        public bool ShowsSystemPrintDialog => false;

        public IReadOnlyList<UiPrinterInfo> GetPrinters() => [new("Office printer", IsDefault: true)];

        public UiPrinterCapabilities GetCapabilities(string printerName) => UiPrinterCapabilities.Unknown;

        public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
            Task.FromResult(UiPrintResult.Cancelled);
    }

    /// <summary>
    /// Draws until the printers that were asked for are known, and the print dialog with them. They
    /// are looked for on another thread, so that is a moment after the key that asked.
    /// </summary>
    internal static void WaitForPrinters(WriterApp app)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (app.IsLookingForPrinters)
        {
            Assert.True(DateTime.UtcNow < deadline, "The print dialog never opened.");
            Thread.Sleep(1);
            app.RenderFrame();
        }
    }

    /// <summary>A destination that takes <paramref name="capacity"/> bytes and then fails, like a disk filling up.</summary>
    internal sealed class FailingStream(int capacity = 0) : Stream
    {
        private long _written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (_written + count > capacity)
                throw new IOException("There is not enough space on the disk.");
            _written += count;
        }
    }
}
