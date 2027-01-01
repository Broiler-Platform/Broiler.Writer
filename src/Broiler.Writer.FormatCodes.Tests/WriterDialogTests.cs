using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.PrintDialog.Standard;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.ScrollView.Standard;
using Broiler.UI.SpinBox.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What all dialogs have in common: how they look, which button is the main one and what presses it, where
/// the keyboard is, and how a form says what is wrong with it.
/// </summary>
public sealed class WriterDialogTests
{
    // --- The look ----------------------------------------------------------------------

    [Fact]
    public void Every_Dialog_Has_The_Same_Title_Frame_And_Labels()
    {
        int seen = 0;
        foreach ((string name, WriterSession session) in WriterForms.All())
        {
            seen++;
            UiElement dialog = session.Modal!;
            Same(WriterPalette.DialogTitle, "TitleBarBackground");
            Same(WriterPalette.Title, "TitleForeground");
            Same(WriterPalette.EditorBorder, "BorderColor");
            Same(WriterPalette.EditorBorder, "ActiveBorderColor");
            Same(WriterDialogs.TitleFont, "TitleFont");
            Same(WriterDialogs.LabelFont, "LabelFont");
            Same(WriterPalette.Muted, "LabelForeground");

            // Not every kind of dialog has all of these to set.
            void Same(object expected, string property) =>
                Assert.True(dialog.GetType().GetProperty(property)?.GetValue(dialog) is not { } value || expected.Equals(value),
                    $"{name}: {property} is {dialog.GetType().GetProperty(property)?.GetValue(dialog)}.");
        }

        Assert.True(seen > 50, "Only " + seen + " dialogs were opened.");
    }

    [Fact]
    public void Every_Dialog_Has_One_Main_Button_And_Ends_In_The_Way_Out()
    {
        foreach ((string name, WriterSession session) in WriterForms.All())
        {
            StandardButton[] buttons = [.. Buttons(session).OrderBy(button => button.Bounds.Bottom).ThenBy(button => button.Bounds.Right)];
            StandardButton[] main = [.. buttons.Where(button => button.IsDefault)];
            Assert.True(main.Length == 1, name + " has " + main.Length + " main buttons.");

            // What loses something is never what Enter does. Neither is giving up, where there is anything else.
            Assert.DoesNotContain(main[0].Text, new[] { "Discard", "Replace", "Save anyway" });
            Assert.True((main[0].Text == "Cancel") == (name == "another file"), name + " has " + main[0].Text + " as its main button.");

            // Broiler.UI has the color dialog's the other way round.
            string last = name is "format.text-color" or "format.highlight" ? "OK" : name == "help.about" ? "OK" : buttons.Length == 1 || name is "view.page-layout" or "graphics.pages" or "problem" ? "Close" : "Cancel";
            Assert.True(buttons[^1].Text == last, name + " ends in " + buttons[^1].Text + ".");
        }
    }

    [Theory]
    [InlineData("paragraph.numbering", "List: A new list", "Markers of a new list: 1, 2, 3", "Level: Level 1")]
    [InlineData("paragraph.properties", "Outline level: Unchanged")]
    [InlineData("page.setup", "Orientation: Portrait")]
    [InlineData("page.section-break", "Where it starts: On the next page", "Page numbers: 1, 2, 3")]
    [InlineData("page.running-content", "Pages: Every page", "Part of the page: Header")]
    [InlineData("page.running-content-link", "Pages: Every page", "Part of the page: Header", "What it shows: The one of the section before")]
    [InlineData("page.pagination", "Keep on one page with the next paragraph: Unchanged", "Keep its lines on one page: Unchanged", "Starts on: Unchanged")]
    [InlineData("table.row-height", "The row is: At least that high")]
    [InlineData("table.cell-properties", "Text stands: Unchanged")]
    [InlineData("table.cell-borders", "Edge: All four", "Line: Solid")]
    [InlineData("table.properties", "Position: At the left", "Fit the columns to what is in them: No", "Keep the table on one page: No")]
    [InlineData("table.row-properties", "This row may go on to the next page: Yes", "Keep this row on one page with the next: No")]
    [InlineData("graphics.insert-shape", "Kind: Text box")]
    [InlineData("graphics.picture", "Keep the proportions: Yes")]
    [InlineData("graphics.placement", "Placed from: Its paragraph", "Behind the text: No")]
    [InlineData("graphics.wrap", "The text goes: On, as if it were not there", "Beside it: Where there is more room")]
    public void What_Can_Only_Be_One_Of_A_Few_Things_Is_Chosen_From_A_List(string command, params string[] lists)
    {
        using WriterSession session = WriterForms.Open(command)!;

        Assert.Equal(lists, WriterForms.Fields(session.Modal).OfType<UiComboBox>().Select(list => list.GetSemanticNode().Name));
    }

