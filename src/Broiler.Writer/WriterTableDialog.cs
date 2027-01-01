using System;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    internal static UiMenuItem CreateTableMenu(WriterCommands dispatcher, UiRichEdit editor,
        Func<UiWindow> owner, Func<BSize> viewport, Action<Action> dispatch)
    {
        var menu = new UiMenuItem("table", "Table") { AccessKey = 'T' };
        Add("insert", "Insert table...", ShowInsert, () => Editable() && Current() is null);
        Add("delete-table", "Delete table", () => Modify("delete-table"), CanEdit);
        menu.Children.Add(new UiMenuItem("rows-separator", "") { IsSeparator = true });
        Add("insert-row", "Insert row below", () => Modify("insert-row"), Regular);
        Add("delete-row", "Delete row", () => Modify("delete-row"), Regular);
        menu.Children.Add(new UiMenuItem("columns-separator", "") { IsSeparator = true });
        Add("insert-column", "Insert column to the right", () => Modify("insert-column"), Regular);
        Add("delete-column", "Delete column", () => Modify("delete-column"), Regular);
        menu.Children.Add(new UiMenuItem("navigation-separator", "") { IsSeparator = true });
        Add("previous-cell", "Previous cell", () => WriterTables.Navigate(editor, -1), HasCell);
        Add("next-cell", "Next cell", () => WriterTables.Navigate(editor, 1), HasCell);
        menu.Children.Add(new UiMenuItem("selection-separator", "") { IsSeparator = true });
        Add("select-cell", "Select cell content", () => Select("cell"), HasCell);
        Add("select-row", "Select row content", () => Select("row"), HasCell);
        Add("select-table", "Select table content", () => Select("table"), HasCell);
        menu.Children.Add(new UiMenuItem("merge-separator", "") { IsSeparator = true });
        Add("merge", "Merge cells...", ShowMerge, Regular);
        Add("split", "Split merged cell", () => Modify("split"), () => CanEdit() &&
            Current() is { Cell: { } cell } && (cell.ColumnSpan > 1 || cell.RowSpan > 1));
        menu.Children.Add(new UiMenuItem("size-separator", "") { IsSeparator = true });
        Add("column-width", "Column width...", () => ShowSize("column-width", "Column width", 60), () => Editable() && HasCell());
        Add("row-height", "Row height...", () => ShowSize("row-height", "Row height", 0), () => Editable() && HasCell());
        menu.Children.Add(new UiMenuItem("properties-separator", "") { IsSeparator = true });
        Add("cell-properties", "Cell properties...", () => ShowCellProperties(owner(), viewport(), editor), () => Editable() && HasCell());
        Add("cell-borders", "Cell borders...", () => ShowCellBorders(owner(), viewport(), editor), () => Editable() && HasCell());
        Add("properties", "Table properties...", () => ShowTableProperties(owner(), viewport(), editor), () => Editable() && HasCell());
        Add("row-properties", "Row properties...", () => ShowTableRowProperties(owner(), viewport(), editor), () => Editable() && HasCell());
        return menu;

        bool Editable() => editor.IsEnabled && !editor.IsReadOnly;
        WriterTables.Location? Current() => WriterTables.At(editor.Document, editor.Selection.Focus);
        bool HasCell() => Current() is not null;
        bool CanEdit() => Editable() && Current() is { } at && WriterTables.CanEdit(editor.Document, at);
        bool Regular() => CanEdit() && Current() is { } at && WriterTables.IsRegular(at);

        void Add(string key, string label, Action action, Func<bool> enabled)
        {
            string command = "table." + key;
            menu.Children.Add(new UiMenuItem(command, label) { CommandName = command });
            dispatcher.Add(new StandardCommand(command, () => dispatch(action), enabled));
        }

        void ShowInsert() => ShowForm(owner(), viewport(), editor, "Insert table", "The table goes after the paragraph at the caret.",
            [new("Rows", "2"), new("Columns", "2")], (document, selection, values) =>
            {
                if (!int.TryParse(values[0], out int rows) || rows is < 1 or > 100)
                    return new("A table has 1 to 100 rows.", 0);
                if (!int.TryParse(values[1], out int columns) || columns is < 1 or > 32)
                    return new("A table has 1 to 32 columns.", 1);
                if (WriterTables.At(document, selection.Focus) is not null)
                    return new("Put the caret outside of this table first.");
                Apply(document, WriterTables.Insert(document, document.ParagraphIndexAt(selection.Focus), rows, columns));
                return null;
            });

        void Select(string kind)
        {
            if (Current() is not { } at)
                return;
            RichTextDocument document = editor.Document;
            var cells = kind switch
            {
                "table" => at.Grid.DistinctCells,
                "row" => at.Grid.DistinctCells.Where(cell => at.Grid.GetCellRange(cell) is { } range &&
                    range.StartRow <= at.Row && range.StartRow + range.RowSpan > at.Row).ToArray(),
                _ => new[] { at.Cell },
            };
            int first = cells.Min(cell => cell.ParagraphIndex);
            int last = cells.Max(cell => cell.ParagraphEnd) - 1;
            editor.Selection = new RichTextRange(document.PositionAt(first, 0),
                document.ParagraphEnd(document.PositionAt(last, 0)));
            editor.Session?.SetFocus(editor);
        }

        void ShowMerge()
        {
            if (Current() is not { } at)
                return;
            var anchor = WriterTables.At(editor.Document, editor.Selection.Anchor);
            int row = ReferenceEquals(anchor?.Table, at.Table) ? Math.Min(anchor!.Row, at.Row) : at.Row;
            int col = ReferenceEquals(anchor?.Table, at.Table) ? Math.Min(anchor!.Column, at.Column) : at.Column;
            int rows = ReferenceEquals(anchor?.Table, at.Table) ? Math.Abs(anchor!.Row - at.Row) + 1 : 1;
            int cols = ReferenceEquals(anchor?.Table, at.Table) ? Math.Abs(anchor!.Column - at.Column) + 1 : Math.Min(2, at.Grid.ColumnCount - col);
            int rowsLeft = at.Grid.RowCount - row, columnsLeft = at.Grid.ColumnCount - col;
            ShowForm(owner(), viewport(), editor, "Merge cells", "The cells are counted down and to the right from the first one selected.",
                [new("Rows to merge", rows.ToString(CultureInfo.InvariantCulture)), new("Columns to merge", cols.ToString(CultureInfo.InvariantCulture))],
                (document, selection, values) =>
                {
                    if (!int.TryParse(values[0], out int height) || height < 1 || height > rowsLeft)
                        return new(rowsLeft == 1 ? "There is only this row." : $"There are 1 to {rowsLeft} rows from here.", 0);
                    if (!int.TryParse(values[1], out int width) || width < 1 || width > columnsLeft)
                        return new(columnsLeft == 1 ? "There is only this column." : $"There are 1 to {columnsLeft} columns from here.", 1);
                    if (height == 1 && width == 1)
                        return new("That is one cell. It takes two to merge.", 1);
                    if (at.Table.Rows.Skip(row).Take(height).Select(item => item.IsHeader).Distinct().Count() > 1)
                        return new("Rows that repeat on every page cannot be merged with others.", 0);
                    var first = at with { Cell = at.Grid.GetCellAt(row, col)!, Row = row, Column = col };
                    var last = at with { Row = row + height - 1, Column = col + width - 1 };
                    Apply(document, WriterTables.Modify(document, first, "merge", endpoint: last));
                    return null;
                });
        }

        void ShowSize(string command, string title, double fallback)
        {
            if (Current() is not { } at)
                return;
            bool isRow = command == "row-height";
            double current = isRow ? at.Table.Rows[at.Row].MinHeight
                : at.Column < at.Table.ColumnWidths.Count ? at.Table.ColumnWidths[at.Column] : fallback;
            WriterFormField[] fields = [new(title + " in points", current.ToString(CultureInfo.InvariantCulture))];
            if (isRow)
                fields = [.. fields, WriterFormField.Choice("The row is", at.Table.Rows[at.Row].ExactHeight ? "exact" : "minimum",
                    ("minimum", "At least that high"), ("exact", "Exactly that high"))];
            ShowForm(owner(), viewport(), editor, title, "", fields, (document, selection, values) =>
                {
                    string rule = isRow ? values[1] : "minimum";
                    double least = isRow && rule == "minimum" ? 0 : 1;
                    if (!double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double size) ||
                        !double.IsFinite(size) || size < least || size > 2000)
                        return new($"That is a number from {least.ToString(CultureInfo.InvariantCulture)} to 2000.", 0);
                    var updated = WriterTableFormatting.Update(document, at.Table, table =>
                        isRow ? WriterTableFormatting.CopyTable(table, table.Rows.Select((row, index) => index == at.Row
                            ? WriterTableFormatting.CopyRow(row, height: size, exactHeight: rule == "exact") : row).ToArray())
                        : WriterTableFormatting.CopyTable(table, widths: Enumerable.Range(0, at.Grid.ColumnCount)
                            .Select(index => index == at.Column ? size : index < table.ColumnWidths.Count ? table.ColumnWidths[index] : 60).ToArray()));
                    editor.ApplyDocumentEdit(document, updated, selection);
                    return null;
                });
        }

        void Modify(string command)
        {
            var document = editor.Document;
            if (CanEdit() && Current() is { } at)
                Apply(document, WriterTables.Modify(document, at, command));
        }

        void Apply(RichTextDocument original, (RichTextDocument Document, int Caret) edit) =>
            editor.ApplyDocumentEdit(original, edit.Document, RichTextRange.Caret(edit.Document.PositionAt(edit.Caret, 0)));
    }
}
