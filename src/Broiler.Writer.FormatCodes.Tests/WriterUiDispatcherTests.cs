using Broiler.Documents.FormatCodes;
using Broiler.Documents.Model;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Work that other threads have for the window. It used to run on the thread that posted it, so a
/// long document changed the Formatting Codes pane from the thread pool while a frame was being
/// drawn, and a screen reader, which asks from a thread of its own, would have read the window the
/// same way.
/// </summary>
public sealed class WriterUiDispatcherTests
{
    [Fact]
    public async Task Work_From_Another_Thread_Waits_For_The_Window()
    {
        int wakes = 0;
        var dispatcher = new WriterUiDispatcher(() => Interlocked.Increment(ref wakes));
        var ran = new List<int>();

        await Task.Run(() =>
        {
            dispatcher.Post(() => ran.Add(1));
            dispatcher.Post(() => ran.Add(2));
        }, TestContext.Current.CancellationToken);

        Assert.Empty(ran);
        Assert.Equal(2, wakes);

        dispatcher.RunPosted();
        Assert.Equal([1, 2], ran);
        Assert.True(dispatcher.CheckAccess());

        dispatcher.RunPosted();
        Assert.Equal(2, ran.Count);
    }

    [Fact]
    public void What_Work_Posts_In_Turn_Waits_For_The_Next_Call()
    {
        int wakes = 0;
        var dispatcher = new WriterUiDispatcher(() => wakes++);
        int turns = 0;
        void Again()
        {
            turns++;
            dispatcher.Post(Again);
        }

        dispatcher.Post(Again);
        dispatcher.RunPosted();
        Assert.Equal(1, turns);
        Assert.Equal(2, wakes);

        dispatcher.RunPosted();
        Assert.Equal(2, turns);
    }

    [Fact]
    public void Questions_Are_Answered_While_A_Command_Shows_A_System_Dialog()
    {
        var dispatcher = new WriterUiDispatcher(() => { });
        bool answered = false;

        // The system's print dialog runs a loop of its own inside the command that showed it.
        dispatcher.Post(() =>
        {
            dispatcher.Post(() => answered = true);
            dispatcher.RunPosted();
            Assert.True(answered);
        });

        dispatcher.RunPosted();
        Assert.True(answered);
    }

    [Fact]
    public void A_Window_With_Nothing_To_Draw_Is_Woken_And_The_Frame_Does_The_Work()
    {
        using var session = new WriterSession();
        session.App.RenderFrame();
        Assert.False(session.Host.IsInvalidated);
        bool ran = false;

        session.App.Session.Dispatcher.Post(() => ran = true);
        Assert.True(session.Host.IsInvalidated);
        Assert.False(ran);

        session.App.RenderFrame();
        Assert.True(ran);
    }

    [Fact]
    public async Task A_Long_Document_Reaches_The_Pane_When_The_Window_Takes_It()
    {
        using var session = new WriterSession();
        RichTextDocument document = RichTextDocument.FromPlainText(
            string.Join("\n", Enumerable.Repeat("x", FormatCodeProjectionPolicy.MaxSynchronousStructuralUnits + 1)));
        session.App.Editor.Document = document;
        WriterFormatCodesController controller = session.App.FormatCodesController;
        Task work = Assert.IsAssignableFrom<Task>(controller.CurrentWork);
        int changes = 0;
        controller.ProjectionChanged += (_, _) => changes++;

        await work.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        // The projection is ready, but nothing in the window has moved.
        Assert.True(controller.IsProjectionPending);
        Assert.Equal(0, changes);

        session.App.RunPosted();

        Assert.False(controller.IsProjectionPending);
        Assert.Equal(1, changes);
    }
}