    [Fact]
    public void What_A_Document_Has_Can_Be_Chosen_Even_If_No_List_Would_Offer_It()
    {
        WriterFormField field = WriterFormField.Choice("Page numbers", "DecimalZero", ("Decimal", "1, 2, 3"), ("UpperRoman", "I, II, III"));
        var list = Assert.IsType<StandardComboBox>(field.Create());

        Assert.Equal("DecimalZero", WriterFormField.Read(list));
        Assert.Equal(3, list.Items.Count);

        // Nothing on an open list says that there is more to scroll to, so it shows all it has.
        Assert.Equal(3, list.MaxDropDownItems);
    }

    [Theory]
    [InlineData("page.setup", "400, 600", "portrait", "50, 60, 70, 80", "30, 40", "2, 12")]
    [InlineData("page.setup", "600, 400", "landscape", "50, 60, 70, 80", "30, 40", "1, 0")]
    [InlineData("page.section", "OddPage", "3, 10", "5", "UpperRoman")]
    [InlineData("table.properties", "75 percent", "Center", "yes", "0", "yes")]
    [InlineData("table.properties", "300 points", "Start", "no", "12", "no")]
    [InlineData("table.row-properties", "1", "no", "yes")]
    [InlineData("table.row-height", "30", "exact")]
    [InlineData("table.column-width", "120")]
    [InlineData("graphics.picture", "45, 30", "no", "A blue field", "10, 0, 5, 0")]
    [InlineData("graphics.placement", "paragraph-page", "1", "-12, 24", "80, 50", "yes", "3")]
    [InlineData("graphics.placement", "page", "2", "12, 24", "80, 50", "no", "0")]
    [InlineData("graphics.wrap", "TopAndBottom", "Left", "6")]
    public void What_A_Form_Applied_Is_What_It_Shows_The_Next_Time(string command, params string[] values)
    {
        using WriterSession session = WriterForms.Open(command)!;
        Assert.NotEqual(values, Shown());
        WriterForms.Fill(session.Modal, values);
        session.Press("Enter");
        Assert.Null(session.Modal);

        session.Command(command);

        Assert.Equal(values, Shown());

        string[] Shown() => [.. WriterForms.Fields(session.Modal).Select(WriterFormField.Read)];
    }

    // --- The keyboard ------------------------------------------------------------------

    [Fact]
    public void Enter_Presses_The_Main_Button_Once_From_Every_Field()
    {
        int pressed = 0;
        foreach (string name in WriterForms.All().Select(dialog => dialog.Name).ToArray())
        {
            for (int index = 0; ; index++)
            {
                using WriterSession session = WriterForms.Open(name)!;
                if (session.Modal is StandardFileDialog or null || Fields(session).ElementAtOrDefault(index) is not { } field)
                    break;

                int presses = 0;
                WriterDialogs.MainButton(session.Modal!)!.Clicked += (_, _) => presses++;
                session.Front.SetFocus(field);
                session.Press("Enter");

                Assert.True(presses == 1, $"{name}: Enter in {field.GetSemanticNode().Name} pressed the main button {presses} times.");
                pressed++;
            }
        }

        Assert.True(pressed > 80, "Only " + pressed + " fields were tried.");

        static IEnumerable<UiElement> Fields(WriterSession session) => WriterSession.Visible([session.Modal!])
            .Where(element => element.CanFocus && element is StandardEdit or UiComboBox);
    }

    [Fact]
    public void Enter_In_A_List_That_Is_Open_Chooses_And_Stays()
    {
        using WriterSession session = WriterForms.Open("page.setup")!;
        var orientation = Assert.Single(WriterForms.Fields(session.Modal).OfType<UiComboBox>());
        session.Front.SetFocus(orientation);

        session.Press("Space");
        Assert.True(orientation.IsDropDownOpen);
        session.Press("Down");
        session.Press("Enter");

        Assert.False(orientation.IsDropDownOpen);
        Assert.Equal("Landscape", orientation.SelectedItem!.Text);
        Assert.Null(session.App.Document.PageGeometry);
        session.Press("Enter");
        Assert.Null(session.Modal);
        Assert.True(session.App.Document.PageGeometry!.Width > session.App.Document.PageGeometry.Height);
    }

