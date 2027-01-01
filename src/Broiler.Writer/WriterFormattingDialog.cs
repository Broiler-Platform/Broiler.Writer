using System;
using System.ComponentModel;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ColorDialog.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.Window;

namespace Broiler.Writer;

internal static partial class WriterFormattingDialog
{
    private const string Changed = "The document or the selection has changed. Close this and open it again.";

    internal static void ShowLanguage(UiWindow owner, BSize viewport, UiRichEdit editor, Action refresh)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        string?[] languages = selection.IsEmpty
            ? [editor.CaretInlineStyle.Language]
            : document.Slice(selection).Paragraphs.SelectMany(p => p.Runs).Select(r => r.Style.Language).Distinct().Take(2).ToArray();
        var input = new StandardEdit
        {
            Text = languages.Length == 1 ? languages[0] ?? "" : "",
            PlaceholderText = languages.Length > 1 ? "Mixed languages" : "en-US",
        };
        StandardDialog dialog = WriterDialogs.Create("Text language");
        WriterForm form = null!;
        form = new WriterForm("", "", [("Language tag, such as en-US or tr", input)],
            [Button("Apply", Submit), Button("Cancel", () => dialog.Cancel())], Button("Clear language", () => Apply(null)));
        WriterDialogs.Show(dialog, form, owner, viewport);

        void Submit()
        {
            string language = input.Text.Trim();
            if (WriterAdvancedCharacterFormatting.IsLanguageTag(language))
                Apply(language);
            else
                form.Refuse(language.Length == 0 ? "Enter a language tag, or press Clear language." : $"“{language}” is not a language tag.", 0);
        }

