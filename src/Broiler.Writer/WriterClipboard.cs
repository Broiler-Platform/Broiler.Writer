using Broiler.UI;
using Broiler.UI.RichEdit;

namespace Broiler.Writer;

/// <summary>What the Writer asks of the clipboard apart from its contents.</summary>
internal static class WriterClipboard
{
    /// <summary>
    /// Whether a command of the editor would do something now. The editor answers for all of them but for
    /// pasting, which it always offers, also with nothing to paste.
    /// </summary>
    public static bool CanRun(UiRichEdit editor, RichEditCommand command, IUiHost? host) =>
        editor.GetCommandState(command).IsEnabled && (command != RichEditCommand.Paste || HasText(host));

    /// <summary>Whether there is something to paste. A browser only says so once somebody pastes, so there it might.</summary>
    private static bool HasText(IUiHost? host) => host is IUiClipboardHost clipboard &&
        (!clipboard.CanQueryTextSynchronously || clipboard.TryGetText(out string text) && !string.IsNullOrEmpty(text));
}