    [Fact]
    public void Tab_Stops_At_Each_Field_Once_And_Selects_What_Is_In_It()
    {
        int fields = 0;
        foreach ((string name, WriterSession session) in WriterForms.All())
        {
            var stops = new HashSet<UiElement>();
            for (session.Press("Tab"); session.Front.FocusedElement is { } stop && stops.Add(stop); session.Press("Tab"))
            {
                // Its frame was a stop of its own, where a number typed went nowhere.
                Assert.False(stop is StandardSpinBox, name + ": " + stop.GetSemanticNode().Name);
                if (stop is not StandardEdit field)
                    continue;
                fields++;
                Assert.True(field.SelectionLength == field.Text.Length, $"{name}: '{field.Text}' in {field.GetSemanticNode().Name} is not selected.");

                // Two selections would not show where one is typing.
                Assert.DoesNotContain(WriterSession.Visible([session.Modal!]).OfType<StandardEdit>(), other => other != field && other.HasSelection);
            }

            Assert.NotEmpty(stops);
        }

        Assert.True(fields > 60, "Only " + fields + " fields were reached.");
    }

    [Fact]
    public void A_Field_Left_With_The_Mouse_Shows_No_Selection_Any_More()
    {
        using WriterSession session = WriterForms.Open("table.insert")!;
        var rows = (StandardEdit)WriterForms.Fields(session.Modal)[0];
        Assert.Equal(1, rows.SelectionLength);

        session.Click(WriterForms.Fields(session.Modal)[1]);

        Assert.NotSame(rows, session.Front.FocusedElement);
        Assert.Equal(0, rows.SelectionLength);
    }

    [Fact]
    public void A_Size_Typed_In_The_Font_Dialog_Is_Applied_With_Enter()
    {
        using WriterSession session = WriterForms.Open("format.font")!;
        var dialog = Assert.IsType<StandardFontDialog>(session.Modal);
        StandardEdit size = Assert.Single(WriterSession.Visible([dialog.SizeSpin]).OfType<StandardEdit>());
        session.Press("Tab");
        Assert.Same(dialog.FamilyList, session.Front.FocusedElement);
        session.Press("Tab");
        Assert.Same(size, session.Front.FocusedElement);

        // The arrows go through the sizes from there as well.
        session.Press("Up");
        Assert.Equal("13", size.Text);

        size.SelectAll();
        session.Type("x");
        session.Press("Enter");
        Assert.Same(dialog, session.Modal);
        Assert.NotEqual("x", size.Text);

        size.SelectAll();
        session.Type("20");
        session.Press("Enter");
        Assert.Null(session.Modal);
        Assert.Equal(20f, session.App.Document.Paragraphs[0].StyleAt(0).FontSize);
    }

