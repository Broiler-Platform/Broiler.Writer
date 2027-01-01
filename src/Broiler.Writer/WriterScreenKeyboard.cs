using System;
using System.Diagnostics;
using Broiler.Input;
using Broiler.Input.Keyboard;
using Broiler.Input.Text;
using Broiler.UI;
using Broiler.UI.Edit.Standard;

namespace Broiler.Writer;

/// <summary>What the keyboard on the screen of a phone does to the text, and what it is told about it.</summary>
/// <remarks>
/// It does not send letters. It says that the word at the caret is "Typ" now, and then that it is "Type". It marks
/// words that are there already, because it might correct them, and keeps asking what is around the caret. As long as
/// a word was held back until it was finished, and a marked one was selected, text got lost: the next letter replaced
/// the marked word, and an unfinished one went with a touch or with the Home button.
///
/// So everything is in the document as soon as it is typed, and a marked word is only remembered. Places are those of
/// the whole text, in which the end of a paragraph takes one, as Android counts them.
/// </remarks>
/// <param name="getEditor">The text that has the keyboard, if any has.</param>
/// <param name="dispatch">Where input goes, as if it came from a real keyboard.</param>
internal sealed class WriterScreenKeyboard(Func<IUiTextEditor?> getEditor, Action<UiInputEvent> dispatch)
{
    private static readonly InputDeviceId Device = InputDeviceId.FromOpaqueValue("writer-screen-keyboard");

    private (IUiTextEditor Editor, int Start, string Text)? _word;
    private (IUiTextEditor Editor, string Text)? _secret;
    private long _sequence;

    /// <summary>What is typed into, for which a phone has keyboards that differ.</summary>
    internal enum Field { None, Document, Line, Password }

    /// <summary>Where the selection is, and the word the keyboard is at, which is at -1 where there is none.</summary>
    internal readonly record struct Place(int Start, int End, int WordStart, int WordEnd);

    public Field Kind => getEditor() switch
    {
        null => Field.None,
        StandardEdit { IsPassword: true } => Field.Password,
        StandardEdit => Field.Line,
        _ => Field.Document,
    };

    public Place Where
    {
        get
        {
            if (getEditor() is not { } editor)
                return new Place(0, 0, -1, -1);
            UiTextEditorMetrics at = editor.GetTextEditorMetrics();
            return WordIn(editor) is { } word
                ? new Place(at.SelectionStart, at.SelectionEnd, word.Start, word.End)
                : new Place(at.SelectionStart, at.SelectionEnd, -1, -1);
        }
    }

    public string Selected => getEditor() is { } editor && editor.GetTextEditorMetrics() is var at
        ? editor.GetTextEditorRange(at.SelectionStart, at.SelectionEnd - at.SelectionStart) : string.Empty;

    public string Before(int length)
    {
        if (getEditor() is not { } editor)
            return string.Empty;
        int end = editor.GetTextEditorMetrics().SelectionStart;
        int start = Math.Max(0, end - Math.Max(0, length));
        return editor.GetTextEditorRange(start, end - start);
    }

    public string After(int length) =>
        getEditor() is { } editor ? editor.GetTextEditorRange(editor.GetTextEditorMetrics().SelectionEnd, Math.Max(0, length)) : string.Empty;

    /// <summary>The word at the caret is this now, and may become another one.</summary>
    /// <param name="caret">Where the caret goes: 1 is behind the text, 0 in front of it, and other numbers are further away.</param>
    public bool Compose(string text, int caret = 1)
    {
        if (getEditor() is not { } editor)
            return false;

        // Nothing can be read back from a password, so what may still change is not typed yet.
        if (Kind == Field.Password)
        {
            _secret = text.Length > 0 ? (editor, text) : null;
            return true;
        }

        (int start, int end) = WordIn(editor) ?? Selection(editor);
        Put(editor, start, end, text, caret);
        _word = text.Length > 0 ? (editor, start, text) : null;
        return true;
    }

    /// <summary>The word at the caret is this, and that is final.</summary>
    public bool Commit(string text, int caret = 1)
    {
        if (getEditor() is not { } editor)
            return false;

        (int start, int end) = WordIn(editor) ?? Selection(editor);
        _word = null;
        _secret = null;
        if (Kind == Field.Password)
            Type(editor, text);
        else
            Put(editor, start, end, text, caret);
        return true;
    }

    /// <summary>Remembers a word that is there already as the one the keyboard is at. Nothing happens to it until it is changed.</summary>
    public bool Mark(int start, int end)
    {
        if (getEditor() is not { } editor)
            return false;
        int length = editor.GetTextEditorMetrics().TextLength;
        (start, end) = (Math.Clamp(Math.Min(start, end), 0, length), Math.Clamp(Math.Max(start, end), 0, length));
        _word = end > start ? (editor, start, editor.GetTextEditorRange(start, end - start)) : null;
        return true;
    }

