using System;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.UI.RichEdit;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    private static void ShowCellProperties(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterTables.At(editor.Document, editor.Selection.Focus) is not { } at)
            return;
        ShowForm(owner, viewport, editor, "Cell properties", "What is unchanged or empty stays as it is in each cell.",
            [
                new("Padding at the left, top, right and bottom in points, or inherit", ""),
                WriterFormField.Choice("Text stands", "", ("", "Unchanged"), ("Top", "At the top"), ("Center", "In the middle"), ("Bottom", "At the bottom")),
                new("Shading, such as #FFF2CC, or none", ""),
            ],
            (document, selection, values) =>
            {
                bool setPadding = values[0].Length > 0;
                TableCellPadding? padding = null;
                if (setPadding && !values[0].Equals("inherit", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Numbers(values[0], 4, out double[] points) || points.Any(value => value > 200))
                        return new("The padding is four numbers from 0 to 200, such as 5, 2, 5, 2, or inherit.", 0);
                    padding = new TableCellPadding(points[0], points[1], points[2], points[3]);
                }

                CellVerticalAlignment? alignment = values[1].Length > 0 ? Enum.Parse<CellVerticalAlignment>(values[1], true) : null;
                BColor? shading = null;
                if (values[2].Length > 0)
                {
                    if (!TryTableColor(values[2], out BColor color))
                        return new("The shading is # and six digits, such as #FFF2CC, or none.", 2);
                    shading = color;
                }

                if (!setPadding && alignment is null && shading is null)
                    return null;
                var cells = WriterTableFormatting.SelectedCells(document, selection, at);
                var updated = WriterTableFormatting.Update(document, at.Table, table =>
                    WriterTableFormatting.FormatCells(table, cells, cell => WriterTableFormatting.CopyCell(cell,
                        padding: padding, setPadding: setPadding, alignment: alignment, shading: shading)));
                editor.ApplyDocumentEdit(document, updated, selection);
                return null;
            });
    }

    private static void ShowCellBorders(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterTables.At(editor.Document, editor.Selection.Focus) is not { } at)
            return;
        ShowForm(owner, viewport, editor, "Cell borders", "",
            [
                WriterFormField.Choice("Edge", "all", ("all", "All four"), ("left", "Left"), ("top", "Top"), ("right", "Right"), ("bottom", "Bottom")),
                WriterFormField.Choice("Line", "Solid", ("Solid", "Solid"), ("Dashed", "Dashed"), ("Dotted", "Dotted"), ("Double", "Double"),
                    ("Groove", "Groove"), ("Ridge", "Ridge"), ("Inset", "Inset"), ("Outset", "Outset"), ("None", "None")),
                new("Width in points", "0.5"), new("Color, such as #000000", "#000000"),
            ],
            (document, selection, values) =>
            {
                string edge = values[0];
                var style = Enum.Parse<TableBorderStyle>(values[1], true);
                if (!double.TryParse(values[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double width) ||
                    !double.IsFinite(width) || width < 0 || width > 20 || style != TableBorderStyle.None && width == 0)
                    return new("The width is a number above 0 and up to 20.", 2);
                if (!WriterCharacterFormatting.TryParseColor(values[3], out BColor color))
                    return new("The color is # and six digits, such as #000000.", 3);
                var border = style == TableBorderStyle.None ? TableBorder.None : new TableBorder(color, width, style);
                var cells = WriterTableFormatting.SelectedCells(document, selection, at);
                var updated = WriterTableFormatting.Update(document, at.Table, table =>
                    WriterTableFormatting.FormatCells(table, cells, cell =>
                    {
                        CellBorders borders = edge switch
                        {
                            "left" => cell.Borders with { Left = border },
                            "right" => cell.Borders with { Right = border },
                            "top" => cell.Borders with { Top = border },
                            "bottom" => cell.Borders with { Bottom = border },
                            _ => cell.Borders with { Left = border, Right = border, Top = border, Bottom = border },
                        };
                        return WriterTableFormatting.CopyCell(cell, borders: borders);
                    }));
                editor.ApplyDocumentEdit(document, updated, selection);
                return null;
            });
    }

    private static void ShowTableProperties(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterTables.At(editor.Document, editor.Selection.Focus) is not { } at)
            return;
        var table = at.Table;
        string width = table.WidthPercent is { } percent ? PointsText(percent) + " percent"
            : table.PreferredWidth is { } points ? PointsText(points) + " points" : "auto";
        ShowForm(owner, viewport, editor, "Table properties", "",
            [
                new("Width, such as 300 points, 80 percent or auto", width),
                WriterFormField.Choice("Position", table.Alignment.ToString(), ("Start", "At the left"), ("Center", "In the middle"), ("End", "At the right")),
                WriterFormField.YesOrNo("Fit the columns to what is in them", table.AutoFit),
                new("Indent at the left in points", PointsText(table.LeftIndent)),
                WriterFormField.YesOrNo("Keep the table on one page", table.KeepTogether),
            ],
            (document, selection, values) =>
            {
                double? preferred = null, percentage = null;
                if (!EqualsText(values[0], "auto"))
                {
                    string[] words = Words(values[0].Replace("%", " percent"));
                    bool isPercent = words.Length == 2 && EqualsText(words[1], "percent");
                    if (words.Length != 2 || !isPercent && !EqualsText(words[1], "points") ||
                        !double.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double amount) ||
                        !double.IsFinite(amount) || amount <= 0 || amount > (isPercent ? 100 : 2000))
                        return new("The width is up to 2000 points, up to 100 percent, or auto, such as 80 percent.", 0);
                    if (isPercent)
                        percentage = amount;
                    else
                        preferred = amount;
                }

                if (!Numbers(values[3], 1, out double[] indent) || indent[0] > 1000)
                    return new("The indent is a number from 0 to 1000.", 3);
                var alignment = Enum.Parse<TableAlignment>(values[1], true);
                _ = Flag(values[2], out bool? autoFit);
                _ = Flag(values[4], out bool? keep);
                var updated = WriterTableFormatting.Update(document, table, current => WriterTableFormatting.CopyTable(current,
                    preferredWidth: preferred, widthPercent: percentage, setWidth: true, alignment: alignment,
                    autoFit: autoFit, leftIndent: indent[0], keepTogether: keep));
                editor.ApplyDocumentEdit(document, updated, selection);
                return null;
            });
    }

    private static void ShowTableRowProperties(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterTables.At(editor.Document, editor.Selection.Focus) is not { } at)
            return;
        var row = at.Table.Rows[at.Row];
        int headers = at.Table.Rows.TakeWhile(item => item.IsHeader).Count();
        ShowForm(owner, viewport, editor, "Row properties", "",
            [
                new("Rows at the top that repeat on every page", headers.ToString(CultureInfo.InvariantCulture)),
                WriterFormField.YesOrNo("This row may go on to the next page", row.CanSplit),
                WriterFormField.YesOrNo("Keep this row on one page with the next", row.KeepWithNext),
            ],
            (document, selection, values) =>
            {
                if (!int.TryParse(values[0], out int count) || count < 0 || count > at.Table.Rows.Count)
                    return new($"That is a number from 0 to {at.Table.Rows.Count}, as many as the table has rows.", 0);
                if (at.Grid.DistinctCells.Any(cell => at.Grid.GetCellRange(cell) is { } span &&
                    span.StartRow < count && span.StartRow + span.RowSpan > count))
                    return new("Merged cells reach across that line. Count all of their rows, or none.", 0);
                _ = Flag(values[1], out bool? split);
                _ = Flag(values[2], out bool? keep);
                var updated = WriterTableFormatting.Update(document, at.Table, table =>
                    WriterTableFormatting.CopyTable(table, table.Rows.Select((item, index) =>
                        WriterTableFormatting.CopyRow(item, header: index < count, canSplit: index == at.Row ? split : null,
                            keepWithNext: index == at.Row ? keep : null)).ToArray()));
                editor.ApplyDocumentEdit(document, updated, selection);
                return null;
            });
    }

    private static bool TryTableColor(string text, out BColor color)
    {
        color = BColor.Empty;
        return text.Equals("none", StringComparison.OrdinalIgnoreCase) || WriterCharacterFormatting.TryParseColor(text, out color);
    }
}