    [Fact]
    public void Pages_That_Cannot_Be_Printed_Keep_The_Print_Dialog_Open()
    {
        using WriterSession session = WriterForms.Open("file.print")!;
        var dialog = Assert.IsType<StandardPrintDialog>(session.Modal);
        session.Front.SetFocus(dialog.PagesEdit);

        session.Type("all but one");
        session.Press("Enter");
        Assert.Same(dialog, session.Modal);

        dialog.PagesEdit.SelectAll();
        session.Type("1");
        session.Press("Enter");
        Assert.Null(session.Modal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Click_Beside_The_Fields_Leaves_The_Keyboard_Where_It_Was(bool dialogWindows)
    {
        using WriterSession session = WriterForms.Open("table.insert", dialogWindows: dialogWindows)!;
        UiElement dialog = session.Modal!;
        UiElement rows = WriterForms.Fields(dialog)[0];
        Assert.Same(rows, session.Front.FocusedElement);

        // What is typed first takes the place of what is there.
        session.Type("1");

        // Below the fields, where a button could be. A screen reader does not hear of it: it would read the
        // field out again.
        WriterForm form = WriterForms.Form(dialog);
        int changes = 0;
        session.Front.SemanticChanged += (_, e) => changes += e.Change == UiSemanticChangeKind.FocusChanged ? 1 : 0;
        session.Click(new BPoint(form.Bounds.Left + 4, form.Bounds.Bottom - 4));
        Assert.Same(rows, session.Front.FocusedElement);
        Assert.Equal(0, changes);
        session.Type("0");

        // And on the title, which is how a dialog is moved.
        ClickTitle();
        Assert.Same(rows, session.Front.FocusedElement);
        session.Type("0");

        // It is where it was, and not where it was at first.
        session.Press("Tab");
        session.Type("1");
        ClickTitle();
        session.Type("2");

        // It closed the dialog here and inserted nothing.
        session.Press("Enter");
        Assert.Null(session.Modal);
        DocumentTable table = Assert.Single(session.App.Document.Tables);
        Assert.Equal((100, 12), (table.Rows.Count, table.ColumnWidths.Count));

        void ClickTitle() => session.Click(new BPoint(dialog.Bounds.Left + (dialog.Bounds.Width / 2), dialog.Bounds.Top + 10));
    }

    [Theory]
    [InlineData("unsaved changes", "Save")]
    [InlineData("another file", "Cancel")]
    [InlineData("password", "Password")]
    [InlineData("format.link", "Address, with http, https or mailto")]
    [InlineData("paragraph.named-styles", "Style name")]
    public void The_Keyboard_Starts_Where_The_Answer_Is(string name, string first)
    {
        using WriterSession session = WriterForms.Open(name)!;

        Assert.Equal(first, session.Front.FocusedElement!.GetSemanticNode().Name);
    }

    [Theory]
    [InlineData("save notes")]
    [InlineData("save review")]
    [InlineData("view.notes")]
    public void Notes_Are_Read_First_And_Closed_With_Enter(string name)
    {
        using WriterSession session = WriterForms.Open(name)!;
        var dialog = (UiDialog)session.Modal!;
        string? result = null;
        dialog.ResultCompleted += (_, e) => result = e.Result.Kind.ToString();
        Assert.IsType<StandardRichEdit>(session.Front.FocusedElement);

        session.Press("Enter");

        // The save review goes on to another format. To save anyway has to be pressed for itself.
        Assert.Equal(name == "save review" ? "Rejected" : "Accepted", result);
    }

    [Theory]
    [InlineData("unsaved changes", "Untitled document", "Save changes before continuing?")]
    [InlineData("another file", "taken.rtf", "Replace it? What is in it now would be lost.")]
    public void A_Question_Is_Said_Aloud_With_What_It_Is_About(string name, string about, string question)
    {
        using var session = new WriterSession();
        List<string> said = Announcements(session.App.Session);
        session.Type("Typed");
        using var folder = new WriterFixtures.TemporaryFolder();
        if (name == "another file")
        {
            File.WriteAllText(folder.File("taken.rtf"), "somebody else's");
            session.Command("file.save-as");
            Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("taken.rtf"));
        }
        else
            session.App.RequestClose();

        string all = Assert.Single(said, message => message.Contains(question, StringComparison.Ordinal));
        Assert.StartsWith(about, all);

        // It was said once the keyboard was on a button. It is not said again for every one Tab goes to, nor
        // for a click on the title.
        session.Press("Tab");
        session.Press("Tab");
        session.App.RenderFrame();
        BRect dialog = session.Modal!.Bounds;
        session.Click(new BPoint(dialog.Left + (dialog.Width / 2), dialog.Top + 10));
        Assert.Single(said, message => message.Contains(question, StringComparison.Ordinal));
    }

    // --- Back on a phone ----------------------------------------------------------------

    [Theory]
    [InlineData("a form")]
    [InlineData("a list in a form")]
    [InlineData("a question")]
    [InlineData("Page Layout")]
    [InlineData("the objects of Page Layout")]
    [InlineData("a menu")]
    [InlineData("the search")]
    [InlineData("the search, from the document")]
    public void Back_Closes_What_Is_In_Front_And_Only_Then_Leaves(string front)
    {
        int closes = 0;
        using var session = new WriterSession(360, 640, requestClose: () => closes++, compactMode: true, codes: false);
        bool isModified = front == "a question";
        if (isModified)
            session.Type("Typed");
        switch (front)
        {
            case "a form" or "a list in a form":
                session.Command("page.setup");
                break;
            case "a question":
                session.App.GoBack();
                break;
            case "Page Layout" or "the objects of Page Layout":
                session.Command("view.page-layout");
                break;
            case "a menu":
                session.Choose("Edit");
                break;
            default:
                session.Command("edit.find");
                break;
        }

        session.App.RenderFrame();
        if (front == "a list in a form")
        {
            var list = Assert.Single(WriterForms.Fields(session.Modal).OfType<UiComboBox>());
            session.Click(list);
            session.App.GoBack();
            Assert.False(list.IsDropDownOpen);
            Assert.NotNull(session.Modal);
        }

        if (front == "the objects of Page Layout")
            session.Find<StandardButton>("Edit objects").Click();
        if (front == "the search, from the document")
            session.App.Session.SetFocus(session.App.EditorSurface);

        session.App.GoBack();

        Assert.Equal(0, closes);
        Assert.Null(session.Modal);
        Assert.False(session.App.Menu.IsOpen);
        Assert.False(session.App.SearchBar.IsOpen);

        session.App.GoBack();
        Assert.Equal(isModified ? 0 : 1, closes);
        Assert.Equal(isModified, session.Modal is not null);
    }

    // --- What is wrong -----------------------------------------------------------------

    /// <summary>A command, the field that is to blame, or -1 for none, and what is put in all of them.</summary>
    public static TheoryData<string, int, string[]> Refusals => new()
    {
        { "format.language", 0, [""] },
        { "format.language", 0, ["not a tag"] },
        { "format.link", 0, ["", "https://example.com"] },
        { "format.link", 1, ["Text", ""] },
        { "format.link", 1, ["Text", "javascript:alert(1)"] },
        { "paragraph.named-styles", 0, [""] },
        { "paragraph.named-styles", 0, ["Unheard of"] },
        { "paragraph.properties", 0, ["1", "", "", "", "", ""] },
        { "paragraph.properties", 1, ["", "tall", "", "", "", ""] },
        { "paragraph.properties", 1, ["", "wide 3", "", "", "", ""] },
        { "paragraph.properties", 2, ["", "", "1, 2", "", "", ""] },
        { "paragraph.properties", 3, ["", "", "", "reddish", "", ""] },
        { "paragraph.properties", 4, ["", "", "", "", "9", ""] },
        { "paragraph.tabs", 0, ["72"] },
        { "paragraph.numbering", 0, ["continue", "Decimal", "1", "1", ""] },
        { "paragraph.numbering", 3, ["new", "Decimal", "1", "0", ""] },
        { "paragraph.numbering", 4, ["new", "Decimal", "1", "1", "wide"] },
        { "page.setup", 0, ["1, 2", "portrait", "72, 72, 72, 72", "36, 36", "1, 0"] },
        { "page.setup", 2, ["595, 842", "portrait", "72, 72, 72", "36, 36", "1, 0"] },
        { "page.setup", 2, ["595, 842", "portrait", "400, 400, 72, 72", "36, 36", "1, 0"] },
        { "page.setup", 2, ["595, 842", "landscape", "72, 72, 300, 300", "36, 36", "1, 0"] },
        { "page.setup", 3, ["595, 842", "portrait", "72, 72, 72, 72", "36", "1, 0"] },
        { "page.setup", 3, ["595, 842", "portrait", "72, 72, 72, 72", "36, 73", "1, 0"] },
        { "page.setup", 4, ["595, 842", "portrait", "72, 72, 72, 72", "36, 36", "17, 0"] },
        { "page.setup", 4, ["595, 842", "portrait", "72, 72, 72, 72", "36, 36", "16, 100"] },
        { "page.section", 1, ["Continuous", "0, 0", "continue", "Decimal"] },
        { "page.section", 1, ["Continuous", "16, 100", "continue", "Decimal"] },
        { "page.section", 2, ["Continuous", "1, 0", "next", "Decimal"] },
        { "page.running-content-link", -1, ["default", "header", "link"] },
        { "page.pagination", 2, ["", "", "1", ""] },
        { "page.pagination", 3, ["", "", "", "soft"] },
        { "table.insert", 0, ["0", "2"] },
        { "table.insert", 1, ["2", "33"] },
        { "table.merge", 0, ["3", "1"] },
        { "table.merge", 1, ["1", "3"] },
        { "table.merge", 1, ["1", "1"] },
        { "table.column-width", 0, ["0"] },
        { "table.row-height", 0, ["-1", "minimum"] },
        { "table.row-height", 0, ["0", "exact"] },
        { "table.cell-properties", 0, ["1", "", ""] },
        { "table.cell-properties", 2, ["", "", "reddish"] },
        { "table.cell-borders", 2, ["all", "Solid", "0", "#000000"] },
        { "table.cell-borders", 3, ["all", "Solid", "1", "reddish"] },
        { "table.properties", 0, ["wide", "Start", "no", "0", "no"] },
        { "table.properties", 0, ["101%", "Start", "no", "0", "no"] },
        { "table.properties", 0, ["300", "Start", "no", "0", "no"] },
        { "table.properties", 3, ["auto", "Start", "no", "far", "no"] },
        { "table.row-properties", 0, ["3", "yes", "no"] },
        { "graphics.insert-shape", 1, ["rectangle", "0, 1", ""] },
        { "graphics.picture", 0, ["90", "yes", "", "0, 0, 0, 0"] },
        { "graphics.picture", 0, ["100, 100", "yes", "", "0, 0, 0, 0"] },
        { "graphics.picture", 0, ["90, 2000", "yes", "", "0, 0, 0, 0"] },
        { "graphics.picture", 3, ["90, 60", "yes", "", "0"] },
        { "graphics.picture", 3, ["90, 60", "yes", "", "50, 0, 50, 0"] },
        { "graphics.placement", 1, ["paragraph", "2", "0, 0", "100, 60", "no", "0"] },
        { "graphics.placement", 1, ["page", "0", "0, 0", "100, 60", "no", "0"] },
        { "graphics.placement", 2, ["paragraph", "1", "0", "100, 60", "no", "0"] },
        { "graphics.placement", 3, ["paragraph", "1", "0, 0", "100", "no", "0"] },
        { "graphics.placement", 5, ["paragraph", "1", "0, 0", "100, 60", "no", "-1"] },
        { "graphics.wrap", 2, ["Square", "Left", "far"] },
    };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void A_Form_That_Cannot_Be_Applied_Goes_To_The_Field_To_Blame(string command, int field, string[] values)
    {
        using WriterSession session = WriterForms.Open(command)!;
        UiElement dialog = session.Modal!;
        List<string> said = Announcements(session.Front);
        RichTextDocument document = session.App.Document;
        UiElement[] fields = WriterForms.Fields(dialog);
        BColor[] borders = [.. fields.Select(Border)];
        WriterForms.Fill(dialog, values);

        session.Click(WriterDialogs.MainButton(dialog)!);

        Assert.Same(dialog, session.Modal);
        Assert.Same(document, session.App.Document);
        string error = WriterForms.Form(dialog).Error;
        Assert.NotEqual(string.Empty, error);
        Assert.Equal(new[] { error }, said);
        Assert.Contains(error, session.App.RenderFrame().Commands.OfType<Broiler.Graphics.RenderList.BRenderCommand.DrawText>()
            .Aggregate(string.Empty, (text, command) => text + command.Text.Text + " "));
        for (int index = 0; index < fields.Length; index++)
        {
            bool isToBlame = index == field;
            Assert.Equal(isToBlame ? WriterPalette.ProblemMark : borders[index], Border(fields[index]));
            Assert.Equal(isToBlame ? error : string.Empty, fields[index].ToolTipText ?? string.Empty);
        }

        if (field >= 0)
            Assert.Same(fields[field], session.Front.FocusedElement);
    }

    [Fact]
    public void What_Was_Wrong_Is_Forgotten_As_Soon_As_It_Is_Changed()
    {
        using WriterSession session = WriterForms.Open("table.insert")!;
        UiElement dialog = session.Modal!;
        var rows = (StandardEdit)WriterForms.Fields(dialog)[0];
        (BColor, BColor) before = (rows.BorderColor, rows.FocusRing);

        session.Type("many");
        session.Press("Enter");
        Assert.NotEqual(string.Empty, WriterForms.Form(dialog).Error);
        Assert.NotEqual(before, (rows.BorderColor, rows.FocusRing));

        // It is selected, so the next thing typed takes its place.
        session.Type("3");
        Assert.Equal("3", rows.Text);
        Assert.Equal(string.Empty, WriterForms.Form(dialog).Error);
        Assert.Equal(before, (rows.BorderColor, rows.FocusRing));
        Assert.Equal(string.Empty, rows.ToolTipText);

        session.Press("Enter");
        Assert.Equal(3, Assert.Single(session.App.Document.Tables).Rows.Count);
    }

    [Fact]
    public void A_Long_Error_Moves_The_Fields_No_Further_Than_It_Needs_And_The_Buttons_Not_At_All()
    {
        using WriterSession session = WriterForms.Open("paragraph.properties")!;
        UiElement dialog = session.Modal!;
        UiElement[] fields = WriterForms.Fields(dialog);
        double[] before = [.. fields.Select(field => field.Bounds.Top)];
        BRect[] buttons = [.. Buttons(session).Select(button => button.Bounds)];

        // One that takes a second line, however wide the letters are.
        WriterForm form = WriterForms.Form(dialog);
        string error = "An error";
        while (BTextMeasurer.MeasureAdvance(error, WriterDialogs.LabelFont) <= form.Bounds.Width)
            error += " in many words";
        form.Refuse(error, 1);
        session.App.RenderFrame();

        double line = BTextMeasurer.GetLineHeight(WriterDialogs.LabelFont);
        double[] moved = [.. fields.Select((field, index) => before[index] - field.Bounds.Top)];
        Assert.InRange(moved[^1], 1, line);
        Assert.Equal(moved.Order(), moved);
        Assert.Equal(buttons, Buttons(session).Select(button => button.Bounds));
    }

    // --- Little room -------------------------------------------------------------------

    [Theory]
    [InlineData(1120, 780)]
    [InlineData(360, 640)]
    public void A_Long_File_Name_Without_A_Space_Is_Shown_To_Its_End(double width, double height)
    {
        using var session = new WriterSession(width, height);
        using var folder = new WriterFixtures.TemporaryFolder();
        string name = string.Concat(Enumerable.Repeat("QuarterlyReport", 8)) + ".rtf";
        File.WriteAllText(folder.File(name), "somebody else's");
        session.Type("Mine");
        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File(name));

        var drawn = session.App.RenderFrame().Commands.OfType<Broiler.Graphics.RenderList.BRenderCommand.DrawText>()
            .Where(command => command.Text.Font.Size == WriterDialogs.HeadingFont.Size && command.Text.Font.Weight == WriterDialogs.HeadingFont.Weight).ToArray();
        Assert.Equal(name, string.Concat(drawn.Select(command => command.Text.Text)));
        WriterForm form = WriterForms.Form(session.Modal);
        Assert.All(drawn, command => Assert.True(command.Origin.X + BTextMeasurer.MeasureAdvance(command.Text.Text, command.Text.Font) <= form.Bounds.Right + 0.5,
            $"'{command.Text.Text}' runs out of the dialog."));
    }

