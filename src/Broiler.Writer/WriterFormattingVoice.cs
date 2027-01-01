using Broiler.UI;
using Broiler.UI.RichEdit;

namespace Broiler.Writer;

/// <summary>Says what a command has done to the formatting, to somebody who does not see the text change.</summary>
/// <remarks>
/// The state of the button on the toolbar can be asked for, and nobody does that after every Ctrl+B. NVDA had
/// nothing to say there. What the caret comes past is not said: that would be every refresh of the status line.
/// </remarks>
internal static class WriterFormattingVoice
{
    /// <param name="where">The part of the window that the words are from.</param>
    public static void Attach(UiSession session, UiRichEdit editor, UiElement where) => editor.CommandExecuted += (_, e) =>
    {
        // Whether the document changed does not matter: with nothing selected it is for what is typed next. The
        // Writer turns capitals on itself, and the editor does not hear of it each time.
        if (e.Command is not (RichEditCommand.AllCaps or RichEditCommand.SmallCaps))
            Say(e.Command, session, editor, where);
    };

    /// <summary>Says what a command has done, if it is one that somebody would want to hear of.</summary>
    public static void Say(RichEditCommand command, UiSession session, UiRichEdit editor, UiElement where)
    {
        if (Describe(command, editor) is { } words)
            session.AnnounceStatus(where, words);
    }

    private static string? Describe(RichEditCommand command, UiRichEdit editor) => command switch
    {
        RichEditCommand.Bold => State("Bold", command, editor),
        RichEditCommand.Italic => State("Italic", command, editor),
        RichEditCommand.Underline => State("Underline", command, editor),
        RichEditCommand.Strikethrough => State("Strikethrough", command, editor),
        RichEditCommand.AllCaps => State("All caps", command, editor),
        RichEditCommand.SmallCaps => State("Small caps", command, editor),
        RichEditCommand.BulletList => State("Bullet list", command, editor),
        RichEditCommand.NumberedList => State("Numbered list", command, editor),
        RichEditCommand.AlignLeft => "Aligned left",
        RichEditCommand.AlignCenter => "Centered",
        RichEditCommand.AlignRight => "Aligned right",
        RichEditCommand.AlignJustify => "Justified",
        RichEditCommand.ClearFormatting => "Formatting cleared",
        _ => null,
    };

    private static string State(string name, RichEditCommand command, UiRichEdit editor) =>
        name + (WriterFormatting.Of(editor).IsOn(command) == true ? " on" : " off");
}
