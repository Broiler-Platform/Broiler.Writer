using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    internal static void AddParagraphCommands(WriterCommands dispatcher, UiMenuItem paragraph,
        UiRichEdit editor, Func<UiWindow> owner, Func<BSize> viewport, Action<Action> dispatch)
    {
        Add("properties", "Properties...", () => ShowParagraphProperties(owner(), viewport(), editor));
        Add("tabs", "Tab stops...", () => ShowTabStops(owner(), viewport(), editor));
        Add("numbering", "List properties...", () => ShowListProperties(owner(), viewport(), editor));
        paragraph.Children.Add(new UiMenuItem("styles-separator", "") { IsSeparator = true });
        Add("named-styles", "Named styles...", () => ShowNamedParagraphStyles(owner(), viewport(), editor));

        var presets = new UiMenuItem("preset", "Formatting preset");
        paragraph.Children.Add(presets);
        AddPreset("body", "Body", null, false, 0, 0);
        AddPreset("title", "Title", 28, true, 0, 12);
        AddPreset("heading-large", "Large heading", 20, true, 12, 6);
        AddPreset("heading-small", "Small heading", 14, true, 8, 4);

        bool CanEdit() => editor.GetCommandState(RichEditCommand.InsertText).IsEnabled;
        void Add(string id, string title, Action action)
        {
            string command = "paragraph." + id;
            paragraph.Children.Add(new UiMenuItem(id, title) { CommandName = command });
            dispatcher.Add(new StandardCommand(command, () => dispatch(action), CanEdit));
        }

        void AddPreset(string id, string title, float? size, bool bold, float before, float after)
        {
            string command = "paragraph.preset." + id;
            presets.Children.Add(new UiMenuItem(id, title) { CommandName = command });
            dispatcher.Add(new StandardCommand(command, () => editor.ApplyParagraphStyleRange(editor.Selection, new ParagraphStyleDelta
            {
                InlinePreset = new InlineStyleDelta { SetFontSize = true, FontSize = size, Bold = bold },
                SpacingBefore = before,
                SpacingAfter = after,
            }), CanEdit));
        }
    }

    private static void ShowNamedParagraphStyles(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        RichTextParagraph sample = document.ParagraphAt(selection.Start);
        var names = document.StyleDefaults.NamedParagraphStyles;
        var name = new StandardEdit { Text = sample.Style.StyleName ?? "", PlaceholderText = "A name of your own" };
        var fields = new List<(string, UiElement)> { ("Style name", name) };
        if (names.Length > 0)
        {
            var picker = new StandardComboBox { MaxDropDownItems = 8 };
            picker.SetItems(names.OrderBy(style => style.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(style => new UiComboBoxItem(style.Name, style.Name)).ToArray());
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is { } item)
                    name.Text = item.Text;
            };
            fields.Insert(0, ("Existing styles", picker));
        }

        StandardDialog dialog = WriterDialogs.Create("Named paragraph styles");
        WriterForm form = null!;
        form = new WriterForm("",
            (names.Length == 0 ? "There are no named styles yet. " : "") + "Save style keeps the formatting of the first selected paragraph under the name below.",
            fields, [Button("Apply style", () => Submit(capture: false)), Button("Cancel", () => dialog.Cancel())],
            Button("Save style", () => Submit(capture: true)), Button("Detach style", () => Submit(capture: false, detach: true)))
        {
            Start = name,
        };
        WriterDialogs.Show(dialog, form, owner, viewport);

        void Submit(bool capture, bool detach = false)
        {
            if (!ReferenceEquals(document, editor.Document) || selection != editor.Selection)
            {
                form.Refuse(Changed);
                return;
            }

            string value = name.Text.Trim();
            if (!detach && !NamedParagraphStyle.IsValidName(value))
            {
                form.Refuse("Enter a style name of 1 to 128 characters.", fields.Count - 1);
                return;
            }

            NamedParagraphStyle? style = detach ? null : document.FindNamedStyle(value);
            if (!capture && !detach && style is null)
            {
                form.Refuse($"There is no style called “{value}”. Save style makes one.", fields.Count - 1);
                return;
            }

            var delta = new ParagraphStyleDelta { SetStyleName = true, StyleName = detach ? null : style?.Name ?? value };
            if (capture)
                delta = delta with { DefineStyle = new NamedParagraphStyle(style?.Name ?? value, sample.Style, sample.MarkStyle) };
            editor.ApplyParagraphStyleRange(selection, delta, selection);
            dialog.Accept();
        }
    }

    private static void ShowParagraphProperties(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        ParagraphStyle style = editor.Document.ParagraphStyleAt(editor.Selection.Start);
        ShowForm(owner, viewport, editor, "Paragraph properties", "Sizes are in points. What is left empty stays as it is.",
            [
                new("Space before and after, such as 6, 12", "") { Placeholder = Pair(style.SpacingBefore, style.SpacingAfter) },
                new("Line height, such as 1.5x, exact 18, minimum 18 or leading 3", "") { Placeholder = LineHeightText(style) },
                new("Left, right and first-line indent, such as 36, 0, default", "") { Placeholder = IndentText(style) },
                new("Background, such as #FFF2CC, or none", "") { Placeholder = ColorText(style.Background) },
                new("Border width and color, such as 1 #000000, or none", "") { Placeholder = BorderText(style.Border) },
                WriterFormField.Choice("Outline level", "", [("", "Unchanged"), ("body", "Body text"), .. Levels]),
            ],
            (_, selection, fields) =>
            {
                if (ReadParagraphProperties(fields, out ParagraphStyleDelta delta) is { } refusal)
                    return refusal;
                if (delta != default)
                    editor.ApplyParagraphStyleRange(selection, delta, selection);
                return null;
            });
    }

    private static IEnumerable<(string Word, string Name)> Levels =>
        Enumerable.Range(1, 9).Select(level => (level.ToString(CultureInfo.InvariantCulture), "Level " + level.ToString(CultureInfo.InvariantCulture)));

    private static WriterRefusal? ReadParagraphProperties(string[] fields, out ParagraphStyleDelta delta)
    {
        delta = new ParagraphStyleDelta();
        if (fields[0].Length > 0)
        {
            string[] values = fields[0].Split(',', StringSplitOptions.TrimEntries);
            if (values.Length != 2 || !TryPoints(values[0], 0, 1584, out float before) || !TryPoints(values[1], 0, 1584, out float after))
                return new("The space is two numbers from 0 to 1584, such as 6, 12.", 0);
            delta = delta with { SpacingBefore = before, SpacingAfter = after };
        }

        if (fields[1].Length > 0)
        {
            var wrong = new WriterRefusal("The line height is a multiple such as 1.5x, or exact, minimum or leading and a number.", 1);
            string[] words = Words(fields[1]);
            if (words.Length == 1 && words[0].EndsWith('x') && TryPoints(words[0][..^1], 0.1f, 20, out float multiplier))
                delta = delta with { LineSpacing = multiplier };
            else if (words.Length == 2 && TryPoints(words[1], words[0] == "leading" ? -1584 : 1, 1584, out float height))
            {
                LineHeightRule? rule = words[0].ToLowerInvariant() switch
                {
                    "exact" => LineHeightRule.Exact,
                    "minimum" => LineHeightRule.AtLeast,
                    "leading" => LineHeightRule.Leading,
                    _ => null,
                };
                if (rule is null)
                    return wrong;
                delta = delta with { LineHeightRule = rule, LineHeight = height };
            }
            else
                return wrong;
        }

        if (fields[2].Length > 0)
        {
            string[] values = fields[2].Split(',', StringSplitOptions.TrimEntries);
            if (values.Length != 3 || !TryIndent(values[0], out float? left) || !TryIndent(values[1], out float? right) || !TryIndent(values[2], out float? first))
                return new("The indents are three numbers, such as 36, 0, 18. Each can be default instead.", 2);
            delta = delta with
            {
                SetLeftIndent = true, LeftIndent = left, SetRightIndent = true, RightIndent = right,
                SetFirstLineIndent = true, FirstLineIndent = first,
            };
        }

        if (fields[3].Length > 0)
        {
            if (!TryParagraphColor(fields[3], out BColor background))
                return new("The background is # and six digits, such as #FFF2CC, or none.", 3);
            delta = delta with { Background = background };
        }

        if (fields[4].Length > 0)
        {
            ParagraphBorder? border = null;
            if (!EqualsText(fields[4], "none"))
            {
                string[] words = Words(fields[4]);
                if (words.Length != 2 || !TryPoints(words[0], 0.25f, 24, out float width) ||
                    !WriterCharacterFormatting.TryParseColor(words[1], out BColor color))
                    return new("The border is a width from 0.25 to 24 and a color, such as 1 #000000, or none.", 4);
                border = new ParagraphBorder(CellBorders.All(new TableBorder(color, width)), new TableCellPadding(3, 3, 3, 3));
            }
            delta = delta with { SetBorder = true, Border = border };
        }

        if (fields[5].Length > 0)
            delta = delta with { SetHeadingLevel = true, HeadingLevel = TryInteger(fields[5], 1, 9, out int level) ? level : null };
        return null;
    }

    private static void ShowTabStops(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        ParagraphTabStops? stops = editor.Document.ParagraphStyleAt(editor.Selection.Start).TabStops;
        ShowForm(owner, viewport, editor, "Tab stops", "Each stop is a position in points and an alignment, and may have a leader. Commas go between them, and none clears them all.",
            [new("Stops, such as 72 left, 144 decimal dot, 216 right dash", stops is null ? "" : FormatTabs(stops))],
            (_, selection, fields) =>
            {
                if (ParseTabStops(fields[0]) is not { } delta)
                    return new("That is not a list of stops. Check it against the example above it.", 0);
                if (delta != default)
                    editor.ApplyParagraphStyleRange(selection, delta, selection);
                return null;
            });
    }

    internal static ParagraphStyleDelta? ParseTabStops(string input)
    {
        if (input.Length == 0)
            return new ParagraphStyleDelta();
        if (EqualsText(input, "none"))
            return new ParagraphStyleDelta { SetTabStops = true };
        var stops = new List<ParagraphTabStop>();
        foreach (string entry in input.Split(',', StringSplitOptions.TrimEntries))
        {
            string[] words = Words(entry);
            if (words.Length is < 2 or > 4 || !TryPoints(words[0], 0, 20000, out float points) ||
                !Enum.TryParse(words[1], ignoreCase: true, out TabAlignment alignment) || !Enum.IsDefined(alignment))
                return null;
            string? leader = words.Length > 2 ? words[2].ToLowerInvariant() switch
            {
                "dot" => ".", "dash" => "-", "line" => "_", "none" => null,
                _ when words[2].Length == 1 && !char.IsControl(words[2][0]) && !char.IsSurrogate(words[2][0]) => words[2],
                _ => "",
            } : null;
            if (leader == "" || words.Length == 4 && (alignment != TabAlignment.Decimal || !EqualsText(words[3], "comma")))
                return null;
            stops.Add(new ParagraphTabStop(points, alignment, leader, words.Length == 4 ? ',' : '.'));
            if (stops.Count > 256)
                return null;
        }
        return new ParagraphStyleDelta { SetTabStops = true, TabStops = new ParagraphTabStops(stops) };
    }

    private static void ShowListProperties(UiWindow owner, BSize viewport, UiRichEdit editor)
    {
        RichTextPosition start = editor.Document.ParagraphStart(editor.Selection.Start);
        ParagraphStyle style = editor.Document.ParagraphStyleAt(start);
        ShowForm(owner, viewport, editor, "List properties", "",
            [
                WriterFormField.Choice("List", "new", ("new", "A new list"), ("continue", "Continue the list above"),
                    ("restart", "Count from another number"), ("remove", "No list")),
                WriterFormField.Choice("Markers of a new list", style.List?.Definition.LevelAt(style.List.Value.Level).Format.ToString() ?? "Decimal",
                    [.. NumberFormats, ("Bullet", "•")]),
                WriterFormField.Choice("Level", (style.List?.Level + 1)?.ToString(CultureInfo.InvariantCulture) ?? "1", [.. Levels]),
                new("Number to count from", "1"),
                new("Hanging indent in points, or empty to keep it", ""),
            ],
            (document, selection, fields) =>
            {
                if (ReadList(document, start, style, fields, out ParagraphStyleDelta delta) is { } refusal)
                    return refusal;
                RichTextRange target = delta.ListReference is { RestartAt: not null } ? RichTextRange.Caret(selection.Start) : selection;
                editor.ApplyParagraphStyleRange(target, delta, selection);
                return null;
            });
    }

    /// <summary>The ways to number something, each by the beginning of its count.</summary>
    private static IEnumerable<(string Word, string Name)> NumberFormats =>
    [
        ("Decimal", "1, 2, 3"), ("UpperRoman", "I, II, III"), ("LowerRoman", "i, ii, iii"),
        ("UpperLetter", "A, B, C"), ("LowerLetter", "a, b, c"),
    ];

    private static WriterRefusal? ReadList(RichTextDocument document, RichTextPosition start, ParagraphStyle style, string[] fields, out ParagraphStyleDelta delta)
    {
        delta = default;
        string action = fields[0];
        if (action == "remove")
        {
            delta = ParagraphStyleDelta.WithListKind(ListKind.None);
            return null;
        }

        ListReference? existing = style.List;
        if (action == "continue" && existing is null)
        {
            RichTextPosition position = start;
            while (position != RichTextDocument.Start && existing is null)
            {
                position = document.ParagraphStart(document.PositionLeftOf(position));
                existing = document.ParagraphStyleAt(position).List;
            }

            if (existing is null)
                return new("There is no list above this paragraph.", 0);
        }

        _ = TryInteger(fields[2], 1, ListDefinition.MaxLevels, out int level);
        int restart = 1;
        if (fields[3].Length > 0 && !TryInteger(fields[3], 1, 1_000_000, out restart))
            return new("The number to count from is a whole one from 1 to 1000000.", 3);

        float hanging = 0;
        if (fields[4].Length > 0 && !TryPoints(fields[4], 0, 1584, out hanging))
            return new("The hanging indent is a number from 0 to 1584.", 4);

        ListDefinition definition;
        if (action == "new" || existing is null)
        {
            var format = Enum.Parse<ListNumberFormat>(fields[1], ignoreCase: true);
            definition = new ListDefinition(Enumerable.Range(0, ListDefinition.MaxLevels).Select(index =>
                ListLevel.DecimalAt(index) with { Format = format, Template = format == ListNumberFormat.Bullet ? "•" : ListLevel.DecimalAt(index).Template,
                    Start = index == level - 1 ? restart : 1 }).ToArray());
        }
        else
            definition = existing.Value.Definition;

        delta = new ParagraphStyleDelta
        {
            SetListReference = true, ListReference = new ListReference(definition, level - 1, action == "restart" ? restart : null),
            IndentLevel = level != style.IndentLevel ? level : null,
            SetLeftIndent = fields[4].Length > 0, LeftIndent = 18 * level + hanging,
            SetFirstLineIndent = fields[4].Length > 0, FirstLineIndent = -hanging,
        };
        return null;
    }

    private static bool TryPoints(string text, float minimum, float maximum, out float value) =>
        float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
        float.IsFinite(value) && value >= minimum && value <= maximum;
    private static bool TryInteger(string text, int minimum, int maximum, out int value) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= minimum && value <= maximum;
    private static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static bool EqualsText(string input, string value) => string.Equals(input, value, StringComparison.OrdinalIgnoreCase);
    private static bool TryIndent(string word, out float? result)
    {
        result = null;
        if (EqualsText(word, "default"))
            return true;
        if (!TryPoints(word, -20000, 20000, out float value))
            return false;
        result = value;
        return true;
    }
    private static bool TryParagraphColor(string word, out BColor color) =>
        WriterCharacterFormatting.TryParseColor(word, out color) || EqualsText(word, "none");
    private static string ColorText(BColor color) => color.IsEmpty ? "none" : $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    private static string Pair(float before, float after) => FormattableString.Invariant($"{before}, {after}");
    private static string IndentText(ParagraphStyle style) => string.Join(", ", Number(style.LeftIndent), Number(style.RightIndent), Number(style.FirstLineIndent));
    private static string Number(float? value) => value?.ToString("G", CultureInfo.InvariantCulture) ?? "default";
    private static string BorderText(ParagraphBorder? border) => border is { } value && value.Edges.Top.IsVisible
        ? FormattableString.Invariant($"{value.Edges.Top.Width} {ColorText(value.Edges.Top.Color)}") : "none";
    private static string LineHeightText(ParagraphStyle style) => style.LineHeightRule switch
    {
        LineHeightRule.Exact => "exact " + Number(style.LineHeight),
        LineHeightRule.AtLeast => "minimum " + Number(style.LineHeight),
        LineHeightRule.Leading => "leading " + Number(style.LineHeight),
        _ => Number(style.LineSpacing > 0 ? style.LineSpacing : 1) + "x",
    };
    private static string FormatTabs(ParagraphTabStops stops) => string.Join(", ", stops.Select(stop =>
        FormattableString.Invariant($"{stop.Position} {stop.Alignment.ToString().ToLowerInvariant()}") +
        (stop.Leader is null && stop.DecimalCharacter != ',' ? "" : " " + (stop.Leader ?? "none")) +
        (stop.DecimalCharacter == ',' ? " comma" : "")));
}