    /// <summary>A phone held upright, with its keyboard over half of it.</summary>
    [Theory]
    [InlineData("paragraph.properties")]
    [InlineData("page.setup")]
    [InlineData("graphics.placement")]
    [InlineData("paragraph.named-styles")]
    public void Tab_Brings_Every_Field_Of_A_Long_Form_Into_View(string command)
    {
        using WriterSession session = WriterForms.Open(command, 360, 330, compactMode: true)!;
        UiElement dialog = session.Modal!;
        UiElement[] fields = WriterForms.Fields(dialog);
        Assert.All(Buttons(session), button => Assert.True(Inside(button.Bounds, new BRect(0, 0, 360, 330)), button.Text + " is out of sight."));
        BRect room = Assert.Single(WriterForms.Form(dialog).Children.OfType<StandardScrollView>()).Bounds;

        var seen = new HashSet<UiElement>();
        for (int turn = 0; turn < (2 * fields.Length) + 8; turn++)
        {
            session.App.RenderFrame();
            if (session.Front.FocusedElement is { } focused && fields.Contains(focused))
            {
                Assert.True(Inside(focused.Bounds, room), $"{focused.GetSemanticNode().Name} is at {focused.Bounds} in {room}.");
                seen.Add(focused);
            }

            session.Press("Tab", turn <= fields.Length + 3 ? KeyboardModifierState.None : KeyboardModifierState.Shift);
        }

        Assert.Equal(fields.Length, seen.Count);
    }

