using System;
using Android.Content;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Views.InputMethods;
using Broiler.Graphics.Geometry;
using Broiler.Input.Touch;
using Broiler.UI;
using Java.Lang;

namespace Broiler.Writer.Android;

/// <summary>Has the keyboard of the phone, and stands unseen behind the view that draws.</summary>
/// <remarks>
/// That one has a connection to the keyboard as well, which holds every word back until it is finished and selects
/// those the keyboard only marks. It comes with a package and is closed to changes, so it gets no focus here.
/// </remarks>
internal sealed class WriterKeyboardView : View
{
    /// <summary>How far a finger may roll and still be a touch.</summary>
    private const double TouchSlop = 10;

    private readonly WriterScreenKeyboard _keyboard;
    private UiElement? _owner;
    private WriterScreenKeyboard.Place? _told;
    private BPoint? _pressed;
    private int _batch;

    public WriterKeyboardView(Context context, WriterScreenKeyboard keyboard)
        : base(context)
    {
        _keyboard = keyboard;
        Focusable = true;
        FocusableInTouchMode = true;

        // Otherwise the window is dimmed after the first key of a real keyboard, to show what has the focus.
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
            DefaultFocusHighlightEnabled = false;
    }

    private InputMethodManager? InputMethod => Context?.GetSystemService(Context.InputMethodService) as InputMethodManager;

    public override bool OnCheckIsTextEditor() => true;

    public override IInputConnection? OnCreateInputConnection(EditorInfo? outAttrs)
    {
        if (outAttrs is null)
            return null;

        // A password is not to be learned, and a field of one line has a key that is done with it.
        outAttrs.InputType = _keyboard.Kind switch
        {
            WriterScreenKeyboard.Field.Password => InputTypes.ClassText | InputTypes.TextVariationPassword,
            WriterScreenKeyboard.Field.Line => InputTypes.ClassText,
            _ => InputTypes.ClassText | InputTypes.TextFlagCapSentences | InputTypes.TextFlagMultiLine,
        };
        outAttrs.ImeOptions = ImeFlags.NoExtractUi |
            (_keyboard.Kind is WriterScreenKeyboard.Field.Document ? (ImeFlags)ImeAction.None : (ImeFlags)ImeAction.Done);
        WriterScreenKeyboard.Place place = _keyboard.Where;
        outAttrs.InitialSelStart = place.Start;
        outAttrs.InitialSelEnd = place.End;
        _told = place;
        _batch = 0;
        return new Connection(this);
    }

    /// <summary>Told of the caret with every frame. Without one there is nothing to type into.</summary>
    public void Follow(UiTextCaretInfo? caret)
    {
        if (caret is null)
        {
            _owner = null;
            InputMethod?.HideSoftInputFromWindow(WindowToken, HideSoftInputFlags.None);
            return;
        }

        RequestFocus();
        if (ReferenceEquals(_owner, caret.Owner))
        {
            Tell();
            return;
        }

        _owner = caret.Owner;
        InputMethod?.RestartInput(this);
        Show();
    }

    /// <summary>
    /// Brings the keyboard back with a touch on the text, after Back has put it away. Android does so by itself only
    /// where another view gets the focus, and then there was no way to type any more.
    /// </summary>
    public void Touched(UiInputEvent input)
    {
        if (input.Kind != UiInputEventKind.TouchContact)
            return;
        if (input.TouchContactState == TouchContactState.Pressed)
        {
            _pressed = input.Position;
            return;
        }

        if (input.TouchContactState == TouchContactState.Released && _pressed is { } pressed &&
            System.Math.Abs(input.Position.X - pressed.X) <= TouchSlop && System.Math.Abs(input.Position.Y - pressed.Y) <= TouchSlop &&
            _owner is { IsDisposed: false } text && text.Bounds.Contains(pressed))
        {
            Show();
        }

        if (input.TouchContactState != TouchContactState.Moved)
            _pressed = null;
    }

