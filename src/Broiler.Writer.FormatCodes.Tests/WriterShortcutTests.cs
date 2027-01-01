using System.Text.RegularExpressions;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input.Keyboard;
using Broiler.Input.Text;
using Broiler.UI;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FormatCodeView;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The application shortcuts, pressed rather than called. Ctrl+S, Ctrl+O and Ctrl+N were named in
/// the toolbar's tooltips and answered by nothing, and no test noticed because every test ran the
/// command behind them instead of the key.
/// </summary>
public sealed class WriterShortcutTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const KeyboardModifierState CtrlShift = KeyboardModifierState.Control | KeyboardModifierState.Shift;

    // The Linux head says "S", Android and the browser "KeyS", and the Windows head a number.
    public enum Spelling { Letter, Code, Number }

    [Theory]
    [InlineData(Spelling.Letter)]
    [InlineData(Spelling.Code)]
    [InlineData(Spelling.Number)]
    public void Ctrl_S_In_A_New_Document_Opens_One_Save_Picker_And_Types_Nothing(Spelling spelling)
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Type("Dear reader");
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);

        Press(session, 'S', spelling);

        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(UiFileDialogMode.Save, picker.Mode);
        Assert.Equal("Dear reader", session.App.Document.PlainText);
        Assert.True(session.App.IsModified);

        // One press is one picker: cancelling it has to lead straight back to the document.
        picker.Cancel();
        Assert.Null(session.Modal);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
    }

    [Theory]
    [InlineData(Spelling.Letter)]
    [InlineData(Spelling.Code)]
    [InlineData(Spelling.Number)]
    public void Ctrl_Shift_S_Asks_For_A_Name_Even_When_The_Document_Has_One(Spelling spelling)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Type("Saved once");
        Press(session, 'S', spelling);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("named.rtf"));
        Assert.Equal("named.rtf", session.App.DocumentName);

        Press(session, 'S', spelling, shift: true);

        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(UiFileDialogMode.Save, picker.Mode);
        Assert.Equal("named", Path.GetFileNameWithoutExtension(picker.FileName));
    }

    [Theory]
    [InlineData(Spelling.Letter)]
    [InlineData(Spelling.Code)]
    [InlineData(Spelling.Number)]
    public void Ctrl_O_Opens_The_Open_Picker_And_Guards_Unsaved_Changes_First(Spelling spelling)
    {
        using var session = new WriterSession();
        session.Command("file.new");

        Press(session, 'O', spelling);
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(UiFileDialogMode.Open, picker.Mode);
        picker.Cancel();

        session.Type("Not saved yet");
        Press(session, 'O', spelling);
        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
    }

    [Theory]
    [InlineData(Spelling.Letter)]
    [InlineData(Spelling.Code)]
    [InlineData(Spelling.Number)]
    public void Ctrl_N_Starts_A_New_Document_And_Guards_Unsaved_Changes_First(Spelling spelling)
    {
        using var session = new WriterSession();
        session.Command("help.sample");
        Assert.NotEqual(string.Empty, session.App.Document.PlainText);

        Press(session, 'N', spelling);
        Assert.Equal(string.Empty, session.App.Document.PlainText);

        session.Type("Not saved yet");
        Press(session, 'N', spelling);
        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
        Assert.Equal("Not saved yet", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Held_Key_Saves_Once_And_The_Next_Press_Saves_Again()
    {
        int saves = 0;
        using var session = new WriterSession(requestSaveDocument: (_, _, _) => saves++);

        for (int repeat = 0; repeat < 5; repeat++)
        {
            session.KeyDown("S", Ctrl);
            // Windows follows every repeat with the control character the chord makes.
            session.Type("\x13");
        }
        Assert.Equal(1, saves);

        session.KeyUp("S", Ctrl);
        session.KeyDown("S", Ctrl);
        Assert.Equal(2, saves);
        Assert.DoesNotContain('\x13', session.App.Document.PlainText);
    }

    [Fact]
    public void A_Key_Up_Lost_To_The_Picker_Does_Not_Cost_The_Next_Press()
    {
        // A dialog with a window of its own takes the focus, and the key comes up over there.
        using var session = new WriterSession();

        session.KeyDown("S", Ctrl);
        Assert.IsType<StandardFileDialog>(session.Modal).Cancel();

        session.KeyDown("S", Ctrl);
        Assert.IsType<StandardFileDialog>(session.Modal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Dialog_Keeps_The_Shortcuts_To_Itself(bool dialogWindows)
    {
        using var session = new WriterSession(printHost: new NoPrinters(), dialogWindows: dialogWindows);
        session.Type(" and more");
        string text = session.App.Document.PlainText;
        session.Press("S", Ctrl);
        UiElement picker = Assert.IsType<StandardFileDialog>(session.Modal);

        session.Press("N", Ctrl);
        session.Press("O", Ctrl);
        session.Press("S", Ctrl);
        session.Press("S", CtrlShift);
        session.Press("P", Ctrl);

        Assert.Same(picker, session.Modal);
        Assert.Single(session.Front.ModalElements);
        Assert.Equal(text, session.App.Document.PlainText);
        Assert.False(session.App.IsPrinting);
    }

    [Fact]
    public void The_Window_Behind_A_Dialogs_Own_Window_Does_Not_Answer_Either()
    {
        // The main window can still be clicked and given the keyboard while a dialog has a window
        // of its own. The session refuses that input, and the shortcuts are read ahead of it.
        using var session = new WriterSession(dialogWindows: true, printHost: new NoPrinters());
        string text = session.App.Document.PlainText;
        session.Press("S", Ctrl);
        UiElement? picker = session.Modal;

        session.App.Dispatch(WindowsKey('N'));
        session.App.Dispatch(WindowsKey('S'));
        session.App.Dispatch(WindowsKey('P'));

        Assert.True(session.App.Session.IsBlockedByExternalModal);
        Assert.Same(picker, session.Modal);
        Assert.Equal(text, session.App.Document.PlainText);
        Assert.False(session.App.IsPrinting);
    }

    [Fact]
    public void An_Open_Menu_Keeps_The_Shortcuts_To_Itself()
    {
        using var session = new WriterSession();
        string text = session.App.Document.PlainText;
        Assert.True(session.App.Menu.OpenPopup());

        session.Press("N", Ctrl);

        Assert.True(session.App.Menu.IsOpen);
        Assert.Equal(text, session.App.Document.PlainText);
    }

    [Fact]
    public void A_Composition_Keeps_The_Keys_That_Choose_Its_Candidates()
    {
        using var session = new WriterSession();
        string text = session.App.Document.PlainText;
        session.Compose("\u304b", TextCompositionState.Started);

        session.Press("N", Ctrl);
        Assert.Equal(text, session.App.Document.PlainText);
        Assert.Equal("\u304b", session.App.Editor.CompositionText);

        session.Compose("\u304b", TextCompositionState.Committed);
        Assert.Equal(text + "\u304b", session.App.Document.PlainText);
        session.Press("N", Ctrl);
        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
    }

    [Theory]
    [InlineData("S", KeyboardModifierState.Control | KeyboardModifierState.Alt)]
    [InlineData("N", KeyboardModifierState.Control | KeyboardModifierState.Alt)]
    [InlineData("N", KeyboardModifierState.Control | KeyboardModifierState.Shift)]
    [InlineData("O", KeyboardModifierState.Control | KeyboardModifierState.Shift)]
    [InlineData("S", KeyboardModifierState.Control | KeyboardModifierState.LeftWindows)]
    [InlineData("S", KeyboardModifierState.None)]
    [InlineData("O", KeyboardModifierState.Alt)]
    public void Another_Chord_On_The_Same_Letter_Is_Left_Alone(string letter, KeyboardModifierState modifiers)
    {
        // A document that New would replace without asking.
        using var session = new WriterSession();
        session.Command("help.sample");
        string text = session.App.Document.PlainText;
        Assert.NotEqual(string.Empty, text);

        session.Press(letter, modifiers);

        Assert.Null(session.Modal);
        Assert.Equal(text, session.App.Document.PlainText);
    }

    [Fact]
    public void AltGr_Types_Its_Letter_On_A_Polish_Keyboard()
    {
        // Windows reports AltGr as Ctrl and Alt together, on exactly the keys N, O and S.
        using var session = new WriterSession();
        string text = session.App.Document.PlainText;

        session.PressWindows('S', control: true, alt: true);
        session.Type("\u015b");

        Assert.Null(session.Modal);
        Assert.Equal(text + "\u015b", session.App.Document.PlainText);
    }

    [Fact]
    public void The_Editors_Own_Keys_Still_Belong_To_The_Editor()
    {
        using var session = new WriterSession();
        session.Command("file.new");
        session.Type("word");

        session.Press("A", Ctrl);
        session.Press("B", Ctrl);
        Assert.True(session.App.Document.Paragraphs[0].StyleAt(0).Bold);
        session.Press("Z", Ctrl);
        Assert.False(session.App.Document.Paragraphs[0].StyleAt(0).Bold);
        session.Press("Y", Ctrl);
        Assert.True(session.App.Document.Paragraphs[0].StyleAt(0).Bold);
    }

    [Fact]
    public void The_Menu_And_The_Toolbar_Write_Each_Shortcut_The_Way_The_Table_Does()
    {
        using var session = new WriterSession();
        UiMenuItem[] items = [.. Items(session.App.Menu.Items)];
        string[] tips = [.. session.App.Toolbar.Children.Select(child => child.ToolTipText ?? string.Empty)];

        foreach (WriterShortcut shortcut in WriterShortcuts.All)
        {
            // The font and its size are boxes on the bar, and the menu has the dialog instead.
            if (shortcut != WriterShortcuts.FontFamily && shortcut != WriterShortcuts.FontSize)
                Assert.Equal(shortcut.Gesture, Assert.Single(items, item => item.CommandName == shortcut.CommandName).Accelerator);

            // The search has a strip of its own and no button on the bar.
            if (shortcut != WriterShortcuts.Find && shortcut != WriterShortcuts.Replace)
                Assert.Single(tips, tip => tip.EndsWith("(" + shortcut.Gesture + ")", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Every_Key_A_Tooltip_Or_The_Menu_Advertises_Is_Answered()
    {
        string[] tips;
        using (var session = new WriterSession(printHost: new NoPrinters()))
        {
            tips = [.. session.App.Toolbar.Children.Select(child => child.ToolTipText).OfType<string>()
                .Concat(Items(session.App.Menu.Items).Where(item => item.Accelerator is not null)
                    .Select(item => item.Text + " (" + item.Accelerator + ")"))];
        }

        (string Tip, string Key, KeyboardModifierState Modifiers)[] advertised = [.. tips
            .Select(tip => (Tip: tip, Match: Regex.Match(tip, @"\((Ctrl\+)?(Shift\+)?(?(1)(\w+)|(F\d+))\)$")))
            .Where(tip => tip.Match.Success)
            .Select(tip => (tip.Tip, (tip.Match.Groups[3].Value + tip.Match.Groups[4].Value) switch { "plus" => "+", "minus" => "-", var key => key },
                (tip.Match.Groups[1].Success ? Ctrl : 0) | (tip.Match.Groups[2].Success ? KeyboardModifierState.Shift : 0)))];
        Assert.True(advertised.Length >= 30, "The window stopped naming its keys: " + string.Join(", ", tips));
        Assert.Contains(advertised, key => key.Key == "F3" && key.Modifiers == KeyboardModifierState.Shift);

        foreach ((string tip, string key, KeyboardModifierState modifiers) in advertised)
        {
            // Two words make two undo steps, so after one undo both Undo and Redo have work to do,
            // and one selected letter of what is left gives every other command some.
            using var session = new WriterSession(printHost: new NoPrinters());
            session.Command("file.new");
            session.Type("two words");
            session.Command("edit.undo");
            RichTextDocument document = session.App.Document;
            session.App.Editor.Selection = new RichTextRange(document.PositionAt(0, 1), document.PositionAt(0, 2));
            session.Command("edit.copy");
            session.Command("view.zoom.150");
            (string, RichTextRange, UiElement?) before = (session.App.LastAction, session.App.Editor.Selection, session.App.Session.FocusedElement);

            if (key == "wheel")
                session.Wheel(new BPoint(400, 300), 1, withControl: modifiers == Ctrl);
            else
                session.Press(key, modifiers);

            Assert.True(session.Modal is not null ||
                (session.App.LastAction, session.App.Editor.Selection, session.App.Session.FocusedElement) != before,
                "Nothing answered the key in \"" + tip + "\".");
        }
    }

    private static IEnumerable<UiMenuItem> Items(IEnumerable<UiMenuItem> items) =>
        items.SelectMany(item => new[] { item }.Concat(Items(item.Children)));

    private static void Press(WriterSession session, char letter, Spelling spelling, bool shift = false)
    {
        if (spelling == Spelling.Number)
            session.PressWindows(letter, control: true, shift);
        else
            session.Press((spelling == Spelling.Code ? "Key" : "") + letter, shift ? CtrlShift : Ctrl);
    }

    /// <summary>Ctrl and a letter as the Windows head delivers it, for input that misses the window in front.</summary>
    private static UiInputEvent WindowsKey(char letter) =>
#pragma warning disable CS0618
        new Broiler.UI.Standard.StandardLegacyGraphicsInputAdapter("writer-shortcuts")
#pragma warning restore CS0618
            .FromKey(new Broiler.Graphics.Windowing.BKeyEventArgs(letter, control: true, shift: false, alt: false));

    private sealed class NoPrinters : IUiPrintHost
    {
        public bool ShowsSystemPrintDialog => false;
        public IReadOnlyList<UiPrinterInfo> GetPrinters() => [];
        public UiPrinterCapabilities GetCapabilities(string printerName) => UiPrinterCapabilities.Unknown;
        public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
            Task.FromResult(UiPrintResult.Cancelled);
    }
}

/// <summary>
/// Keys as the Windows head delivers them. It numbers every key, so code that asked for "F6" or
/// "PageDown" by name worked everywhere the tests looked and nowhere on Windows.
/// </summary>
public sealed class WriterKeyNamesTests
{
    private const int Tab = 0x09, PageDown = 0x22, End = 0x23, Home = 0x24, Down = 0x28, F3 = 0x72, F6 = 0x75;

    [Fact]
    public void F6_And_Shift_F6_Move_Between_The_Document_The_Codes_And_The_Menu()
    {
        using var session = new WriterSession();
        UiElement document = session.App.EditorSurface;
        Assert.Same(document, session.App.Session.FocusedElement);

        session.PressWindows(F6);
        Assert.IsAssignableFrom<UiFormatCodeView>(session.App.Session.FocusedElement);
        session.PressWindows(F6);
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
        session.PressWindows(F6);
        Assert.Same(document, session.App.Session.FocusedElement);
        session.PressWindows(F6, shift: true);
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
    }

    [Fact]
    public void Ctrl_Shift_F3_Hides_And_Shows_The_Codes()
    {
        using var session = new WriterSession();
        Assert.Contains("Formatting Codes", session.DrawnText());

        session.PressWindows(F3, control: true, shift: true);
        Assert.DoesNotContain("Formatting Codes", session.DrawnText());
        session.PressWindows(F3, control: true, shift: true);
        Assert.Contains("Formatting Codes", session.DrawnText());
    }

    [Fact]
    public void Page_Keys_And_Line_Keys_Follow_The_Page_On_Screen()
    {
        using var numbered = new WriterSession();
        using var named = new WriterSession();
        foreach (WriterSession session in new[] { numbered, named })
        {
            session.App.Editor.Document = WriterFixtures.ThreePages;
            session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
            session.App.RenderFrame();
        }

        // The named spelling is what the page navigation was written and tested against.
        foreach ((int code, string name) in new[] { (End, "End"), (Home, "Home"), (Down, "Down"), (End, "End"), (PageDown, "PageDown") })
        {
            numbered.PressWindows(code);
            named.Press(name);
            Assert.Equal(named.App.Editor.Selection, numbered.App.Editor.Selection);
            Assert.Equal(named.DrawnText(), numbered.DrawnText());
        }
    }

    [Fact]
    public void Tab_Moves_Through_A_Table_Instead_Of_Typing_In_It()
    {
        using var session = new WriterSession();
        RichTextDocument document = WriterFixtures.ThreePages;
        session.App.Editor.Document = document;
        session.App.Editor.Selection = RichTextRange.Caret(document.PositionAt(2, 0));

        session.PressWindows(Tab);

        Assert.Same(document, session.App.Document);
        Assert.Equal(3, document.ParagraphIndexAt(session.App.Editor.Selection.Focus));
    }

    [Theory]
    [InlineData('A')]
    [InlineData('7')]
    public void A_Key_That_Types_Keeps_Its_Number(char key)
    {
#pragma warning disable CS0618
        UiInputEvent input = new Broiler.UI.Standard.StandardLegacyGraphicsInputAdapter("test")
            .FromKey(new Broiler.Graphics.Windowing.BKeyEventArgs(key, false, false, false));
#pragma warning restore CS0618

        // What the key types depends on the layout, and a list jumps to what a one-letter name says.
        Assert.Same(input, WriterKeyNames.Normalize(input));
        Assert.True(input.IsKey(key, key.ToString()));
    }
}
