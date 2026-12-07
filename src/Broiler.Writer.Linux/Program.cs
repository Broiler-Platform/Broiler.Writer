using System;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Documents.Pdf;
using Broiler.Documents.Pdf.Images;
using Broiler.Documents.Pdf.Fonts;

namespace Broiler.Writer;

/// <summary>Linux entry point for Broiler Writer.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        // Composition root: without a codec catalog the renderer cannot decode
        // the images a document embeds, and the editor would draw every picture
        // as an empty outline.
        Broiler.Graphics.Imaging.BImageCodecs.Use(
            new Broiler.Media.MediaCodecCatalog(Broiler.Media.Image.Managed.ManagedImageCodecs.CreateCodecs()));

        // And without a font resolver the software rasterizer draws every family in the one face it
        // discovered, so the font dialog would offer a list it could not honour. The Windows head
        // needs no equivalent: Direct2D lays every run out through DirectWrite, which resolves
        // families itself.
        Broiler.Graphics.Text.BSystemFonts.InstallFontFileResolver();

        LinuxWriterOptions options = LinuxWriterOptions.Parse(args);
        if (options.ShowHelp)
        {
            LinuxWriterOptions.PrintHelp();
            return 0;
        }

        if (options.OpenWindow && !OperatingSystem.IsLinux())
        {
            Console.WriteLine("Windowed Broiler Writer uses the Linux X11/OpenGL backend; running offscreen on this OS.");
            options = options with { OpenWindow = false, EnableEvdevInput = false, RunUntilClose = false };
        }

        using CancellationTokenSource shutdown = new();
        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            shutdown.Cancel();
        };

        try
        {
            return await LinuxWriterRunner
                .RunAsync(options, CreateDocumentFormats(), shutdown.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
        {
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine(exception);
            return 1;
        }
    }

    /// <summary>
    /// The document formats this head offers: the shared four, plus PDF for
    /// opening.
    /// </summary>
    /// <remarks>
    /// <para>
    /// PDF is registered here rather than in <c>Broiler.Writer.Core</c>
    /// deliberately. Putting it in the shared core would hand it to every head
    /// that references the core — including the Android and WebAssembly Writers,
    /// whose package-size, memory, trimming and AOT gates it has not passed — and
    /// a codec must not reach a head by being someone else's transitive reference
    /// (PDF roadmap §10.1). Each head that wants it says so, here.
    /// </para>
    /// <para>
    /// Opening only. <c>PdfDocumentCodec</c> implements writing, but PDF export
    /// has its own release gate that has not been passed, so this head offers no
    /// PDF save filter and its save dispatch has no PDF entry.
    /// </para>
    /// </remarks>
    private static WriterDocumentFormats CreateDocumentFormats()
    {
        var formats = WriterDocumentFormats.CreateDefault().With(
            new WriterDocumentFormat(
                new Broiler.Documents.Pdf.PdfDocumentCodec(CreatePdfServices()),
                "PDF",
                WriterFormatCapabilities.Open)
            {
                Passwords = CreatePdfPasswords(),
            });
#if LEGACY_OFFICE_PREVIEW
        return WriterLegacyOfficeFormats.Compose(formats);
#else
        return formats;
#endif
    }

    /// <summary>
    /// How a password reaches the PDF codec: the three refusals a password
    /// answers, and read options that carry one.
    /// </summary>
    /// <remarks>
    /// A document protected only by its permissions needs none of this - it
    /// opens with its empty user password. This is for one that needs a
    /// password to open, or whose permissions withhold copying, which is what
    /// opening it in the Writer does and what its owner password lifts. The
    /// options keep the limits and resource policy the Writer reads with and
    /// add the credentials; the password goes no further than the read.
    /// </remarks>
    private static WriterPasswordSupport CreatePdfPasswords() =>
        new(
            PdfDiagnosticCodes.EncryptionPasswordRequired,
            PdfDiagnosticCodes.EncryptionPasswordIncorrect,
            PdfDiagnosticCodes.EncryptionExtractionNotPermitted,
            static (options, password) =>
                new PdfReadOptions(options.Limits, resourcePolicy: options.ResourcePolicy)
                    .WithCredentials(PdfDecryptionCredentials.FromPassword(password)));

    /// <summary>
    /// The PDF service graph this head composes: the JPEG decoder, the sfnt
    /// font-program reader, the ICC colour-profile reader, and a URI policy
    /// that admits the schemes a document's links are ordinarily written in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Composing a filter is what puts a picture on the page. Since the §6.2
    /// conversion context landed, a decoded image is admitted by the caller's
    /// resource policy and projected into the document, so this is the line that
    /// decides whether a PDF's photographs are visible in the Writer or reported
    /// as skipped.
    /// </para>
    /// <para>
    /// <strong>Why JPEG and nothing else.</strong> Not because the others are
    /// uncleared — IP-008 approved JBIG2 and IP-009 retired the fax patent
    /// position — but because both of their decode paths rest on
    /// <c>SRC-017</c>, which is pending: the fax decoder needs T.4's transcribed
    /// code tables and JBIG2's MMR regions decode through that same decoder. A
    /// pending row still blocks, so neither is composed into anything that
    /// ships. JPEG 2000 has no entropy decoder to compose at all.
    /// </para>
    /// <para>
    /// Referencing <c>Broiler.Documents.Pdf.Images</c> links those adapters even
    /// so. Linking is not composing, and the composition test asserts the
    /// difference.
    /// </para>
    /// <para>
    /// <strong>Why the font-program reader is composed.</strong> A PDF says what
    /// its glyphs spell in one of two ways: a <c>ToUnicode</c> map, or not at
    /// all. A subsetted symbolic font without one extracts as nothing - not as
    /// wrong text, as no text - and the program the document already embeds
    /// carries the answer in its own character map. IP-012 approved reading one
    /// for exactly that, and only that: no outlines, no metrics, no shaping, and
    /// no embedding, which this release does not do at all.
    /// </para>
    /// <para>
    /// It stays a satellite package and an explicit opt-in because a font parser
    /// is one of the two largest attack surfaces a PDF reader has, so a host that
    /// composes none links none. <c>GraphicsFontProgramReader</c> goes to
    /// <c>BFontProgramInspector</c> rather than the renderer's parser for the
    /// same reason the JPEG decoder is a separate decision: the inspector refuses
    /// a malformed program where the renderer's parser repairs it into plausible
    /// output, and on this side of the boundary the program arrived inside
    /// somebody else's document (PDF roadmap &#167;6.5).
    /// </para>
    /// <para>
    /// <strong>Why the ICC profile reader is composed.</strong> A colour-managed
    /// producer writes its pictures in an <c>ICCBased</c> colour space - a
    /// scanner's, a camera's, a press profile's - and without a reader such a
    /// picture is refused by name and missing from the page. IP-024 approved an
    /// independent implementation of the profile functionality a PDF uses, and
    /// <c>IccColorProfileReader</c> converts to sRGB, the space the renderer
    /// draws in. It reads only the profile the document embeds, within the
    /// codec's profile budget, and it decodes nothing itself: a JPEG in an
    /// ICC-based space is still decoded by the filter above, and takes its
    /// colour from the profile once it is.
    /// </para>
    /// <para>
    /// <strong>Why http and mailto are admitted.</strong> The policy's own
    /// default is absolute <c>https</c> alone, which is the right default for a
    /// library that cannot know what its caller will do with a link: a target a
    /// reader admits is one a writer may later be asked to emit. A Writer opening
    /// a document a person chose to open is the narrower case the default is
    /// strict for. A <c>mailto:</c> in a letterhead and an <c>http://</c> on a
    /// document older than the web's move to TLS are ordinary content, and
    /// refusing them turned real links into plain text with a line in a dialog as
    /// the only trace.
    /// </para>
    /// <para>
    /// This widens the scheme list and nothing else. Everything the policy
    /// refuses on other grounds stays refused - <c>javascript:</c>,
    /// <c>file:</c>, <c>data:</c>, local and UNC paths, protocol-handler and
    /// unknown schemes, values that are not absolute URIs, targets carrying user
    /// information or no host, and anything past the length cap - and validation
    /// still performs no I/O of any kind, so opening a document never contacts a
    /// link (ADR 0009). The deliberate half of the trade is that a plain
    /// <c>http</c> target now becomes an active link in the opened document
    /// rather than inert text.
    /// </para>
    /// </remarks>
    private static PdfCodecServices CreatePdfServices() =>
        PdfCodecServices.Base
            .WithStreamFilters(new JpegStreamFilter())
            .WithUriPolicy(new PdfUriPolicy(allowHttp: true, allowMailto: true))
            .WithFontProgramReader(new GraphicsFontProgramReader())
            .WithColorProfileReader(new IccColorProfileReader());

}
