using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What a dialog's buttons and instructions look like when there is little room. Page Layout cut its
/// row into eight equal slots, which ran the labels together in the window the review measured, and
/// the forms cut off the very instructions that list what may be typed.
/// </summary>
public sealed class WriterDialogActionTests
{
    /// <summary>The default window, the two the review measured, and a phone held upright.</summary>
    public static TheoryData<double, double> Windows => new()
    {
        { 1120, 780 },
        { 651, 511 },
        { 635, 472 },
        { 360, 640 },
    };

    [Theory]
    [MemberData(nameof(Windows))]
    public void Every_Dialog_The_Menu_Opens_Shows_Its_Labels_To_The_End(double width, double height)
    {
        string[] commands = MenuCommands();
        var opened = new HashSet<string>();
        Open(SelectSomeText, commands);
        Open(EnterATable, commands.Where(name => name.StartsWith("table.", StringComparison.Ordinal)));
        Open(SelectAShape, commands.Where(name => name.StartsWith("graphics.", StringComparison.Ordinal)));

        // A dialog that stops opening would otherwise pass for one that is laid out well.
        Assert.Superset(new HashSet<string>
        {
            "file.new", "file.open", "file.save-as", "format.font", "format.language", "format.link", "format.text-color",
            "page.setup", "page.section", "page.pagination", "paragraph.properties", "paragraph.tabs", "paragraph.numbering",
            "paragraph.named-styles", "table.insert", "table.properties", "table.cell-properties", "graphics.insert-shape",
            "graphics.placement", "graphics.wrap", "graphics.text", "view.page-layout", "view.notes", "help.about",
        }, opened);

        void Open(Action<WriterSession> prepare, IEnumerable<string> names)
        {
            foreach (string name in names)
            {
                using var session = new WriterSession(width, height);
                prepare(session);
                if (!session.App.Menu.CommandDispatcher!.TryExecute(name) || session.Modal is not { } dialog)
                    continue;

                opened.Add(name);
                session.App.RenderFrame();

                // Broiler.UI lays this one out itself, in rows of one height, which cuts a label on a phone.
                if (width < 600 && name is "page.setup" or "page.section-paper")
                    AssertActionsReadable(dialog, name);
                else
                    AssertReadable(dialog, name);
            }
        }
    }

