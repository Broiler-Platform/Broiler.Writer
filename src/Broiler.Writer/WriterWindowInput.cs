using System.Diagnostics;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>
/// How input enters a window of the Writer's: the main one, and on Windows each dialog's own.
/// </summary>
internal static class WriterWindowInput
{
    private static readonly InputDeviceId Pointer = InputDeviceId.FromOpaqueValue("writer-window");

    private const KeyboardModifierState DesktopChords =
        KeyboardModifierState.Alt | KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;

    /// <summary>Hands <paramref name="input"/> to the window's session. True when something answered it.</summary>
    /// <remarks>
    /// Answering can close the dialog the session belongs to, so the session may be disposed when
    /// this returns.
    /// </remarks>
    public static bool Dispatch(UiSession session, UiInputEvent input)
    {
        input = WriterKeyNames.Normalize(input);
        return session.DispatchInput(input) || MoveFocusOnTab(session, input);
    }

    /// <summary>
    /// What a window is told when the mouse has left it: that it is over nothing. Otherwise the control it was
    /// over last goes on looking pointed at, and shows its tooltip half a second later.
    /// </summary>
    public static UiInputEvent PointerLeft() => UiInputEvent.FromMouseMove(new MouseMoveEvent(
        new InputEventHeader(Pointer, new InputTimestamp(Stopwatch.GetTimestamp(), Stopwatch.Frequency, "stopwatch"), 1),
        InputPoint.ClientDeviceIndependentPixels(-1, -1), MouseButtons.None, InputEventSource.Synthetic));

    /// <summary>
    /// Moves between a dialog's controls with Tab and Shift+Tab. Broiler.UI knows the order and
    /// leaves the key to the application, which never took it up: a dialog opened with the focus
    /// on its own frame, where Tab did nothing and typing went nowhere.
    /// </summary>
    /// <remarks>
    /// Only a Tab that nothing wanted for itself gets here, because a text surface inside a dialog
    /// types its tabs. Ctrl+Tab is the way out of one: no text surface takes that, and without it
    /// the buttons beside the text could only be reached with a mouse. Outside a dialog the
    /// document has the key.
    /// </remarks>
    private static bool MoveFocusOnTab(UiSession session, UiInputEvent input)
    {
        if (session.IsDisposed ||
            session.ModalElement is not { } dialog ||
            input.Kind != UiInputEventKind.KeyboardKey ||
            input.KeyTransition != KeyboardKeyTransition.Down ||
            (input.KeyModifiers & DesktopChords) != 0 ||
            !input.IsKey(0x09, "Tab"))
        {
            return false;
        }

        // The frame has the focus while the dialog opens, but it is nowhere to come back to: it
        // shows no focus and answers only the keys every control in it passes on.
        dialog.IsTabStop = false;
        bool back = (input.KeyModifiers & KeyboardModifierState.Shift) != 0;
        return new StandardFocusScope(session).MoveFocus(back ? -1 : 1, dialog);
    }
}
