using System;
using System.Linq;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Menu.Standard;

namespace Broiler.Writer;

/// <summary>
/// Keeps the keyboard with the text being worked on, the document or its Formatting Codes. The menu
/// and the controls around the text only borrow it.
/// </summary>
/// <remarks>
/// A control takes the focus when it is pressed and then held on to it, and the menu bar kept it
/// after F6: whichever way a command had been reached, the next thing typed went nowhere.
/// </remarks>
internal sealed class WriterTextFocus
{
    private readonly UiSession _session;
    private readonly StandardMenu _menu;
    private readonly UiElement _codes;
    private readonly Func<UiElement> _document;
    private readonly Action _focusDocument;
    private readonly UiElement[] _chrome;
    private bool _worksInCodes;

    /// <param name="document">What shows the document now: in pages, or without them.</param>
    /// <param name="focusDocument">Gives the document the keyboard.</param>
    /// <param name="chrome">What is around the text and works with the mouse: toolbar, splitter, status line.</param>
    public WriterTextFocus(UiSession session, StandardMenu menu, UiElement codes,
        Func<UiElement> document, Action focusDocument, params UiElement[] chrome)
    {
        _session = session;
        _menu = menu;
        _codes = codes;
        _document = document;
        _focusDocument = focusDocument;
        _chrome = chrome;
    }

    private bool IsDialogOpen => _session.ModalElement is not null || _session.IsBlockedByExternalModal;

    /// <summary>
    /// Notes which of the two texts is being worked on, before <paramref name="input"/> is acted on.
    /// F6 passes through the Formatting Codes on its way to the menu, which is not working in them.
    /// </summary>
    public void Note(UiInputEvent input)
    {
        bool isWork = input.Kind is UiInputEventKind.TextInput or UiInputEventKind.TextComposition ||
            (input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down && !input.IsKey(0x75, "F6"));
        if (isWork)
            NoteText();
    }

    /// <summary>
    /// The menu bar after F6, before a menu is open. The menu returns the focus to whatever had it
    /// when it opened, so that is made the text and not the bar itself, and Escape goes back there.
    /// True when <paramref name="input"/> was for that.
    /// </summary>
    public bool HandleClosedMenuKey(UiInputEvent input)
    {
        if (_session.FocusedElement != _menu || _menu.IsOpen || IsDialogOpen ||
            input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down)
        {
            return false;
        }

        if (input.IsKey(0x1B, "Escape"))
        {
            Return();
            return true;
        }

        if (!input.IsKey(0x28, "Down") && !input.IsKey(0x0D, "Enter") && !input.IsKey(0x20, "Space"))
            return false;

        Return();
        return _menu.OpenPopup();
    }

    /// <summary>Gives the keyboard back once <paramref name="input"/> ends the mouse's use of something around the text.</summary>
    public void ReturnAfter(UiInputEvent input)
    {
        // Whatever is still open or being dragged has the input captured.
        if (input.Kind != UiInputEventKind.PointerButton || input.MouseButtonTransition != MouseButtonTransition.Up ||
            IsDialogOpen || _session.CapturedElement is not null || _session.FocusedElement is not { } focused)
        {
            return;
        }

        if (_chrome.Any(part => focused == part || focused.IsDescendantOf(part)))
            Return();
        else
            NoteText();
    }

    /// <summary>Gives the keyboard back to the text that was being worked on.</summary>
    public void Return()
    {
        if (_worksInCodes && _codes.Visibility == UiVisibility.Visible)
            _session.SetFocus(_codes);
        else
            _focusDocument();
    }

    private void NoteText()
    {
        if (_session.FocusedElement is { } focused && (focused == _codes || focused == _document()))
            _worksInCodes = focused == _codes;
    }
}
