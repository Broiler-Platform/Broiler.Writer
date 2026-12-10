using Broiler.Documents.Xls;

namespace Broiler.Writer;

internal static class WriterLegacyOfficeFormats
{
#if XLS_WRITE_PREVIEW
    private const WriterFormatCapabilities XlsCapabilities = WriterFormatCapabilities.Open | WriterFormatCapabilities.Save;
#else
    private const WriterFormatCapabilities XlsCapabilities = WriterFormatCapabilities.Open;
#endif

    internal static WriterDocumentFormats Compose(WriterDocumentFormats formats) =>
        formats.With(
            new WriterDocumentFormat(new XlsDocumentCodec(), "XLS Workbook", XlsCapabilities)
            {
                ReviewPartialImport = true,
            });
}
