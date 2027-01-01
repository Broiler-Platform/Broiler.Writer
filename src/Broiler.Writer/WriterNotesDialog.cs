using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Broiler.Documents;
using Broiler.Documents.Model;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>
/// Presents file-format diagnostics, save review and editing-view notes.
/// </summary>
internal static class WriterNotes
{
    /// <summary>
    /// A dialog listing <paramref name="diagnostics"/>. StandardDialog is sealed
    /// and arranges every child across its whole client area, so the content is
    /// one element that lays itself out rather than a subclass.
    /// </summary>
    public static StandardDialog CreateDialog(string fileName, IReadOnlyList<DocumentDiagnostic> diagnostics, bool reviewSave = false)
    {
        string title = (reviewSave ? "Review format changes for " : "Notes for ") + fileName;
        string description = reviewSave
            ? "Some document content or formatting may change in this file."
                + (diagnostics.Count == 0 ? string.Empty : "\n\n" + Describe(diagnostics))
            : Describe(diagnostics);
        return CreateDialog(title, description, reviewSave);
    }

    internal static StandardDialog CreateViewDialog(RichTextDocument document, bool showsHiddenText = true, bool isPaginated = true) =>
        CreateDialog("Editing view notes", DescribeView(document, showsHiddenText, isPaginated), reviewSave: false);

    internal static string DescribeView(RichTextDocument document, bool showsHiddenText = true, bool isPaginated = true)
    {
        IReadOnlyList<DocumentDiagnostic> notes = WriterViewDiagnostics.Collect(document, showsHiddenText, isPaginated);
        return notes.Count == 0 ? WriterViewDiagnostics.EmptyMessage : Describe(notes);
    }

    internal static StandardDialog CreateImportReview(string fileName, IReadOnlyList<DocumentDiagnostic> diagnostics) =>
        CreateDialog("Review import of " + fileName,
            "The import omits some document content.\n\n" + Describe(diagnostics), reviewSave: false, reviewImport: true);

    /// <summary>
    /// All of a problem's text, which the bar under the toolbar has one line for, with the same
    /// things to do about it. What was chosen runs once the dialog is out of the way, because it
    /// may open one of its own.
    /// </summary>
    internal static StandardDialog CreateProblemDialog(WriterProblem problem)
    {
        Action? chosen = null;
        StandardDialog dialog = CreateDialog("What went wrong", problem.Describe(), opened =>
        {
            var buttons = new List<StandardButton>();
            if (problem.Retry is { } retry)
                buttons.Add(CreateButton("Try again", () => Choose(retry)));
            if (problem.ChooseAnother is { } another)
                buttons.Add(CreateButton(problem.ChooseAnotherLabel, () => Choose(another)));
            buttons.Add(CreateButton("Close", () => opened.Cancel()));
            return [.. buttons];

            void Choose(Action action)
            {
                chosen = action;
                opened.Accept();
            }
        });
        dialog.ResultCompleted += (_, _) => chosen?.Invoke();
        return dialog;
    }

    // What loses something is never what Enter does. It has to be pressed for itself.
    private static StandardDialog CreateDialog(string title, string description, bool reviewSave, bool reviewImport = false) =>
        CreateDialog(title, description, dialog => reviewSave
            ? [CreateButton("Save as...", () => dialog.Reject()),
               CreateButton("Save anyway", () => dialog.Accept()),
               CreateButton("Cancel", () => dialog.Cancel())]
            : reviewImport
                ? [CreateButton("Open anyway", () => dialog.Accept()),
                   CreateButton("Cancel", () => dialog.Cancel())]
                : [CreateButton("Close", () => dialog.Accept())]);

    private static StandardDialog CreateDialog(string title, string description, Func<StandardDialog, StandardButton[]> createButtons)
    {
        StandardDialog dialog = WriterDialogs.Create(title);

        // Read-only rather than a label so the list scrolls when a document
        // reports more notes than fit, and so a code can be selected and copied
        // into a bug report.
        var text = new StandardRichEdit
        {
            IsReadOnly = true,
            AccessibleName = title,
            Font = WriterDialogs.LabelFont,

            // The scrollbar lies over the margin.
            PaddingX = 14,
            PaddingY = 10,
        };
        text.SetPlainText(description);
        dialog.AddChild(new WriterForm("", "", [("", text)], createButtons(dialog)) { LeastHeight = 320 });
        return dialog;
    }

    private static StandardButton CreateButton(string label, Action action)
    {
        var button = new StandardButton { Text = label };
        button.Clicked += (_, _) => action();
        return button;
    }

    /// <summary>
    /// One entry per note: severity, code, then the message. The code is included
    /// because it is the part worth searching for or quoting - the message says
    /// what happened, the code says which rule produced it.
    /// </summary>
    internal static string Describe(IReadOnlyList<DocumentDiagnostic> diagnostics)
    {
        if (diagnostics is null || diagnostics.Count == 0)
            return "This document opened with nothing to report.";

        var builder = new StringBuilder();
        builder.Append(diagnostics.Count.ToString(CultureInfo.InvariantCulture))
            .Append(diagnostics.Count == 1 ? " note:" : " notes:");

        foreach (DocumentDiagnostic diagnostic in diagnostics)
        {
            builder.Append(NL).Append(NL)
                .Append(diagnostic.Severity.ToString().ToLowerInvariant())
                .Append("  ")
                .Append(diagnostic.Code)
                .Append(NL)
                .Append("    ")
                .Append(diagnostic.Message);
        }

        return builder.ToString();
    }

    private const string NL = "\n";
}