    [Theory]
    [InlineData("format.link", "Display text", "Target address")]
    [InlineData("format.language", "Enter a language tag such as en-US or tr.")]
    [InlineData("table.insert", "Rows", "Columns")]
    [InlineData("paragraph.named-styles", "Style name")]
    public void The_Label_Above_A_Field_Names_It_To_A_Screen_Reader(string command, params string[] names)
    {
        using var session = new WriterSession();
        SelectSomeText(session);
        session.Command(command);

        Assert.Equal(names, WriterSession.Visible(session.Modal!.Children)
            .OfType<Broiler.UI.Edit.Standard.StandardEdit>().Select(field => field.GetSemanticNode().Name));
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Page_Layout_Actions_Stay_Readable_And_In_Place_In_Every_Mode(double width, double height)
    {
        using var session = new WriterSession(width, height);
        SelectSomeText(session);
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement dialog = session.Modal!;
        AssertReadable(dialog, "Page Layout");
        (string Text, BRect Bounds)[] resting = Places();
        Assert.Equal(8, resting.Length);

        foreach ((string enter, string leave) in new[]
                 {
                     ("Type on page", "Finish typing"), ("Edit text", "Discard"), ("Edit objects", "Finish objects"),
                 })
        {
            session.Click(session.Find<StandardButton>(enter));
            session.App.RenderFrame();
            AssertReadable(dialog, enter);
            Assert.Equal(resting.Select(place => place.Bounds), Places().Select(place => place.Bounds));
            session.Click(session.Find<StandardButton>(leave));
            session.App.RenderFrame();
            Assert.Equal(resting, Places());
        }

        (string Text, BRect Bounds)[] Places() =>
            [.. Buttons(dialog).Where(button => button.IconPainter is null).Select(button => (button.Text, button.Bounds))];
    }

    [Fact]
    public void Close_Keeps_The_Right_End_Of_The_Last_Row_Below_The_Preview()
    {
        using var session = new WriterSession(651, 511);
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement content = Assert.Single(session.Modal!.Children);
        StandardButton[] buttons = [.. content.Children.OfType<StandardButton>()];
        StandardButton close = Assert.Single(buttons, button => button.Text == "Close");

        Assert.Equal(content.Bounds.Right, close.Bounds.Right, 3);
        Assert.Equal(content.Bounds.Bottom, close.Bounds.Bottom, 3);
        Assert.All(buttons, button => Assert.True(button.Bounds.Bottom <= close.Bounds.Bottom));
        Assert.True(buttons.Select(button => button.Bounds.Top).Distinct().Count() > 1, "The row was expected to wrap at this width.");

        BRect preview = Assert.Single(content.Children.OfType<StandardPrintPreview>()).Bounds;
        Assert.All(buttons, button => Assert.True(button.Bounds.Top >= preview.Bottom));
        Assert.True(preview.Height > 300, "The buttons left the preview " + preview.Height + " pixels.");
    }

    [Theory]
    [InlineData("view.page-layout")]
    [InlineData("paragraph.named-styles")]
    [InlineData("paragraph.properties")]
    public void An_Open_Dialog_Keeps_Its_Actions_Whole_When_The_Window_Shrinks(string command)
    {
        using var session = new WriterSession(1120, 780);
        session.Command(command);
        session.App.RenderFrame();

        session.Resize(651, 511);

        AssertActionsReadable(session.Modal!, command);
    }

    [Fact]
    public void Tab_Visits_The_Page_Layout_Actions_In_Reading_Order()
    {
        using var session = new WriterSession(651, 511);
        SelectSomeText(session);
        session.Command("view.page-layout");
        session.App.RenderFrame();

        var visited = new List<StandardButton>();
        for (int i = 0; i < 12 && visited.LastOrDefault()?.Text != "Close"; i++)
        {
            session.Press("Tab");
            if (session.App.Session.FocusedElement is StandardButton button)
                visited.Add(button);
        }

        // The pages are one of one and nothing is selected, so three of the eight have nothing to do.
        Assert.Equal(new[] { "Go to body", "Edit text", "Type on page", "Edit objects", "Close" }, visited.Select(button => button.Text));
        Assert.Equal(visited, visited.OrderBy(button => button.Bounds.Top).ThenBy(button => button.Bounds.Left));
    }

    [Theory]
    [InlineData("Type on page", "Finish typing")]
    [InlineData("Edit text", "Apply")]
    [InlineData("Edit text", "Discard")]
    [InlineData("Edit objects", "Finish objects")]
    public void Every_Page_Layout_Mode_Is_Entered_And_Left_Without_A_Mouse(string enter, string leave)
    {
        using var session = new WriterSession(651, 511);
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement dialog = session.Modal!;
        FocusButton(enter, KeyboardModifierState.None);
        session.Press("Enter");

        // Tab belongs to the page in all three: it types a tab, or goes to the next object. That
        // left no key that reached Apply, and the text typed so far could only be thrown away.
        FocusButton(leave, KeyboardModifierState.Control);
        session.Press("Enter");

        Assert.Same(dialog, session.Modal);
        Assert.Equal(string.Empty, session.App.Document.PlainText);
        Assert.NotNull(session.Find<StandardButton>(enter));

        void FocusButton(string text, KeyboardModifierState modifiers)
        {
            for (int i = 0; i < 12; i++)
            {
                session.Press("Tab", modifiers);
                if (session.App.Session.FocusedElement is StandardButton button && button.Text == text)
                    return;
            }

            Assert.Fail(text + " was not reached.");
        }
    }

    [Fact]
    public void Ctrl_Tab_Goes_Straight_From_The_Page_Editor_To_Apply()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        session.Find<StandardButton>("Edit text").Click();
        session.Type("Typed in Page Layout");

        session.Press("Tab", KeyboardModifierState.Control);
        Assert.Equal("Apply", Assert.IsType<StandardButton>(session.App.Session.FocusedElement).Text);
        session.Press("Enter");

        Assert.Equal("Typed in Page Layout", session.App.Document.PlainText);
    }