    [Theory]
    [InlineData(651, 511)]
    [InlineData(360, 640)]
    [InlineData(1600, 1100)]
    public void A_Dialog_Goes_Where_It_Would_Have_Opened_When_The_Window_Changes(double width, double height)
    {
        foreach ((string name, WriterSession session) in WriterForms.All())
        {
            BRect before = session.Modal!.Bounds;
            session.Resize(width, height);

            using WriterSession opened = WriterForms.Open(name, width, height)!;
            Assert.True(opened.Modal!.Bounds == session.Modal.Bounds, $"{name} is at {session.Modal.Bounds} and not at {opened.Modal.Bounds}.");

            session.Resize(1120, 780);
            Assert.Equal(before, session.Modal.Bounds);
        }
    }

    [Fact]
    public void A_Dialog_That_Was_Moved_Stays_Where_It_Was_Put_As_Far_As_It_Fits()
    {
        using WriterSession session = WriterForms.Open("table.insert")!;
        UiElement dialog = session.Modal!;
        BRect before = dialog.Bounds;
        var title = new BPoint(before.Left + (before.Width / 2), before.Top + 10);
        session.Drag([title, new BPoint(title.X - 100, title.Y + 150)]);
        session.App.RenderFrame();
        BRect moved = dialog.Bounds;
        Assert.Equal(new BRect(before.Left - 100, before.Top + 150, before.Width, before.Height), moved);

        session.Resize(1000, 760);
        Assert.Equal(moved, dialog.Bounds);

        session.Resize(700, 400);
        Assert.Equal(moved.Size, dialog.Bounds.Size);
        Assert.Equal(400, dialog.Bounds.Bottom);
        Assert.True(Inside(dialog.Bounds, new BRect(0, 0, 700, 400)));
    }

