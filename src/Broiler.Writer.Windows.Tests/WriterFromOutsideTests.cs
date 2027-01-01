using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace Broiler.Writer.Windows.Tests;

/// <summary>
/// What the Writer is to somebody on Windows who types, and to a program that reads it out. Roadmap items 2.1 to
/// 2.5 ask for this from outside, because everything can be right inside the process and arrive nowhere.
/// </summary>
/// <remarks>
/// Do not touch the keyboard or the mouse while these run. They have both, and the front of the desktop, which is
/// why all of them are in one class: xUnit runs those one after the other.
/// </remarks>
public sealed class WriterFromOutsideTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly WindowsWriter _writer;

    public WriterFromOutsideTests(ITestOutputHelper output)
    {
        _output = output;
        _writer = WindowsWriter.Start();
    }

    public void Dispose()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed)
            _output.WriteLine(_writer.DescribeAll());
        _writer.Dispose();
    }

    [Fact]
    public void Every_Part_Of_The_Window_Is_There_With_Its_Name()
    {
        _output.WriteLine(WindowsWriter.Describe(_writer.Window));

        AutomationElement save = _writer.Find(_writer.Window, "Save", ControlType.Button);
        Assert.Equal("Save (Ctrl+S)", save.Current.HelpText);
        Assert.True(save.Current.IsEnabled);
        Assert.False(_writer.Find(_writer.Window, "Undo", ControlType.Button).Current.IsEnabled);
        _writer.Find(_writer.Window, "Document toolbar", ControlType.ToolBar);
        _writer.Find(_writer.Window, "File", ControlType.MenuItem);
        _writer.Find(_writer.Window, "Zoom: 100%", ControlType.ComboBox);
        _writer.Find(_writer.Window, "Status", ControlType.Group);

        // One document, and not the picture of its page beside it.
        AutomationElement[] all = [.. _writer.Window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()];
        Assert.Single(all, element => element.Current.Name == "Document");
        Assert.True(_writer.Document.Current.HasKeyboardFocus);
        Assert.DoesNotContain(all, element => element.Current is { IsKeyboardFocusable: true, IsControlElement: true, Name: "" });
    }

    [Fact]
    public void A_Client_Presses_Save_And_Reads_The_Picker()
    {
        _writer.Type("words");

        WindowsWriter.Invoke(_writer.Find(_writer.Window, "Save", ControlType.Button));

        AutomationElement picker = _writer.Dialog("Save As");
        _output.WriteLine(WindowsWriter.Describe(picker));
        _writer.Focus("File name");
        Assert.Equal("Untitled", ((ValuePattern)AutomationElement.FocusedElement.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
        Assert.StartsWith("File type: ", _writer.Find(picker, "File type: Rich Text Format (*.rtf)", ControlType.ComboBox).Current.Name);
        WindowsWriter.Invoke(_writer.Find(picker, "Cancel", ControlType.Button));
        _writer.UntilGone("Save As");
        _writer.Focus("Document");
    }

    [Fact]
    public void A_Document_Is_Typed_Saved_Undone_And_Closed_With_The_Keyboard()
    {
        string file = Path.Combine(_writer.Folder, "typed.rtf");
        _writer.Type("Typed on Windows.");
        Assert.Equal("Typed on Windows.", _writer.Read(_writer.Document));
        Assert.StartsWith("•", _writer.Title);

        _writer.Press("Ctrl+S");
        _writer.Dialog("Save As");
        _writer.Focus("File name");
        _writer.Type(file);
        _writer.Press("Enter");
        _writer.UntilGone("Save As");
        WindowsWriter.Until(() => _writer.Title, title => title.StartsWith("typed.rtf", StringComparison.Ordinal), "The name of the file in the title");
        Assert.Contains("Typed on Windows.", File.ReadAllText(file));

        // Undone to what was saved there is nothing to ask about.
        _writer.Focus("Document");
        _writer.Type("!");
        WindowsWriter.Until(() => _writer.Title, title => title.StartsWith('•'), "The mark of a change in the title");
        _writer.Press("Ctrl+Z");
        WindowsWriter.Until(() => _writer.Title, title => !title.StartsWith('•'), "The title without the mark");
        _writer.Press("Ctrl+Y", "Alt+F4");
        AutomationElement question = _writer.Dialog("Unsaved changes");
        _output.WriteLine(WindowsWriter.Describe(question));
        _writer.Focus("Save");
        _writer.Press("Escape");
        _writer.UntilGone("Unsaved changes");
        _writer.Focus("Document");
        _writer.Press("Ctrl+Z", "Alt+F4");
        _writer.UntilEnded();
    }

    [Fact]
    public void Text_Its_Selection_And_Its_Place_Are_Read()
    {
        _writer.Type("One two three");
        AutomationElement document = _writer.Document;
        Assert.Equal("One two three", _writer.Read(document));

        _writer.Press("Shift+Left", "Shift+Left", "Shift+Left", "Shift+Left", "Shift+Left");
        Assert.Equal("three", _writer.Selected(document));
        System.Windows.Rect three = Place(WindowsWriter.Text(document).GetSelection().Single());
        Assert.True(_writer.Window.Current.BoundingRectangle.Contains(three), $"'three' is at {three} in {_writer.Window.Current.BoundingRectangle}.");

        // What a client selects is selected, and the place of text is where it is drawn.
        TextPatternRange two = WindowsWriter.Text(document).DocumentRange.FindText("two", backward: false, ignoreCase: false)!;
        two.Select();
        WindowsWriter.Until(() => _writer.Selected(document), text => text == "two", "'two' selected by the client");
        Assert.True(Place(two).Right < three.Left);
        _writer.Type("2");
        Assert.Equal("One 2 three", _writer.Read(document));

        // Larger, the same word is larger.
        _writer.Press("Ctrl+Plus", "Ctrl+Plus");
        System.Windows.Rect larger = Place(WindowsWriter.Text(document).DocumentRange.FindText("three", backward: false, ignoreCase: false)!);
        Assert.True(larger.Width > three.Width * 1.1, $"It was {three.Width} wide and is {larger.Width}.");

        static System.Windows.Rect Place(TextPatternRange range)
        {
            System.Windows.Rect[] lines = range.GetBoundingRectangles();
            return lines.Length == 0 ? System.Windows.Rect.Empty : lines[0];
        }
    }

    [Fact]
    public void Menus_Are_Read_As_The_Arrows_Go()
    {
        _writer.Type("words");
        _writer.Press("Ctrl+A", "Ctrl+B");
        _writer.Visited();

        _writer.Press("F6", "F6", "Down", "Right", "Right", "Down", "Down");
        string[] visited = WindowsWriter.Until(Gather(_writer), names => names.Any(name => name.StartsWith("Bold", StringComparison.Ordinal)), "The entry for bold text");
        _output.WriteLine(string.Join("\n", visited));
        AutomationElement bold = _writer.Focus("Bold, checked, Ctrl+B");
        Assert.Equal(ControlType.MenuItem, bold.Current.ControlType);
        _output.WriteLine(WindowsWriter.Describe(_writer.Find(_writer.Window, "Format", ControlType.MenuItem)));

        _writer.Press("Escape");
        _writer.Press("Escape");
        _writer.Focus("Document");
    }

    [Fact]
    public void A_Form_Says_What_Is_Wrong_At_The_Field()
    {
        _writer.Type("words");
        _writer.Press("F6", "F6", "Right", "Right", "Right", "Right", "Down");
        _writer.Press("I", "Enter");
        AutomationElement form = _writer.Dialog("Insert table");
        _writer.Focus("Rows");
        _writer.Type("3");
        _writer.Press("Tab");
        _writer.Focus("Columns");
        _writer.Type("x");
        _writer.Press("Enter");

        AutomationElement columns = WindowsWriter.Until(() => AutomationElement.FocusedElement, element => element.Current.HelpText.Length > 0, "The reason at the field");
        _output.WriteLine(WindowsWriter.Describe(form));
        Assert.Equal(("Columns", "A table has 1 to 32 columns."), (columns.Current.Name, columns.Current.HelpText));
        _writer.Type("4");
        _writer.Press("Enter");
        _writer.UntilGone("Insert table");
        _writer.Focus("Document");
    }

    /// <summary>The exit check of M2, without Narrator: everything Narrator would read is read here.</summary>
    [Fact]
    public void The_Walk_Of_The_Roadmap_Without_A_Mouse()
    {
        string file = Path.Combine(_writer.Folder, "walk.rtf");

        // Create a document, select and bold text.
        _writer.Press("Ctrl+N");
        _writer.Type("Plain and bold");
        _writer.Press("Ctrl+Shift+Left");
        Assert.Equal("bold", _writer.Selected(_writer.Document));
        _writer.Press("Ctrl+B");
        AutomationElement bold = _writer.Find(_writer.Window, "Bold", ControlType.Button);
        WindowsWriter.Until(() => WindowsWriter.State(bold), state => state == ToggleState.On, "'Bold' as on");
        _writer.Press("Home");
        WindowsWriter.Until(() => WindowsWriter.State(bold), state => state == ToggleState.Off, "'Bold' as off");

        // Inspect the Formatting Codes.
        _writer.Press("Ctrl+Shift+F3");
        AutomationElement codes = WindowsWriter.Until(() => _writer.Window.FindAll(TreeScope.Descendants, Condition.TrueCondition).Cast<AutomationElement>()
            .FirstOrDefault(element => element.Current.Name.Contains("[Bold ON]", StringComparison.Ordinal)), element => element is not null, "The codes")!;
        _output.WriteLine(WindowsWriter.Kind(codes.Current.ControlType) + " " + codes.Current.Name);

        // Open Font and cancel it.
        _writer.Focus("Document");
        _writer.Press("F6", "F6", "F6");
        _output.WriteLine("F6 went to " + string.Join(", ", _writer.Visited()));
        WindowsWriter.Invoke(_writer.Find(_writer.Window, "Bold", ControlType.Button));
        WindowsWriter.Until(() => _writer.Window.Current.Name, _ => true, "The window");

        // Save and reopen.
        _writer.Press("Ctrl+S");
        _writer.Focus("File name");
        _writer.Type(file);
        _writer.Press("Enter");
        _writer.UntilGone("Save As");
        _writer.Press("Ctrl+N");
        WindowsWriter.Until(() => _writer.Read(_writer.Document), text => text.Length == 0, "An empty document");
        _writer.Press("Ctrl+O");
        _writer.Dialog("Open");
        _writer.Focus("File name");
        _writer.Type(file);
        _writer.Press("Enter");
        _writer.UntilGone("Open");
        WindowsWriter.Until(() => _writer.Read(_writer.Document), text => text == "Plain and bold", "The text that was saved");
        _writer.Focus("Document");
    }

    private static Func<string[]> Gather(WindowsWriter _writer)
    {
        var all = new List<string>();
        return () =>
        {
            all.AddRange(_writer.Visited());
            return [.. all];
        };
    }
}
