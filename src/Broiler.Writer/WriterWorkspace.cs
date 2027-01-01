using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Broiler.UI;
using Broiler.UI.Splitter.Standard;

namespace Broiler.Writer;

/// <summary>How the window is set up, as far as that is the user's own doing.</summary>
/// <param name="ShowsFormattingCodes">Whether the Formatting Codes are shown.</param>
/// <param name="EditorFraction">How much of the height the document gets beside them.</param>
/// <remarks>
/// It is about the window and never about a document: setting it up marks nothing as modified.
/// </remarks>
internal sealed record WriterWorkspace(bool ShowsFormattingCodes, double EditorFraction)
{
    private const string Codes = "formattingCodes";
    private const string Visible = "visible";
    private const string Share = "documentShare";

    /// <summary>What someone who has set up nothing gets, which is the window to write in.</summary>
    public static WriterWorkspace Default { get; } = new(false, WriterFormatCodesLayout.DefaultEditorFraction);

    /// <summary>
    /// Reads what <see cref="WriteTo"/> wrote. Anything missing, unreadable or out of range is as if
    /// it had never been set.
    /// </summary>
    public static WriterWorkspace ReadFrom(string? settings)
    {
        using JsonDocument? document = TryParse(settings);
        if (document is null || !document.RootElement.TryGetProperty(Codes, out JsonElement codes) ||
            codes.ValueKind != JsonValueKind.Object)
        {
            return Default;
        }

        bool visible = codes.TryGetProperty(Visible, out JsonElement shown) && shown.ValueKind == JsonValueKind.True;
        double fraction = codes.TryGetProperty(Share, out JsonElement share) && share.ValueKind == JsonValueKind.Number &&
            share.TryGetDouble(out double stated) ? stated : double.NaN;
        return new WriterWorkspace(visible, WriterFormatCodesLayout.ValidFraction(fraction));
    }

    /// <summary>
    /// <paramref name="settings"/> with this in place of what they said about the workspace.
    /// Everything else in them stays, which another version of the Writer may have put there.
    /// </summary>
    public string WriteTo(string? settings)
    {
        using JsonDocument? document = TryParse(settings);
        using var written = new MemoryStream();
        using (var json = new Utf8JsonWriter(written, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            if (document is not null)
            {
                foreach (JsonProperty other in document.RootElement.EnumerateObject().Where(property => !property.NameEquals(Codes)))
                    other.WriteTo(json);
            }

            json.WriteStartObject(Codes);
            json.WriteBoolean(Visible, ShowsFormattingCodes);
            json.WriteNumber(Share, Math.Round(EditorFraction, 4));
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(written.ToArray());
    }

    private static JsonDocument? TryParse(string? settings)
    {
        if (string.IsNullOrWhiteSpace(settings))
            return null;

        JsonDocument? document = null;
        try
        {
            document = JsonDocument.Parse(settings);
            if (document.RootElement.ValueKind == JsonValueKind.Object)
                return document;
        }
        catch (JsonException)
        {
            // Cut short, or never ours.
        }

        document?.Dispose();
        return null;
    }
}

/// <summary>Where a head keeps what a person has set up, as one text it does not have to understand.</summary>
/// <remarks>
/// Neither direction reports an error. Without anywhere to keep them the settings last as long as the
/// window does, and that is not worth a message while somebody is writing.
/// </remarks>
internal interface IWriterSettings
{
    /// <summary>The settings as they were last written, or null when there are none to be had.</summary>
    string? Read();

    /// <summary>Replaces them.</summary>
    void Write(string settings);
}

/// <summary>Settings in a file of the user's own.</summary>
internal sealed class WriterSettingsFile(string path) : IWriterSettings
{
    /// <summary>Far more than the settings take, and little enough to read before the first frame.</summary>
    private const long MaximumBytes = 64 * 1024;

    public string Path { get; } = path;

    /// <summary>
    /// The file in the folder the platform has for this, beside the launcher's:
    /// <c>%APPDATA%\Broiler</c> on Windows and <c>~/.config/Broiler</c> on Linux. Null where there is
    /// no such folder.
    /// </summary>
    public static WriterSettingsFile? ForUser()
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(folder) ? null
            : new WriterSettingsFile(System.IO.Path.Combine(folder, "Broiler", "writer.settings.json"));
    }

    public string? Read()
    {
        try
        {
            var file = new FileInfo(Path);
            return file.Exists && file.Length <= MaximumBytes ? File.ReadAllText(Path) : null;
        }
        catch (Exception error) when (IsStorageFailure(error))
        {
            return null;
        }
    }

    public void Write(string settings)
    {
        try
        {
            if (System.IO.Path.GetDirectoryName(Path) is { Length: > 0 } folder)
                Directory.CreateDirectory(folder);
            WriterSavePolicy.CommitFile(Path, Encoding.UTF8.GetBytes(settings));
        }
        catch (Exception error) when (IsStorageFailure(error))
        {
            // A full disk or a folder nobody may write to. See the remarks on the interface.
        }
    }

    private static bool IsStorageFailure(Exception error) =>
        error is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException;
}

/// <summary>Keeps the Formatting Codes the way they were left, for the rest of this run and for the next.</summary>
internal sealed class WriterWorkspaceKeeper
{
    private readonly IWriterSettings? _settings;
    private readonly StandardSplitter _splitter;
    private readonly Func<double> _height;
    private bool _moved;

    /// <param name="settings">Where to keep it, or null to keep it only until the window closes.</param>
    /// <param name="session">The window the splitter is in.</param>
    /// <param name="splitter">What divides the height, which is set to the share it had last time.</param>
    /// <param name="height">The height the document and the codes share.</param>
    public WriterWorkspaceKeeper(IWriterSettings? settings, UiSession session, StandardSplitter splitter, Func<double> height)
    {
        _settings = settings;
        _splitter = splitter;
        _height = height;
        Current = WriterWorkspace.ReadFrom(settings?.Read());
        _splitter.Minimum = WriterFormatCodesLayout.MinimumEditorFraction;
        _splitter.Maximum = WriterFormatCodesLayout.MaximumEditorFraction;
        _splitter.Value = Current.EditorFraction;
        _splitter.ValueChanged += (_, _) => _moved = true;
        session.InputDispatched += (_, _) =>
        {
            // Not while it is being dragged, which would write a file for every pixel.
            if (_moved && session.CapturedElement != _splitter)
                Settle();
        };
    }

    /// <summary>The workspace as the user prefers it, which a low window may not have room for.</summary>
    public WriterWorkspace Current { get; private set; }

    /// <summary>Notes that the pane was opened or put away.</summary>
    public void PaneShown(bool shown) => Keep(Current with { ShowsFormattingCodes = shown });

    /// <summary>Notes where the splitter was left, once it has been let go of.</summary>
    /// <remarks>
    /// In a low window the two are held to the least they can do with, and the splitter goes on moving
    /// without them. What is kept is the share that was seen, and when nothing was seen to change
    /// neither does the preference: the large window it was made for may be back in a moment.
    /// </remarks>
    private void Settle()
    {
        double height = _height();
        double seen = WriterFormatCodesLayout.SeenFraction(height, _splitter.Value);
        double before = WriterFormatCodesLayout.SeenFraction(height, Current.EditorFraction);
        _splitter.Value = Math.Abs(seen - before) < 0.001 ? Current.EditorFraction : seen;
        _moved = false;
        Keep(Current with { EditorFraction = _splitter.Value });
    }

    private void Keep(WriterWorkspace workspace)
    {
        if (workspace == Current)
            return;

        Current = workspace;
        _settings?.Write(workspace.WriteTo(_settings.Read()));
    }
}
