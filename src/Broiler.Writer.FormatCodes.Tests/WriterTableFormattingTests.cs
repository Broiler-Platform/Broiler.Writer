using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

public sealed class WriterTableFormattingTests
{
    [Fact]
    public void Properties_Apply_To_Selected_Cells_With_Undo_And_Docx_Odt_Roundtrip()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        var table = new DocumentTable(0, 4,
            [new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
             new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)])], [100, 100]);
        app.Editor.Document = RichTextDocument.FromPlainText("A\nB\nC\nD").WithTables([table]);
        app.Editor.Selection = new(app.Document.PositionAt(0, 0), app.Document.PositionAt(1, 1));
        var original = app.Document;
        Submit(app, "cell-properties", "5, 6, 7, 8", "bottom", "#123456");
        Submit(app, "cell-borders", "all", "double", "2", "#654321");
        var formatted = app.Document;
        foreach (var cell in formatted.Tables[0].Rows[0].Cells)
        {
            Assert.Equal(new TableCellPadding(5, 6, 7, 8), cell.Padding);
            Assert.Equal(CellVerticalAlignment.Bottom, cell.VerticalAlignment);
            Assert.Equal(new BColor(0x12, 0x34, 0x56), cell.Shading);
            Assert.Equal(TableBorderStyle.Double, cell.Borders.Left.Style);
            Assert.Equal(2, cell.Borders.Right.Width);
        }
        Assert.Null(formatted.Tables[0].Rows[1].Cells[0].Padding);
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("edit.undo"));
        Assert.Equal(TableBorder.None, app.Document.Tables[0].Rows[0].Cells[0].Borders.Left);
        Assert.True(app.Menu.CommandDispatcher.TryExecute("edit.undo"));
        Assert.Same(original, app.Document);
        Assert.True(app.Menu.CommandDispatcher.TryExecute("edit.redo"));
        Assert.True(app.Menu.CommandDispatcher.TryExecute("edit.redo"));
        Submit(app, "properties", "percent, 75", "center", "yes", "12", "yes");
        Submit(app, "row-properties", "1", "no", "yes");
        foreach (var codec in new Broiler.Documents.DocumentCodec[]
                 { new Broiler.Documents.Docx.DocxDocumentCodec(), new Broiler.Documents.Odt.OdtDocumentCodec() })
        {
            using var stream = new MemoryStream();
            codec.Write(app.Document, stream);
            stream.Position = 0;
            var restored = codec.Read(stream).Document;
            Assert.Equal(app.Document.PlainText, restored.PlainText);
            var reopened = Assert.Single(restored.Tables);
            Assert.Equal(75, reopened.WidthPercent);
            Assert.Equal(TableAlignment.Center, reopened.Alignment);
            if (codec is Broiler.Documents.Docx.DocxDocumentCodec)
                Assert.True(reopened.Rows[0].IsHeader);
            else if (!reopened.Rows[0].IsHeader)
                Assert.Contains("row behavior", WriterTables.DescribeFirstSaveChange(app.Document, restored));
            Assert.False(reopened.Rows[1].IsHeader);
            Assert.False(reopened.Rows[0].CanSplit);
            var cell = reopened.Rows[0].Cells[0];
            Assert.Equal(new TableCellPadding(5, 6, 7, 8), cell.Padding);
            Assert.Equal(CellVerticalAlignment.Bottom, cell.VerticalAlignment);
            Assert.Equal(TableBorderStyle.Double, cell.Borders.Top.Style);
            Assert.Equal(new BColor(0x12, 0x34, 0x56), cell.Shading);
        }
    }

    [Fact]
    public void Nested_Sizing_And_Formatting_Preserve_Parent_And_Text()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        var nested = new DocumentTable(1, 1, [new TableRow([new TableCell(1, 1, 0)])], [50]);
        var parent = new DocumentTable(0, 3, [new TableRow([new TableCell(0, 3, 0, tables: [nested])])], [200]);
        app.Editor.Document = RichTextDocument.FromPlainText("Before\nInside\nAfter").WithTables([parent]);
        app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(1, 0));
        var original = app.Document;
        Submit(app, "properties", "points, 80", "end", "no", "4", "no");
        Submit(app, "column-width", "70");
        Submit(app, "row-height", "18", "exact");
        Submit(app, "cell-properties", "3, 4, 5, 6", "center", "none");
        var changed = Assert.Single(app.Document.Tables[0].Rows[0].Cells[0].Tables);
        Assert.Equal(80, changed.PreferredWidth);
        Assert.Equal(70, Assert.Single(changed.ColumnWidths));
        Assert.Equal(18, changed.Rows[0].MinHeight);
        Assert.True(changed.Rows[0].ExactHeight);
        Assert.Equal(CellVerticalAlignment.Center, changed.Rows[0].Cells[0].VerticalAlignment);
        Assert.Equal(parent.ColumnWidths, app.Document.Tables[0].ColumnWidths);
        Assert.Equal(original.PlainText, app.Document.PlainText);
        for (int index = 0; index < 4; index++)
            Assert.True(app.Menu.CommandDispatcher!.TryExecute("edit.undo"));
        Assert.Same(original, app.Document);
    }

    [Fact]
    public void Header_Control_Repeats_In_Page_Layout_And_Print()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        const int count = 30;
        app.Editor.Document = RichTextDocument.FromParagraphs(Enumerable.Range(0, count)
                .Select(index => RichTextParagraph.Plain(index == 0 ? "Repeated heading" : "Body row " + index)))
            .WithPageGeometry(PageGeometry.A4)
            .WithTables([new DocumentTable(0, count, Enumerable.Range(0, count)
                .Select(index => new TableRow([new TableCell(index, 1, 0)], minHeight: 60)).ToArray(), [300])]);
        Submit(app, "row-properties", "1", "no", "no");
        using var print = WriterPageLayout.CreatePaginator(app.Editor.Font.FamilyName).Paginate(app.Document,
            Broiler.Documents.Pagination.DocumentPaginator.PreferredSetup(app.Document), TestContext.Current.CancellationToken);
        Assert.True(print.PageCount > 1);
        for (int index = 0; index < print.PageCount; index++)
            Assert.Contains("Repeated heading", string.Concat(print.GetPage(index).Commands.OfType<BRenderCommand.DrawText>()
                .Select(command => command.Text.Text)));
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("view.page-layout"));
        var dialog = Assert.IsType<StandardDialog>(app.Session.ModalElement);
        var preview = Assert.Single(Assert.Single(dialog.Children).Children.OfType<Broiler.UI.PrintPreview.Standard.StandardPrintPreview>());
        Assert.Equal(print.PageCount, preview.PageCount);
    }

    [Fact]
    public void Formatting_Save_Review_Reports_Lost_Cell_And_Nested_Settings()
    {
        var nested = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)])], [50]);
        var outer = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0, tables: [nested])])], [100]);
        var original = RichTextDocument.FromPlainText("Cell").WithTables([outer]);
        var changed = WriterTableFormatting.Update(original, nested, table => WriterTableFormatting.CopyTable(table, alignment: TableAlignment.End));
        Assert.Contains("formatting", WriterTables.DescribeFirstSaveChange(original, changed));
        var padded = WriterTableFormatting.Update(original, outer, table => WriterTableFormatting.FormatCells(table,
            [table.Rows[0].Cells[0]], cell => WriterTableFormatting.CopyCell(cell, padding: new(10, 20, 30, 40), setPadding: true)));
        Assert.Contains("formatting", WriterTables.DescribeFirstSaveChange(original, padded));
        Assert.Null(WriterTables.DescribeFirstSaveChange(original, original));
    }

    [Fact]
    public void Structural_Edits_Preserve_Header_Groups_And_Reject_Merges_Into_Body_Rows()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.Document = RichTextDocument.FromPlainText("Header one\nHeader two\nBody").WithTables([
            new DocumentTable(0, 3, [
                new TableRow([new TableCell(0, 1, 0, padding: new(5, 6, 7, 8))], isHeader: true, minHeight: 30, exactHeight: true),
                new TableRow([new TableCell(1, 1, 0)], isHeader: true),
                new TableRow([new TableCell(2, 1, 0)])], [100], alignment: TableAlignment.Center)]);
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table.insert-row"));
        var table = Assert.Single(app.Document.Tables);
        Assert.Equal(new[] { true, true, true, false }, table.Rows.Select(row => row.IsHeader));
        Assert.Equal(TableAlignment.Center, table.Alignment);
        Assert.True(table.Rows[0].ExactHeight);
        Assert.Equal(new TableCellPadding(5, 6, 7, 8), table.Rows[0].Cells[0].Padding);
        app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(2, 0));
        var before = app.Document;
        Assert.True(app.Menu.CommandDispatcher.TryExecute("table.merge"));
        Fill(app, "2", "1");
        Assert.NotNull(app.Session.ModalElement);
        Assert.Same(before, app.Document);
    }

    [Fact]
    public void Repeated_Header_Boundary_Cannot_Cut_A_Rowspan()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.Document = RichTextDocument.FromPlainText("Merged\nRight\nBelow").WithTables([
            new DocumentTable(0, 3, [new TableRow([new TableCell(0, 1, 0, rowSpan: 2), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 1)])], [100, 100])]);
        var original = app.Document;
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table.row-properties"));
        Fill(app, "1", "yes", "no");
        Assert.NotNull(app.Session.ModalElement);
        Assert.Same(original, app.Document);
        Fill(app, "2", "yes", "no");
        Assert.Null(app.Session.ModalElement);
        Assert.All(app.Document.Tables[0].Rows, row => Assert.True(row.IsHeader));
    }

    [Fact]
    public void A_New_Table_Has_A_Thin_Line_Around_Every_Cell_And_Is_One_Undo_Step()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.SetPlainText("Before\nAfter");
        var original = app.Document;
        Submit(app, "insert", "2", "3");
        var inserted = app.Document;
        Assert.Equal(6, Cells(inserted).Length);
        Assert.All(Cells(inserted), cell => Assert.Equal(ThinLines, cell.Borders));
        Undo(app);
        Assert.Same(original, app.Document);
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("edit.redo"));
        Assert.Same(inserted, app.Document);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_New_Table_Can_Be_Seen_With_And_Without_Pages(bool continuous)
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        if (continuous)
            Assert.True(app.Menu.CommandDispatcher!.TryExecute("view.pagination"));
        app.Editor.SetPlainText("Before");
        Assert.Equal(0, LinesAcross());
        Submit(app, "insert", "2", "3");
        // Over, between and under the two rows.
        Assert.Equal(3, LinesAcross());

        int LinesAcross() => app.RenderFrame().Commands.OfType<BRenderCommand.FillRect>()
            .Where(fill => fill.Color == BColor.Black && fill.Rect.Height < 1 && fill.Rect.Width > 50)
            .Select(fill => Math.Round(fill.Rect.Top)).Distinct().Count();
    }

    // Every cell looks different, and the letters say which one the cells look like afterwards.
    [Theory]
    [InlineData("insert-row", 0, 'A', "AB AB CD")]
    [InlineData("insert-row", 0, 'D', "AB CD CD")]
    [InlineData("insert-column", 0, 'A', "AAB CCD")]
    [InlineData("insert-column", 0, 'D', "ABB CDD")]
    // Under the heading the body begins. Between two rows of a heading it goes on.
    [InlineData("insert-row", 1, 'A', "AB CD CD")]
    [InlineData("insert-row", 2, 'A', "AB AB CD")]
    [InlineData("insert-row", 2, 'D', "AB CD CD")]
    public void Added_Cells_Look_Like_Those_Beside_Them(string command, int headers, char caret, string expected)
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.Document = FourLooks(headers);
        app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(caret - 'A', 0));
        var original = app.Document;
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table." + command));
        Assert.Equal(expected, Looks(app.Document, original));
        Undo(app);
        Assert.Same(original, app.Document);
    }

    [Fact]
    public void Split_Cells_Look_Like_The_Merged_One()
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.Document = FourLooks(headers: 0);
        app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(0, 0));
        var original = app.Document;
        Submit(app, "merge", "2", "2");
        var merged = app.Document;
        Assert.Single(merged.Tables[0].Rows[0].Cells);
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table.split"));
        Assert.Equal("AA AA", Looks(app.Document, original));
        Undo(app);
        Assert.Same(merged, app.Document);
    }

    [Fact]
    public void A_Diagonal_Line_Stays_In_Its_Cell()
    {
        var line = new TableBorder(BColor.Black, 1);
        var table = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0,
            borders: CellBorders.All(line) with { DiagonalDown = line, DiagonalUp = line })])], [60]);
        var document = RichTextDocument.FromPlainText("Crossed out").WithTables([table]);
        foreach (string command in new[] { "insert-row", "insert-column" })
        {
            var changed = WriterTables.Modify(document, WriterTables.At(document, RichTextDocument.Start)!, command).Document;
            Assert.Equal([table.Rows[0].Cells[0].Borders, CellBorders.All(line)], Cells(changed).Select(cell => cell.Borders));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Table_Keeps_Its_Lines_Or_Has_None_Through_Edits_And_Docx_Odt_Roundtrip(bool lines)
    {
        using var host = new WriterUiHost(() => new BSize(1200, 800), () => 1, () => { }, _ => { });
        using var app = new WriterApp(host, () => { });
        app.Editor.SetPlainText("Before");
        Submit(app, "insert", "2", "2");
        if (!lines)
        {
            app.Editor.Selection = new(app.Document.PositionAt(1, 0), app.Document.PositionAt(4, 0));
            Submit(app, "cell-borders", "all", "none", "0", "#000000");
            app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(1, 0));
        }

        Check(4);
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table.insert-row"));
        Check(6);
        Assert.True(app.Menu.CommandDispatcher.TryExecute("table.insert-column"));
        Check(9);
        app.Editor.Selection = RichTextRange.Caret(app.Document.PositionAt(1, 0));
        Submit(app, "merge", "2", "2");
        Check(6);
        Assert.True(app.Menu.CommandDispatcher.TryExecute("table.split"));
        Check(9);

        void Check(int count)
        {
            Assert.Equal(count, Cells(app.Document).Length);
            Assert.All(Cells(app.Document), cell => Assert.Equal(lines ? ThinLines : default, cell.Borders));
            foreach (var codec in new Broiler.Documents.DocumentCodec[]
                     { new Broiler.Documents.Docx.DocxDocumentCodec(), new Broiler.Documents.Odt.OdtDocumentCodec() })
            {
                using var stream = new MemoryStream();
                codec.Write(app.Document, stream);
                stream.Position = 0;
                var restored = codec.Read(stream).Document;
                Assert.Null(WriterTables.DescribeFirstSaveChange(app.Document, restored));
                Assert.Equal(count, Cells(restored).Length);
                Assert.All(Cells(restored), cell => Assert.Equal(lines ? ThinLines : default, cell.Borders));
            }
        }
    }

    private static CellBorders ThinLines => CellBorders.All(new TableBorder(new BColor(0, 0, 0), 0.5));

    private static void Undo(WriterApp app) => Assert.True(app.Menu.CommandDispatcher!.TryExecute("edit.undo"));

    /// <summary>The cells of the only table, without what merged cells leave behind in the rows they reach into.</summary>
    private static TableCell[] Cells(RichTextDocument document) =>
        [.. Assert.Single(document.Tables).Rows.SelectMany(row => row.Cells).Where(cell => !cell.IsRowSpanContinuation)];

    /// <summary>A table of two rows and two columns, A to D, in which no edge, padding or shading is there twice.</summary>
    private static RichTextDocument FourLooks(int headers)
    {
        return RichTextDocument.FromPlainText("A\nB\nC\nD").WithTables([new DocumentTable(0, 4,
            [new TableRow([Cell(0), Cell(1)], isHeader: headers > 0), new TableRow([Cell(2), Cell(3)], isHeader: headers > 1)], [100, 100])]);

        static TableCell Cell(int index) => new(index, 1, index % 2, shading: new BColor((byte)(40 * index), 90, 200),
            borders: new CellBorders(Edge(index, 1), Edge(index, 2), Edge(index, 3), Edge(index, 4)),
            padding: new TableCellPadding(index, index + 4, index + 8, index + 12), verticalAlignment: (CellVerticalAlignment)(index % 3));
        static TableBorder Edge(int index, int side) => new(new BColor((byte)(50 * side), 0, (byte)(60 * index)), index + side / 4d, (TableBorderStyle)index);
    }

    /// <summary>Which cell of <paramref name="original"/> each cell looks like, row by row.</summary>
    private static string Looks(RichTextDocument document, RichTextDocument original)
    {
        var known = Cells(original).Select(Look).ToList();
        return string.Join(" ", Assert.Single(document.Tables).Rows.Select(row =>
            string.Concat(row.Cells.Select(cell => known.IndexOf(Look(cell)) is >= 0 and var index ? "ABCD"[index] : '?'))));

        static (CellBorders, TableCellPadding?, BColor, CellVerticalAlignment) Look(TableCell cell) =>
            (cell.Borders, cell.Padding, cell.Shading, cell.VerticalAlignment);
    }

    private static void Submit(WriterApp app, string command, params string[] values)
    {
        Assert.True(app.Menu.CommandDispatcher!.TryExecute("table." + command));
        Fill(app, values);
        Assert.Null(app.Session.ModalElement);
    }

    private static void Fill(WriterApp app, params string[] values)
    {
        var dialog = Assert.IsType<StandardDialog>(app.Session.ModalElement);
        var children = Assert.Single(dialog.Children).Children;
        var inputs = children.OfType<StandardEdit>().ToArray();
        Assert.Equal(values.Length, inputs.Length);
        for (int index = 0; index < values.Length; index++)
            inputs[index].Text = values[index];
        Assert.Single(children.OfType<StandardButton>(), button => button.Text == "Apply").Click();
    }
}