    private void Show() => InputMethod?.ShowSoftInput(this, ShowFlags.Implicit);

    /// <summary>Tells the keyboard where the caret and its word are, once it is done with what belongs together.</summary>
    private void Tell()
    {
        WriterScreenKeyboard.Place place = _keyboard.Where;
        if (_batch > 0 || _told == place)
            return;
        _told = place;
        InputMethod?.UpdateSelection(this, place.Start, place.End, place.WordStart, place.WordEnd);
    }

    private bool Done(bool result)
    {
        Tell();
        return result;
    }

    /// <summary>What the keyboard says and asks, handed on to where it can be tested without a phone.</summary>
    private sealed class Connection(WriterKeyboardView view) : BaseInputConnection(view, true)
    {
        private readonly WriterKeyboardView _view = view;

        private WriterScreenKeyboard Keyboard => _view._keyboard;

        public override bool BeginBatchEdit()
        {
            _view._batch++;
            return true;
        }

        public override bool EndBatchEdit()
        {
            _view._batch = System.Math.Max(0, _view._batch - 1);
            _view.Tell();
            return _view._batch > 0;
        }

        public override bool SetComposingText(ICharSequence? text, int newCursorPosition) =>
            _view.Done(Keyboard.Compose(text?.ToString() ?? string.Empty, newCursorPosition));

        public override bool CommitText(ICharSequence? text, int newCursorPosition) =>
            _view.Done(Keyboard.Commit(text?.ToString() ?? string.Empty, newCursorPosition));

        public override bool SetComposingRegion(int start, int end) => _view.Done(Keyboard.Mark(start, end));

        public override bool FinishComposingText() => _view.Done(Keyboard.Finish());

        public override bool DeleteSurroundingText(int beforeLength, int afterLength) =>
            _view.Done(Keyboard.Delete(beforeLength, afterLength));

        public override bool DeleteSurroundingTextInCodePoints(int beforeLength, int afterLength)
        {
            // Twice as many characters are enough for as many code points.
            string before = Keyboard.Before(beforeLength * 2);
            string after = Keyboard.After(afterLength * 2);
            int start = before.Length;
            for (int i = 0; i < beforeLength && start > 0; i++)
                start -= start > 1 && char.IsSurrogatePair(before, start - 2) ? 2 : 1;
            int end = 0;
            for (int i = 0; i < afterLength && end < after.Length; i++)
                end += end + 1 < after.Length && char.IsSurrogatePair(after, end) ? 2 : 1;
            return _view.Done(Keyboard.Delete(before.Length - start, end));
        }

        public override bool SetSelection(int start, int end) => _view.Done(Keyboard.Select(start, end));

        public override bool ReplaceText(int start, int end, ICharSequence text, int newCursorPosition, TextAttribute? textAttribute) =>
            _view.Done(Keyboard.Replace(start, end, text.ToString(), newCursorPosition));

        /// <summary>The key of a field of one line, which says that it is done, or what a key for the end of a line does.</summary>
        public override bool PerformEditorAction(ImeAction actionCode)
        {
            Keyboard.Press("Enter");
            return _view.Done(true);
        }

        public override ICharSequence? GetTextBeforeCursorFormatted(int length, GetTextFlags flags) =>
            new Java.Lang.String(Keyboard.Before(length));

        public override ICharSequence? GetTextAfterCursorFormatted(int length, GetTextFlags flags) =>
            new Java.Lang.String(Keyboard.After(length));

        public override ICharSequence? GetSelectedTextFormatted(GetTextFlags flags) =>
            Keyboard.Selected is { Length: > 0 } selected ? new Java.Lang.String(selected) : null;

        public override CapitalizationMode GetCursorCapsMode(CapitalizationMode reqModes)
        {
            string before = Keyboard.Before(100);
            return TextUtils.GetCapsMode(before, before.Length, reqModes);
        }
    }
}
