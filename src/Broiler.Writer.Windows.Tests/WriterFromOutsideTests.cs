using System.Drawing;
using System.Globalization;

namespace Broiler.Writer.Windows.Tests;

/// <summary>
/// What the Writer is to somebody on Windows who types, and to a program that reads it out. The roadmap asks for
/// this from outside, because everything can be right inside the process and arrive nowhere. What it calls the exit
/// checks of its milestones is done here with real keys.
/// </summary>
/// <remarks>
/// Do not touch the keyboard or the mouse while these run. They have both, the clipboard, and the front of the
/// desktop, which is why all of them are in one class: xUnit runs those one after the other.
/// </remarks>
public sealed class WriterFromOutsideTests(ITestOutputHelper output) : IDisposable
{
    /// <summary>A word that is half bold, and the same word three more times, once on the next page.</summary>
    private const string Apples = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\f0\fs24 An ap{\b ple} a day.\par Another apple.\page\par One more apple, and an apple.\par}";

    /// <summary>A PDF that says "Quarterly figures" to whoever knows "open sesame".</summary>
    private const string LockedPdf =
        "JVBERi0xLjcKMSAwIG9iago8PCAvVHlwZSAvQ2F0YWxvZyAvUGFnZXMgMiAwIFIgPj4KZW5kb2JqCjIgMCBvYmoKPDwgL1R5cGUgL1BhZ2VzIC9LaWRzIFszIDAgUl0gL0NvdW50IDEgPj4KZW5kb2" +
        "JqCjMgMCBvYmoKPDwgL1R5cGUgL1BhZ2UgL1BhcmVudCAyIDAgUiAvTWVkaWFCb3ggWzAgMCA2MTIgNzkyXSAvUmVzb3VyY2VzIDw8IC9Gb250IDw8IC9GMSA0IDAgUiA+PiA+PiAvQ29udGVudHMg" +
        "NSAwIFIgPj4KZW5kb2JqCjQgMCBvYmoKPDwgL1R5cGUgL0ZvbnQgL1N1YnR5cGUgL1R5cGUxIC9CYXNlRm9udCAvSGVsdmV0aWNhIC9FbmNvZGluZyAvV2luQW5zaUVuY29kaW5nID4+CmVuZG9iag" +
        "o1IDAgb2JqCjw8IC9MZW5ndGggNDggPj4Kc3RyZWFtCgQozHrFTYIEPgwmqXhP6/IbSbvZOrGS19AS1mnYd4T24W1ZEYB3j/JlBu6zFmoKlgplbmRzdHJlYW0KZW5kb2JqCjYgMCBvYmoKPDwgL0Zp" +
        "bHRlciAvU3RhbmRhcmQgL1YgMiAvUiAzIC9MZW5ndGggMTI4IC9QIC00IC9PIDw4OTUyN0FEQ0FBN0Y5RTI5RTI2QTg2NDlEQUUwRkZCMkU4QUQ1NzAxRjQyNkVGOTM3MEVGOUVDNUY4RDA0QzU5Pi" +
        "AvVSA8MDgxQTBENzhGRjQ0RDYxMEFCQTg0RTRDQTdFN0E2RUQwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMDAwMD4gPj4KZW5kb2JqCnhyZWYKMCA3CjAwMDAwMDAwMDAgNjU1MzUgZiAKMDAw" +
        "MDAwMDAwOSAwMDAwMCBuIAowMDAwMDAwMDU4IDAwMDAwIG4gCjAwMDAwMDAxMTUgMDAwMDAgbiAKMDAwMDAwMDI0MSAwMDAwMCBuIAowMDAwMDAwMzM4IDAwMDAwIG4gCjAwMDAwMDA0MzYgMDAwMD" +
        "AgbiAKdHJhaWxlcgo8PCAvU2l6ZSA3IC9Sb290IDEgMCBSIC9FbmNyeXB0IDYgMCBSIC9JRCBbPDAzMEUxOTI0MkYzQTQ1NTA1QjY2NzE3Qzg3OTI5REE4PiA8MDMwRTE5MjQyRjNBNDU1MDVCNjY3" +
        "MTdDODc5MjlEQTg+XSA+PgpzdGFydHhyZWYKNjQzCiUlRU9GCg==";

    private readonly WindowsWriter _writer = new();

    public void Dispose()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed)
        {
            output.WriteLine(_writer.Describe());
            _writer.Picture("failed-" + TestContext.Current.TestMethod?.MethodName);
        }

        _writer.Dispose();
    }

    // --- What there is, and that it can be used without seeing it (M2) --------------------------------

    [Fact]
    public void Every_Part_Of_The_Window_Is_There_With_Its_Name()
    {
        output.WriteLine(_writer.Window.Describe());

        WindowsControl save = _writer.Find("Button", "Save");
        Assert.Equal("Save (Ctrl+S)", save.Description);
        Assert.True(save.IsEnabled);
        Assert.False(_writer.Find("Button", "Undo").IsEnabled);
        _writer.Find("ToolBar", "Document toolbar");
        _writer.Find("ComboBox", "Zoom: 100%");
        Assert.True(_writer.Find("Group", "Status").IsEnabled);
        Assert.Equal(["File", "Edit", "Format", "View", "Table", "Graphics", "Help"], _writer.Find("Menu", "Menu bar").Children.Select(menu => menu.Name));

        // One document, and not the picture of its page beside it. The title bar is from Windows.
        Assert.Single(_writer.Window.Named("Document"));
        Assert.True(_writer.Document.HasKeyboard);
        WindowsControl inside = Assert.Single(_writer.Window.Children, part => part.Kind == "Pane");
        Assert.DoesNotContain(inside.All, control => control is { TakesKeyboard: true, Name: "" });
    }

    [Fact]
    public void A_Client_Presses_Save_And_Reads_The_Picker()
    {
        _writer.Type("words");

        _writer.Find("Button", "Save").Press();

        WindowsControl picker = _writer.Dialog("Save As");
        WindowsControl name = _writer.Focus("File name");
        Assert.Equal("Untitled", name.Value);
        output.WriteLine(picker.Describe());
        _writer.Picture("save-as");
        WindowsWriter.Find(picker, "ComboBox", "File type: Rich Text Format (*.rtf)");
        WindowsWriter.Find(picker, "Button", "Cancel").Press();
        _writer.UntilGone("Save As");
        _writer.Focus("Document");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Text_The_Caret_And_The_Selection_Are_Read(bool pages)
    {
        if (!pages)
            _writer.Choose("View", "Pagination");
        _writer.Focus("Document");
        _writer.Type("One two three");
        WindowsControl document = _writer.Document;
        Assert.Equal("One two three", document.Text);
        Assert.Equal(13, document.Caret);

        _writer.Press("Shift+Left", "Shift+Left", "Shift+Left", "Shift+Left", "Shift+Left");
        Assert.Equal("three", WindowsWriter.Until(() => document.SelectedText, text => text == "three", "'three' selected"));
        _writer.Press("Home", "Right", "Right");
        WindowsWriter.Until(() => document.Caret, caret => caret == 2, "The caret behind two letters");
        Assert.Equal(string.Empty, document.SelectedText);

        // What a client selects is selected, and typing replaces it.
        document.Select("two");
        WindowsWriter.Until(() => document.SelectedText, text => text == "two", "'two' selected by the client");
        _writer.Type("2");
        WindowsWriter.Until(() => document.Text, text => text == "One 2 three", "The text with what was typed");
        Assert.Single(_writer.Window.Named("Document"));
    }

    [Fact]
    public void Menus_Are_Read_As_The_Arrows_Go()
    {
        // The mouse lies where the menu opens, as it often does.
        Rectangle window = _writer.Window.Place;
        WindowsInput.Move(window.Left + 180, window.Top + 250);
        _writer.Type("words");
        _writer.Press("Ctrl+A", "Ctrl+B");
        _writer.Visited();

        WindowsControl bold = _writer.Reach("Format", "Bold");
        Assert.Equal(("MenuItem", "Bold, checked, Ctrl+B"), (bold.Kind, bold.Name));
        Assert.Equal("Italic, not checked, Ctrl+I", _writer.Step("Down"));
        _writer.Picture("menu");
        output.WriteLine("Announced: " + string.Join("; ", _writer.Visited()));

        _writer.Press("Escape", "Escape");
        _writer.Focus("Document");
    }

    [Fact]
    public void A_Form_Says_What_Is_Wrong_At_The_Field()
    {
        _writer.Type("words");
        _writer.Choose("Table", "Insert table");
        WindowsControl form = _writer.Dialog("Insert table");
        _writer.Focus("Rows");
        _writer.Type("3");
        _writer.Press("Tab");
        _writer.Focus("Columns");
        _writer.Type("x");
        _writer.Said();
        _writer.Press("Enter");

        _writer.UntilSaid("A table has 1 to 32 columns.");
        WindowsControl columns = _writer.Focus("Columns");
        Assert.Equal("A table has 1 to 32 columns.", columns.Description);
        output.WriteLine(form.Describe());
        _writer.Picture("insert-table");
        _writer.Type("4");
        _writer.Press("Enter");
        _writer.UntilGone("Insert table");
        _writer.Focus("Document");
    }

    [Fact]
    public void What_Is_Typed_For_A_Password_Is_Told_To_Nobody()
    {
        string file = Path.Combine(_writer.Folder, "locked.pdf");
        File.WriteAllBytes(file, Convert.FromBase64String(LockedPdf));
        Open(file);
        WindowsControl dialog = _writer.Dialog("Password for locked.pdf");
        WindowsControl field = _writer.Focus("Password");
        _writer.Type("open sesame");
        _writer.Press("Shift+Home");

        Assert.True(field.IsPassword);
        Assert.DoesNotContain(dialog.All, control => control.Everything.Contains("sesame", StringComparison.Ordinal));
        output.WriteLine(dialog.Describe());
        _writer.Press("Enter");
        WindowsWriter.Until(() => _writer.Document.Text, text => text.Contains("Quarterly figures", StringComparison.Ordinal), "The text that the password opens");
    }

    /// <summary>The exit check of M2: everything that Narrator would say is read here.</summary>
    [Fact]
    public void A_Document_Is_Made_Formatted_And_Opened_Again_Without_Seeing_It()
    {
        string file = Path.Combine(_writer.Folder, "walk.rtf");

        // Create a document, select and bold text.
        _writer.Press("Ctrl+N");
        _writer.Type("Plain and bold");
        _writer.Press("Ctrl+Shift+Left");
        WindowsWriter.Until(() => _writer.Document.SelectedText, text => text == "bold", "'bold' selected");
        _writer.Press("Ctrl+B");
        WindowsControl bold = _writer.Find("Button", "Bold");
        WindowsWriter.Until(() => bold.IsOn, isOn => isOn == true, "'Bold' as on");
        _writer.Press("Home");
        WindowsWriter.Until(() => bold.IsOn, isOn => isOn == false, "'Bold' as off");

        // Inspect the Formatting Codes.
        _writer.Press("Ctrl+Shift+F3", "F6");
        WindowsControl codes = WindowsWriter.Until(() => WindowsControl.Focused, control => control.Name.StartsWith("Formatting Codes. ", StringComparison.Ordinal), "The codes");
        var said = new List<string> { codes.Name };
        for (int index = 0; index < 16 && !said[^1].Contains("Bold", StringComparison.Ordinal); index++)
        {
            _writer.Press("Right");
            said.Add(WindowsControl.Focused.Name);
        }

        output.WriteLine("In the codes: " + string.Join("; ", said.Distinct()));
        Assert.Contains("Bold", said[^1]);
        _writer.Picture("codes");
        _writer.Press("Escape");
        _writer.Focus("Document");

        // Open Font and cancel it.
        _writer.Choose("Format", "Font");
        WindowsControl font = _writer.Dialog("Font");
        WindowsControl first = WindowsWriter.Until(() => WindowsControl.Focused, control => control.Name is "Font family" or "Segoe UI", "The list of fonts with the keyboard");
        output.WriteLine($"Font begins at {first}\n" + font.Describe());
        _writer.Picture("font");
        _writer.Press("Escape");
        _writer.UntilGone("Font");
        _writer.Focus("Document");

        // Save and reopen.
        Save(file);
        _writer.Press("Ctrl+N");
        WindowsWriter.Until(() => _writer.Document.Text, text => text.Length == 0, "An empty document");
        Open(file);
        WindowsWriter.Until(() => _writer.Document.Text, text => text == "Plain and bold", "The text that was saved");
        _writer.Focus("Document");
    }

    /// <summary>The same with a screen reader beside it, which decides itself what is worth saying.</summary>
    [Fact]
    public void A_Screen_Reader_Says_Where_It_Is_And_What_Happens()
    {
        Assert.SkipUnless(WindowsScreenReader.Program is not null, "Needs NVDA, whose program BROILER_NVDA names.");
        string file = Path.Combine(_writer.Folder, "heard.rtf");
        using var reader = new WindowsScreenReader();

        Assert.Contains("Document", After("the start", _writer.Restart));
        After("typing", () => _writer.Type("Plain and bold"));
        Assert.Contains("bold", After("Ctrl+Shift+Left", () => _writer.Press("Ctrl+Shift+Left")));
        Assert.Contains("Bold on", After("Ctrl+B", () => _writer.Press("Ctrl+B")));
        After("Home", () => _writer.Press("Home"));
        After("Ctrl+Right", () => _writer.Press("Ctrl+Right"));
        Assert.Contains("Formatting Codes shown", After("Ctrl+Shift+F3", () => _writer.Press("Ctrl+Shift+F3")));
        Assert.Contains("Formatting Codes", After("F6", () => _writer.Press("F6")));
        After("Right", () => _writer.Press("Right"));
        After("Escape", () => _writer.Press("Escape"));
        After("F6, F6", () => _writer.Press("F6", "F6"));
        After("Down", () => _writer.Press("Down"));
        After("Right, Right", () => _writer.Press("Right", "Right"));
        Assert.Contains("Font", After("Down", () => _writer.Press("Down")));
        Assert.Contains("Font", After("Enter", () => _writer.Press("Enter")));
        After("Tab", () => _writer.Press("Tab"));
        Assert.Contains("Document", After("Escape", () => _writer.Press("Escape")));
        Assert.Contains("File name", After("Ctrl+S", () => _writer.Press("Ctrl+S")));
        Assert.Contains("Saved heard.rtf", After("the name and Enter", () =>
        {
            _writer.Type(file);
            _writer.Press("Enter");
            _writer.UntilGone("Save As");
        }));
        Assert.Contains("Find", After("Ctrl+F", () => _writer.Press("Ctrl+F")));
        Assert.Contains("1 of 1", After("typing 'bold'", () => _writer.Type("bold")));
        Assert.Contains("No results", After("typing '!'", () => _writer.Type("!")));
        After("Escape", () => _writer.Press("Escape"));
        Assert.Contains("Open failed", After("Ctrl+O and a name that is not there", () =>
        {
            _writer.Press("Ctrl+O");
            _writer.Focus("File name");
            _writer.Type("gone.rtf");
            _writer.Press("Enter");
            _writer.UntilGone("Open");
        }));
        Assert.Contains("Opened heard.rtf", After("Ctrl+O, the name and Enter", () => Open(file)));
        Assert.Contains("Plain", After("Ctrl+Shift+Right", () => _writer.Press("Ctrl+Shift+Right")));

        string After(string what, Action action)
        {
            action();
            string heard = reader.Heard();
            output.WriteLine($"{what}: {heard} [{string.Join(", ", _writer.Visited())}]");
            return heard;
        }
    }

    /// <summary>The exit check of M2 word for word, with the screen reader that comes with Windows.</summary>
    [Fact]
    public void Narrator_Is_Told_Enough_To_Make_A_Document()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("BROILER_NARRATOR") == "1",
            "Starts Narrator, which speaks, and shows windows of its own when it likes. Set BROILER_NARRATOR to 1 for it.");
        string file = Path.Combine(_writer.Folder, "told.rtf");
        using var narrator = new WindowsNarrator();

        string start = narrator.HeardAfter(_writer.Restart);
        Assert.SkipWhen(start.Length == 0, "Narrator does not copy what it has said in this version of Windows.");
        output.WriteLine("the start: " + start);

        // Create a document, select and bold text. The page is empty and untouched, so there is nothing new to hear.
        _writer.Press("Ctrl+N");
        _writer.Type("Plain and bold");
        Hears("bold selected", "Ctrl+Shift+Left");
        Hears("Bold on", "Ctrl+B");

        // Inspect the Formatting Codes.
        Hears("Formatting Codes shown", "Home", "Ctrl+Shift+F3");
        Hears("Formatting Codes", "F6");
        Hears("[Bold OFF]", "End", "Left");
        Hears("Document", "Escape");

        // Open Font and cancel it.
        Hears("Menu bar", "F6", "F6");
        Hears("Format", "Down", "Right", "Right");
        Hears("Font", "Down");
        Hears("Segoe UI", "Enter");
        Hears("Document", "Escape");

        // Save and reopen.
        Hears("File name", "Ctrl+S");
        Assert.Contains("Saved told.rtf", After("the name and Enter", "Saved told.rtf", () =>
        {
            _writer.Type(file);
            _writer.Press("Enter");
            _writer.UntilGone("Save As");
        }));
        Hears("new line", "Ctrl+N");
        Assert.Contains("Opened told.rtf", After("Ctrl+O, the name and Enter", "Opened told.rtf", () => Open(file)));
        Hears("Plain", "Ctrl+Shift+Right");

        void Hears(string expected, params string[] keys) =>
            Assert.Contains(expected, After(string.Join(", ", keys), expected, () => _writer.Press(keys)));

        string After(string what, string expected, Action action)
        {
            string heard = narrator.HeardAfter(action, expected);
            output.WriteLine($"{what}: {heard} [{string.Join(", ", _writer.Visited())}]");

            // It reads out notices about its new features, in the middle of whatever it was saying.
            Assert.SkipWhen(!heard.Contains(expected) && heard.Contains("Narrator"), "Narrator talked about itself, and not about the Writer.");
            return heard;
        }
    }

    // --- Files (M1) --------------------------------------------------------------------------------------

    [Fact]
    public void A_Document_Is_Typed_Saved_Undone_And_Closed_With_The_Keyboard()
    {
        string file = Path.Combine(_writer.Folder, "typed.rtf");
        _writer.Type("Typed on Windows.");
        Assert.Equal("Typed on Windows.", _writer.Document.Text);
        Assert.StartsWith("•", _writer.Title);

        Save(file);
        _writer.UntilTitle(title => title.StartsWith("typed.rtf", StringComparison.Ordinal), "The name of the file in the title");
        Assert.Contains("Typed on Windows.", File.ReadAllText(file));

        // Undone to what was saved, there is nothing to ask about.
        _writer.Focus("Document");
        _writer.Type("!");
        _writer.UntilTitle(title => title.StartsWith('•'), "The mark of a change in the title");
        _writer.Press("Ctrl+Z");
        _writer.UntilTitle(title => !title.StartsWith('•'), "The title without the mark");
        _writer.Press("Ctrl+Y", "Alt+F4");
        output.WriteLine(_writer.Dialog("Unsaved changes").Describe());
        _writer.Focus("Save");
        _writer.Picture("unsaved-changes");
        _writer.Press("Escape");
        _writer.UntilGone("Unsaved changes");
        _writer.Focus("Document");
        _writer.Press("Ctrl+Z", "Alt+F4");
        _writer.UntilEnded();
    }

    [Fact]
    public void A_Save_That_Fails_Loses_Nothing_And_Can_Be_Done_Again()
    {
        string file = Path.Combine(_writer.Folder, "in-use.rtf");
        _writer.Type("Mine");
        using (new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            // On the way out, which is when it would be lost.
            _writer.Press("Alt+F4");
            _writer.Focus("Save");
            output.WriteLine(WindowsInput.Stack());
            _writer.Press("Enter");
            _writer.Dialog("Save As");
            _writer.Focus("File name");
            output.WriteLine(WindowsInput.Stack());
            _writer.Type(file);
            _writer.Press("Enter");
            _writer.Dialog("Replace a file");
            _writer.Focus("Cancel");
            output.WriteLine(WindowsInput.Stack());
            _writer.Picture("replace-a-file");
            _writer.Press("Tab");
            _writer.Focus("Replace");
            _writer.Press("Space");
            _writer.UntilSaid("Save failed");
            output.WriteLine(WindowsInput.Stack());

            // The third dialog in a row has gone, and the Writer is still the one in front.
            _writer.Focus("Document");
        }

        Assert.Equal("Mine", _writer.Document.Text);
        Assert.StartsWith("•", _writer.Title);
        _writer.Picture("save-failed");
        _writer.Find("Button", "Try again").Press();
        _writer.UntilTitle(title => title.StartsWith("in-use.rtf", StringComparison.Ordinal), "The name of the file in the title");
        Assert.Contains("Mine", File.ReadAllText(file));
    }

    /// <summary>A dialog that opens from the answer to another one has to leave the Writer in front like any other.</summary>
    [Theory]
    [InlineData("leave")]
    [InlineData("replace, no")]
    [InlineData("replace")]
    public void The_Writer_Stays_In_Front_After_Two_Dialogs(string way)
    {
        string file = Path.Combine(_writer.Folder, "there.rtf");
        File.WriteAllText(file, "something else");
        _writer.Type("Mine");
        if (way == "leave")
        {
            _writer.Press("Alt+F4");
            _writer.Focus("Save");
            output.WriteLine(WindowsInput.Stack());
            _writer.Press("Enter");
            _writer.Focus("File name");
            output.WriteLine(WindowsInput.Stack());
            _writer.Press("Escape");
        }
        else
        {
            _writer.Press("Ctrl+S");
            _writer.Focus("File name");
            output.WriteLine(WindowsInput.Stack());
            _writer.Type(file);
            _writer.Press("Enter");
            _writer.Focus("Cancel");
            output.WriteLine(WindowsInput.Stack());
            if (way == "replace")
            {
                _writer.Press("Tab");
                _writer.Focus("Replace");
                _writer.Press("Enter");
            }
            else
            {
                // A no goes back to the picker, which is one more in the row.
                _writer.Press("Escape");
                _writer.Focus("File name");
                output.WriteLine(WindowsInput.Stack());
                Assert.Equal("something else", File.ReadAllText(file));
                _writer.Press("Escape");
            }
        }

        Thread.Sleep(500);
        output.WriteLine(WindowsInput.Stack());
        _writer.Focus("Document");
    }

    /// <summary>And one that lies on another has to leave that one in front, and not the window under both.</summary>
    [Fact]
    public void A_Question_In_Front_Of_A_Dialog_Gives_The_Keyboard_Back_To_It()
    {
        _writer.Type("words");
        _writer.Choose("File", "Page Layout");
        WindowsWriter.Find(_writer.Dialog("Page Layout"), "Button", "Edit text").Press();
        string editor = WindowsWriter.Until(() => WindowsControl.Focused, control => control.Kind is "Edit" or "Document", "A text field with the keyboard").Name;
        _writer.Type("more ");
        _writer.Press("Escape");
        _writer.Dialog("Changed text");
        _writer.Focus("Apply");
        output.WriteLine($"'{editor}' had the keyboard. {WindowsInput.Stack()}");

        _writer.Press("Escape");
        _writer.UntilGone("Changed text");
        WindowsWriter.Until(() => WindowsInput.TitleOf(WindowsInput.Foreground().Window), title => title == "Page Layout", "Page Layout in front");
        _writer.Focus(editor);
        _writer.Type("and more ");
        output.WriteLine($"{WindowsControl.Focused}: '{WindowsControl.Focused.Text}'");
        Assert.Contains("and more ", WindowsControl.Focused.Text);
    }

    [Fact]
    public void What_Has_Only_A_Name_Goes_To_The_Documents()
    {
        string name = "writer-check-" + Guid.NewGuid().ToString("N") + ".rtf";
        string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string file = Path.Combine(documents.Length > 0 ? documents : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), name);
        try
        {
            _writer.Type("words");
            Save(name);
            WindowsWriter.Until(() => File.Exists(file), isThere => isThere, file);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void Text_Goes_To_Other_Programs_And_Comes_From_Them()
    {
        _writer.Type("To the clipboard");
        _writer.Press("Ctrl+A", "Ctrl+C");
        WindowsWriter.Until(() => WindowsDesktop.Copied, text => text == "To the clipboard", "The text on the clipboard");

        WindowsDesktop.Copied = "From elsewhere: äöü €\r\nA second line";
        _writer.Press("Ctrl+V");
        WindowsWriter.Until(() => _writer.Document.Text, text => text == "From elsewhere: äöü €\nA second line", "What was copied elsewhere");
    }

    // --- The window (M3, M4) -----------------------------------------------------------------------------

    /// <summary>With real clicks: whoever clicks into the middle of the window hits the text that is around the caret.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    [InlineData(400)]
    public void The_Caret_Stays_In_View_When_The_Zoom_Changes(int percent)
    {
        WindowsInput.Place(_writer.Main, 651, 511);
        string words = string.Join(" ", Enumerable.Range(100, 200));
        _writer.Type(words);
        WindowsWriter.Until(() => _writer.Document.Text, text => text == words, "All the words");
        _writer.Press("Ctrl+Home");
        WindowsWriter.Until(() => _writer.Document.Caret, caret => caret == 0, "The caret at the beginning");
        _writer.Press("End");
        int line = WindowsWriter.Until(() => _writer.Document.Caret, caret => caret is > 20 and < 200, "The caret at the end of the first line");

        _writer.Choose("View", "Zoom: ", percent + "%");
        _writer.Find("ComboBox", $"Zoom: {percent}%");
        Assert.Equal(line, _writer.Document.Caret);
        _writer.Picture("zoom-" + percent);

        _writer.Click(_writer.Document);
        int clicked = WindowsWriter.Until(() => _writer.Document.Caret, caret => caret != line, "The caret where the mouse was");
        int below = clicked / line;
        int across = clicked % line;
        output.WriteLine($"{percent}%: a line has {line} characters, and the middle of the window is {below} lines below and {across} across.");
        Assert.InRange(below, 0, percent == 100 ? 12 : 8);
        if (percent > 100)
            Assert.InRange(across, line / 3, line);

        _writer.Press("Ctrl+0");
        _writer.Find("ComboBox", "Zoom: 100%");
    }

    /// <summary>The sizes the roadmap names, with everything open that takes room.</summary>
    [Theory]
    [InlineData(1136, 819)]
    [InlineData(651, 511)]
    [InlineData(0, 0)]
    public void Nothing_Lies_On_Anything_Else(int width, int height)
    {
        Size(width, height);
        string name = width == 0 ? "maximized" : width + "x" + height;
        _writer.Type("One two three");
        _writer.Press("Ctrl+Shift+Left");
        _writer.Picture("window-" + name);
        AssertLaidOut(_writer.Window);

        _writer.Press("Ctrl+Shift+F3", "Escape", "Ctrl+H");
        _writer.Focus("Replace with");
        _writer.Picture("everything-" + name);
        AssertLaidOut(_writer.Window);
        _writer.Press("Escape");

        // The dialog whose buttons ran into each other at the smaller one.
        _writer.Choose("File", "Page Layout");
        WindowsControl layout = _writer.Dialog("Page Layout");
        WindowsWriter.Find(layout, "Button", "Close");
        _writer.Picture("page-layout-" + name);
        AssertLaidOut(layout);
    }

    [Fact]
    public void The_Workspace_Is_Found_As_It_Was_Left()
    {
        _writer.Press("Ctrl+Shift+F3");
        WindowsControl splitter = WindowsWriter.Until(Splitter, found => found is not null, "The edge of the codes")!;
        string before = splitter.Name;
        Rectangle place = splitter.Place;
        int middle = place.Left + (place.Width / 2);
        _writer.Drag(new Point(middle, place.Top + (place.Height / 2)), new Point(middle, place.Top - 90));
        string after = WindowsWriter.Until(() => Splitter()!.Name, name => name != before, "The edge somewhere else");
        output.WriteLine($"'{before}' and then '{after}'.");
        Assert.DoesNotContain("•", _writer.Title);

        // A window that is small for a while changes nothing about it.
        Size restored = WindowsInput.PlaceOf(_writer.Main).Size;
        WindowsInput.Place(_writer.Main, 651, 511);
        Thread.Sleep(300);
        WindowsInput.Place(_writer.Main, restored.Width, restored.Height);
        WindowsWriter.Until(() => Splitter()!.Name, name => name == after, "The edge where it was");

        _writer.Press("Alt+F4");
        _writer.UntilEnded();
        _writer.Start();
        WindowsWriter.Until(() => Splitter()?.Name, name => name == after, "The edge where it was left");

        WindowsControl? Splitter() => _writer.Window.All.FirstOrDefault(control => control.Name.StartsWith("Resize panes", StringComparison.Ordinal));
    }

    /// <summary>Nothing of a tooltip is exposed, because the button says the same. So this looks at the screen.</summary>
    [Fact]
    public void A_Tooltip_Comes_And_Goes_With_The_Mouse()
    {
        WindowsInput.Place(_writer.Main, 900, 600);
        Rectangle window = WindowsInput.PlaceOf(_writer.Main);
        Rectangle save = _writer.Find("Button", "Save").Place;
        var under = new Rectangle(save.Left, save.Bottom + 4, 120, 20);
        WindowsInput.Move(window.Left + 400, window.Top + 400);
        Thread.Sleep(400);
        string without = WindowsDesktop.Look(under);

        WindowsInput.Move(save.Left + (save.Width / 2), save.Top + (save.Height / 2));
        WindowsWriter.Until(() => WindowsDesktop.Look(under) != without, isThere => isThere, "A tooltip under Save");
        _writer.Picture("tooltip");

        // Out of the window in one movement, which the Writer hears of only if it asks.
        WindowsInput.Move(window.Right + 60, window.Top + 300);
        WindowsWriter.Until(() => WindowsDesktop.Look(under) == without, hasGone => hasGone, "That it goes");

        // The next key sends it away as well.
        WindowsInput.Move(save.Left + (save.Width / 2), save.Top + (save.Height / 2));
        WindowsWriter.Until(() => WindowsDesktop.Look(under) != without, isThere => isThere, "The tooltip once more");
        _writer.Type("x");
        WindowsWriter.Until(() => WindowsDesktop.Look(under) == without, hasGone => hasGone, "That it goes when something is typed");
    }

    [Fact]
    public void The_Sample_Asks_Before_It_Replaces_A_Draft()
    {
        _writer.Type("A draft");
        _writer.Choose("Help", "Open sample document");
        _writer.Dialog("Unsaved changes");
        _writer.Focus("Save");
        _writer.Press("Escape");
        _writer.UntilGone("Unsaved changes");
        Assert.Equal("A draft", _writer.Document.Text);

        _writer.Press("Ctrl+Z");
        while (_writer.Title.StartsWith('•'))
            _writer.Press("Ctrl+Z");
        _writer.Choose("Help", "Open sample document");
        WindowsWriter.Until(() => _writer.Document.Text, text => text.Length > 300, "The sample");
        _writer.Picture("sample");
    }

    // --- Find and replace (M5) -----------------------------------------------------------------------------

    [Fact]
    public void A_Word_Is_Found_On_Every_Page_And_Replaced()
    {
        string file = Path.Combine(_writer.Folder, "apples.rtf");
        File.WriteAllText(file, Apples);
        Open(file);
        string text = WindowsWriter.Until(() => _writer.Document.Text, all => all.Contains("apple", StringComparison.Ordinal), "The text with the apples");
        _writer.Find("Text", "Page 1 of 2");

        _writer.Press("Ctrl+F");
        _writer.Focus("Find");
        _writer.Said();
        _writer.Type("apple");
        _writer.UntilSaid("1 of 4");
        Assert.Equal("apple", _writer.Document.SelectedText);
        _writer.Press("Enter", "Enter");
        _writer.UntilSaid("3 of 4");
        _writer.Find("Text", "Page 2 of 2");
        _writer.Picture("find");
        Assert.DoesNotContain("•", _writer.Title);

        _writer.Press("Ctrl+H");
        _writer.Focus("Replace with");
        _writer.Type("pear");
        _writer.Press("Enter");
        WindowsWriter.Until(() => Count("pear"), count => count == 1, "One pear");
        _writer.Find("Button", "Replace all").Press();
        _writer.UntilSaid("Replaced 3");
        Assert.Equal((0, 4), (Count("apple"), Count("pear")));

        // One Undo takes the batch back, and one Redo does it again.
        _writer.Press("Escape");
        _writer.Focus("Document");
        _writer.Press("Ctrl+Z");
        WindowsWriter.Until(() => Count("pear"), count => count == 1, "One pear after one Undo");
        _writer.Press("Ctrl+Y");
        WindowsWriter.Until(() => Count("pear"), count => count == 4, "Four pears after one Redo");
        _writer.Press("Ctrl+S");
        _writer.UntilTitle(title => !title.StartsWith('•'), "The title without the mark");
        string saved = File.ReadAllText(file);
        output.WriteLine(saved);
        Assert.DoesNotContain("apple", saved);

        int Count(string word) => _writer.Document.Text.Split(word).Length - 1;
    }

    // --- Formatting (M6) -----------------------------------------------------------------------------------

    [Fact]
    public void Font_And_Size_Are_Changed_With_The_Keyboard_In_A_Small_Window()
    {
        string file = Path.Combine(_writer.Folder, "fonts.rtf");
        WindowsInput.Place(_writer.Main, 651, 511);
        _writer.Type("One two three");
        _writer.Press("Ctrl+Shift+Left");
        Assert.Contains("1 of 3 words", _writer.Find("Group", "Status").Description);

        _writer.Press("Ctrl+Shift+F");
        _writer.Focus("Font");
        _writer.Type("Georgia");
        _writer.Press("Enter");
        _writer.Focus("Document");
        _writer.Press("Ctrl+Shift+P");
        _writer.Focus("Font size");
        _writer.Type("20");
        _writer.Press("Enter");
        _writer.Focus("Document");
        _writer.Find("ComboBox", "Font: Georgia");
        _writer.Find("ComboBox", "Font size: 20");
        Assert.Equal("three", _writer.Document.SelectedText);
        _writer.Picture("font-and-size");

        // The dialog and the file say the same.
        _writer.Choose("Format", "Font");
        WindowsWriter.Find(_writer.Dialog("Font"), "Spinner", "Size in points: 20");
        _writer.Press("Escape");
        _writer.UntilGone("Font");
        Save(file);
        string saved = File.ReadAllText(file);
        Assert.Contains("Georgia", saved);
        Assert.Contains(@"\fs40", saved);

        // Only some of it is that large.
        _writer.Press("Ctrl+A");
        WindowsControl size = WindowsWriter.Until(() => _writer.Window.All.FirstOrDefault(control => control.Kind == "ComboBox" && control.Name.StartsWith("Font size", StringComparison.Ordinal)),
            control => control is not null && control.Name != "Font size: 20", "Another size for all of it")!;
        output.WriteLine($"All of it: '{size.Name}'.");
    }

    [Fact]
    public void What_The_Toolbar_Has_No_Room_For_Can_Be_Used_All_The_Same()
    {
        WindowsInput.Place(_writer.Main, 651, 511);
        _writer.Type("words");

        WindowsControl list = _writer.Find("Button", "Numbered list");
        output.WriteLine($"{list} at {list.Place}");
        list.Toggle();
        WindowsWriter.Until(() => list.IsOn, isOn => isOn == true, "'Numbered list' as on");
        _writer.Picture("numbered-list");
    }

    [Fact]
    public void The_Print_Dialog_Knows_The_Printers_Of_This_Machine()
    {
        _writer.Type("words");
        _writer.Press("Ctrl+P");

        // Windows is asked for its printers first, and on a machine that has just started that takes a while.
        WindowsControl print = _writer.Dialog("Print", TimeSpan.FromSeconds(60));
        WindowsWriter.Until(() => WindowsControl.Focused.Name, name => name.StartsWith("Printer: ", StringComparison.Ordinal), "The list of printers with the keyboard");
        output.WriteLine(print.Describe());
        _writer.Picture("print");
        AssertLaidOut(print);
        _writer.Press("Escape");
        _writer.UntilGone("Print");
        _writer.Focus("Document");
    }

    // --- The desktop around it -----------------------------------------------------------------------------

    /// <summary>At another scale of the display, set while the Writer runs and set before it starts.</summary>
    [Theory]
    [InlineData(150)]
    [InlineData(175)]
    [InlineData(200)]
    public void Everything_Is_In_Its_Place_When_Windows_Makes_It_Larger(int percent)
    {
        Assert.SkipUnless(WindowsDesktop.IsNobodys, "Changes the display, which is left to the machines of the continuous integration.");
        using IDisposable? scale = WindowsDesktop.Scale(percent, output.WriteLine);
        Assert.SkipWhen(scale is null, $"The screen is too small for {percent}%.");
        uint dots = (uint)(96 * percent / 100);

        WindowsWriter.Until(() => WindowsInput.DotsOf(_writer.Main), dpi => dpi == dots, $"A window at {dots} dots per inch");
        Check("while-running");
        _writer.Restart();
        Assert.Equal(dots, WindowsInput.DotsOf(_writer.Main));
        Check("from-the-start");

        void Check(string when)
        {
            string name = percent.ToString(CultureInfo.InvariantCulture) + "-" + when;
            _writer.Focus("Document");
            _writer.Type("One two three four");
            _writer.Press("Ctrl+Shift+Left");
            _writer.Picture("scale-" + name);
            AssertLaidOut(_writer.Window);

            // The mouse hits what it points at.
            _writer.Click(_writer.Find("Button", "Bold"));
            WindowsWriter.Until(() => _writer.Find("Button", "Bold").IsOn, isOn => isOn == true, "'Bold' after a click on it");
            _writer.Choose("Format", "Font");
            WindowsControl font = _writer.Dialog("Font");
            _writer.Picture("scale-" + name + "-font");
            AssertLaidOut(font);
            _writer.Click(WindowsWriter.Find(font, "Button", "Cancel"));
            _writer.UntilGone("Font");
        }
    }

    [Fact]
    public void A_Theme_With_High_Contrast_Takes_Nothing_Away()
    {
        Assert.SkipUnless(WindowsDesktop.IsNobodys, "Changes the colors of the desktop, which is left to the machines of the continuous integration.");
        using IDisposable theme = WindowsDesktop.HighContrast();
        _writer.Restart();
        _writer.Type("One two three");
        _writer.Press("Ctrl+Shift+Left");
        WindowsWriter.Until(() => _writer.Document.SelectedText, text => text == "three", "'three' selected");
        _writer.Picture("high-contrast");
        AssertLaidOut(_writer.Window);
        _writer.Choose("Format", "Font");
        WindowsControl font = _writer.Dialog("Font");
        _writer.Picture("high-contrast-font");
        AssertLaidOut(font);
    }

    // --- Helpers -----------------------------------------------------------------------------------------------

    private void Save(string file)
    {
        _writer.Press("Ctrl+S");
        _writer.Dialog("Save As");
        _writer.Focus("File name");
        _writer.Type(file);
        _writer.Press("Enter");
        _writer.UntilGone("Save As");
    }

    private void Open(string file)
    {
        _writer.Press("Ctrl+O");
        _writer.Dialog("Open");
        _writer.Focus("File name");
        _writer.Type(file);
        _writer.Press("Enter");
        _writer.UntilGone("Open");
    }

    private void Size(int width, int height)
    {
        if (width == 0)
            WindowsInput.Maximize(_writer.Main);
        else
            WindowsInput.Place(_writer.Main, width, height);
        Thread.Sleep(300);
    }

    /// <summary>Everything is inside the window, and nothing beside something else reaches into it.</summary>
    private static void AssertLaidOut(WindowsControl window)
    {
        Rectangle whole = window.Place;
        var wrong = new List<string>();
        Check(window);
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));

        void Check(WindowsControl parent)
        {
            (WindowsControl Control, Rectangle Place)[] children = [.. parent.Children
                .Select(child => (Control: child, child.Place)).Where(child => child.Place is { Width: > 0, Height: > 0 })];
            foreach ((WindowsControl control, Rectangle place) in children)
            {
                if (!Rectangle.Inflate(whole, 1, 1).Contains(place))
                    wrong.Add($"{control} at {place} reaches out of {whole}");
                foreach ((WindowsControl other, Rectangle beside) in children.TakeWhile(one => one.Control != control))
                {
                    Rectangle both = Rectangle.Intersect(place, beside);
                    if (both is { Width: > 1, Height: > 1 })
                        wrong.Add($"{control} at {place} lies on {other} at {beside}");
                }

                Check(control);
            }
        }
    }
}
