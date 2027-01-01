using System;
using System.Text;

namespace Broiler.Writer;

/// <summary>What the Writer was doing when something went wrong, which is what has to work for it to be put right.</summary>
internal enum WriterTask
{
    Open,
    Save,
    InsertPicture,
    Print,
}

/// <summary>Something that went wrong, and what the user can do about it from where it is shown.</summary>
/// <param name="Task">What was being done. Doing it successfully is what resolves the problem.</param>
/// <param name="Text">What happened, in a sentence that stands by itself.</param>
internal sealed record WriterProblem(WriterTask Task, string Text)
{
    /// <summary>The file it happened to, when there is one.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// Does the same again, or null when that could only fail the same way: a format nobody can
    /// read is not worth a second try, and a disk that was full may have room now.
    /// </summary>
    public Action? Retry { get; init; }

    /// <summary>Lets the user pick something else: another destination, another document, another picture.</summary>
    public Action? ChooseAnother { get; init; }

    /// <summary>What <see cref="ChooseAnother"/> is called on a button.</summary>
    public string ChooseAnotherLabel => Task switch
    {
        WriterTask.Save => "Save as...",
        WriterTask.Open => "Open another...",
        WriterTask.InsertPicture => "Choose picture...",
        _ => "Choose another...",
    };

    /// <summary>Everything there is to say, for the dialog that has the room to say it.</summary>
    public string Describe()
    {
        var text = new StringBuilder(Text);
        if (!string.IsNullOrWhiteSpace(Path) && !Text.Contains(Path, StringComparison.Ordinal))
            text.Append("\n\n").Append(Path);

        string? standing = Task switch
        {
            WriterTask.Save => "The document is still open here with its changes.",
            WriterTask.Open => "The open document is unchanged.",
            WriterTask.InsertPicture => "The document is unchanged.",
            _ => null,
        };
        if (standing is not null && !Text.Contains(standing, StringComparison.Ordinal))
            text.Append("\n\n").Append(standing);
        return text.ToString();
    }
}
