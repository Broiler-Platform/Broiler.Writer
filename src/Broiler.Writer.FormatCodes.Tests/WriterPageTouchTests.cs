using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.Dialog.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// A finger on the page. It counted as a mouse, so drawing one over the page selected text, and a document could not be
/// read beyond what the window showed without hitting a button of the status line for each page.
/// </summary>
public sealed class WriterPageTouchTests
{
    [Fact]
    public void A_Finger_Moves_The_Page_And_Leaves_The_Caret()
    {
        using Phone phone = Open(Lines);
        BRect before = phone.Caret;

        phone.Press(200, 600);
        for (int y = 590; y >= 300; y -= 10)
            phone.Move(200, y);
        phone.Release(200, 300);

        Assert.Equal(before.Top - 300, phone.Caret.Top, 1);
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), phone.Selection);

        // As far as the last page, which the status line follows.
        for (int i = 0; i < 20; i++)
            phone.Swipe(200, 600, 200, 130);
        Assert.Equal($"Page {phone.Pages} of {phone.Pages}", phone.Session.PageShown());

        // The caret is out of sight and what is typed still goes there, so the keyboard has to stay.
        Assert.NotNull(phone.Session.Host.LastCaret);
        for (int i = 0; i < 20; i++)
            phone.Swipe(200, 130, 200, 600);
        Assert.Equal(before, phone.Caret);
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), phone.Selection);
    }

    [Fact]
    public void A_Finger_Moves_A_Wide_Page_Sideways_Too()
    {
        using Phone phone = Open(Lines);
        BRect before = phone.Caret;

        phone.Swipe(300, 400, 250, 400);

        Assert.Equal(before.Left - 50, phone.Caret.Left, 1);
        Assert.Equal(before.Top, phone.Caret.Top, 1);
    }

    [Fact]
    public void A_Touch_Places_The_Caret_Also_When_It_Rolls_A_Little()
    {
        using Phone phone = Open("one two three");
        phone.Session.App.Editor.Selection = RichTextRange.Caret(phone.Session.App.Document.PositionAt(0, 5));
        BRect caret = phone.Caret;
        phone.Session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);

        phone.Press(caret.Left, caret.Top + 8);
        phone.Move(caret.Left + 3, caret.Top + 12);
        phone.Release(caret.Left + 2, caret.Top + 11);

        Assert.Equal(caret, phone.Caret);
        Assert.Null(phone.Session.App.Session.CapturedElement);

        // The next one begins anew, wherever it is.
        phone.Tap(caret.Left + 200, caret.Top + 8);
        Assert.Equal(13, phone.Session.App.Document.OffsetAt(phone.Selection.Focus));
    }

    [Fact]
    public void Holding_A_Word_Selects_It_And_Offers_To_Copy_It()
    {
        using Phone phone = Open("one two three");
        BRect two = phone.CaretAt(5);

        phone.Press(two.Left, two.Top + 8);
        phone.Wait(500);
        phone.Release(two.Left, two.Top + 8);

        Assert.Equal("two", phone.Selected);
        phone.Session.ClickText("Copy");
        Assert.Equal("two", phone.Session.Clipboard);
    }

    [Fact]
    public void Holding_A_Word_And_Moving_On_Selects_More()
    {
        using Phone phone = Open("one two three four");
        BRect two = phone.CaretAt(5);
        BRect four = phone.CaretAt(16);
        BRect one = phone.CaretAt(1);

        phone.Press(two.Left, two.Top + 8);
        phone.Wait(500);
        phone.Move(four.Left, four.Top + 8);
        Assert.Equal("two three fo", phone.Selected);

        // The word it began with stays in it on the way back as well.
        phone.Move(two.Left, two.Top + 8);
        Assert.Equal("two", phone.Selected);
        phone.Move(one.Left, one.Top + 8);
        phone.Release(one.Left, one.Top + 8);
        Assert.Equal("ne two", phone.Selected);
        Assert.Equal(two.Top, phone.CaretAt(5).Top);
    }

    [Fact]
    public void Holding_Where_There_Is_No_Word_Places_The_Caret()
    {
        using Phone phone = Open("one two");
        BRect end = phone.CaretAt(7);
        phone.Session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);

        phone.Press(end.Left + 100, end.Top + 200);
        phone.Wait(500);
        phone.Release(end.Left + 100, end.Top + 200);

        Assert.Equal("two", phone.Selected);

        phone.Session.App.Editor.Document = RichTextDocument.Empty;
        phone.Press(end.Left, end.Top + 8);
        phone.Wait(500);
        phone.Release(end.Left, end.Top + 8);
        Assert.Equal("", phone.Selected);
        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), phone.Selection);
    }

    [Fact]
    public void A_Second_Finger_Or_A_Touch_That_Is_Taken_Away_Does_Nothing()
    {
        using Phone phone = Open("one two three");
        BRect two = phone.CaretAt(5);
        phone.Session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);

        phone.Press(two.Left, two.Top + 8);
        phone.Touch(2, two.Left + 40, two.Top + 8, TouchContactState.Pressed);
        phone.Touch(2, two.Left + 40, two.Top + 8, TouchContactState.Released);
        phone.Touch(1, two.Left, two.Top + 8, TouchContactState.Cancelled);

        Assert.Equal(RichTextRange.Caret(RichTextDocument.Start), phone.Selection);
        phone.Tap(two.Left, two.Top + 8);
        Assert.Equal(two, phone.Caret);
    }

    [Theory]
    [InlineData("one two", 5, "two")]
    [InlineData("one two", 3, "one")]
    [InlineData("one two", 4, "two")]
    [InlineData("one  two", 4, "")]
    [InlineData("I don't know", 3, "don't")]
    [InlineData("I don\u2019t know", 6, "don\u2019t")]
    [InlineData("'quoted'", 2, "quoted")]
    [InlineData("a_name2 = 3", 2, "a_name2")]
    [InlineData("well-known", 2, "well")]
    [InlineData("\u6F22\u5B57", 1, "\u5B57")]
    [InlineData("", 0, "")]
    [InlineData("...", 1, "")]
    public void The_Word_At_A_Place_Is_The_One_That_Is_Pointed_At(string text, int at, string word)
    {
        (int start, int end) = WriterWords.At(text, at);

        Assert.Equal(word, text[start..end]);
    }

    private static string Lines => string.Join("\n", Enumerable.Range(1, 200).Select(number => "Line " + number));

    private static Phone Open(string text)
    {
        var session = new WriterSession(411, 841, compactMode: true, codes: false);
        session.App.Editor.Document = RichTextDocument.FromPlainText(text);
        session.App.Editor.Selection = RichTextRange.Caret(RichTextDocument.Start);
        session.App.RenderFrame();
        return new Phone(session);
    }

    /// <summary>The window of a phone, a finger on it, and the time that goes by.</summary>
    private sealed class Phone(WriterSession session) : IDisposable
    {
        private long _milliseconds = 1000;
        private long _sequence;

        public WriterSession Session => session;

        public RichTextRange Selection => session.App.Editor.Selection;

        public string Selected => session.App.Document.Slice(Selection).PlainText;

        public int Pages => int.Parse(session.PageShown().Split(' ')[^1]);

        public BRect Caret
        {
            get
            {
                session.App.RenderFrame();
                return Assert.IsType<UiTextCaretInfo>(session.Host.LastCaret).Bounds;
            }
        }

        public BRect CaretAt(int offset)
        {
            RichTextRange before = Selection;
            session.App.Editor.Selection = RichTextRange.Caret(session.App.Document.PositionAt(0, offset));
            BRect caret = Caret;
            session.App.Editor.Selection = before;
            session.App.RenderFrame();
            return caret;
        }

        public void Wait(int milliseconds) => _milliseconds += milliseconds;

        public void Press(double x, double y) => Touch(1, x, y, TouchContactState.Pressed);

        public void Move(double x, double y) => Touch(1, x, y, TouchContactState.Moved);

        public void Release(double x, double y) => Touch(1, x, y, TouchContactState.Released);

        public void Tap(double x, double y)
        {
            Press(x, y);
            Release(x, y);
        }

        public void Swipe(double x, double y, double toX, double toY)
        {
            Press(x, y);
            for (int i = 1; i <= 10; i++)
                Move(x + ((toX - x) * i / 10), y + ((toY - y) * i / 10));
            Release(toX, toY);
        }

        public void Touch(long contact, double x, double y, TouchContactState state)
        {
            _milliseconds += 10;
            session.App.Dispatch(UiInputEvent.FromTouchContact(new TouchContactEvent(
                new InputEventHeader(InputDeviceId.FromOpaqueValue("phone"), new InputTimestamp(_milliseconds, 1000, "test"), ++_sequence),
                contact, InputPoint.ClientDeviceIndependentPixels(x, y), state)));
            session.App.RenderFrame();
        }

        public void Dispose() => session.Dispose();
    }
}
