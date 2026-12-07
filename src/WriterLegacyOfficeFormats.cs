using Broiler.Documents.Doc;
using Broiler.Documents.LegacyOffice;
using Broiler.Documents.Xls;

namespace Broiler.Writer;

internal static class WriterLegacyOfficeFormats
{
#if DOC_WRITE_PREVIEW
    private const WriterFormatCapabilities DocCapabilities = WriterFormatCapabilities.Open | WriterFormatCapabilities.Save;
#else
    private const WriterFormatCapabilities DocCapabilities = WriterFormatCapabilities.Open;
#endif
#if XLS_WRITE_PREVIEW
    private const WriterFormatCapabilities XlsCapabilities = WriterFormatCapabilities.Open | WriterFormatCapabilities.Save;
#else
    private const WriterFormatCapabilities XlsCapabilities = WriterFormatCapabilities.Open;
#endif

    internal static WriterDocumentFormats Compose(WriterDocumentFormats formats) =>
        formats.With(
            new WriterDocumentFormat(new DocDocumentCodec(), "DOC Document", DocCapabilities)
            {
                ReviewPartialImport = true,
            },
            new WriterDocumentFormat(new XlsDocumentCodec(), "XLS Workbook", XlsCapabilities)
            {
                ReviewPartialImport = true,
            }).WithCompoundReader(LegacyOfficeClassifier.ReadIfCompoundFile);
}
