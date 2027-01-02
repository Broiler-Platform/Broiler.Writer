using Broiler.Documents;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FileDialog;
using Broiler.UI.Menu;
using Broiler.UI.Window;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>Opens the Writer's dialogs, fills them in and answers them.</summary>
internal static class WriterForms
{
    /// <summary>The dialogs that come up by themselves, in the order <see cref="Open"/> knows them.</summary>
    private static readonly string[] Asked =
        ["unsaved changes", "another file", "save notes", "save review", "import review", "problem", "password"];

    private static readonly Lazy<string[]> Commands = new(() =>
    {
        using var session = new WriterSession();
        return [.. Of(session.App.Menu.Items).Distinct()];

        static IEnumerable<string> Of(IEnumerable<UiMenuItem> items) => items.SelectMany(item =>
            (item.CommandName is { Length: > 0 } name ? [name] : Array.Empty<string>()).Concat(Of(item.Children)));
    });

    /// <summary>
    /// Every dialog there is, each in front of a window of its own: those the menus lead to, by the name of
    /// the command, and those that come up by themselves.
    /// </summary>
    public static IEnumerable<(string Name, WriterSession Session)> All(double width = 1120, double height = 780, bool compactMode = false)
    {
        foreach (string name in Commands.Value.Concat(Asked))
        {
            if (Open(name, width, height, compactMode) is not { } session)
                continue;
            using (session)
                yield return (name, session);
        }
    }

    /// <summary>
    /// A window with a dialog in front of it and with what the dialog is about selected behind it. Null for a
    /// command that leads to none.
    /// </summary>
    public static WriterSession? Open(string name, double width = 1120, double height = 780, bool compactMode = false, bool dialogWindows = false)
    {
        var session = new WriterSession(width, height, compactMode: compactMode, dialogWindows: dialogWindows, printHost: new WriterFixtures.IdlePrinter());
        if (Asked.Contains(name))
        {
            Ask(session, name);
        }
        else
        {
            Action<WriterSession> prepare = name switch
            {
                "table.insert" or "graphics.insert-shape" => SelectSomeText,
                "graphics.picture" => SelectAPicture,
                _ when name.StartsWith("table.", StringComparison.Ordinal) => EnterATable,
                _ when name.StartsWith("graphics.", StringComparison.Ordinal) => SelectAShape,
                _ => SelectSomeText,
            };
            prepare(session);
            session.App.Menu.CommandDispatcher!.TryExecute(name);
            session.WaitForPrinters();
        }

        if (session.Modal is null)
        {
            session.Dispose();
            return null;
        }

        Draw(session);
        return session;
    }

    /// <summary>Lays out the window and the dialog, which may have a window of its own.</summary>
    public static void Draw(WriterSession session)
    {
        session.App.RenderFrame();
        session.Front.RenderFrame();
    }

    private static void Ask(WriterSession session, string name)
    {
        var owner = (UiWindow)session.App.Session.Roots[0];
        var notes = new[] { new DocumentDiagnostic(DocumentDiagnosticSeverity.Warning, "DOCX2031", "Two comments were left out.") };
        switch (name)
        {
            case "unsaved changes":
                session.Type("Typed");
                session.App.RequestClose();
                return;
            case "another file":
                using (var folder = new WriterFixtures.TemporaryFolder())
                {
                    File.WriteAllText(folder.File("taken.rtf"), "somebody else's");
                    session.Command("file.save-as");
                    Assert.IsAssignableFrom<UiFileDialog>(session.Modal).Accept(folder.File("taken.rtf"));
                }
                return;
            case "password":
                new WriterPasswordPrompt("report.pdf", WriterPasswordReason.Required, _ => { }, () => { }).Show(owner, session.Host.ViewportSize);
                return;
        }

        WriterDialogs.Show(name switch
        {
            "save review" => WriterNotes.CreateDialog("report.md", notes, reviewSave: true),
            "import review" => WriterNotes.CreateImportReview("report.docx", notes),
            "problem" => WriterNotes.CreateProblemDialog(new WriterProblem(WriterTask.Save, "Could not save report.docx. The disk is full.")
                { Retry = () => { }, ChooseAnother = () => { } }),
            _ => WriterNotes.CreateDialog("report.docx", notes),
        }, owner, session.Host.ViewportSize);
    }

    public static void SelectSomeText(WriterSession session)
    {
        session.Command("file.new");
        session.Type("Some words to work on");
        session.Press("A", KeyboardModifierState.Control);
    }

    public static void EnterATable(WriterSession session)
    {
        RichTextDocument document = WriterFixtures.ThreePages;
        session.App.Editor.Document = document;
        session.App.Editor.Selection = RichTextRange.Caret(document.PositionAt(document.Tables[0].ParagraphIndex, 0));
    }

    public static void SelectAShape(WriterSession session)
    {
        var box = new DocumentShape(0, 30, 20, 100, 60, fill: ShapeFill.Solid(BColor.White),
            paragraphs: [RichTextParagraph.Plain("In the box")], behindText: false)
        {
            IsTextFrame = true,
        };
        session.App.Editor.Document = RichTextDocument.FromPlainText("Anchor").WithShapes([box]);
        WriterGraphics.Select(session.App.Editor, box);
    }

    /// <summary>The picture of <see cref="WriterFixtures.ThreePages"/>, which is 90 by 60 points.</summary>
    public static void SelectAPicture(WriterSession session)
    {
        RichTextDocument document = WriterFixtures.ThreePages;
        int paragraph = document.Paragraphs.ToList().FindIndex(item => item.Text == InlineImage.PlaceholderText);
        session.App.Editor.Document = document;
        session.App.Editor.Selection = new RichTextRange(document.PositionAt(paragraph, 0), document.PositionAt(paragraph, 1));
    }

    /// <summary>The fields of a dialog from the top, to type in or to choose from.</summary>
    public static UiElement[] Fields(UiElement? dialog) =>
        [.. WriterSession.Visible([Assert.IsType<StandardDialog>(dialog)]).Where(element => element is StandardEdit or UiComboBox)];

    /// <summary>Puts a value into every field. In a list that is the word of an entry, and nothing for the one that changes nothing.</summary>
    public static void Fill(UiElement? dialog, params string[] values)
    {
        UiElement[] fields = Fields(dialog);
        Assert.Equal(values.Length, fields.Length);
        for (int index = 0; index < values.Length; index++)
            Set(fields[index], values[index]);
    }

    public static void Set(UiElement field, string value)
    {
        if (field is StandardEdit edit)
        {
            edit.Text = value;
            return;
        }

        var list = (UiComboBox)field;
        string word = value.Length == 0 ? "unchanged" : value;
        int entry = list.Items.ToList().FindIndex(item => item.Id.Equals(word, StringComparison.OrdinalIgnoreCase));
        Assert.True(entry >= 0, $"There is no '{word}' among {string.Join(", ", list.Items.Select(item => item.Id))}.");
        list.SelectIndex(entry);
    }

    public static StandardButton Button(UiElement? dialog, string text) =>
        Assert.Single(WriterSession.Visible([dialog!]).OfType<StandardButton>(), button => button.Text == text);

    /// <summary>Says that another file may be replaced, which a save asks before anything is written.</summary>
    public static void ConfirmReplacing(UiElement? dialog)
    {
        Assert.Equal("Replace a file", Assert.IsType<StandardDialog>(dialog).Title);
        Button(dialog, "Replace").Click();
    }

    /// <summary>What is in a dialog of the Writer's own.</summary>
    public static WriterForm Form(UiElement? dialog) => Assert.IsType<WriterForm>(Assert.Single(dialog!.Children));
}