    [Theory]
    [InlineData("Type on page")]
    [InlineData("Edit text")]
    public void Objects_Wait_Until_The_Text_Is_Finished(string mode)
    {
        using var session = new WriterSession();
        session.Command("view.page-layout");
        session.App.RenderFrame();
        StandardButton objects = session.Find<StandardButton>("Edit objects");
        Assert.True(objects.IsEnabled);

        session.Find<StandardButton>(mode).Click();
        Assert.False(objects.IsEnabled);

        session.Find<StandardButton>(mode == "Edit text" ? "Discard" : "Finish typing").Click();
        Assert.True(objects.IsEnabled);
    }

    [Fact]
    public void A_Larger_Font_Makes_Wider_Buttons_And_Higher_Rows()
    {
        StandardButton[] buttons = [new() { Text = "Type on page" }, new() { Text = "Edit objects" }, new() { Text = "Close" }];
        var rows = new WriterActionRows(buttons[..2], buttons[2..]);
        double width = rows.SingleRowWidth;
        double height = rows.HeightFor(width);
        rows.Arrange(new BRect(0, 0, width, height));
        Assert.Single(buttons.Select(button => button.Bounds.Top).Distinct());
        AssertLabelsFit(buttons);

        foreach (StandardButton button in buttons)
            button.Font = button.Font with { Size = button.Font.Size * 2 };
        double larger = rows.HeightFor(width);
        rows.Arrange(new BRect(0, 0, width, larger));

        Assert.True(larger > height);
        AssertLabelsFit(buttons);
        AssertApart(buttons, "a larger font");
        Assert.All(buttons, button => Assert.True(button.Bounds.Right <= width + 0.001 && button.Bounds.Bottom <= larger + 0.001));
    }

    [Fact]
    public void Answers_That_Do_Not_Fit_Beside_Each_Other_Wrap_At_The_Right()
    {
        StandardButton[] answers = [new() { Text = "Save anyway" }, new() { Text = "Save as..." }, new() { Text = "Cancel" }];
        var rows = new WriterActionRows([], answers);
        double width = rows.SingleRowWidth - 1;
        rows.Arrange(new BRect(10, 20, width, rows.HeightFor(width)));

        Assert.Equal(answers[0].Bounds.Top, answers[1].Bounds.Top);
        Assert.True(answers[2].Bounds.Top >= answers[0].Bounds.Bottom);
        Assert.Equal(10 + width, answers[1].Bounds.Right, 3);
        Assert.Equal(10 + width, answers[2].Bounds.Right, 3);
        AssertApart(answers, "two rows");
    }

    [Fact]
    public void A_Form_Short_Of_Height_Gives_Up_Its_Spacing_Before_Its_Text()
    {
        var label = new StandardLabel { Text = "A label that explains the field below it" };
        var field = new Broiler.UI.Edit.Standard.StandardEdit();
        var apply = new StandardButton { Text = "Apply" };
        var form = new WriterDialogFields([label, field], [apply]);
        double comfortable = form.HeightFor(400);
        double text = BTextMeasurer.GetLineHeight(label.Font);

        Arrange(comfortable);
        Assert.Equal(30, label.Bounds.Height, 3);
        Assert.Equal(30, field.Bounds.Height, 3);

        Arrange(comfortable - 10);
        Assert.InRange(label.Bounds.Height, text, 29.999);
        Assert.InRange(field.Bounds.Height, text, 29.999);
        Assert.True(field.Bounds.Bottom <= apply.Bounds.Top);
        Assert.Equal(30, apply.Bounds.Height, 3);

        void Arrange(double height)
        {
            form.Measure(new BSize(400, height));
            form.Arrange(new BRect(0, 0, 400, height));
        }
    }

    private static string[] MenuCommands()
    {
        using var session = new WriterSession();
        return [.. Commands(session.App.Menu.Items).Distinct()];

        static IEnumerable<string> Commands(IEnumerable<UiMenuItem> items) => items.SelectMany(item =>
            (item.CommandName is { Length: > 0 } name ? [name] : Array.Empty<string>()).Concat(Commands(item.Children)));
    }

    private static void SelectSomeText(WriterSession session)
    {
        session.Command("file.new");
        session.Type("Some words to work on");
        session.Press("A", KeyboardModifierState.Control);
    }

