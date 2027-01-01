using System;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    internal static UiMenuItem CreateGraphicsMenu(WriterCommands dispatcher, UiRichEdit editor,
        Func<UiWindow> owner, Func<BSize> viewport, Action<Action> dispatch)
    {
        var menu = new UiMenuItem("graphics", "Graphics") { AccessKey = 'G' };
        bool Editable() => editor.IsEnabled && !editor.IsReadOnly;
        bool HasShape() => WriterGraphics.Selected(editor) is { } shape && WriterGraphics.Editable(shape);
        InlineImage? CurrentPicture() => WriterGraphics.InlineAt(editor)?.Image ?? (HasShape() ? WriterGraphics.Selected(editor)?.Image : null);
        bool HasPicture() => CurrentPicture() is not null;
        Add("insert-shape", "Insert shape or text box...", () => ShowInsertShape(owner(), viewport(), editor), Editable);
        Add("float-picture", "Float selected inline picture", () => FloatPicture(editor), () => Editable() && WriterGraphics.InlineAt(editor) is not null);
        menu.Children.Add(new UiMenuItem("selection-separator", "") { IsSeparator = true });
        Add("next", "Select next floating object", () => WriterGraphics.Next(editor), () => WriterGraphics.Shapes(editor.Document).Any());
        menu.Children.Add(new UiMenuItem("picture-separator", "") { IsSeparator = true });
        Add("picture", "Picture properties...", () => ShowPictureProperties(owner(), viewport(), editor), () => Editable() && HasPicture());
        Add("intrinsic", "Use intrinsic picture size", () => RestoreIntrinsic(editor), () => Editable() &&
            CurrentPicture() is { } image && WriterGraphics.Intrinsic(image) is not null);
        menu.Children.Add(new UiMenuItem("object-separator", "") { IsSeparator = true });
        Add("placement", "Object size and position...", () => ShowShapePlacement(owner(), viewport(), editor), () => Editable() && HasShape());
        Add("wrap", "Object text wrapping...", () => ShowShapeWrap(owner(), viewport(), editor), () => Editable() && HasShape());
        Add("text", "Edit text box...", () => ShowShapeText(owner(), viewport(), editor), () => Editable() && HasShape() && WriterGraphics.Selected(editor)!.Image is null);
        menu.Children.Add(new UiMenuItem("delete-separator", "") { IsSeparator = true });
        Add("delete", "Delete selected floating object", () =>
        {
            if (WriterGraphics.Selected(editor) is { } shape) WriterGraphics.Apply(editor, editor.Document, shape, null);
        }, () => Editable() && HasShape());
        menu.Children.Add(new UiMenuItem("pages-separator", "") { IsSeparator = true });
        Add("pages", "Edit objects on page...", () => WriterPageLayout.Show(owner(), viewport(), editor,
            editor is StandardRichEdit rich ? rich.Font.FamilyName : "Segoe UI",
            editGraphics: true), () => WriterGraphics.Shapes(editor.Document).Any());
        return menu;

        void Add(string id, string label, Action action, Func<bool> enabled)
        {
            string command = "graphics." + id;
            dispatcher.Add(new StandardCommand(command, () => dispatch(action), enabled));
            menu.Children.Add(new UiMenuItem(command, label) { CommandName = command });
        }
    }

    internal static void ShowSelectedGraphics(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (editor.IsReadOnly || WriterGraphics.Selected(editor) is not { } shape || !WriterGraphics.Editable(shape)) return;
        if (shape.Image is not null) ShowPictureProperties(owner, viewport, editor, floatingOnly: true);
        else ShowShapePlacement(owner, viewport, editor);
    }

    internal static void ShowInsertShapeDialog(UiWindow owner, BSize viewport, UiRichEdit editor) =>
        ShowInsertShape(owner, viewport, editor);

    private static void ShowInsertShape(UiWindow owner, BSize viewport, UiRichEdit editor) =>
        ShowForm(owner, viewport, editor, "Insert shape or text box", "It belongs to the paragraph at the caret, and can be moved in Page Layout.",
            [
                WriterFormField.Choice("Kind", "textbox", ("textbox", "Text box"), ("rectangle", "Rectangle"), ("ellipse", "Ellipse")),
                new("Width and height in points", "240, 120"), new("Text of a text box", "Text box"),
            ],
            (document, selection, values) =>
            {
                string kind = values[0];
                if (!GraphicsSize(values[1], out double[] size))
                    return new(WrongSize, 1);
                var shape = new DocumentShape(document.ParagraphIndexAt(selection.Focus), 0, 0, size[0], size[1],
                    ShapeFill.Solid(BColor.White), BColor.Black, kind == "textbox" ? [RichTextParagraph.Plain(values[2])] : [],
                    behindText: false, wrap: ShapeWrap.Square,
                    textPadding: new(6, 6, 6, 6), geometry: kind == "ellipse" ? ShapeGeometry.Ellipse : ShapeGeometry.Rectangle)
                { IsTextFrame = kind == "textbox" };
                editor.ApplyDocumentEdit(document, document.WithShapes([.. document.Shapes, shape]), selection);
                WriterGraphics.Select(editor, shape);
                return null;
            });

    private static void FloatPicture(UiRichEdit editor)
    {
        if (WriterGraphics.InlineAt(editor) is not { } picture) return;
        var document = editor.Document;
        var size = PictureSize(picture.Image);
        var shape = new DocumentShape(document.ParagraphIndexAt(picture.Range.Start), 0, 0, size.Width, size.Height,
            image: picture.Image, behindText: false, wrap: ShapeWrap.Square);
        var removed = document.DeleteRange(picture.Range);
        if (editor.ApplyDocumentEdit(document, removed.Document.WithShapes([.. removed.Document.Shapes, shape]), RichTextRange.Caret(removed.Caret)))
            WriterGraphics.Select(editor, shape);
    }

    private static (double Width, double Height) PictureSize(InlineImage image) =>
        image.TryGetDisplaySize(out double width, out double height) ? (width, height) : (120, 90);

    private const string WrongSize = "These are two numbers above 0 and up to 2000, such as 240, 120.";

    private static bool GraphicsSize(string text, out double[] size) => Numbers(text, 2, out size) && size.All(value => value > 0 && value <= 2000);

    private static void ShowPictureProperties(UiWindow owner, BSize viewport, UiRichEdit editor, bool floatingOnly = false)
    {
        var inline = floatingOnly ? null : WriterGraphics.InlineAt(editor);
        var shape = inline is null ? WriterGraphics.Selected(editor) : null;
        var image = inline?.Image ?? shape?.Image;
        if (image is null) return;
        var intrinsic = WriterGraphics.Intrinsic(image);
        var size = shape is null ? PictureSize(image) : (shape.Width, shape.Height);
        string description = image.IsMissingPayload ? "The picture itself is missing or was blocked. What belongs to it can still be changed."
            : intrinsic is { } known ? $"Its own size is {PointsText(known.Width, known.Height)} points."
            : "";
        ShowForm(owner, viewport, editor, "Picture properties", description,
            [
                new("Width and height in points", PointsText(size.Item1, size.Item2)),
                WriterFormField.YesOrNo("Keep the proportions", WriterGraphics.AspectLocked(editor)),
                new("Alternative text, which is read out instead of the picture", image.AltText),
                new("Cut off at the left, top, right and bottom in percent", PointsText(image.Presentation.CropLeft * 100, image.Presentation.CropTop * 100,
                    image.Presentation.CropRight * 100, image.Presentation.CropBottom * 100)),
            ],
            (document, selection, values) =>
            {
                if (!GraphicsSize(values[0], out double[] next))
                    return new(WrongSize, 0);
                _ = Flag(values[1], out bool? locked);
                if (!Numbers(values[3], 4, out double[] crop))
                    return new("These are four numbers, such as 0, 10, 0, 10.", 3);
                if (crop[0] + crop[2] >= 100 || crop[1] + crop[3] >= 100)
                    return new("That would cut off all of the picture.", 3);
                if (locked!.Value && size.Item1 > 0 && size.Item2 > 0)
                {
                    bool changedWidth = Math.Abs(next[0] - size.Item1) > .01, changedHeight = Math.Abs(next[1] - size.Item2) > .01;
                    if (changedWidth && !changedHeight) next[1] = next[0] * size.Item2 / size.Item1;
                    else if (changedHeight && !changedWidth) next[0] = next[1] * size.Item1 / size.Item2;
                    else if (Math.Abs(next[0] / next[1] - size.Item1 / size.Item2) > .005)
                        return new("These are other proportions. Change only one of the two, or do not keep the proportions.", 0);
                    if (next.Any(value => value > 2000))
                        return new("With its proportions kept it would be larger than 2000 points.", 0);
                }

                var updated = image.WithSize(next[0], next[1]).WithAltText(values[2]).WithPresentation(image.Presentation with
                    { CropLeft = crop[0] / 100, CropTop = crop[1] / 100, CropRight = crop[2] / 100, CropBottom = crop[3] / 100 });
                if (shape is not null)
                    WriterGraphics.Apply(editor, document, shape, WriterGraphics.Copy(shape, width: next[0], height: next[1], image: updated));
                else
                    editor.ApplyDocumentEdit(document, WriterGraphics.ReplaceInline(document, inline!, updated), selection);
                WriterGraphics.SetAspectLocked(editor, locked.Value);
                return null;
            });
    }

    private static void RestoreIntrinsic(UiRichEdit editor)
    {
        var inline = WriterGraphics.InlineAt(editor);
        var shape = inline is null ? WriterGraphics.Selected(editor) : null;
        var image = inline?.Image ?? shape?.Image;
        if (image is null || WriterGraphics.Intrinsic(image) is not { } size) return;
        if (shape is not null)
            WriterGraphics.Apply(editor, editor.Document, shape, WriterGraphics.Copy(shape, width: size.Width, height: size.Height,
                image: image.WithSize(size.Width, size.Height)));
        else editor.ApplyDocumentEdit(editor.Document, WriterGraphics.ReplaceInline(editor.Document, inline!, image.WithSize(size.Width, size.Height)), editor.Selection);
    }

    private static void ShowShapePlacement(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterGraphics.Selected(editor) is not { } shape) return;
        bool running = !editor.Document.Shapes.Contains(shape);
        string mode = shape.IsPageAnchored ? "page" : shape.OffsetFromPage ? "paragraph-page" : shape.OffsetXFromColumn ? "column" : "paragraph";
        int current = shape.IsPageAnchored ? shape.AnchorPage : shape.ParagraphIndex + 1;
        WriterFormField[] anchor = running ? [] :
        [
            WriterFormField.Choice("Placed from", mode, ("paragraph", "Its paragraph"), ("column", "Its paragraph and the column"),
                ("paragraph-page", "The page its paragraph is on"), ("page", "A page by its number")),
            new("Number of that paragraph or page", current.ToString(CultureInfo.InvariantCulture)),
        ];
        ShowForm(owner, viewport, editor, "Object size and position",
            running ? "It is part of a header or footer, so this changes it on every page that has it." : "",
            [
                .. anchor,
                new(running ? "Right and down in points" : "Right and down from there in points", PointsText(shape.OffsetX, shape.OffsetY)),
                new("Width and height in points", PointsText(shape.Width, shape.Height)),
                WriterFormField.YesOrNo("Behind the text", shape.BehindText),
                new("Order among the objects, 0 for the lowest", shape.ZOrder.ToString(CultureInfo.InvariantCulture)),
            ],
            (document, selection, values) =>
            {
                int rest = anchor.Length;
                string kind = running ? "" : values[0];
                int number = current;
                if (!running && (!int.TryParse(values[1], out number) || number < 1 || number > (kind == "page" ? 1_000_000 : document.ParagraphCount)))
                    return new(kind == "page" ? "The number of a page is 1 or more."
                        : document.ParagraphCount == 1 ? "There is only one paragraph." : $"There are {document.ParagraphCount} paragraphs.", 1);
                if (!SignedPoints(values[rest], 2, out double[] position))
                    return new("These are two numbers from -2000 to 2000, such as 0, 36.", rest);
                if (!GraphicsSize(values[rest + 1], out double[] size))
                    return new(WrongSize, rest + 1);
                _ = Flag(values[rest + 2], out bool? behind);
                if (!int.TryParse(values[rest + 3], out int z) || z is < 0 or > 1_000_000)
                    return new("The order is a whole number from 0 to 1000000.", rest + 3);
                var replacement = WriterGraphics.Copy(shape, x: position[0], y: position[1], width: size[0], height: size[1],
                    behind: behind, z: z, paragraph: running ? null : kind == "page" ? shape.ParagraphIndex : number - 1,
                    page: running ? null : kind == "page" ? number : 0,
                    fromPage: running ? null : kind == "paragraph-page", fromColumn: running ? null : kind == "column", resetAnchor: !running);
                WriterGraphics.Apply(editor, document, shape, replacement);
                return null;
            });
    }

    private static bool SignedPoints(string value, int count, out double[] points)
    {
        var parts = value.Split(',', StringSplitOptions.TrimEntries);
        points = new double[count];
        if (parts.Length != count) return false;
        for (int index = 0; index < count; index++)
            if (!double.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out points[index]) ||
                !double.IsFinite(points[index]) || Math.Abs(points[index]) > 2000) return false;
        return true;
    }

    private static void ShowShapeWrap(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterGraphics.Selected(editor) is not { } shape) return;
        ShowForm(owner, viewport, editor, "Object text wrapping", "",
            [
                WriterFormField.Choice("The text goes", shape.Wrap.ToString(), ("Square", "Around it"), ("TopAndBottom", "Above and below it"), ("None", "On, as if it were not there")),
                WriterFormField.Choice("Beside it", shape.WrapSide.ToString(), ("Largest", "Where there is more room"), ("Left", "At the left"), ("Right", "At the right")),
                new("Distance to the text in points", PointsText(shape.WrapDistance)),
            ],
            (document, selection, values) =>
            {
                var wrap = Enum.Parse<ShapeWrap>(values[0], true);
                var side = Enum.Parse<WrapSide>(values[1], true);
                if (!Numbers(values[2], 1, out double[] distance) || distance[0] > 200)
                    return new("The distance is a number from 0 to 200.", 2);
                WriterGraphics.Apply(editor, document, shape, WriterGraphics.Copy(shape, wrap: wrap, side: side, distance: distance[0]));
                return null;
            });
    }

    private static void ShowShapeText(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        if (WriterGraphics.Selected(editor) is not { } shape) return;
        var document = editor.Document;
        var text = RichTextDocument.FromParagraphs(shape.Paragraphs.Count > 0 ? shape.Paragraphs : [RichTextParagraph.Empty]).WithTables(shape.Tables);
        ShowRichRunningBand(owner, viewport, editor, "Text box", text, updated =>
            WriterGraphics.Apply(editor, document, shape, WriterGraphics.Copy(shape, paragraphs: updated.Paragraphs, tables: updated.Tables)));
    }
}
