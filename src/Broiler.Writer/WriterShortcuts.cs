using System.Collections.Generic;
using Broiler.Input.Keyboard;
using Broiler.UI;

namespace Broiler.Writer;

/// <summary>A key the application answers, the command it runs, and how the key is written.</summary>
/// <param name="CommandName">The command, as the menu's dispatcher knows it.</param>
/// <param name="Gesture">The key as a menu or a tooltip writes it.</param>
/// <param name="Letter">The letter pressed with Ctrl.</param>
/// <param name="Shift">Whether Shift has to be held as well. Without it, Shift makes another chord.</param>
internal sealed record WriterShortcut(string CommandName, string Gesture, char Letter, bool Shift = false)
{
    private const KeyboardModifierState Chord =
        KeyboardModifierState.Control | KeyboardModifierState.Shift | KeyboardModifierState.Alt |
        KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;

    /// <summary>What a tooltip says about the command: its name, then the key that also runs it.</summary>
    public string Describe(string text) => text + " (" + Gesture + ")";

    /// <summary>Whether <paramref name="input"/> is about this shortcut's letter, whatever is held with it.</summary>
    public bool IsLetterOf(UiInputEvent input) => input.IsKey(Letter, Letter.ToString());

    /// <summary>
    /// Whether <paramref name="input"/> presses the shortcut. Alt is refused along with the other
    /// extra keys: AltGr arrives as Ctrl+Alt on Windows, where it types the accented letters of a
    /// Polish keyboard on exactly these keys.
    /// </summary>
    public bool IsPressedBy(UiInputEvent input) =>
        input.Kind == UiInputEventKind.KeyboardKey &&
        input.KeyTransition == KeyboardKeyTransition.Down &&
        (input.KeyModifiers & Chord) ==
            (Shift ? KeyboardModifierState.Control | KeyboardModifierState.Shift : KeyboardModifierState.Control) &&
        IsLetterOf(input);
}

/// <summary>
/// The application shortcuts, in the one table the key handler, the menu and the tooltips all read.
/// </summary>
/// <remarks>
/// The tooltips used to spell their own keys, so nothing noticed that "Save (Ctrl+S)" named a key
/// no code answered. A shortcut is advertised by being in this table now, and being in it is what
/// binds it. The keys the editor answers itself (Ctrl+Z, Ctrl+B and the rest) are not repeated here.
/// </remarks>
internal static class WriterShortcuts
{
    public static readonly WriterShortcut New = new("file.new", "Ctrl+N", 'N');
    public static readonly WriterShortcut Open = new("file.open", "Ctrl+O", 'O');
    public static readonly WriterShortcut Save = new("file.save", "Ctrl+S", 'S');
    public static readonly WriterShortcut SaveAs = new("file.save-as", "Ctrl+Shift+S", 'S', Shift: true);
    public static readonly WriterShortcut Find = new("edit.find", "Ctrl+F", 'F');
    public static readonly WriterShortcut Replace = new("edit.replace", "Ctrl+H", 'H');
    public static readonly WriterShortcut FontFamily = new("format.font-family", "Ctrl+Shift+F", 'F', Shift: true);
    public static readonly WriterShortcut FontSize = new("format.font-size", "Ctrl+Shift+P", 'P', Shift: true);
    public static readonly WriterShortcut AlignLeft = new("paragraph.left", "Ctrl+L", 'L');
    public static readonly WriterShortcut AlignCenter = new("paragraph.center", "Ctrl+E", 'E');
    public static readonly WriterShortcut AlignRight = new("paragraph.right", "Ctrl+R", 'R');
    public static readonly WriterShortcut Justify = new("paragraph.justify", "Ctrl+J", 'J');

    public static IReadOnlyList<WriterShortcut> All { get; } =
        [New, Open, Save, SaveAs, Find, Replace, FontFamily, FontSize, AlignLeft, AlignCenter, AlignRight, Justify];

    /// <summary>The shortcut <paramref name="input"/> presses, or null.</summary>
    public static WriterShortcut? PressedBy(UiInputEvent input)
    {
        foreach (WriterShortcut shortcut in All)
        {
            if (shortcut.IsPressedBy(input))
                return shortcut;
        }

        return null;
    }
}
