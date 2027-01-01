using System.Diagnostics;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ColorDialog.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.ListView.Standard;
using Broiler.UI.PrintDialog.Standard;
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
        return AnswerDialog(session, input) || session.DispatchInput(input) || MoveFocusOnTab(session, input);
    }

    /// <summary>
    /// Presses the main button of a dialog on Enter where a field of Broiler.UI's keeps the key to itself. In
    /// the font dialog a size could be typed, but only the mouse or Tab got from there to OK.
    /// </summary>
    private static bool AnswerDialog(UiSession session, UiInputEvent input)
    {
        if (input.Kind != UiInputEventKind.KeyboardKey ||
            input.KeyTransition != KeyboardKeyTransition.Down ||
            !input.IsKey(0x0D, "Enter") ||
            session.ModalElement is not { } dialog ||
            WriterDialogs.MainButton(dialog) is not { } main)
        {
            return false;
        }

        switch (session.FocusedElement)
        {
            // It opens with the key, and with Space and the arrows too.
            case UiComboBox { IsDropDownOpen: false }:
            case StandardListView when dialog is StandardFontDialog:
            // The picker is told of a typed path by its button.
            case StandardEdit when dialog is StandardFileDialog:
                break;

            // The field has the key first, for what was typed. If it had to put that right, that is to be seen
            // before the dialog is gone.
            case StandardEdit field when dialog is StandardFontDialog or StandardPrintDialog or StandardColorDialog:
                string typed = field.Text;
                session.DispatchInput(input);
                if (session.IsDisposed || field.IsDisposed || field.Text != typed)
                    return true;
                break;

            // A color is pressed to have it, and not to look at it first.
            case StandardButton color when dialog is StandardColorDialog && WriterDialogs.ColorOf(color) is not null:
                color.Click();
                break;

            default:
                return false;
        }

        main.Click();
        return true;
    }

    /// <summary>
    /// What a window is told when the mouse has left it: that it is over nothing. Otherwise the control it was
    /// over last goes on looking pointed at, and shows its tooltip half a second later.
    /// </summary>
    public static UiInputEvent PointerLeft() => UiInputEvent.FromMouseMove(new MouseMoveEvent(
        new InputEventHeader(Pointer, new InputTimestamp(Stopwatch.GetTimestamp(), Stopwatch.Frequency, "stopwatch"), 1),
        InputPoint.ClientDeviceIndependentPixels(-1, -1), MouseButtons.None, InputEventSource.Synthetic));

    /// <summary>The key that closes what is in front, for a device that has another way to ask for it.</summary>
    public static UiInputEvent Escape() => UiInputEvent.FromKeyboardKey(new KeyboardKeyEvent(
        new InputEventHeader(Pointer, new InputTimestamp(Stopwatch.GetTimestamp(), Stopwatch.Frequency, "stopwatch"), 1),
        KeyboardKey.FromName("Escape"), KeyboardKeyTransition.Down, KeyboardModifierState.None, NativeKeyCode: 0x1B, ScanCode: 0,
        RepeatCount: 1, IsExtended: false, WasDown: false, Source: InputEventSource.Synthetic));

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
        UiElement? before = session.FocusedElement;
        if (!new StandardFocusScope(session).MoveFocus(back ? -1 : 1, dialog))
            return false;

        // What is typed next takes the place of what is in the field, as it does in the one a dialog starts with.
        if (!ReferenceEquals(before, session.FocusedElement))
            WriterDialogs.Leave(before);
        (session.FocusedElement as StandardEdit)?.SelectAll();
        return true;
    }
}
