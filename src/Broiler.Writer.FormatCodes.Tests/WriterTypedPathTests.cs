using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Imaging;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.FileDialog.Standard;

namespace Broiler.Writer.FormatCodes.Tests;

/// <summary>
/// What is typed into the name box of the picker, where it is more than a name. The checks on Windows found that
/// the folder was cut off and the file saved somewhere else.
/// </summary>
public sealed class WriterTypedPathTests : IDisposable
{
    private readonly WriterSession _session = new();
    private readonly WriterFixtures.TemporaryFolder _shown = new();
    private readonly WriterFixtures.TemporaryFolder _other = new();

    public void Dispose()
    {
        _session.Dispose();
        _shown.Dispose();
        _other.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_Document_Goes_Where_The_Typed_Path_Says(bool withMouse)
    {
        _session.Type("Mine");
        StandardFileDialog picker = Open("file.save-as");

        Answer(picker, _other.File("June.rtf"), withMouse);

        Assert.Null(_session.Modal);
        Assert.Contains("Mine", File.ReadAllText(_other.File("June.rtf")));
        Assert.Empty(Directory.GetFiles(_shown.Path));
        Assert.False(_session.App.IsModified);
        Assert.Contains("June.rtf", _session.App.WindowTitle);
    }

    [Fact]
    public void Quotes_A_Way_From_The_Folder_Shown_And_A_Missing_Extension_Are_Understood()
    {
        Directory.CreateDirectory(_shown.File("Reports"));
        _session.Type("Mine");

        Answer(Open("file.save-as"), $"\"{_other.File("quoted.rtf")}\"");
        Assert.True(File.Exists(_other.File("quoted.rtf")));
        Answer(Open("file.save-as"), Path.Combine("Reports", "June"));
        Assert.True(File.Exists(Path.Combine(_shown.Path, "Reports", "June.rtf")));
        Answer(Open("file.save-as"), "\"named.rtf\"");
        Assert.True(File.Exists(_shown.File("named.rtf")));
        Assert.Null(_session.Modal);
    }

    [Fact]
    public void A_Typed_Folder_Is_Gone_To()
    {
        _session.Type("Mine");
        StandardFileDialog picker = Open("file.save-as");

        Answer(picker, _other.Path);
        Assert.Same(picker, _session.Modal);
        Assert.Equal(_other.Path, picker.CurrentDirectory);
        Assert.Equal(string.Empty, picker.FileNameEdit.Text);

        // One up and down again, which is a way and no name.
        Answer(picker, "..");
        Assert.Equal(Path.GetDirectoryName(_other.Path), picker.CurrentDirectory);
        Answer(picker, Path.GetFileName(_other.Path) + Path.DirectorySeparatorChar);
        Assert.Equal(_other.Path, picker.CurrentDirectory);

        Answer(picker, "June");
        Assert.Null(_session.Modal);
        Assert.True(File.Exists(_other.File("June.rtf")));
    }

    [Fact]
    public void A_Folder_That_Is_Not_There_Is_Not_Made()
    {
        _session.Type("Mine");

        Answer(Open("file.save-as"), Path.Combine(_other.File("Reprots"), "June.rtf"));

        Assert.Null(_session.Modal);
        Assert.True(_session.App.IsModified);
        Assert.Empty(Directory.GetFileSystemEntries(_other.Path));
        Assert.Empty(Directory.GetFileSystemEntries(_shown.Path));
        Assert.Equal("Save failed: There is no folder " + _other.File("Reprots"), _session.App.Problem);
        Assert.Same(_session.App.EditorSurface, _session.App.Session.FocusedElement);

        // The next try starts with the name that was meant.
        _session.Click(_session.Find<StandardButton>("Save as..."));
        Assert.Equal("June", Assert.IsType<StandardFileDialog>(_session.Modal).FileName);
    }

    [Fact]
    public void A_Folder_That_Is_Not_There_Keeps_Nobody_From_Asking_Again()
    {
        _session.Type("Mine");
        _session.Command("file.new");
        _session.Press("Enter");
        StandardFileDialog picker = Assert.IsType<StandardFileDialog>(_session.Modal);

        Answer(picker, Path.Combine(_other.File("Reprots"), "June.rtf"));
        Assert.Equal("Mine", _session.App.Document.PlainText);

        _session.Command("file.new");
        Assert.Equal("Unsaved changes", Assert.IsType<StandardDialog>(_session.Modal).Title);
    }

    [Fact]
    public void A_Typed_Name_Without_An_Extension_Gets_That_Of_The_Chosen_Kind()
    {
        _session.Type("Mine");
        StandardFileDialog picker = Open("file.save-as");
        int kind = picker.FileTypeFilters.ToList().FindIndex(filter => filter.Name.Contains("docx", StringComparison.OrdinalIgnoreCase));
        picker.SelectedFileTypeFilterIndex = kind;

        Answer(picker, _other.File("June"));

        Assert.Equal(["June.docx"], Directory.GetFiles(_other.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void The_Question_Before_A_File_Is_Replaced_Is_About_The_File_That_Was_Typed()
    {
        File.WriteAllText(_other.File("June.rtf"), "somebody else's");
        _session.Type("Mine");

        Answer(Open("file.save-as"), _other.File("June.rtf"));

        Assert.Equal("Replace a file", Assert.IsType<StandardDialog>(_session.Modal).Title);
        Assert.Equal("somebody else's", File.ReadAllText(_other.File("June.rtf")));
    }

    [Fact]
    public void A_Typed_Path_Is_Opened()
    {
        _session.Type("Mine");
        Answer(Open("file.save-as"), _other.File("June.rtf"));
        _session.Command("file.new");

        Answer(Open("file.open"), _other.File("June.rtf"));

        Assert.Null(_session.Modal);
        Assert.Equal("Mine", _session.App.Document.PlainText);
    }

    [Fact]
    public void A_Typed_Path_Is_Inserted()
    {
        using (var pixels = new BBitmap(4, 3))
        {
            pixels.Clear(BColor.White);
            File.WriteAllBytes(_other.File("dot.png"), pixels.Encode());
        }

        Answer(Open("insert.picture"), _other.File("dot.png"));

        Assert.Null(_session.Modal);
        Assert.Null(_session.App.Problem);
        Assert.Contains(InlineImage.PlaceholderText, _session.App.Document.PlainText);
    }

    private StandardFileDialog Open(string command)
    {
        _session.Command(command);
        var picker = Assert.IsType<StandardFileDialog>(_session.Modal);
        picker.CurrentDirectory = _shown.Path;
        _session.App.RenderFrame();
        return picker;
    }

    private void Answer(StandardFileDialog picker, string typed, bool withMouse = false)
    {
        picker.FileNameEdit.SelectAll();
        _session.Type(typed);
        if (withMouse)
            _session.Click(WriterDialogs.MainButton(picker)!);
        else
            _session.Press("Enter");
    }
}
