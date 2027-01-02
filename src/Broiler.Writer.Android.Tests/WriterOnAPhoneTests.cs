using System.Diagnostics;
using System.Drawing;

namespace Broiler.Writer.Android.Tests;

/// <summary>
/// The Writer on a phone, from outside. That it compiles says little there: how the keyboard types, what Android shows
/// after the phone was turned, and what is left when it has ended the application are Android's doing.
/// </summary>
/// <remarks>
/// For an emulator of a Pixel 6 with Android 14 and Google's keyboard, with the debug build of the Writer on it:
/// <code>adb install -r src/Broiler.Writer.Android/bin/Debug/net10.0-android36.0/org.broiler.writer-Signed.apk</code>
/// </remarks>
public sealed class WriterOnAPhoneTests : IDisposable
{
    /// <summary>Where the first word of an empty page begins, at 100%.</summary>
    private static readonly Point FirstLine = new(330, 714);

    /// <summary>Where Android's picker saves, unless somebody goes somewhere else in it.</summary>
    private const string Folder = "/sdcard/Download";

    private readonly ITestOutputHelper _output;

    public WriterOnAPhoneTests(ITestOutputHelper output)
    {
        _output = output;
        Assert.SkipWhen(Phone.WhyNot is not null, Phone.WhyNot ?? string.Empty);
        Phone.Begin();
    }

    public void Dispose()
    {
        if (TestContext.Current.TestState?.Result != TestResult.Failed)
            return;
        Phone.Picture("failed-" + TestContext.Current.TestMethod?.MethodName);
        _output.WriteLine(Phone.Describe());
    }

    [Fact]
    public void Everything_That_Fingers_Type_Is_There()
    {
        // The keyboard went with every space, and the touches after it landed on the page.
        Phone.Type("typed on a phone and more\n");
        Phone.Type("second line");
        Assert.True(Phone.KeyboardIsShown);
        Phone.Picture("typed");

        Phone.Type("\b\b\b");

        Assert.Equal("Typed on a phone and more\nSecond l", Phone.ReadText());
    }

    [Fact]
    public void Everything_That_Is_Typed_With_Keys_Is_There()
    {
        // The keyboard of the screen marks each word, and every letter took the place of the ones before it.
        Phone.TypeKeys("Typed with keys");

        Assert.Equal("Typed with keys", Phone.ReadText());
    }

    [Fact]
    public void A_Touch_On_A_Word_Changes_Only_What_Is_Typed_There()
    {
        Phone.Type("one more word ");
        Phone.Tap(FirstLine);
        Phone.Type("n");

        Assert.Equal("none more word ", Phone.ReadText(), ignoreCase: true);
    }

    [Fact]
    public void The_Keyboard_Goes_With_Back_And_Comes_With_A_Touch()
    {
        Phone.Type("words");
        Phone.Press("BACK");
        Phone.Until(() => !Phone.KeyboardIsShown, "That the keyboard goes");
        Thread.Sleep(1000);
        Phone.Picture("without-the-keyboard");
        AssertDrawn(new Rectangle(0, 1550, 1080, 700));

        Phone.Tap(new Point(600, 1000));
        Phone.Until(() => Phone.KeyboardIsShown, "The keyboard");
        Phone.Type(" more");

        Assert.Equal("Words more", Phone.ReadText());
    }

    [Fact]
    public void The_Writer_Fills_The_Screen_After_The_Phone_Was_Turned()
    {
        Phone.Type("words");
        Phone.Press("BACK");
        Phone.Until(() => !Phone.KeyboardIsShown, "That the keyboard goes");

        Phone.Turn(isOnItsSide: true);
        Phone.Picture("on-its-side");
        AssertDrawn(new Rectangle(1300, 70, 950, 900));

        Phone.Turn(isOnItsSide: false);
        Phone.Picture("turned-back");
        AssertDrawn(new Rectangle(0, 1550, 1080, 700));
        Assert.Equal("Words", Phone.ReadText());
    }

    [Fact]
    public void A_Finger_Moves_The_Page_And_Selects_Nothing()
    {
        Phone.TypeKeys("top");
        Phone.Press([.. Enumerable.Repeat("ENTER", 60)]);
        Phone.TypeKeys("end");
        Phone.Picture("the-end");
        (_, byte[] end) = Phone.Look();

        Phone.Swipe(new Point(540, 500), new Point(540, 1300));
        Phone.Swipe(new Point(540, 500), new Point(540, 1300));
        Phone.Picture("moved-up");
        Assert.NotEqual(end, Phone.Look().Points);
        Assert.True(Phone.KeyboardIsShown);

        // What is typed goes to the caret, which has stayed where it was. Nothing was selected that it would replace.
        Phone.TypeKeys("!");
        Assert.Equal("top" + new string('\n', 60) + "end!", Phone.ReadText());
    }

