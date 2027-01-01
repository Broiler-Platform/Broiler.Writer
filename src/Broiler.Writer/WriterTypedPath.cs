using System;
using System.IO;
using Broiler.UI.Button.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>Takes a path that is typed or pasted into the name box of the file picker for what it says.</summary>
/// <remarks>
/// The picker keeps the name and drops the folder, without a word. What was saved as <c>C:\Reports\June.rtf</c>
/// landed as June.rtf in whatever folder was shown, and was said to be saved.
/// </remarks>
internal sealed class WriterTypedPath
{
    private readonly StandardFileDialog _dialog;

    private WriterTypedPath(StandardFileDialog dialog) => _dialog = dialog;

    /// <summary>The path that was typed, in full. Null where only a name was, or something was picked from the list.</summary>
    public string? Value { get; private set; }

    /// <summary>Looks at the name box of a picker whenever it is about to be answered.</summary>
    public static WriterTypedPath In(StandardFileDialog dialog)
    {
        var typed = new WriterTypedPath(dialog);
        StandardButton main = WriterDialogs.MainButton(dialog) ?? throw new ArgumentException("The picker has no main button.", nameof(dialog));

        // A command runs before the button tells the picker, which cuts the path then.
        main.Command = new StandardCommand("picker.typed-path", typed.Take);
        return typed;
    }

    /// <summary>What was chosen: the path that was typed, or else what the picker made of the rest.</summary>
    public string Or(string chosen) => Value ?? chosen;

    private void Take()
    {
        Value = null;

        // Explorer copies a path in quotes.
        string typed = _dialog.FileNameEdit.Text.Trim().Trim('"').Trim();
        if (typed.Length == 0)
            return;
        if (Path.GetFileName(typed) == typed && typed is not ("." or ".."))
        {
            _dialog.FileNameEdit.Text = typed;
            return;
        }

        string path;
        try
        {
            path = Path.GetFullPath(typed, _dialog.CurrentDirectory);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return;
        }

        if (Directory.Exists(path))
        {
            // A folder is gone to. What the file is called is still to be said.
            _dialog.CurrentDirectory = Path.TrimEndingDirectorySeparator(path);
            _dialog.FileNameEdit.Text = string.Empty;
            return;
        }

        Value = Path.HasExtension(path) ? path : path + _dialog.DefaultExtension;
    }
}