    /// <summary>The word stays as it is.</summary>
    public bool Finish()
    {
        _word = null;
        if (_secret is { } secret)
        {
            _secret = null;
            if (getEditor() is { } editor && ReferenceEquals(editor, secret.Editor))
                Type(editor, secret.Text);
        }

        return getEditor() is not null;
    }

    public bool Replace(int start, int end, string text, int caret = 1)
    {
        if (getEditor() is not { } editor)
            return false;
        _word = null;
        Put(editor, Math.Min(start, end), Math.Max(start, end), text, caret);
        return true;
    }

    public bool Select(int start, int end) => getEditor()?.SetEditorSelection(start, end) ?? false;

    /// <summary>Takes away what is beside the selection and the word the keyboard is at, and leaves both.</summary>
    public bool Delete(int before, int after)
    {
        if (getEditor() is not { } editor)
            return false;

        UiTextEditorMetrics at = editor.GetTextEditorMetrics();
        (int Start, int End)? word = WordIn(editor);
        if (word is null && at.SelectionStart == at.SelectionEnd)
        {
            // One is what the key would take, and that knows more: it ends a list, and works in the Formatting Codes.
            if ((before, after) is (1, 0) or (0, 1))
                Press(before == 1 ? "Backspace" : "Delete");
            else
                editor.DeleteSurroundingText(before, after);
            return true;
        }

        int from = Math.Min(at.SelectionStart, word?.Start ?? at.SelectionStart);
        int to = Math.Max(at.SelectionEnd, word?.End ?? at.SelectionEnd);
        before = Math.Clamp(before, 0, from);
        after = Math.Clamp(after, 0, at.TextLength - to);
        Put(editor, to, to + after, string.Empty, 1);
        Put(editor, from - before, from, string.Empty, 1);
        if (_word is { } kept)
            _word = kept with { Start = kept.Start - before };
        return editor.SetEditorSelection(at.SelectionStart - before, at.SelectionEnd - before);
    }

    /// <summary>A key with a name, such as the one that ends a line.</summary>
    public void Press(string name)
    {
        foreach (KeyboardKeyTransition transition in new[] { KeyboardKeyTransition.Down, KeyboardKeyTransition.Up })
        {
            dispatch(UiInputEvent.FromKeyboardKey(new KeyboardKeyEvent(Header(), KeyboardKey.FromName(name), transition,
                KeyboardModifierState.None, NativeKeyCode: 0, ScanCode: 0, RepeatCount: 1, IsExtended: false, WasDown: false,
                Source: InputEventSource.Synthetic)));
        }
    }

    private static (int Start, int End) Selection(IUiTextEditor editor) =>
        editor.GetTextEditorMetrics() is var at ? (at.SelectionStart, at.SelectionEnd) : default;

    /// <summary>The word the keyboard is at, as long as it is still there. Undo and much else may have changed it.</summary>
    private (int Start, int End)? WordIn(IUiTextEditor editor)
    {
        if (_word is not { } word)
            return null;
        if (ReferenceEquals(word.Editor, editor) && editor.GetTextEditorRange(word.Start, word.Text.Length) == word.Text)
            return (word.Start, word.Start + word.Text.Length);
        _word = null;
        return null;
    }

    /// <summary>
    /// Makes a part of the text into another one and touches only what is different. One letter more is a letter that
    /// is typed, so undo and the formatting are what they are with a real keyboard.
    /// </summary>
    private void Put(IUiTextEditor editor, int start, int end, string text, int caret)
    {
        string old = editor.GetTextEditorRange(start, end - start);
        int same = 0;
        while (same < old.Length && same < text.Length && old[same] == text[same])
            same++;
        if (same > 0 && char.IsHighSurrogate(text[same - 1]))
            same--;

        if (same < old.Length || same < text.Length)
        {
            if (Selection(editor) != (start + same, end))
                editor.SetEditorSelection(start + same, end);
            if (same < text.Length)
                Type(editor, text[same..]);
            else
                editor.DeleteSurroundingText(0, 0);
        }

        // Enter in a dialog presses its button, and then there is no field any more.
        int place = caret > 0 ? start + text.Length + caret - 1 : start + caret;
        if (ReferenceEquals(getEditor(), editor) && Selection(editor) != (place, place))
            editor.SetEditorSelection(place, place);
    }

    /// <summary>Types over the selection. The end of a line is a key.</summary>
    private void Type(IUiTextEditor editor, string text)
    {
        string[] lines = text.Split('\n');
        for (int i = 0; i < lines.Length && ReferenceEquals(getEditor(), editor); i++)
        {
            if (i > 0)
                Press("Enter");
            if (lines[i].Length > 0)
                dispatch(UiInputEvent.FromTextInput(new TextInputEvent(Header(), lines[i], InputEventSource.Synthetic)));
        }
    }

    private InputEventHeader Header() =>
        new(Device, new InputTimestamp(Stopwatch.GetTimestamp(), Stopwatch.Frequency, "stopwatch"), ++_sequence);
}