    [Fact]
    public void A_Short_Form_Goes_Out_Of_The_Way_Of_A_Phones_Keyboard()
    {
        using WriterSession session = WriterForms.Open("table.insert", 360, 640, compactMode: true)!;
        UiElement dialog = session.Modal!;
        BRect before = dialog.Bounds;

        // Less than half of the dialog was left to be seen here, and none of its fields.
        session.Resize(360, 330);

        BRect room = Assert.Single(WriterForms.Form(dialog).Children.OfType<StandardScrollView>()).Bounds;
        Assert.All(WriterForms.Fields(dialog), field => Assert.True(Inside(field.Bounds, room)));
        Assert.All(Buttons(session), button => Assert.True(Inside(button.Bounds, new BRect(0, 0, 360, 330))));

        session.Resize(360, 640);
        Assert.Equal(before, dialog.Bounds);
    }

    [Fact]
    public void A_Button_Stays_Under_The_Finger_That_Puts_The_Keyboard_Away()
    {
        using WriterSession session = WriterForms.Open("table.insert", 360, 330, compactMode: true)!;
        UiElement dialog = session.Modal!;
        BRect before = dialog.Bounds;
        BRect apply = WriterForms.Button(dialog, "Apply").Bounds;
        var finger = new BPoint(apply.Left + (apply.Width / 2), apply.Top + (apply.Height / 2));

        session.Touch(finger, TouchContactState.Pressed);
        session.Resize(360, 640);
        Assert.Equal(before, dialog.Bounds);
        session.Touch(finger, TouchContactState.Released);

        Assert.Null(session.Modal);
        Assert.Single(session.App.Document.Tables);
    }

