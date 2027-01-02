using Broiler.Documents.Model;
using Broiler.Graphics.RenderList;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.PrintDialog.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// The time between Ctrl+P and the print dialog, for a system that takes long to name its printers.
/// The window used to stand still for all of it, 17 seconds once.
/// </summary>
public sealed class WriterPrinterLookupTests
{
    private const KeyboardModifierState Ctrl = KeyboardModifierState.Control;
    private const string Looking = "Looking for printers…";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Window_Goes_On_While_Printers_Are_Looked_For(bool dialogWindows)
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer, dialogWindows: dialogWindows);
        session.Press("P", Ctrl);
        printer.UntilAsked();

        Assert.Null(session.Modal);
        Assert.True(session.App.IsPrinting);
        Assert.Contains(Looking, session.DrawnText());

        // What is typed arrives and is drawn, and the line goes on saying what is being waited for.
        session.Press("N", Ctrl);
        session.Type("meanwhile");
        Assert.Equal("meanwhile", session.App.Document.PlainText);
        string[] drawn = session.DrawnText();
        Assert.Contains("meanwhile", drawn);
        Assert.Contains(Looking, drawn);

        printer.Answer();
        session.WaitForPrinters();

        // The pages are those of the document as it is now.
        var dialog = Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Equal("Office", dialog.Settings.PrinterName);
        Assert.True(dialog.CanPrint);
        Assert.Contains(dialog.Pages!.GetPage(0).Commands.OfType<BRenderCommand.DrawText>(),
            command => command.Text.Text.Contains("meanwhile", StringComparison.Ordinal));
        Assert.DoesNotContain(Looking, session.DrawnText());
    }

    /// <summary>The printers are one question to the system, and what the first of them can do is another.</summary>
    [Fact]
    public void Nothing_Is_Asked_Of_The_System_On_The_Thread_Of_The_Window()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        printer.Answer();

        session.Press("P", Ctrl);
        session.WaitForPrinters();

        var dialog = Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Equal(7, dialog.Capabilities.MaximumCopies);
        Assert.Equal(["printers", "Office"], printer.Questions);
        Assert.DoesNotContain(Environment.CurrentManagedThreadId, printer.Threads);

        // Another one is asked about when it is chosen.
        dialog.Settings = dialog.Settings with { PrinterName = "Attic" };
        Assert.Equal(["printers", "Office", "Attic"], printer.Questions);
    }

    [Fact]
    public void A_Second_Ctrl_P_Neither_Asks_Again_Nor_Opens_Two_Dialogs()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.UntilAsked();

        session.Press("P", Ctrl);
        session.App.RenderFrame();
        session.Press("P", Ctrl);
        Assert.False(session.App.Menu.CommandDispatcher!.TryExecute("file.print"));

        printer.Answer();
        session.WaitForPrinters();
        Assert.IsType<StandardPrintDialog>(Assert.Single(session.App.Session.ModalElements)).Cancel();
        UntilPrinted(session);

        Assert.Null(session.Modal);
        Assert.Equal(1, printer.Asked);
    }

    [Fact]
    public void Escape_Gives_Up_And_The_Answer_Opens_Nothing()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.UntilAsked();

        session.Press("Escape");
        Assert.False(session.App.IsPrinting);
        Assert.Equal("Printing cancelled", session.App.LastAction);
        Assert.DoesNotContain(Looking, session.DrawnText());

        printer.Answer();
        UntilAnswered(session);
        Assert.Null(session.Modal);

        // The next time begins from the start.
        session.Press("P", Ctrl);
        session.WaitForPrinters();
        Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Equal(2, printer.Asked);
    }

    [Fact]
    public void Ctrl_P_After_Escape_Takes_The_Answer_That_Is_Still_To_Come()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.UntilAsked();
        session.Press("Escape");

        session.Press("P", Ctrl);
        Assert.Contains(Looking, session.DrawnText());

        // A second question would come from another thread, which may take a moment to begin.
        Assert.False(SpinWait.SpinUntil(() => printer.Asked > 1, TimeSpan.FromMilliseconds(500)));
        printer.Answer();
        session.WaitForPrinters();

        Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Equal(1, printer.Asked);
    }

    /// <summary>Escape belongs to what is in front first: here to a menu and then to the search.</summary>
    [Fact]
    public void Escape_Closes_What_Is_Open_Before_It_Gives_Up()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.UntilAsked();

        session.Press("F", Ctrl);
        session.Press("Escape");
        Assert.True(session.App.IsLookingForPrinters);

        session.Click(session.App.Menu.Titles[0]);
        Assert.True(session.App.Menu.IsOpen);
        session.Press("Escape");
        Assert.False(session.App.Menu.IsOpen);
        Assert.True(session.App.IsLookingForPrinters);

        session.Press("Escape");
        Assert.False(session.App.IsLookingForPrinters);
        printer.Answer();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Dialog_That_Was_Opened_Meanwhile_Is_Finished_First(bool dialogWindows)
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer, dialogWindows: dialogWindows);
        session.Press("P", Ctrl);
        printer.UntilAsked();
        session.Press("O", Ctrl);
        var files = Assert.IsType<StandardFileDialog>(session.Modal);

        printer.Answer();
        UntilAnswered(session);
        Assert.Same(files, session.Modal);
        Assert.Single(session.Front.ModalElements);

        files.Cancel();
        session.App.RenderFrame();
        Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Single(session.Front.ModalElements);
    }

    [Fact]
    public void An_Open_Menu_Is_Finished_First()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.UntilAsked();
        session.Click(session.App.Menu.Titles[0]);

        printer.Answer();
        UntilAnswered(session);
        Assert.Null(session.Modal);
        Assert.True(session.App.Menu.IsOpen);

        session.Press("Escape");
        session.App.RenderFrame();
        Assert.IsType<StandardPrintDialog>(session.Modal);
    }

    /// <summary>A key that is down when the dialog opens comes up in the window of that, and is not held for ever here.</summary>
    [Fact]
    public void A_Shortcut_Held_While_The_Dialog_Opens_Works_The_Next_Time()
    {
        using var printer = new SlowPrinter();
        using var session = new WriterSession(printHost: printer, dialogWindows: true);
        session.Press("P", Ctrl);
        printer.UntilAsked();
        session.KeyDown("L", Ctrl);

        printer.Answer();
        session.WaitForPrinters();
        session.KeyUp("L", Ctrl);
        Assert.IsType<StandardPrintDialog>(session.Modal).Cancel();
        session.Command("paragraph.right");
        session.Press("L", Ctrl);

        Assert.Equal(TextAlignment.Left, session.App.Document.Paragraphs[0].Style.Alignment);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Window_Can_Be_Closed_While_Printers_Are_Looked_For(bool isModified)
    {
        using var printer = new SlowPrinter();
        bool closed = false;
        var session = new WriterSession(printHost: printer, requestClose: () => closed = true);
        if (isModified)
            session.Type("not saved");
        session.Press("P", Ctrl);
        printer.UntilAsked();

        session.App.RequestClose();
        if (isModified)
        {
            Assert.False(closed);
            session.Click(session.Find<StandardButton>("Discard"));
        }

        Assert.True(closed);
        Assert.False(session.App.IsPrinting);

        // The frame that a head may still draw, and the one that takes the answer.
        session.App.RenderFrame();
        session.Dispose();
        printer.Answer();
        UntilAnswered(session, draw: false);
        Assert.Equal(1, printer.Asked);
    }

    /// <summary>The dialog says what comes of it, as it did when it asked by itself.</summary>
    [Fact]
    public void A_System_That_Cannot_Name_Its_Printers_Is_Reported_In_The_Dialog()
    {
        using var printer = new SlowPrinter { Failure = new InvalidOperationException("the spooler is not running") };
        using var session = new WriterSession(printHost: printer);
        session.Press("P", Ctrl);
        printer.Answer();
        session.WaitForPrinters();

        var dialog = Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Equal("No printers are installed.", dialog.DisplayedProblem);
        Assert.Contains("No printers are installed.", session.DrawnText());
        Assert.False(dialog.AcceptPrint());
        session.Press("Escape");
        UntilPrinted(session);

        // And it can be tried again.
        printer.Failure = null;
        session.Press("P", Ctrl);
        session.WaitForPrinters();
        Assert.True(Assert.IsType<StandardPrintDialog>(session.Modal).CanPrint);
    }

    [Fact]
    public void A_Printer_That_Does_Not_Answer_Can_Be_Chosen_All_The_Same()
    {
        using var printer = new SlowPrinter { CapabilitiesFailure = new InvalidOperationException("the driver is missing") };
        using var session = new WriterSession(printHost: printer);
        printer.Answer();
        session.Press("P", Ctrl);
        session.WaitForPrinters();

        var dialog = Assert.IsType<StandardPrintDialog>(session.Modal);
        Assert.Same(UiPrinterCapabilities.Unknown, dialog.Capabilities);
        Assert.True(dialog.CanPrint);
        Assert.Equal(["printers", "Office"], printer.Questions);
    }

    /// <summary>Until the window has taken the answer, whether or not it still wants it.</summary>
    private static void UntilAnswered(WriterSession session, bool draw = true)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (session.App.IsAskingForPrinters)
        {
            Assert.True(DateTime.UtcNow < deadline, "The window never took the answer.");
            Thread.Sleep(1);
            if (draw)
                session.App.RenderFrame();
            else
                session.App.RunPosted();
        }
    }

    private static void UntilPrinted(WriterSession session)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (session.App.IsPrinting)
        {
            Assert.True(DateTime.UtcNow < deadline, "The print job never finished.");
            Thread.Sleep(1);
            session.App.RenderFrame();
        }
    }

    /// <summary>A system that says nothing about its printers until <see cref="Answer"/>.</summary>
    private sealed class SlowPrinter : IUiPrintHost, IDisposable
    {
        private readonly ManualResetEventSlim _asked = new();
        private readonly ManualResetEventSlim _answer = new();
        private readonly List<(string Question, int Thread)> _questions = [];

        public Exception? Failure { get; set; }

        public Exception? CapabilitiesFailure { get; init; }

        public bool ShowsSystemPrintDialog => false;

        /// <summary>What was asked, in order: "printers", or the name of the one that was asked about.</summary>
        public string[] Questions
        {
            get { lock (_questions) return [.. _questions.Select(question => question.Question)]; }
        }

        /// <summary>The threads that had to wait for an answer.</summary>
        public int[] Threads
        {
            get { lock (_questions) return [.. _questions.Select(question => question.Thread)]; }
        }

        /// <summary>How often the printers were looked for.</summary>
        public int Asked => Questions.Count(question => question == "printers");

        public void UntilAsked() => Assert.True(_asked.Wait(TimeSpan.FromSeconds(30)), "The printers were never asked for.");

        public void Answer() => _answer.Set();

        public IReadOnlyList<UiPrinterInfo> GetPrinters()
        {
            Note("printers");
            return Failure is null ? [new("Attic"), new("Office", IsDefault: true)] : throw Failure;
        }

        public UiPrinterCapabilities GetCapabilities(string printerName)
        {
            Note(printerName);
            return CapabilitiesFailure is null ? new UiPrinterCapabilities { MaximumCopies = 7 } : throw CapabilitiesFailure;
        }

        public Task<UiPrintResult> PrintAsync(UiPrintJob job, CancellationToken cancellationToken = default) =>
            Task.FromResult(UiPrintResult.Cancelled);

        /// <summary>Lets a thread go that still waits, so that a test that failed does not hold on to it.</summary>
        public void Dispose() => _answer.Set();

        private void Note(string question)
        {
            lock (_questions)
                _questions.Add((question, Environment.CurrentManagedThreadId));
            _asked.Set();
            if (!_answer.Wait(TimeSpan.FromSeconds(60)))
                throw new TimeoutException("The test never let the printers go.");
        }
    }
}