    [Fact]
    public void A_Draft_Is_There_Again_After_Android_Has_Ended_The_Writer()
    {
        // The last word is still at the keyboard, which has not been told that it is finished.
        Phone.Type("not saved yet");

        Phone.End();
        Phone.Start();
        Phone.Picture("the-draft-again");

        Assert.Equal("Not saved yet", Phone.ReadText());
    }

    [Fact]
    public void A_Draft_That_Was_Discarded_Does_Not_Come_Back()
    {
        Phone.Type("nothing worth keeping");
        Phone.Press("BACK");
        Phone.Until(() => !Phone.KeyboardIsShown, "That the keyboard goes");

        // Back asks what to do with it, and Tab goes from Save to Discard.
        Phone.Press("BACK");
        Thread.Sleep(1000);
        Phone.Picture("the-question");
        Phone.Press("TAB", "ENTER");
        Thread.Sleep(2000);
        Assert.Null(Phone.ReadDraft());

        Phone.Start();
        Assert.Equal("", Phone.ReadText());
    }

    [Fact]
    public void A_Document_Is_Saved_Where_The_Picker_Says()
    {
        Phone.Shell($"rm -f {Folder}/*.rtf");
        Phone.Type("kept");

        // Out of the picker without saving, and nothing has changed.
        Save();
        Phone.Press("BACK");
        Thread.Sleep(1500);
        Phone.Picture("not-saved");
        Assert.Equal("", Phone.Shell($"ls {Folder}").Trim());

        Save();
        Phone.TapOn("SAVE");
        Thread.Sleep(2000);
        Phone.Picture("saved");

        Assert.Equal(["Kept"], Phone.ReadFiles(Folder));
        Assert.Equal("Kept", Phone.ReadText());
    }

    [Fact]
    public void A_Saved_Document_Goes_To_Its_File_Again_After_Android_Has_Ended_The_Writer()
    {
        // It came back without its file, and was saved as a second copy.
        Phone.Shell($"rm -f {Folder}/*.rtf");
        Phone.Type("kept");
        Save();
        Phone.TapOn("SAVE");
        UntilSaved("Kept");

        Phone.End();
        Phone.Start();
        Phone.Picture("the-document-again");
        Phone.TypeKeys("again ");
        Phone.PressTogether("CTRL_LEFT", "S");

        UntilSaved("again Kept");
        Phone.Picture("saved-again");
    }

    [Fact]
    public void A_Document_Is_Saved_Where_The_Picker_Says_After_Android_Has_Ended_The_Writer_Behind_It()
    {
        Phone.Shell($"rm -f {Folder}/*.rtf");
        Phone.Type("kept");
        Save();

        Phone.EndBehind();
        Phone.TapOn("SAVE");
        UntilSaved("Kept");
        Phone.Picture("saved-by-the-next");

        // And from then on that is its file.
        Phone.Start();
        Phone.TypeKeys("again ");
        Phone.PressTogether("CTRL_LEFT", "S");
        UntilSaved("again Kept");
    }

    [Fact]
    public void A_File_That_May_No_Longer_Be_Written_Is_Left_Alone_And_Another_Place_Asked_For()
    {
        Phone.Shell($"rm -f {Folder}/*.rtf");
        Phone.Type("kept");
        Save();
        Phone.TapOn("SAVE");
        UntilSaved("Kept");
        Phone.End();
        Phone.Shell($"rm -f {Folder}/*.rtf; printf '%s' '{{\\rtf1 Theirs}}' > {Folder}/Theirs.rtf");
        Phone.MoveFileOfDraft("content://com.android.externalstorage.documents/document/primary%3ADownload%2FTheirs.rtf");

        Phone.Start();
        Phone.TypeKeys("again ");
        Phone.PressTogether("CTRL_LEFT", "S");
        Thread.Sleep(1500);
        Phone.Picture("another-place");
        Phone.TapOn("SAVE");

        UntilSaved("Theirs", "again Kept");
        Phone.Picture("saved-in-another-place");
    }

    /// <summary>Asks for a place to save to, as far as Android's picker.</summary>
    private static void Save()
    {
        Phone.PressTogether("CTRL_LEFT", "S");
        Phone.TapOn("Rich Text Format (*.rtf)");
        Thread.Sleep(1500);
    }

    /// <summary>Waits until these are the texts of all files there are.</summary>
    private static void UntilSaved(params string[] texts)
    {
        string[] found = [];
        for (var patience = Stopwatch.StartNew(); patience.Elapsed < TimeSpan.FromSeconds(30); Thread.Sleep(500))
        {
            found = Phone.ReadFiles(Folder);
            if (found.SequenceEqual(texts))
                return;
        }

        Assert.Equal(texts, found);
    }

    private static void AssertDrawn(Rectangle part) => Assert.InRange(Phone.BlackIn(part), 0, 0.02);
}