        void Apply(string? language)
        {
            if (!ReferenceEquals(document, editor.Document) || selection != editor.Selection)
            {
                form.Refuse(Changed);
                return;
            }

            editor.ApplyInlineStyleRange(selection, InlineStyleDelta.WithLanguage(language));
            refresh();
            dialog.Accept();
        }
    }

    internal static void ShowColor(UiWindow owner, BSize viewport, UiRichEdit editor, RichEditCommand command, Action refresh)
    {
        bool highlight = command == RichEditCommand.SetBackground;
        RichTextRange selection = editor.Selection;
        RichTextDocument document = editor.Document;
        BColor[] colors = selection.IsEmpty
            ? [ColorOf(editor.CaretInlineStyle)]
            : document.Slice(selection).Paragraphs.SelectMany(p => p.Runs).Select(r => ColorOf(r.Style)).Distinct().Take(2).ToArray();
        var dialog = new StandardColorDialog
        {
            Title = highlight ? "Highlight" : "Text color",
            CanClose = !OperatingSystem.IsBrowser(),
            SelectedColor = colors.Length == 1 && !colors[0].IsEmpty
                ? colors[0]
                : highlight ? new BColor(255, 255, 0) : BColor.Black,
        };
        dialog.ResultCompleted += (_, e) =>
        {
            if (e.Result.Kind != UiDialogResultKind.Accepted ||
                !ReferenceEquals(document, editor.Document) || selection != editor.Selection)
                return;

            BColor color = dialog.SelectedColor;
            editor.ExecuteCommand(command, color.A == 0 ? BColor.Empty : color);
            refresh();
        };

        WriterAccessibleNames.Apply(dialog);
        WriterDialogs.Style(dialog);
        dialog.ShowColorModal(owner, WriterDialogs.Place(dialog, viewport));

        // At the color there is, so that Enter alone changes nothing.
        WriterDialogs.Begin(dialog, dialog.Children.OfType<StandardButton>().FirstOrDefault(button => WriterDialogs.ColorOf(button) == dialog.SelectedColor)
            ?? WriterDialogs.MainButton(dialog));

        BColor ColorOf(InlineStyle style) => highlight ? style.Background : style.Foreground;
    }

    internal static void ShowLink(UiWindow owner, BSize viewport, UiRichEdit editor, Action<Uri> openUrl)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        RichTextRange range = WriterCharacterFormatting.LinkRange(document, selection);
        RichTextDocument selected = document.Slice(range);
        string[] targets = selected.Paragraphs.SelectMany(p => p.Runs).Select(r => r.Style.LinkHref ?? "").Distinct().Take(2).ToArray();
        var text = new StandardEdit
        {
            Text = selected.PlainText,
            PlaceholderText = "Display text",
            IsReadOnly = !WriterCharacterFormatting.CanReplaceLinkText(selected),
        };
        var target = new StandardEdit
        {
            Text = targets.Length == 1 ? targets[0] : "",
            PlaceholderText = targets.Length > 1 ? "Mixed link targets" : "https://example.com",
        };
        StandardDialog dialog = WriterDialogs.Create("Link");
        WriterForm form = null!;
        var open = Button("Open link", Open);
        open.IsEnabled = targets.Length == 1 && WriterCharacterFormatting.TryGetExternalLink(targets[0], out _);
        var remove = Button("Remove link", Remove);
        remove.IsEnabled = selected.Paragraphs.Any(p => p.Runs.Any(r => !string.IsNullOrEmpty(r.Style.LinkHref)));
        form = new WriterForm("", targets.Length > 1 ? "Not all of what is selected leads to the same address." : "",
            [("Display text", text), ("Address, with http, https or mailto", target)],
            [Button("Apply", Submit), Button("Cancel", () => dialog.Cancel())], remove, open)
        {
            Start = range.IsEmpty ? text : target,
        };
        WriterDialogs.Show(dialog, form, owner, viewport);

        bool IsCurrent() => ReferenceEquals(document, editor.Document) && selection == editor.Selection;

        void Submit()
        {
            if (!IsCurrent())
                form.Refuse(Changed);
            else if (text.Text.Length == 0)
                form.Refuse("Enter the text that leads to the address.", 0);
            else if (!WriterCharacterFormatting.TryGetExternalLink(target.Text.Trim(), out _))
                form.Refuse(target.Text.Trim().Length == 0 ? "Enter an address, such as https://example.com." : "That is not a web or mail address. One begins with https:// or mailto:.", 1);
            else if (WriterCharacterFormatting.ApplyLink(editor, range, text.Text, target.Text.Trim()))
                dialog.Accept();
            else
                form.Refuse("This text cannot be a link.", 0);
        }

        void Remove()
        {
            if (!IsCurrent())
            {
                form.Refuse(Changed);
                return;
            }

            editor.ApplyInlineStyleRange(range, InlineStyleDelta.WithLink(null), selection);
            dialog.Accept();
        }

        void Open()
        {
            if (!WriterCharacterFormatting.TryGetExternalLink(targets[0], out Uri? url))
                return;
            try
            {
                openUrl(url!);
            }
            catch (Exception error) when (error is Win32Exception or InvalidOperationException or NotSupportedException)
            {
                form.Refuse("The link could not be opened here.");
            }
        }
    }

    /// <summary>A dialog with fields about what is selected.</summary>
    /// <param name="introduction">What there is to know before filling it in, or nothing.</param>
    /// <param name="apply">
    /// Does what the fields say, which it is given as words in their order, or says why it cannot.
    /// </param>
    /// <param name="action">What the main button is called.</param>
    /// <param name="afterwards">Goes on from here once the dialog is out of the way, such as to another one.</param>
    /// <param name="keepSpaces">Whether spaces at the ends of what was typed are meant.</param>
    private static void ShowForm(UiWindow owner, BSize viewport, UiRichEdit editor, string title, string introduction,
        WriterFormField[] fields, Func<RichTextDocument, RichTextRange, string[], WriterRefusal?> apply,
        string action = "Apply", Action<string[]>? afterwards = null, bool keepSpaces = false)
    {
        RichTextDocument document = editor.Document;
        RichTextRange selection = editor.Selection;
        UiElement[] inputs = [.. fields.Select(field => field.Create())];
        StandardDialog dialog = WriterDialogs.Create(title);
        WriterForm form = null!;
        form = new WriterForm("", introduction, [.. fields.Zip(inputs, (field, input) => (field.Label, input))],
            [Button(action, Submit), Button("Cancel", () => dialog.Cancel())]);
        WriterDialogs.Show(dialog, form, owner, viewport);

        void Submit()
        {
            if (!ReferenceEquals(document, editor.Document) || selection != editor.Selection)
            {
                form.Refuse(Changed);
                return;
            }

            string[] values = [.. inputs.Select(WriterFormField.Read).Select(value => keepSpaces ? value : value.Trim())];
            if (apply(document, selection, values) is { } refusal)
            {
                form.Refuse(refusal.Text, refusal.Field);
                return;
            }

            dialog.Accept();
            afterwards?.Invoke(values);
        }
    }

    private static StandardButton Button(string text, Action action)
    {
        var button = new StandardButton { Text = text };
        button.Clicked += (_, _) => action();
        return button;
    }
}
