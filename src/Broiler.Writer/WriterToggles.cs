using Broiler.Documents.Model;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.RichEdit;

namespace Broiler.Writer;

/// <summary>Runs the commands of the editor, and turns on for all of a selection what only some of it has.</summary>
/// <remarks>
/// The editor goes by the last letter. With a bold heading and the text under it selected, bold came on
/// or went off depending on which of the two was selected last. A button that says "some of it is bold"
/// has one thing left to do.
/// </remarks>
internal static class WriterToggles
{
    public static bool Execute(UiRichEdit editor, RichEditCommand command) =>
        IsTurnedOffByMistake(editor, command)
            ? InlineDelta(command) is { } style
                ? editor.ApplyInlineStyleRange(editor.Selection, style)
                : editor.ApplyParagraphStyleRange(editor.Selection, ParagraphStyleDelta.WithListKind(KindOf(command)))
            : WriterCapitalization.Execute(editor, command);

    /// <summary>
    /// The command that <paramref name="input"/> is a key of, if it is one the editor would do the wrong way
    /// round. It answers all of its other keys itself.
    /// </summary>
    public static RichEditCommand? MisreadKey(UiRichEdit editor, UiInputEvent input)
    {
        const KeyboardModifierState chord = KeyboardModifierState.Control | KeyboardModifierState.Shift | KeyboardModifierState.Alt |
            KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;
        if (input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down ||
            (input.KeyModifiers & chord) != KeyboardModifierState.Control)
        {
            return null;
        }

        RichEditCommand? command = input.IsKey('B', "B") ? RichEditCommand.Bold
            : input.IsKey('I', "I") ? RichEditCommand.Italic
            : input.IsKey('U', "U") ? RichEditCommand.Underline : null;
        return command is { } known && IsTurnedOffByMistake(editor, known) ? known : null;
    }

    private static bool IsTurnedOffByMistake(UiRichEdit editor, RichEditCommand command) =>
        !editor.Selection.IsEmpty && (InlineDelta(command) is not null || KindOf(command) != ListKind.None) &&
        editor.GetCommandState(command) is { IsEnabled: true, IsToggled: true } &&
        WriterFormatting.Of(editor).IsOn(command) is null;

    private static InlineStyleDelta? InlineDelta(RichEditCommand command) => command switch
    {
        RichEditCommand.Bold => InlineStyleDelta.ToggleBold(true),
        RichEditCommand.Italic => InlineStyleDelta.ToggleItalic(true),
        RichEditCommand.Underline => InlineStyleDelta.ToggleUnderline(true),
        RichEditCommand.Strikethrough => InlineStyleDelta.ToggleStrikethrough(true),
        _ => null,
    };

    private static ListKind KindOf(RichEditCommand command) => command switch
    {
        RichEditCommand.BulletList => ListKind.Bullet,
        RichEditCommand.NumberedList => ListKind.Numbered,
        _ => ListKind.None,
    };
}
