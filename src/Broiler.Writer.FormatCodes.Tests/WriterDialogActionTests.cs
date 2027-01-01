using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Menu;
using Broiler.UI.PrintPreview.Standard;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.ScrollView.Standard;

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
        var opened = new HashSet<string>();
        foreach ((string name, WriterSession session) in WriterForms.All(width, height))
        {
            opened.Add(name);
            AssertReadable(session.Modal!, name);
        }

        // A dialog that stops opening would otherwise pass for one that is laid out well.
        Assert.Superset(new HashSet<string>
        {
            "file.new", "file.open", "file.save-as", "file.print", "format.font", "format.language", "format.link", "format.text-color",
            "page.setup", "page.section", "page.pagination", "paragraph.properties", "paragraph.tabs", "paragraph.numbering",
            "paragraph.named-styles", "table.insert", "table.properties", "table.cell-properties", "graphics.insert-shape",
            "graphics.picture", "graphics.placement", "graphics.wrap", "graphics.text", "view.page-layout", "view.notes", "help.about",
            "unsaved changes", "another file", "save notes", "save review", "import review", "problem", "password",
        }, opened);
    }

    [Theory]
    [InlineData("format.link", "Display text", "Address, with http, https or mailto")]
    [InlineData("format.language", "Language tag, such as en-US or tr")]
    [InlineData("table.insert", "Rows", "Columns")]
    [InlineData("paragraph.named-styles", "Style name")]
    public void The_Label_Above_A_Field_Names_It_To_A_Screen_Reader(string command, params string[] names)
    {
        using var session = new WriterSession();
        WriterForms.SelectSomeText(session);
        session.Command(command);

        Assert.Equal(names, WriterSession.Visible(session.Modal!.Children)
            .OfType<Broiler.UI.Edit.Standard.StandardEdit>().Select(field => field.GetSemanticNode().Name));
    }

    [Theory]
    [MemberData(nameof(Windows))]
    public void Page_Layout_Actions_Stay_Readable_And_In_Place_In_Every_Mode(double width, double height)
    {
        using var session = new WriterSession(width, height);
        WriterForms.SelectSomeText(session);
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
        WriterForms.SelectSomeText(session);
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
    [InlineData(false)]
    [InlineData(true)]
    public void Leaving_Page_Layout_Leaves_Its_Text_Editor_First(bool withMouse)
    {
        using var session = new WriterSession();
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement dialog = session.Modal!;
        session.Find<StandardButton>("Edit text").Click();
        session.App.RenderFrame();

        Leave();
        Assert.Same(dialog, session.Modal);
        Assert.Empty(WriterSession.Visible([dialog]).OfType<StandardRichEdit>());

        Leave();
        Assert.Null(session.Modal);

        void Leave()
        {
            if (withMouse)
                session.Click(new BPoint(dialog.Bounds.Right - 16, dialog.Bounds.Top + 16));
            else
                session.Press("Escape");
        }
    }

    [Theory]
    [InlineData("Apply", "Typed")]
    [InlineData("Discard", "")]
    public void Text_Typed_In_Page_Layout_Is_Asked_About_Before_It_Is_Gone(string answer, string expected)
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement dialog = session.Modal!;
        session.Find<StandardButton>("Edit text").Click();
        session.Type("Typed");

        // It closed Page Layout here, and with it went the text.
        session.Press("Escape");
        Assert.Equal("Changed text", Assert.IsType<StandardDialog>(session.Modal).Title);
        WriterForms.Button(session.Modal, answer).Click();

        Assert.Same(dialog, session.Modal);
        Assert.Equal(expected, session.App.Document.PlainText);
        Assert.Empty(WriterSession.Visible([dialog]).OfType<StandardRichEdit>());
        session.Press("Escape");
        Assert.Null(session.Modal);
    }

    [Fact]
    public void Text_Typed_In_Page_Layout_Can_Be_Gone_On_With()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        session.Find<StandardButton>("Edit text").Click();
        session.Type("Typed");
        session.Press("Escape");

        session.Press("Escape");
        session.Type(" on");
        session.Press("Tab", KeyboardModifierState.Control);
        session.Press("Enter");

        Assert.Equal("Typed on", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Click_On_The_Frame_Of_Page_Layout_Leaves_The_Caret_In_The_Text()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Command("view.page-layout");
        session.App.RenderFrame();
        UiElement dialog = session.Modal!;
        session.Find<StandardButton>("Edit text").Click();
        session.Type("Typed");
        session.App.RenderFrame();

        session.Click(new BPoint(dialog.Bounds.Left + 5, dialog.Bounds.Bottom - 5));
        session.Type(" on");
        session.Find<StandardButton>("Apply").Click();

        Assert.Equal("Typed on", session.App.Document.PlainText);
    }

    [Fact]
    public void The_Main_Button_Of_Page_Layout_Ends_What_Is_Going_On()
    {
        using var session = new WriterSession();
        session.Command("view.page-layout");
        Assert.Equal("Close", Main());

        session.Find<StandardButton>("Edit text").Click();
        Assert.Equal("Apply", Main());
        session.Find<StandardButton>("Discard").Click();
        Assert.Equal("Close", Main());

        string Main() => Assert.Single(Buttons(session.Modal!), button => button.IsDefault).Text;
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

            // The labels and the fields of a form scroll, and are its only child that does.
            foreach (StandardScrollView fields in content.Children.OfType<StandardScrollView>())
            {
                UiElement rows = Assert.Single(fields.Children);
                AssertApart([.. rows.Children], what);
                Assert.All(rows.Children, row => Assert.True(row.Bounds.Left >= fields.Bounds.Left && row.Bounds.Right <= fields.Bounds.Right, what + " is cut at the side."));

                // The name of every choice ends before the arrow.
                Assert.All(rows.Children.OfType<StandardComboBox>().SelectMany(list => list.Items, (list, item) => (list, item)), choice =>
                    Assert.True(BTextMeasurer.MeasureAdvance(choice.item.Text, choice.list.Font) <= choice.list.Bounds.Width - 30, $"{what}: '{choice.item.Text}' is cut."));
            }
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
