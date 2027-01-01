using System;
using System.IO;

namespace Broiler.Writer;

/// <summary>Where the Writer's file dialogs open.</summary>
/// <remarks>
/// They used to open in the directory the process was started from, which is the launcher's choice
/// and never the user's. Each dialog now takes the first of its places that is there: a folder on
/// a drive that has gone away is passed over rather than shown as an error.
///
/// Documents and pictures are remembered apart. Inserting one holiday photo should not send the
/// next Save As to the camera roll.
/// </remarks>
internal sealed class WriterFolders
{
    private readonly Func<string, bool> _exists;
    private readonly Func<Environment.SpecialFolder, string> _known;
    private string? _lastDocuments;
    private string? _lastPictures;

    /// <param name="exists">Whether a folder can be opened now. Null asks the file system.</param>
    /// <param name="known">Where the user's own folders are. Null asks the platform.</param>
    public WriterFolders(Func<string, bool>? exists = null, Func<Environment.SpecialFolder, string>? known = null)
    {
        _exists = exists ?? Directory.Exists;
        _known = known ?? Environment.GetFolderPath;
    }

    /// <summary>
    /// The folder of the open document, then the one a document was last opened from or saved to,
    /// then the user's Documents and home folders.
    /// </summary>
    public string ForDocuments(string? currentDocument) => FirstAvailable(
        FolderOf(currentDocument),
        _lastDocuments,
        _known(Environment.SpecialFolder.MyDocuments),
        _known(Environment.SpecialFolder.UserProfile));

    /// <summary>
    /// The folder a picture was last inserted from, then the user's Pictures folder, then wherever
    /// a document would be looked for.
    /// </summary>
    public string ForPictures(string? currentDocument) => FirstAvailable(
        _lastPictures,
        _known(Environment.SpecialFolder.MyPictures),
        ForDocuments(currentDocument));

    /// <summary>Remembers the folder of a document that was opened or saved. Call it once that has succeeded.</summary>
    public void DocumentUsed(string path) => _lastDocuments = FolderOf(path) ?? _lastDocuments;

    /// <summary>Remembers the folder of a picture that was inserted. Call it once that has succeeded.</summary>
    public void PictureUsed(string path) => _lastPictures = FolderOf(path) ?? _lastPictures;

    private string FirstAvailable(params ReadOnlySpan<string?> folders)
    {
        foreach (string? folder in folders)
        {
            if (!string.IsNullOrWhiteSpace(folder) && _exists(folder))
                return folder;
        }

        // Nothing of the user's is there. The dialog has to start somewhere it can list.
        return Environment.CurrentDirectory;
    }

    private static string? FolderOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return null;

        string? folder = Path.GetDirectoryName(path);
        return string.IsNullOrWhiteSpace(folder) ? null : folder;
    }
}
