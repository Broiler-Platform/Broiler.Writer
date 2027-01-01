using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Standard;
using Broiler.UI.Window;

using Broiler.Graphics.Paging;
using Broiler.UI.Dialog.Standard;
namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    internal static void AddPageStructureCommands(WriterCommands dispatcher, UiMenuItem menu, UiRichEdit editor,
        Func<UiWindow> owner, Func<BSize> viewport, Action<Action> dispatch)
    {
        Add("page.setup", "Page setup", () => ShowPageSetup(owner(), viewport(), editor));
        Add("page.section-paper", "Section page setup", () => ShowPageSetup(owner(), viewport(), editor, sectionOnly: true));
        menu.Children.Add(new UiMenuItem("sections-separator", "") { IsSeparator = true });
        Add("page.section", "Section properties", () => ShowSection(owner(), viewport(), editor, split: false));
        Add("page.section-break", "Insert section break", () => ShowSection(owner(), viewport(), editor, split: true));
        menu.Children.Add(new UiMenuItem("headers-separator", "") { IsSeparator = true });
        Add("page.running-content", "Headers and footers", () => ShowRunningMenu(rich: false));
        Add("page.running-content-rich", "Format header or footer", () => ShowRunningMenu(rich: true));
        Add("page.running-content-link", "Link header or footer", () => ShowRunningLink(owner(), viewport(), editor));
        menu.Children.Add(new UiMenuItem("pagination-separator", "") { IsSeparator = true });
        Add("page.pagination", "Paragraph pagination", () => ShowPagination(owner(), viewport(), editor));

        void Add(string command, string title, Action open)
        {
            menu.Children.Add(new UiMenuItem(command, title + "...") { CommandName = command });
            dispatcher.Add(new StandardCommand(command, () => dispatch(open), () => !editor.IsReadOnly && editor.IsEnabled));
        }

        void ShowRunningMenu(bool rich) => ShowForm(owner(), viewport(), editor, "Headers and footers", "",
            [Pages("default"), HeaderOrFooter], (_, _, _) => null, action: "Edit",
            afterwards: values => dispatch(() => ShowRunningBand(owner(), viewport(), editor, Enum.Parse<PageSelection>(values[0], true), values[1] == "header", rich)));
    }

    private static WriterFormField Pages(string word) =>
        WriterFormField.Choice("Pages", word, ("default", "Every page"), ("first", "First page, if different"), ("even", "Even pages, if different"));

    private static WriterFormField HeaderOrFooter => WriterFormField.Choice("Part of the page", "header", ("header", "Header"), ("footer", "Footer"));

    private static void ShowPageSetup(UiWindow owner, BSize viewport, UiRichEdit editor, bool sectionOnly = false)
    {
        RichTextDocument snapshot = editor.Document;
        int index = snapshot.ParagraphIndexAt(editor.Selection.Start);
        DocumentSection? section = sectionOnly ? DocumentSection.Containing(snapshot.Sections, index) : null;
        PageGeometry original = section?.Page ?? snapshot.PageGeometry ?? PageGeometry.A4;
        string title = sectionOnly ? "Section page setup" : "Page setup";
        var initial = new PageSetupOptions(new BSize(original.Width, original.Height),
            new BPageMargins(original.MarginLeft, original.MarginTop, original.MarginRight, original.MarginBottom),
            original.HeaderDistance, original.FooterDistance, section?.ColumnCount ?? original.ColumnCount,
            section?.ColumnGap ?? original.ColumnGap);
        ShowForm(owner, viewport, editor, title, "Sizes are in points. An inch has 72 of them.",
            [
                new("Width and height of the paper", PointsText(initial.PaperSize.Width, initial.PaperSize.Height)),
                WriterFormField.Choice("Orientation", initial.PaperSize.Width > initial.PaperSize.Height ? "landscape" : "portrait",
                    ("portrait", "Portrait"), ("landscape", "Landscape")),
                new("Margins at the left, right, top and bottom", PointsText(initial.Margins.Left, initial.Margins.Right, initial.Margins.Top, initial.Margins.Bottom)),
                new("Header and footer, from the edge of the paper", PointsText(initial.HeaderDistance, initial.FooterDistance)),
                new("Number of columns, and the gap between them", PointsText(initial.ColumnCount, initial.ColumnGap)),
            ],
            (_, _, fields) =>
            {
                if (ReadPageSetup(fields, out PageSetupOptions? options) is { } refusal)
                    return refusal;
                Apply(snapshot, original with
                {
                    Width = options!.PaperSize.Width, Height = options.PaperSize.Height,
                    MarginLeft = options.Margins.Left, MarginRight = options.Margins.Right,
                    MarginTop = options.Margins.Top, MarginBottom = options.Margins.Bottom,
                    HeaderDistance = options.HeaderDistance, FooterDistance = options.FooterDistance,
                    ColumnCount = options.ColumnCount, ColumnGap = options.ColumnGap,
                });
                return null;
            });

        void Apply(RichTextDocument document, PageGeometry page)
        {
            if (!sectionOnly)
                editor.ApplyPageStructure(page, document.Sections, document.RunningContent);
            else
            {
                var sections = EditSection(document, index, false, page.ColumnCount, page.ColumnGap,
                    section?.BreakType ?? SectionBreakType.Continuous, section?.PageNumberStart, section?.PageNumberFormat, page);
                editor.ApplyPageStructure(document.PageGeometry, sections, document.RunningContent);
            }
        }
    }

    private static WriterRefusal? ReadPageSetup(string[] fields, out PageSetupOptions? options)
    {
        options = null;
        if (!Numbers(fields[0], 2, out double[] paper) || paper.Any(value => value < 36))
            return new("The paper has two sizes from 36 to 20000, such as 595, 842.", 0);
        if (!Numbers(fields[2], 4, out double[] margins))
            return new("There are four margins, such as 72, 72, 72, 72.", 2);
        if (!Numbers(fields[3], 2, out double[] distances))
            return new("These are two distances, such as 36, 36.", 3);
        if (!Columns(fields[4], out int count, out double gap))
            return new("These are 1 to 16 columns and a gap, such as 2, 18.", 4);

        // The paper is turned to what was chosen, whichever way round its sizes are written.
        bool isLandscape = fields[1] == "landscape";
        double width = isLandscape ? paper.Max() : paper.Min();
        double height = isLandscape ? paper.Min() : paper.Max();
        if (margins[0] + margins[1] >= width || margins[2] + margins[3] >= height)
            return new("The margins leave no room for the text.", 2);
        if (margins[0] + margins[1] + (gap * (count - 1)) >= width)
            return new("The gaps between the columns leave no room for the text.", 4);
        if (distances[0] > margins[2] || distances[1] > margins[3])
            return new("The header and the footer have to be inside the margins.", 3);

        options = new PageSetupOptions(new BSize(width, height),
            new BPageMargins(margins[0], margins[2], margins[1], margins[3]), distances[0], distances[1], count, gap);
        return null;
    }

    private static void ShowSection(UiWindow owner, BSize viewport, UiRichEdit editor, bool split)
    {
        RichTextDocument document = editor.Document;
        int index = document.ParagraphIndexAt(editor.Selection.Start);
        DocumentSection? existing = DocumentSection.Containing(document.Sections, index);
        PageGeometry page = existing?.Page ?? document.PageGeometry ?? PageGeometry.A4;
        ShowForm(owner, viewport, editor, split ? "Insert section break" : "Section properties",
            split ? "The new section starts with the paragraph at the caret." : "This is for the section at the caret.",
            [
                WriterFormField.Choice("Where it starts", split ? "NextPage" : existing?.BreakType.ToString() ?? "Continuous",
                    ("Continuous", "On the same page"), ("NextPage", "On the next page"), ("NextColumn", "In the next column"),
                    ("OddPage", "On the next odd page"), ("EvenPage", "On the next even page")),
                new("Number of columns, and the gap between them in points", PointsText(existing?.ColumnCount ?? page.ColumnCount, existing?.ColumnGap ?? page.ColumnGap)),
                new("Number of its first page, or continue", split ? "continue" : existing?.PageNumberStart?.ToString(CultureInfo.InvariantCulture) ?? "continue"),
                WriterFormField.Choice("Page numbers", existing?.PageNumberFormat?.ToString() ?? "Decimal", [.. NumberFormats]),
            ], (snapshot, selection, fields) =>
            {
                var kind = Enum.Parse<SectionBreakType>(fields[0], true);
                var format = Enum.Parse<ListNumberFormat>(fields[3], true);
                if (!Columns(fields[1], out int columns, out double gap))
                    return new("These are 1 to 16 columns and a gap, such as 2, 18.", 1);
                if (gap * (columns - 1) >= page.ContentWidth)
                    return new("The gaps between the columns leave no room for the text.", 1);
                int? restart = null;
                if (!fields[2].Equals("continue", StringComparison.OrdinalIgnoreCase))
                {
                    if (!int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int start) || start is < 1 or > 1_000_000)
                        return new("The number is a whole one from 1 to 1000000. Continue goes on from the page before.", 2);
                    restart = start;
                }
                if (split && snapshot.Tables.Any(table => index > table.ParagraphIndex && index < table.ParagraphEnd))
                    return new("A section cannot start inside of a table. Put the caret before or after it.");
                IReadOnlyList<DocumentSection> sections = EditSection(snapshot, index, split, columns, gap, kind, restart, format);
                editor.ApplyPageStructure(snapshot.PageGeometry, sections, snapshot.RunningContent);
                return null;
            });
    }

    internal static IReadOnlyList<DocumentSection> EditSection(RichTextDocument document, int index, bool split,
        int columns, double gap, SectionBreakType kind, int? pageNumber, ListNumberFormat? format, PageGeometry? page = null)
    {
        DocumentSection? existing = DocumentSection.Containing(document.Sections, index);
        var sections = document.Sections.Where(section => !ReferenceEquals(section, existing)).ToList();
        int first = existing?.ParagraphIndex ?? sections.Where(section => section.ParagraphEnd <= index)
            .Select(section => section.ParagraphEnd).DefaultIfEmpty(0).Max();
        int end = existing?.ParagraphEnd ?? sections.Where(section => section.ParagraphIndex > index)
            .Select(section => section.ParagraphIndex).DefaultIfEmpty(document.ParagraphCount).Min();
        if (split && index > first)
        {
            sections.Add(CopySection(existing, first, index, existing?.ColumnCount ?? document.PageGeometry?.ColumnCount ?? 1,
                existing?.ColumnGap ?? document.PageGeometry?.ColumnGap ?? 0, existing?.BreakType ?? SectionBreakType.Continuous,
                existing?.PageNumberStart, existing?.PageNumberFormat, preserveEnd: false));
            first = index;
        }
        sections.Add(CopySection(existing, first, end, columns, gap, kind, pageNumber, format, page: page));
        return sections.OrderBy(section => section.ParagraphIndex).ToArray();
    }

    private static DocumentSection CopySection(DocumentSection? original, int start, int end, int columns, double gap,
        SectionBreakType kind, int? pageNumber, ListNumberFormat? format, bool preserveEnd = true, RunningContent? running = null,
        PageGeometry? page = null) =>
        new(start, end - start, columns, gap, page ?? original?.Page, running ?? original?.RunningContent, original?.Background ?? default,
            original?.PageStyles, original?.Hidden ?? false, original?.DontBalanceColumns ?? false, kind,
            original?.LeftIndent ?? 0, original?.RightIndent ?? 0, pageNumber)
        {
            PageNumberFormat = format,
            FootnotesEnding = preserveEnd ? original?.FootnotesEnding ?? [] : [],
            ColumnSeparator = original?.ColumnSeparator ?? false,
        };

    private static void ShowRunningBand(UiWindow owner, BSize viewport, UiRichEdit editor, PageSelection variant, bool header, bool rich)
    {
        RichTextDocument document = editor.Document;
        DocumentSection? section = DocumentSection.Containing(document.Sections, document.ParagraphIndexAt(editor.Selection.Start));
        RunningContent running = section?.RunningContent ?? document.RunningContent;
        RunningContent effective = document.RunningContentFor(section);
        IReadOnlyList<RichTextParagraph> band = header ? effective.Header(variant) : effective.Footer(variant);
        var shapes = header ? effective.HeaderShapes(variant) : effective.FooterShapes(variant);
        var tables = header ? effective.HeaderTables(variant) : effective.FooterTables(variant);
        string title = $"{variant} {(header ? "header" : "footer")}";
        bool complex = band.Count > 1 || band.Any(paragraph => paragraph.Style != ParagraphStyle.Default) ||
            band.SelectMany(paragraph => paragraph.Runs).Any(run =>
            run.Style with { PageField = null, StyleReference = null } != InlineStyle.Default ||
            run.Style.StyleReference is { ParagraphStyle: false } or { FromBottom: true } ||
            run.Style.PageField is not (null or
                { Kind: PageFieldKind.PageNumber, Format: ListNumberFormat.Decimal, Adjust: 0, FollowsPageFormat: true } or
                { Kind: PageFieldKind.PageCount, Format: ListNumberFormat.Decimal, Adjust: 0, FollowsPageFormat: false })) ||
            shapes.Count + tables.Count > 0;
        if (rich || complex)
        {
            ShowRichRunningBand(owner, viewport, editor, title,
                RichTextDocument.FromParagraphs(band).WithShapes(shapes).WithTables(tables),
                updated => ApplyBand(updated.Paragraphs, updated.Shapes, updated.Tables));
            return;
        }
        string template = string.Concat(band.SelectMany(paragraph => BandText(paragraph)));
        ShowForm(owner, viewport, editor, title, (running.IsLinked(variant, header)
                ? "This is the one of the section before. Changed here, it becomes one of its own. " : "") +
                "{page} is the number of the page, {pages} how many there are, and {style:Name} the last text in that style.",
            [new("Text", template)], (snapshot, selection, values) =>
            {
                if (values[0] == template)
                    return null;
                foreach (Match match in Regex.Matches(values[0], @"\{style:([^{}]+)\}"))
                {
                    string name = match.Groups[1].Value.Trim();
                    if (name.Contains('"') || snapshot.FindNamedStyle(name) is null)
                        return new($"There is no paragraph style called “{name}”.", 0);
                }
                IReadOnlyList<RichTextParagraph> paragraphs = values[0].Length == 0 ? [] : [ParseRunningBand(values[0], snapshot)];
                ApplyBand(paragraphs, [], []);
                return null;
            }, keepSpaces: true);

        void ApplyBand(IReadOnlyList<RichTextParagraph> paragraphs, IReadOnlyList<DocumentShape> newShapes, IReadOnlyList<DocumentTable> newTables)
        {
            RunningContent updated = header ? running.WithHeader(variant, paragraphs, newShapes, newTables)
                : running.WithFooter(variant, paragraphs, newShapes, newTables);
            if (variant == PageSelection.First)
                updated = updated.WithDifferentFirstPage(true);
            ApplyRunningContent(editor, document, section, updated);
        }
    }

    private static void ShowRunningLink(UiWindow owner, BSize viewport, UiRichEdit editor) =>
        ShowForm(owner, viewport, editor, "Link header or footer", "A section can use the header or footer of the section before it, or have one of its own.",
            [Pages("default"), HeaderOrFooter,
             WriterFormField.Choice("What it shows", "link", ("link", "The one of the section before"), ("unlink", "One of its own"))],
            (document, selection, values) =>
            {
                var variant = Enum.Parse<PageSelection>(values[0], true);
                bool header = values[1] == "header";
                bool link = values[2] == "link";
                int index = document.ParagraphIndexAt(selection.Start);
                DocumentSection? section = DocumentSection.Containing(document.Sections, index);
                if (section is null || section.ParagraphIndex == 0)
                    return new("There is no section before this one. Put the caret in a later one.");

                RunningContent running = section.RunningContent ?? document.RunningContent;
                if (link == running.IsLinked(variant, header))
                    return null;
                RunningContent resolved = document.RunningContentFor(section);
                if (link)
                {
                    DocumentSection? previous = DocumentSection.Containing(document.Sections, section.ParagraphIndex - 1);
                    resolved = document.RunningContentFor(previous);
                    int count = header ? resolved.Header(variant).Count + resolved.HeaderShapes(variant).Count
                        : resolved.Footer(variant).Count + resolved.FooterShapes(variant).Count;
                    if (count == 0)
                        return new("The section before has none for these pages.", 0);
                }

                RunningContent updated = header ? running.WithHeader(variant, resolved.Header(variant),
                    resolved.HeaderShapes(variant), resolved.HeaderTables(variant)) : running.WithFooter(variant, resolved.Footer(variant),
                    resolved.FooterShapes(variant), resolved.FooterTables(variant));
                if (link)
                    updated = updated.WithLink(variant, header);
                if (variant == PageSelection.First)
                    updated = updated.WithDifferentFirstPage(true);
                ApplyRunningContent(editor, document, section, updated);
                return null;
            });

    private static void ApplyRunningContent(UiRichEdit editor, RichTextDocument document, DocumentSection? section, RunningContent updated)
    {
        if (section is null)
            editor.ApplyPageStructure(document.PageGeometry, document.Sections, updated);
        else
            editor.ApplyPageStructure(document.PageGeometry, document.Sections.Select(item => ReferenceEquals(item, section)
                ? CopySection(section, section.ParagraphIndex, section.ParagraphEnd, section.ColumnCount, section.ColumnGap,
                    section.BreakType, section.PageNumberStart, section.PageNumberFormat, running: updated)
                : item).ToArray(), document.RunningContent);
    }

    private static void ShowRichRunningBand(UiWindow owner, BSize viewport, UiRichEdit body, string title,
        RichTextDocument band, Action<RichTextDocument> apply)
    {
        RichTextDocument before = body.Document;
        RichTextRange selection = body.Selection;
        var input = new StandardRichEdit { Document = band, PaddingX = 12, PaddingY = 8 };
        if (body is StandardRichEdit rich)
            input.Font = rich.Font;
        StandardDialog dialog = WriterDialogs.Create(title);
        WriterForm form = null!;
        form = new WriterForm("", "", [("Text", input)], [Button("Apply", Submit), Button("Cancel", () => dialog.Cancel())],
            Format("Bold", RichEditCommand.Bold), Format("Italic", RichEditCommand.Italic), Format("Underline", RichEditCommand.Underline));
        WriterDialogs.Show(dialog, form, owner, viewport, height: 350);

        StandardButton Format(string name, RichEditCommand command) => Button(name, () =>
        {
            input.ExecuteCommand(command);
            input.Session?.SetFocus(input);
        });

        void Submit()
        {
            if (!ReferenceEquals(before, body.Document) || selection != body.Selection)
            {
                form.Refuse(Changed);
                return;
            }

            if (!ReferenceEquals(band, input.Document))
                apply(input.Document);
            dialog.Accept();
        }
    }

    private static IEnumerable<string> BandText(RichTextParagraph paragraph)
    {
        int offset = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            yield return run.Style.PageField?.Kind switch
            {
                PageFieldKind.PageNumber => "{page}",
                PageFieldKind.PageCount => "{pages}",
                _ => run.Style.StyleReference is { } reference
                    ? "{style:" + reference.StyleName + "}"
                    : paragraph.Text.Substring(offset, run.Length),
            };
            offset += run.Length;
        }
    }

    internal static RichTextParagraph ParseRunningBand(string text, RichTextDocument? document = null)
    {
        RichTextParagraph paragraph = RichTextParagraph.Empty;
        foreach (string part in Regex.Split(text, @"(\{pages?\}|\{style:[^{}]+\})"))
        {
            PageField? field = part switch
            {
                "{page}" => new PageField(PageFieldKind.PageNumber) { FollowsPageFormat = true },
                "{pages}" => new PageField(PageFieldKind.PageCount),
                _ => null,
            };
            NamedParagraphStyle? namedStyle = part.StartsWith("{style:", StringComparison.Ordinal)
                ? document?.FindNamedStyle(part[7..^1].Trim()) : null;
            var reference = namedStyle is null ? null : new StyleReferenceField(namedStyle.Name) { ParagraphStyle = true };
            string value = reference is not null
                ? reference.Text(document!.Paragraphs, (0, 0), (document.ParagraphCount, 0)) ?? namedStyle!.Name
                : field is not null ? "1" : part;
            paragraph = paragraph.InsertText(paragraph.Length, value, new InlineStyle { PageField = field, StyleReference = reference });
        }
        return paragraph;
    }

    private static void ShowPagination(UiWindow owner, BSize viewport, UiRichEdit editor) =>
        ShowForm(owner, viewport, editor, "Paragraph pagination", "What is unchanged or empty stays as it is in each paragraph.",
            [
                WriterFormField.YesOrNo("Keep on one page with the next paragraph"),
                WriterFormField.YesOrNo("Keep its lines on one page"),
                new("Fewest lines at the top and the bottom of a page, such as 2, 2, or default", ""),
                WriterFormField.Choice("Starts on", "", ("", "Unchanged"), ("none", "The same page"), ("page", "A new page"),
                    ("column", "A new column"), ("soft", "A new page, as last laid out")),
            ],
            (document, selection, fields) =>
            {
                _ = Flag(fields[0], out bool? keepNext);
                _ = Flag(fields[1], out bool? keepTogether);
                bool setLines = fields[2].Length > 0;
                int? widow = null, orphan = null;
                if (setLines && !fields[2].Equals("default", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Numbers(fields[2], 2, out double[] counts) || counts.Any(value => value > 20 || value != Math.Truncate(value)))
                        return new("These are two whole numbers from 0 to 20, such as 2, 2, or default.", 2);
                    widow = (int)counts[0];
                    orphan = (int)counts[1];
                }

                string before = fields[3];
                if (before == "soft")
                {
                    int first = document.ParagraphIndexAt(selection.Start);
                    int last = document.ParagraphIndexAt(selection.End);
                    if (first == 0 || Enumerable.Range(first, last - first + 1).Any(index =>
                        document.Paragraphs[index].Length == 0 ||
                        document.Tables.Any(table => index >= table.ParagraphIndex && index < table.ParagraphEnd &&
                            !table.CanAnchorSoftBreak(index)) ||
                        DocumentSection.Containing(document.Sections, index)?.Hidden == true))
                        return new("A page can only start with a paragraph that has text, or with the first one of a table row.", 3);
                }
                var delta = new ParagraphStyleDelta
                {
                    KeepWithNext = keepNext, KeepTogether = keepTogether, SetLineCounts = setLines,
                    WidowLines = widow, OrphanLines = orphan, PageBreakBefore = before == "" ? null : before == "page",
                    ColumnBreakBefore = before == "" ? null : before == "column",
                    SoftPageBreak = before is "" ? null : before == "soft",
                };
                if (delta != default)
                    editor.ApplyParagraphStyleRange(selection, delta, selection);
                return null;
            });

    private static string PointsText(params double[] numbers) =>
        string.Join(", ", numbers.Select(number => number.ToString("0.###", CultureInfo.InvariantCulture)));

    private static bool Numbers(string text, int count, out double[] values)
    {
        string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
        values = new double[count];
        if (parts.Length != count)
            return false;
        for (int index = 0; index < count; index++)
        {
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out values[index]) ||
                !double.IsFinite(values[index]) || values[index] is < 0 or > 20000)
                return false;
        }
        return true;
    }

    private static bool Columns(string text, out int count, out double gap)
    {
        count = 1;
        gap = 0;
        if (!Numbers(text, 2, out double[] values) || values[0] is < 1 or > 16 || values[0] != Math.Truncate(values[0]))
            return false;
        count = (int)values[0];
        gap = values[1];
        return true;
    }

    private static bool Flag(string value, out bool? result)
    {
        result = value.ToLowerInvariant() switch { "yes" => true, "no" => false, _ => null };
        return result.HasValue || value == "";
    }
}