    private static void EnterATable(WriterSession session)
    {
        RichTextDocument document = WriterFixtures.ThreePages;
        session.App.Editor.Document = document;
        session.App.Editor.Selection = RichTextRange.Caret(document.PositionAt(document.Tables[0].ParagraphIndex, 0));
    }

    private static void SelectAShape(WriterSession session)
    {
        var box = new DocumentShape(0, 30, 20, 100, 60, fill: ShapeFill.Solid(BColor.White),
            paragraphs: [RichTextParagraph.Plain("In the box")], behindText: false)
        {
            IsTextFrame = true,
        };
        session.App.Editor.Document = RichTextDocument.FromPlainText("Anchor").WithShapes([box]);
        WriterGraphics.Select(session.App.Editor, box);
    }

    /// <summary>
    /// Every button and every label of a dialog is shown to its end, inside the dialog, and nothing
    /// lies on anything else.
    /// </summary>
    private static void AssertReadable(UiElement dialog, string what)
    {
        AssertActionsReadable(dialog, what);
        foreach (StandardLabel label in WriterSession.Visible(dialog.Children).OfType<StandardLabel>()
                     .Where(label => label.Trimming == UiTextTrimming.None))
        {
            // A label that does not wrap claims to fit any width it is offered, so its text is measured.
            bool wraps = label.Wrapping == UiTextWrapping.Wrap;
            double width = wraps ? 0 : BTextMeasurer.MeasureAdvance(label.Text, label.Font);
            double height = wraps
                ? label.Measure(new BSize(label.Bounds.Width, double.PositiveInfinity)).Height
                : BTextMeasurer.GetLineHeight(label.Font);
            Assert.True(width <= label.Bounds.Width + 0.5 && height <= label.Bounds.Height + 0.5,
                what + ": '" + label.Text + "' needs " + width + " × " + height + " and has " + label.Bounds.Size + ".");
        }
    }

    private static void AssertActionsReadable(UiElement dialog, string what)
    {
        StandardButton[] buttons = Buttons(dialog);
        Assert.NotEmpty(buttons);
        AssertLabelsFit(buttons);
        Assert.All(buttons, button => Assert.True(Inside(button.Bounds, dialog.Bounds), what + ": " + button.Text + " is outside the dialog."));

        // The editor lies over the pages it edits, on purpose; everything else has a place of its own.
        if (dialog is StandardDialog && Assert.Single(dialog.Children) is { } content)
        {
            AssertApart([.. content.Children.Where(child => child.Visibility == UiVisibility.Visible &&
                !(child is StandardRichEdit && content.Children.OfType<StandardPrintPreview>().Any()))], what);
        }
    }

    private static void AssertLabelsFit(StandardButton[] buttons) => Assert.All(
        buttons.Where(button => button.IconPainter is null), button =>
        {
            double text = BTextMeasurer.Measure(button.Text, button.Font).Size.Width;
            Assert.True(text + 4 <= button.Bounds.Width, "'" + button.Text + "' needs " + text + " and has " + button.Bounds.Width + ".");
            Assert.True(BTextMeasurer.GetLineHeight(button.Font) <= button.Bounds.Height, "'" + button.Text + "' is cut off below.");
        });

    private static void AssertApart(UiElement[] elements, string what)
    {
        for (int i = 0; i < elements.Length; i++)
        {
            for (int j = i + 1; j < elements.Length; j++)
            {
                BRect overlap = elements[i].Bounds.Intersect(elements[j].Bounds);
                Assert.True(overlap.Width <= 0.01 || overlap.Height <= 0.01,
                    what + ": " + elements[i].GetSemanticNode().Name + " and " + elements[j].GetSemanticNode().Name + " overlap by " + overlap + ".");
            }
        }
    }

    private static StandardButton[] Buttons(UiElement dialog) =>
        [.. WriterSession.Visible(dialog.Children).OfType<StandardButton>()];

    private static bool Inside(BRect inner, BRect outer) =>
        inner.Left >= outer.Left && inner.Top >= outer.Top && inner.Right <= outer.Right && inner.Bottom <= outer.Bottom;
}