    [Fact]
    public void A_Dialog_Goes_To_Its_Place_Once_The_Finger_Is_Up()
    {
        using WriterSession session = WriterForms.Open("table.insert", 360, 640, compactMode: true)!;
        UiElement field = WriterForms.Fields(session.Modal)[1];
        session.Hold(field);
        session.Resize(360, 330);
        session.Release(field);
        session.App.RenderFrame();

        using WriterSession opened = WriterForms.Open("table.insert", 360, 330, compactMode: true)!;
        Assert.Equal(opened.Modal!.Bounds, session.Modal!.Bounds);
    }

    [Fact]
    public void A_Field_Stays_In_View_When_The_Keyboard_Of_A_Phone_Comes_Up()
    {
        using WriterSession session = WriterForms.Open("paragraph.properties", 360, 640, compactMode: true)!;
        UiElement dialog = session.Modal!;
        UiElement border = WriterForms.Fields(dialog)[4];
        session.Click(border);

        session.Resize(360, 330);
        session.App.RenderFrame();

        BRect room = Assert.Single(WriterForms.Form(dialog).Children.OfType<StandardScrollView>()).Bounds;
        Assert.Same(border, session.Front.FocusedElement);
        Assert.True(Inside(border.Bounds, room), $"The field is at {border.Bounds} in {room}.");
        Assert.All(Buttons(session), button => Assert.True(Inside(button.Bounds, new BRect(0, 0, 360, 330)), button.Text + " is out of sight."));
    }

    /// <summary>With an error of two lines, which leaves the fields less room, and with one of a single line.</summary>
    [Theory]
    [InlineData("paragraph.properties", 0, "1", 2)]
    [InlineData("graphics.placement", 1, "2", 1)]
    public void A_Refusal_Scrolls_To_Its_Field(string command, int wrong, string value, int lines)
    {
        using WriterSession session = WriterForms.Open(command, 360, 330, compactMode: true)!;
        UiElement dialog = session.Modal!;
        UiElement[] fields = WriterForms.Fields(dialog);
        WriterForms.Set(fields[wrong], value);
        session.Front.SetFocus(fields[^1]);
        fields[^1].BringIntoView();
        session.App.RenderFrame();
        BRect before = Room();
        Assert.False(Inside(fields[wrong].Bounds, before));

        session.Press("Enter");
        session.App.RenderFrame();

        Assert.Equal(lines > 1, Room().Height < before.Height);
        Assert.Same(fields[wrong], session.Front.FocusedElement);
        Assert.True(Inside(fields[wrong].Bounds, Room()), $"The field is at {fields[wrong].Bounds} in {Room()}.");

        BRect Room() => Assert.Single(WriterForms.Form(dialog).Children.OfType<StandardScrollView>()).Bounds;
    }

    private static BColor Border(UiElement field) => field is StandardEdit edit ? edit.BorderColor : ((StandardComboBox)field).BorderColor;

    private static IEnumerable<StandardButton> Buttons(WriterSession session) =>
        WriterSession.Visible(session.Modal!.Children).OfType<StandardButton>().Where(button => button.Text.Length > 0 && !button.Bounds.IsEmpty);

    private static bool Inside(BRect inner, BRect outer) =>
        inner.Left >= outer.Left - 0.01 && inner.Top >= outer.Top - 0.01 && inner.Right <= outer.Right + 0.01 && inner.Bottom <= outer.Bottom + 0.01;

    private static List<string> Announcements(UiSession session)
    {
        var said = new List<string>();
        session.SemanticChanged += (_, e) =>
        {
            if (e.Change == UiSemanticChangeKind.StatusAnnounced && e.Message is { Length: > 0 } message)
                said.Add(message);
        };
        return said;
    }
}
