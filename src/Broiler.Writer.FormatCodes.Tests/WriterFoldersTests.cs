using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.UI.FileDialog.Standard;
using static System.Environment;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// Where a file dialog opens. It used to be the directory the Writer was started from, and one
/// inserted picture was enough to move every later Save As to the pictures.
/// </summary>
public sealed class WriterFoldersTests
{
    private const string Report = "/work/reports/report.rtf";

    [Fact]
    public void Documents_Start_Beside_The_Open_One_Then_Where_The_Last_One_Was()
    {
        var folders = new WriterFolders(_ => true, Known);
        Assert.Equal("/home/me/Documents", folders.ForDocuments(null));

        folders.DocumentUsed("/mail/letters/letter.rtf");

        Assert.Equal(Folder("/mail/letters/letter.rtf"), folders.ForDocuments(null));
        Assert.Equal(Folder(Report), folders.ForDocuments(Report));
    }

    [Fact]
    public void A_Folder_That_Is_Not_There_Is_Passed_Over()
    {
        var available = new HashSet<string>();
        var folders = new WriterFolders(available.Contains, Known);
        folders.DocumentUsed("/mail/letters/letter.rtf");

        // Nothing of the user's is left, so what remains is a folder the dialog can at least list.
        Assert.Equal(CurrentDirectory, folders.ForDocuments(Report));
        available.Add("/home/me");
        Assert.Equal("/home/me", folders.ForDocuments(Report));
        available.Add("/home/me/Documents");
        Assert.Equal("/home/me/Documents", folders.ForDocuments(Report));
        available.Add(Folder("/mail/letters/letter.rtf"));
        Assert.Equal(Folder("/mail/letters/letter.rtf"), folders.ForDocuments(Report));
        available.Add(Folder(Report));
        Assert.Equal(Folder(Report), folders.ForDocuments(Report));
    }

    [Fact]
    public void Pictures_Are_Remembered_Apart_From_Documents()
    {
        var folders = new WriterFolders(_ => true, Known);
        Assert.Equal("/home/me/Pictures", folders.ForPictures(Report));

        folders.PictureUsed("/camera/roll/beach.png");
        Assert.Equal(Folder("/camera/roll/beach.png"), folders.ForPictures(Report));
        Assert.Equal("/home/me/Documents", folders.ForDocuments(null));

        folders.DocumentUsed(Report);
        Assert.Equal(Folder("/camera/roll/beach.png"), folders.ForPictures(Report));
    }

    [Fact]
    public void Pictures_Fall_Back_To_Where_A_Document_Would_Be()
    {
        var folders = new WriterFolders(folder => folder != "/home/me/Pictures", Known);
        Assert.Equal(Folder(Report), folders.ForPictures(Report));
    }

    [Fact]
    public void A_Platform_Without_The_Usual_Folders_Is_No_Error()
    {
        var folders = new WriterFolders(_ => false, _ => string.Empty);
        Assert.Equal(CurrentDirectory, folders.ForDocuments(null));
        Assert.Equal(CurrentDirectory, folders.ForPictures(null));
        folders.DocumentUsed("no-folder.rtf");
        Assert.Equal(CurrentDirectory, folders.ForDocuments("no-folder.rtf"));
    }

    [Fact]
    public void The_First_Save_Opens_In_A_Folder_Of_The_Users()
    {
        using var session = new WriterSession();
        session.Command("file.save");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        Assert.Equal(new WriterFolders().ForDocuments(null), picker.CurrentDirectory);
    }

    [Fact]
    public void Only_A_Save_That_Worked_Is_Remembered()
    {
        using var saved = new WriterFixtures.TemporaryFolder();
        using var refused = new WriterFixtures.TemporaryFolder();
        using var session = new WriterSession();

        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(saved.File("kept.rtf"));
        Assert.False(session.App.IsModified);
        session.Command("file.new");

        // A name nothing can be written in, in a folder that is perfectly all right to open.
        session.Type("Unsaved");
        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(refused.File("report.unknown"));
        Assert.StartsWith("Save failed:", session.App.LastAction);

        session.Command("file.save-as");
        Assert.Equal(saved.Path, Assert.IsType<StandardFileDialog>(session.Modal).CurrentDirectory);
    }

    [Fact]
    public void An_Inserted_Picture_Moves_Only_The_Picture_Dialog()
    {
        using var documents = new WriterFixtures.TemporaryFolder();
        using var pictures = new WriterFixtures.TemporaryFolder();
        string picture = pictures.File("sample.png");
        using (var pixels = new BBitmap(4, 3))
        {
            pixels.Clear(BColor.White);
            File.WriteAllBytes(picture, pixels.Encode());
        }
        File.WriteAllText(pictures.File("not-a-picture.txt"), "text");
        using var session = new WriterSession();
        session.Command("file.save-as");
        Assert.IsType<StandardFileDialog>(session.Modal).Accept(documents.File("letter.rtf"));
        session.Command("file.new");

        string before = PictureFolder(session);
        Assert.NotEqual(pictures.Path, before);
        Assert.False(session.App.InsertPicture(pictures.File("not-a-picture.txt")));
        Assert.Equal(before, PictureFolder(session));
        Assert.True(session.App.InsertPicture(picture));
        Assert.Equal(pictures.Path, PictureFolder(session));

        session.Command("file.save-as");
        Assert.Equal(documents.Path, Assert.IsType<StandardFileDialog>(session.Modal).CurrentDirectory);
    }

    private static string PictureFolder(WriterSession session)
    {
        session.Command("insert.picture");
        var picker = Assert.IsType<StandardFileDialog>(session.Modal);
        string folder = picker.CurrentDirectory;
        picker.Cancel();
        return folder;
    }

    private static string Known(SpecialFolder folder) => folder switch
    {
        SpecialFolder.MyDocuments => "/home/me/Documents",
        SpecialFolder.MyPictures => "/home/me/Pictures",
        SpecialFolder.UserProfile => "/home/me",
        _ => string.Empty,
    };

    // Path.GetDirectoryName writes the platform's own separators, so the expectation does too.
    private static string Folder(string path) => Path.GetDirectoryName(path)!;
}
