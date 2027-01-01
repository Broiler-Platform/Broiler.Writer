using System;
using System.Collections.Concurrent;
using System.Threading;
using Broiler.UI;

namespace Broiler.Writer;

/// <summary>
/// Keeps what other threads have for the window until the window takes it: a projection of a long
/// document that is ready, or a question from a screen reader.
/// </summary>
/// <remarks>
/// The elements of a window may only be touched by the loop that draws it. What a thread posted
/// used to run on that thread, which changed the Formatting Codes pane while a frame was reading it.
///
/// Broiler.UI has a queued dispatcher as well, for a window that lives on one thread. The Linux
/// head's does not: its loop goes on wherever its last wait came back, so what makes work safe
/// there is that the loop runs it and not which thread that happens to be.
/// </remarks>
internal sealed class WriterUiDispatcher : IUiDispatcher
{
    private readonly ConcurrentQueue<Action> _posted = new();
    private readonly Action _wake;
    private int _thread = Environment.CurrentManagedThreadId;

    /// <param name="wake">
    /// Makes the window call <see cref="RunPosted"/> soon. It is called on the thread that posted.
    /// </param>
    public WriterUiDispatcher(Action wake) => _wake = wake ?? throw new ArgumentNullException(nameof(wake));

    /// <summary>Whether this is the thread the window last took its work on.</summary>
    public bool CheckAccess() => Volatile.Read(ref _thread) == Environment.CurrentManagedThreadId;

    public void Post(Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        _posted.Enqueue(callback);
        _wake();
    }

    /// <summary>
    /// Runs what has been posted so far, in order. What that posts in turn waits for the next call,
    /// so this always ends. It may be called from inside itself: a command that shows one of the
    /// system's own dialogs does not return until that closes, and a screen reader goes on asking.
    /// </summary>
    public void RunPosted()
    {
        Volatile.Write(ref _thread, Environment.CurrentManagedThreadId);
        for (int waiting = _posted.Count; waiting > 0 && _posted.TryDequeue(out Action? callback); waiting--)
            callback();
    }
}
