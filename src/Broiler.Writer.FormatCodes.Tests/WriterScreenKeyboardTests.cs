using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Edit.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Typing with the keyboard on the screen of a phone. The calls are the ones Google's keyboard makes, in the order
/// it makes them, as they were written down on an emulator.
/// </summary>
public sealed class WriterScreenKeyboardTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Everything_That_Is_Typed_With_A_Finger_Is_There_At_Once(bool paginated)
    {
        using WriterSession session = Open(paginated);
        WriterScreenKeyboard keyboard = Keyboard(session);
        const string text = "Typed on a phone, and 2 words more. ";

        for (int typed = 1; typed <= text.Length; typed++)
        {
            Tap(keyboard, text, typed - 1);

            string expected = text[..typed];
            Assert.Equal(expected, session.App.Document.PlainText);
            Assert.Equal(expected, keyboard.Before(200));
            Assert.Equal((typed, typed), (keyboard.Where.Start, keyboard.Where.End));

            // A phone takes its keyboard away when there is no caret, and it went with every space.
            session.App.RenderFrame();
            Assert.NotNull(session.Host.LastCaret);
        }

        Assert.Equal(-1, keyboard.Where.WordStart);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_Word_That_Is_Only_Marked_Stays(bool paginated)
    {
        // The keyboard marks the word at the caret after every letter of a real one, and it was selected, so that the
        // next letter took its place. Of a whole sentence one letter was left.
        using WriterSession session = Open(paginated);
        WriterScreenKeyboard keyboard = Keyboard(session);

        string typed = "";
        foreach (char letter in "Typed on a phone")
        {
            session.Type(letter.ToString());
            typed += letter;
            int word = typed.LastIndexOf(' ') + 1;
            keyboard.Mark(word, typed.Length);

            Assert.Equal(typed, session.App.Document.PlainText);
            Assert.True(session.App.Editor.Selection.IsEmpty);
            Assert.Equal(typed.Length, keyboard.Where.Start);
            Assert.Equal(word < typed.Length ? (word, typed.Length) : (-1, -1), (keyboard.Where.WordStart, keyboard.Where.WordEnd));
        }

        keyboard.Finish();
        session.Type("!");
        Assert.Equal("Typed on a phone!", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Marked_Word_Is_Corrected_Where_It_Is()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        session.Type("Teh end of teh day");

        // A touch on the first word, and one on a suggestion.
        keyboard.Select(2, 2);
        keyboard.Mark(0, 3);
        keyboard.Commit("The");
        Assert.Equal("The end of teh day", session.App.Document.PlainText);
        Assert.Equal(3, keyboard.Where.Start);

        // Newer versions of Android say it in one call.
        keyboard.Replace(11, 14, "the");
        Assert.Equal("The end of the day", session.App.Document.PlainText);

        // A letter in the middle of a word comes as the whole word, with the caret behind the letter.
        keyboard.Select(6, 6);
        keyboard.Mark(4, 7);
        keyboard.Compose("ennd", 1 - 1);
        Assert.Equal("The ennd of the day", session.App.Document.PlainText);
        Assert.Equal(4, keyboard.Where.Start);
    }

    [Fact]
    public void A_Word_Is_Corrected_As_It_Is_Finished()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);

        foreach (string so in new[] { "T", "Te", "Teh" })
            keyboard.Compose(so);
        keyboard.Commit("The ");

        Assert.Equal("The ", session.App.Document.PlainText);
        Assert.Equal(4, keyboard.Where.Start);
    }

    [Fact]
    public void Undo_And_Bold_Are_What_They_Are_With_A_Real_Keyboard()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        Taps(keyboard, "plain ");
        session.Press("B", KeyboardModifierState.Control);
        Taps(keyboard, "bold");

        RichTextParagraph paragraph = Assert.Single(session.App.Document.Paragraphs);
        Assert.False(paragraph.StyleAt(3).Bold);
        Assert.True(paragraph.StyleAt("plain ".Length).Bold);
        Assert.True(paragraph.StyleAt("plain bol".Length).Bold);

        // The same letters typed, and then as often undone.
        using WriterSession typed = Open();
        typed.Type("plain ");
        typed.Press("B", KeyboardModifierState.Control);
        typed.Type("bold");
        while (typed.App.IsModified)
        {
            typed.Command("edit.undo");
            session.Command("edit.undo");
            Assert.Equal(typed.App.Document.PlainText, session.App.Document.PlainText);
        }

        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void Enter_And_Backspace_Do_What_The_Keys_Do()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        session.Command("paragraph.bullets");
        Taps(keyboard, "first");

        // A line end arrived as a character, and characters that cannot be seen are left out of what is typed.
        keyboard.Commit("first\n");
        Taps(keyboard, "second ");
        Assert.Equal("first\nsecond ", session.App.Document.PlainText);
        Assert.Equal("first\nsecond ", keyboard.Before(100));
        Assert.All(session.App.Document.Paragraphs, paragraph => Assert.Equal(ListKind.Bullet, paragraph.Style.ListKind));

        for (int i = 0; i < "second ".Length; i++)
            keyboard.Delete(1, 0);
        Assert.Equal("first\n", session.App.Document.PlainText);

        // All of them are one step, as they are with the key.
        session.Command("edit.undo");
        Assert.Equal("first\nsecond ", session.App.Document.PlainText);
        session.Command("edit.redo");
        keyboard.Commit("😀");
        keyboard.Delete(2, 0);
        Assert.Equal("first\n", session.App.Document.PlainText);

        // At the start of a line the key does what the editor has for it, and so does this.
        using WriterSession typed = Open();
        typed.App.Editor.Document = session.App.Document;
        typed.App.Editor.Selection = session.App.Editor.Selection;
        for (int i = 0; i < 3; i++)
        {
            typed.Press("Backspace");
            keyboard.Delete(1, 0);
            Assert.Equal(typed.App.Document.PlainText, session.App.Document.PlainText);
            Assert.Equal(typed.App.Document.Paragraphs.Select(paragraph => paragraph.Style.ListKind),
                session.App.Document.Paragraphs.Select(paragraph => paragraph.Style.ListKind));
        }

        Assert.NotEqual("first\n", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Word_Belongs_To_The_Field_It_Was_Typed_In()
    {
        // Both say the same in the same place, and the keyboard is only told later that it is at another one.
        var first = new StandardEdit { Text = "word" };
        var second = new StandardEdit { Text = "word" };
        StandardEdit field = first;
        var keyboard = new WriterScreenKeyboard(() => field, input => field.DispatchInput(input));
        keyboard.Mark(0, 4);
        Assert.Equal(4, keyboard.Where.WordEnd);

        field = second;

        Assert.Equal(-1, keyboard.Where.WordEnd);
    }

    [Fact]
    public void What_Is_Beside_A_Word_Is_Deleted_And_The_Word_Is_Not()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        session.Type("one two three");
        keyboard.Select(5, 5);
        keyboard.Mark(4, 7);

        keyboard.Delete(2, 3);

        Assert.Equal("ontworee", session.App.Document.PlainText);
        Assert.Equal(new WriterScreenKeyboard.Place(3, 3, 2, 5), keyboard.Where);
    }

    [Fact]
    public void A_Word_Nobody_Has_Finished_Is_Not_Lost()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using WriterSession session = Open(compact: true);
        WriterScreenKeyboard keyboard = Keyboard(session);
        session.App.RenderFrame();
        BRect start = session.Host.LastCaret!.Bounds;
        Taps(keyboard, "One two thr");

        // The Home button: Android asks for the draft first and talks to the keyboard later.
        session.App.WriteRecoveryCheckpoint(folder.File("draft"));
        using (var later = new WriterSession(compactMode: true))
        {
            later.App.RestoreRecoveryCheckpoint(folder.File("draft"), legacyRtf: false);
            Assert.Equal("One two thr", later.App.Document.PlainText);
        }

        // A touch somewhere else. What the keyboard says after it is about the word it was at.
        session.Click(new BPoint(start.Left + 1, start.Top + (start.Height / 2)));
        keyboard.Finish();
        Assert.Equal("One two thr", session.App.Document.PlainText);
        Assert.Equal(0, keyboard.Where.Start);

        Taps(keyboard, "x");
        Assert.Equal("xOne two thr", session.App.Document.PlainText);
    }

    [Fact]
    public void A_Word_That_Was_Undone_Is_Forgotten()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        Taps(keyboard, "undone");
        session.Command("edit.undo");

        Assert.Equal("", session.App.Document.PlainText);
        Assert.Equal(new WriterScreenKeyboard.Place(0, 0, -1, -1), keyboard.Where);

        keyboard.Compose("n");
        Assert.Equal("n", session.App.Document.PlainText);
    }

    [Fact]
    public void The_Field_Of_A_Dialog_Has_Its_Own_Text()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        Taps(keyboard, "a word and a word");
        Assert.Equal(WriterScreenKeyboard.Field.Document, keyboard.Kind);

        session.Press("F", KeyboardModifierState.Control);
        Assert.Equal(WriterScreenKeyboard.Field.Line, keyboard.Kind);
        Taps(keyboard, "word");

        Assert.Equal("word", Assert.IsType<StandardEdit>(session.App.Session.FocusedElement).Text);
        Assert.Equal("word", keyboard.Before(100));
        Assert.Equal("a word and a word", session.App.Document.PlainText);

        // Enter goes to the next result, and leaves the field as it is.
        RichTextRange first = session.App.Editor.Selection;
        keyboard.Commit("word\n");
        Assert.NotEqual(first, session.App.Editor.Selection);
        Assert.Equal("word", keyboard.Before(100));
    }

    [Fact]
    public void Enter_Presses_The_Button_Of_A_Dialog()
    {
        using WriterSession session = Open();
        WriterScreenKeyboard keyboard = Keyboard(session);
        session.Command("table.insert");
        Assert.NotNull(session.Modal);
        Assert.Equal(WriterScreenKeyboard.Field.Line, keyboard.Kind);

        Assert.NotEqual("", keyboard.Selected);
        keyboard.Compose("4");
        keyboard.Commit("4\n");

        Assert.Null(session.Modal);
        Assert.Equal(4, Math.Max(session.App.Document.Tables[0].Rows.Count, session.App.Document.Tables[0].Rows[0].Cells.Count));
        Assert.Equal(WriterScreenKeyboard.Field.Document, keyboard.Kind);
    }

    [Fact]
    public void A_Password_Is_Typed_And_Not_Told()
    {
        var field = new StandardEdit { IsPassword = true };
        List<string> typed = [];
        var keyboard = new WriterScreenKeyboard(() => field, input =>
        {
            if (input.Text is { Length: > 0 } text)
                typed.Add(text);
        });
        Assert.Equal(WriterScreenKeyboard.Field.Password, keyboard.Kind);

        // A keyboard that composes one all the same is waited for, because nothing can be taken back here.
        keyboard.Compose("s");
        keyboard.Compose("se");
        Assert.Empty(typed);
        keyboard.Commit("secret");
        keyboard.Compose("!");
        keyboard.Finish();

        Assert.Equal(["secret", "!"], typed);
        Assert.Equal("", keyboard.Before(100) + keyboard.Selected + keyboard.After(100));
        Assert.Equal(new WriterScreenKeyboard.Place(0, 0, -1, -1), keyboard.Where);
    }

    [Fact]
    public void Without_A_Text_There_Is_Nothing_To_Type_Into()
    {
        var keyboard = new WriterScreenKeyboard(() => null, _ => Assert.Fail("Nobody is there to hear this."));

        Assert.Equal(WriterScreenKeyboard.Field.None, keyboard.Kind);
        Assert.False(keyboard.Compose("a") | keyboard.Commit("a") | keyboard.Mark(0, 1) | keyboard.Finish() |
            keyboard.Replace(0, 1, "a") | keyboard.Select(0, 1) | keyboard.Delete(1, 0));
        Assert.Equal("", keyboard.Before(10) + keyboard.Selected + keyboard.After(10));
        Assert.Equal(new WriterScreenKeyboard.Place(0, 0, -1, -1), keyboard.Where);
    }

    private static WriterSession Open(bool paginated = true, bool compact = false)
    {
        var session = new WriterSession(compactMode: compact);
        if (!paginated)
            session.Command("view.pagination");
        return session;
    }

    private static WriterScreenKeyboard Keyboard(WriterSession session) =>
        new(() => session.App.Session.FocusedElement as IUiTextEditor, session.App.Dispatch);

    private static void Taps(WriterScreenKeyboard keyboard, string text)
    {
        for (int i = 0; i < text.Length; i++)
            Tap(keyboard, text, i);
    }

    /// <summary>A finger on a key: a letter makes the word longer, and anything else ends it.</summary>
    private static void Tap(WriterScreenKeyboard keyboard, string text, int at)
    {
        int start = at;
        while (start > 0 && char.IsLetterOrDigit(text[start - 1]))
            start--;
        if (char.IsLetterOrDigit(text[at]))
            keyboard.Compose(text[start..(at + 1)]);
        else
            keyboard.Commit(text[start..(at + 1)]);
    }
}
