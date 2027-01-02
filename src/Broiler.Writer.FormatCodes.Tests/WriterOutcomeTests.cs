using System.Text;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.PrintDialog.Standard;
using Broiler.UI.RichEdit;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What the user is told about a save, an open, a picture and a print job. A picture that could
/// not be inserted was written down where nothing drew it, and a failed save took the end of the
/// status line, where a path of any length was cut off.
/// </summary>
public sealed class WriterOutcomeTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const KeyboardModifierState Shift = KeyboardModifierState.Shift;

    public enum Failure { Save, Open, MissingPicture, UnsupportedPicture, Print }

    [Theory]
    [InlineData(Failure.Save, true, "Save as...")]
    [InlineData(Failure.Open, true, "Open another...")]
    [InlineData(Failure.MissingPicture, true, "Choose picture...")]
    [InlineData(Failure.UnsupportedPicture, false, "Choose picture...")]
    [InlineData(Failure.Print, true, null)]
    public void Every_Failure_Is_Shown_The_Same_Way_And_Stays_While_The_User_Works(Failure failure, bool canRetry, string? another)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(printHost: new Printer { Refusal = "the queue is paused" });
        string text = Fail(session, folder, failure);

        Assert.Equal(text, session.App.Problem);
        Assert.Equal(canRetry, Buttons(session).Contains("Try again"));
        if (another is not null)
            Assert.Contains(another, Buttons(session));
        Assert.Contains("Details...", Buttons(session));
        Assert.Contains("Dismiss", Buttons(session));

        session.Press("End");
        session.Press("A", Ctrl);
        session.Type("still working");
        session.Press("Z", Ctrl);
        session.Command("view.zoom.150");
        session.Command("view.formatting-codes");
        session.Press("F6");

        Assert.Equal(text, session.App.Problem);
        Assert.Contains(session.DrawnText(), line => Says(line, text));

        session.Click(session.Find<StandardButton>("Dismiss"));
        Assert.Null(session.App.Problem);
        Assert.DoesNotContain(session.DrawnText(), line => Says(line, text));
        Assert.True(session.App.ProblemBar.Bounds.IsEmpty);
    }

    [Theory]
    [InlineData(Failure.Save)]
    [InlineData(Failure.Open)]
    [InlineData(Failure.MissingPicture)]
    [InlineData(Failure.Print)]
    public void Trying_Again_Once_The_Cause_Is_Gone_Resolves_It(Failure failure)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        var printer = new Printer { Refusal = "the queue is paused" };
        using var session = new WriterSession(printHost: printer);
        Fail(session, folder, failure);

        switch (failure)
        {
            case Failure.Save:
                folder.Unblock();
                break;
            case Failure.Open:
                File.WriteAllText(folder.File("missing.rtf"), @"{\rtf1 found again}");
                break;
            case Failure.MissingPicture:
                File.WriteAllBytes(folder.File("missing.png"), SamplePicture());
                break;
            case Failure.Print:
                printer.Refusal = null;
                break;
        }
        session.Click(session.Find<StandardButton>("Try again"));
        if (failure == Failure.Print)
        {
            session.WaitForPrinters();
            Assert.True(Assert.IsType<StandardPrintDialog>(session.Modal).AcceptPrint());
            WaitForPrint(session);
        }

        Assert.Null(session.App.Problem);
        switch (failure)
        {
            case Failure.Save:
                Assert.False(session.App.IsModified);
                Assert.Contains("Kept", File.ReadAllText(folder.BlockedFileAfterUnblocking("refused.rtf")));
                break;
            case Failure.Open:
                Assert.Equal("found again", session.App.Document.PlainText);
                break;
            case Failure.MissingPicture:
                Assert.Contains(session.App.Document.Paragraphs.SelectMany(paragraph => paragraph.Runs), run => run.Style.Image is not null);
                break;
            case Failure.Print:
                Assert.Contains(session.DrawnText(), line => line.StartsWith("Printed 1 page", StringComparison.Ordinal));
                break;
        }
    }

    [Fact]
    public void A_Refused_Save_Can_Go_Somewhere_Else_Under_The_Same_Name()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        Fail(session, folder, Failure.Save);

        session.Click(session.Find<StandardButton>("Save as..."));

        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(UiFileDialogMode.Save, picker.Mode);
        Assert.Equal("refused", Path.GetFileNameWithoutExtension(picker.FileName));
        picker.Accept(folder.File("elsewhere.rtf"));
        Assert.Null(session.App.Problem);
        Assert.Equal("elsewhere.rtf", session.App.DocumentName);
        Assert.False(session.App.IsModified);
    }

    [Theory]
    [InlineData("file.new")]
    [InlineData("file.open")]
    [InlineData("file.exit")]
    public void A_Save_That_Fails_On_The_Way_Out_Keeps_The_Document(string command)
    {
        int left = 0;
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(requestClose: () => left++);
        session.Press("N", Ctrl);
        session.Type("Kept");
        session.Command(command);
        session.Press("Enter");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.BlockedFile("refused.rtf"));

        // No dialog stands in the way of copying the text out, and the keyboard is back in it.
        Assert.Null(session.Modal);
        Assert.Equal(0, left);
        Assert.Equal("Kept", session.App.Document.PlainText);
        Assert.True(session.App.IsModified);
        Assert.StartsWith("Save failed:", session.App.Problem);
        Assert.Same(session.App.EditorSurface, session.App.Session.FocusedElement);
        session.Type("!");
        Assert.Equal("Kept!", session.App.Document.PlainText);

        folder.Unblock();
        session.Click(session.Find<StandardButton>("Try again"));
        Assert.False(session.App.IsModified);
        Assert.Equal(0, left);
    }

    [Fact]
    public void Opening_Again_Asks_About_Changes_Made_Since()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        Fail(session, folder, Failure.Open);
        File.WriteAllText(folder.File("missing.rtf"), @"{\rtf1 found again}");
        session.Type("edited meanwhile");

        session.Click(session.Find<StandardButton>("Try again"));

        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(session.Modal).Title);
        Assert.Contains("edited meanwhile", session.App.Document.PlainText);
    }

    [Fact]
    public void The_Details_Hold_All_Of_It_And_Offer_The_Same_Ways_Out()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        string text = Fail(session, folder, Failure.Save);

        session.Click(session.Find<StandardButton>("Details..."));

        var dialog = Assert.IsType<StandardDialog>(session.Modal);
        string details = WriterSession.Visible(dialog.Children).OfType<UiRichEdit>().Single().GetPlainText();
        Assert.StartsWith(text, details);
        Assert.Contains(folder.BlockedFile("refused.rtf"), details);
        folder.Unblock();
        WriterSession.Visible(dialog.Children).OfType<StandardButton>().Single(button => button.Text == "Try again").Click();

        Assert.Null(session.Modal);
        Assert.Null(session.App.Problem);
        Assert.False(session.App.IsModified);
    }

    [Fact]
    public void The_Keyboard_Reaches_A_Problem_And_Comes_Back()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        Fail(session, folder, Failure.Save);
        UiElement document = session.App.EditorSurface;
        Assert.Same(document, session.App.Session.FocusedElement);

        // One step back from the document, or the whole way round.
        session.Press("F6", Shift);
        Assert.Equal("Try again", Focused(session));
        session.Press("F6");
        Assert.Same(document, session.App.Session.FocusedElement);
        session.Press("F6");
        session.Press("F6");
        session.Press("F6");
        Assert.Equal("Try again", Focused(session));

        session.Press("Right");
        Assert.Equal("Save as...", Focused(session));
        session.Press("Tab");
        Assert.Equal("Details...", Focused(session));
        session.Press("Tab", Shift);
        Assert.Equal("Save as...", Focused(session));
        session.Press("Escape");
        Assert.Same(document, session.App.Session.FocusedElement);
        Assert.NotNull(session.App.Problem);

        session.Press("F6", Shift);
        session.Press("Left");
        Assert.Equal("Dismiss", Focused(session));
        session.Press("Enter");
        Assert.Null(session.App.Problem);
        Assert.Same(document, session.App.Session.FocusedElement);
        session.Press("F6", Shift);
        Assert.Same(session.App.Menu, session.App.Session.FocusedElement);
    }

    [Fact]
    public void A_Save_Is_Confirmed_Until_It_Stops_Being_True()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Kept");
        SaveAs(session, folder.File("kept.rtf"));
        Assert.Contains("Saved kept.rtf", session.DrawnText());

        session.Press("Home");
        session.Command("view.zoom.150");
        Assert.Contains("Saved kept.rtf", session.DrawnText());

        session.Type("!");
        Assert.DoesNotContain(session.DrawnText(), line => line.Contains("Saved kept.rtf", StringComparison.Ordinal));

        session.Press("S", Ctrl);
        Assert.Null(session.Modal);
        Assert.Contains("Saved kept.rtf", session.DrawnText());
    }

    [Fact]
    public void An_Export_That_Loses_Something_Says_So_When_It_Is_Done()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Plain");
        session.Press("A", Ctrl);
        session.Press("U", Ctrl);
        session.Press("S", Ctrl | Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("copy.md"));
        Assert.IsType<StandardDialog>(session.Modal).Accept();

        Assert.Contains(session.DrawnText(), line => line.StartsWith("Saved copy.md with format changes", StringComparison.Ordinal));
    }

    [Fact]
    public void An_Open_That_Left_Something_Out_Says_So_And_A_Clean_One_Does_Not()
    {
        using var session = new WriterSession();
        using var empty = new MemoryStream(Encoding.ASCII.GetBytes(@"{\rtf1}"));
        Assert.True(session.App.LoadDocument(empty, "empty.rtf"));
        Assert.Contains(session.DrawnText(), line => line.StartsWith("Opened empty.rtf (no readable content)", StringComparison.Ordinal));

        using var clean = new MemoryStream(Encoding.ASCII.GetBytes(@"{\rtf1 text}"));
        Assert.True(session.App.LoadDocument(clean, "clean.rtf"));
        Assert.DoesNotContain(session.DrawnText(), line => line.Contains("Opened", StringComparison.Ordinal));
    }

    [Fact]
    public void Each_Outcome_Is_Said_Aloud_Once()
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();
        var said = new List<(string? Message, UiSemanticNode Source)>();
        session.App.Session.SemanticChanged += (_, e) =>
        {
            if (e.Change == UiSemanticChangeKind.StatusAnnounced)
                said.Add((e.Message, e.Element!.GetSemanticNode()));
        };

        string problem = Fail(session, folder, Failure.Save);
        session.Press("Home");
        session.Command("view.zoom.150");
        session.DrawnText();
        folder.Unblock();
        session.Click(session.Find<StandardButton>("Try again"));
        session.Press("End");
        session.DrawnText();
        session.Press("O", Ctrl);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.BlockedFileAfterUnblocking("refused.rtf"));
        session.DrawnText();

        Assert.Equal([problem, "Saved refused.rtf", "Opened refused.rtf"], said.Select(item => item.Message));

        // An error is read before other speech, and only the element that reports it can say it is one.
        Assert.Equal(UiSemanticRole.StatusAnnouncement, said[0].Source.Role);
        Assert.Equal(problem, said[0].Source.Name);
        Assert.True(said[0].Source.State.HasFlag(UiSemanticState.Invalid));
        Assert.False(said[1].Source.State.HasFlag(UiSemanticState.Invalid));
    }

    [Theory]
    [InlineData(1120, 780, false)]
    [InlineData(651, 511, false)]
    [InlineData(420, 780, true)]
    [InlineData(360, 640, true)]
    public void A_Problem_Fits_The_Window_And_Makes_Room_For_Itself(double width, double height, bool compact)
    {
        using var folder = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession(width, height, compactMode: compact);
        session.App.RenderFrame();
        double before = session.App.EditorSurface.Bounds.Top;
        session.Command("file.new");
        Assert.False(session.App.InsertPicture(folder.File("a-picture-with-a-long-name-that-is-not-there.png")));
        session.App.RenderFrame();

        BRect bar = session.App.ProblemBar.Bounds;
        UiElement[] shown = [.. session.App.ProblemBar.Children.Where(child => child.Visibility == UiVisibility.Visible)];
        Assert.Equal(5, shown.Length);
        for (int i = 0; i < shown.Length; i++)
        {
            BRect bounds = shown[i].Bounds;
            Assert.True(bounds.Width > 0 && bounds.Height > 0);
            Assert.InRange(bounds.Left, bar.Left, bar.Right);
            Assert.InRange(bounds.Right, bar.Left, bar.Right);
            Assert.InRange(bounds.Top, bar.Top, bar.Bottom);
            Assert.InRange(bounds.Bottom, bar.Top, bar.Bottom);
            for (int other = 0; other < i; other++)
                Assert.True(bounds.Intersect(shown[other].Bounds).IsEmpty, "Two parts of the message overlap.");
        }
        Assert.Equal(session.App.Toolbar.Bounds.Bottom, bar.Top);
        Assert.Equal(before + bar.Height, session.App.EditorSurface.Bounds.Top);

        session.Click(session.Find<StandardButton>("Dismiss"));
        session.App.RenderFrame();
        Assert.Equal(before, session.App.EditorSurface.Bounds.Top);
    }

    [Fact]
    public void The_Toolbar_The_Menu_And_The_Key_Lead_To_One_Picker()
    {
        using var session = new WriterSession();
        session.Press("N", Ctrl);
        session.Type("Kept");

        session.Click(session.App.Toolbar.Children.Single(child => child.GetSemanticNode().Name == "Save"));
        CancelPicker(session);

        session.App.RenderFrame();
        BRect file = session.App.Menu.Bounds;
        session.Click(new BPoint(file.Left + 20, file.Top + 10));
        Assert.True(session.App.Menu.IsOpen);
        session.Press("Down");
        session.Type("s");
        session.Press("Enter");
        CancelPicker(session);

        session.Press("S", Ctrl);
        CancelPicker(session);
        Assert.True(session.App.IsModified);
        Assert.Equal("Kept", session.App.Document.PlainText);

        static void CancelPicker(WriterSession session)
        {
            var picker = Assert.IsType<StandardFileDialog>(session.Modal);
            Assert.Equal(UiFileDialogMode.Save, picker.Mode);
            Assert.Single(session.App.Session.ModalElements);
            picker.Cancel();
            Assert.Null(session.Modal);
            Assert.Null(session.App.Problem);
        }
    }

    /// <summary>Makes one thing go wrong the way it would for a user, and returns what has to be said about it.</summary>
    private static string Fail(WriterSession session, WriterFixtures.TemporaryFolder folder, Failure failure)
    {
        session.Press("N", Ctrl);
        switch (failure)
        {
            case Failure.Save:
                session.Type("Kept");
                SaveAs(session, folder.BlockedFile("refused.rtf"));
                break;
            case Failure.Open:
                session.Press("O", Ctrl);
                Assert.IsType<StandardFileDialog>(session.Modal).Accept(folder.File("missing.rtf"));
                break;
            case Failure.MissingPicture:
            case Failure.UnsupportedPicture:
                string picture = folder.File(failure == Failure.MissingPicture ? "missing.png" : "notes.txt");
                if (failure == Failure.UnsupportedPicture)
                    File.WriteAllText(picture, "not a picture");
                session.Command("insert.picture");
                Assert.IsType<StandardFileDialog>(session.Modal).Accept(picture);
                break;
            case Failure.Print:
                session.Press("P", Ctrl);
                session.WaitForPrinters();
                Assert.True(Assert.IsType<StandardPrintDialog>(session.Modal).AcceptPrint());
                WaitForPrint(session);
                break;
        }

        Assert.Null(session.Modal);
        string problem = Assert.IsType<string>(session.App.Problem);
        Assert.Contains(session.DrawnText(), line => Says(line, problem));
        return problem;
    }

    /// <summary>Whether a drawn line is the message, or as much of its beginning as the window had room for.</summary>
    private static bool Says(string line, string message)
    {
        string drawn = line.TrimEnd('.', '\u2026');
        return drawn.Length > 40 ? message.StartsWith(drawn, StringComparison.Ordinal) : line == message;
    }

    private static void SaveAs(WriterSession session, string path)
    {
        session.Press("S", Ctrl | Shift);
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(path);
    }

    private static string[] Buttons(WriterSession session) =>
        [.. session.App.ProblemBar.Children.OfType<StandardButton>().Where(button => button.Visibility == UiVisibility.Visible).Select(button => button.Text)];

    private static string Focused(WriterSession session) => session.App.Session.FocusedElement!.GetSemanticNode().Name;

    private static byte[] SamplePicture() => WriterFixtures.ThreePages.Paragraphs.SelectMany(paragraph => paragraph.Runs)
        .Select(run => run.Style.Image).OfType<InlineImage>().Single().Data.ToArray();

    private static void WaitForPrint(WriterSession session)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        do
        {
            session.App.RenderFrame();
            if (!session.App.IsPrinting)
                return;
            Thread.Sleep(5);
        }
        while (DateTime.UtcNow < deadline);
        Assert.Fail("The print job never finished.");
    }

    private sealed class Printer : IUiPrintHost
    {
        public string? Refusal { get; set; }
        public bool ShowsSystemPrintDialog => false;
        public IReadOnlyList<UiPrinterInfo> GetPrinters() => [new UiPrinterInfo("Office", IsDefault: true)];
        public UiPrinterCapabilities GetCapabilities(string printerName) => UiPrinterCapabilities.Unknown;
        public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
            Task.FromResult(Refusal is null ? UiPrintResult.Printed(1) : UiPrintResult.Failed(Refusal));
    }
}
