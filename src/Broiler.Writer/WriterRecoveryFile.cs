using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace Broiler.Writer;

/// <summary>Which file the document in a recovery checkpoint belongs to, kept in a file of its own beside that.</summary>
/// <param name="Location">Where the file is, in the platform's words, which only the head understands.</param>
/// <param name="Name">What the document is called.</param>
/// <param name="IsModified">Whether it has changes that are not in the file.</param>
/// <remarks>
/// The two are written one after the other, and the application may be ended in between. So this names the
/// checkpoint it was written for and counts for nothing beside another. The text comes back as a draft then, and
/// a draft never takes the place of a file by itself.
/// </remarks>
internal sealed record WriterRecoveryFile(string Location, string Name, bool IsModified)
{
    private const string Checkpoint = "checkpoint";
    private const string LocationKey = "location";
    private const string NameKey = "name";
    private const string Modified = "modified";

    /// <summary>Far more than an address and a name take.</summary>
    private const long MaximumBytes = 64 * 1024;

    internal static string PathBeside(string checkpointPath) => checkpointPath + ".file";

    /// <param name="checkpointPath">Where the checkpoint is.</param>
    /// <param name="checkpoint">What is in it.</param>
    internal void Write(string checkpointPath, ReadOnlySpan<byte> checkpoint)
    {
        using var written = new MemoryStream();
        using (var json = new Utf8JsonWriter(written, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString(Checkpoint, Identify(checkpoint));
            json.WriteString(LocationKey, Location);
            json.WriteString(NameKey, Name);
            json.WriteBoolean(Modified, IsModified);
            json.WriteEndObject();
        }

        WriterSavePolicy.CommitFile(PathBeside(checkpointPath), written.ToArray());
    }

    /// <summary>Reads what <see cref="Write"/> wrote, or null where nothing was written for this checkpoint.</summary>
    internal static WriterRecoveryFile? Read(string checkpointPath, ReadOnlySpan<byte> checkpoint)
    {
        try
        {
            var file = new FileInfo(PathBeside(checkpointPath));
            if (!file.Exists || file.Length > MaximumBytes)
                return null;

            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(file.FullName));
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, Checkpoint) != Identify(checkpoint) ||
                Text(root, LocationKey) is not { Length: > 0 } location || Text(root, NameKey) is not { Length: > 0 } name)
                return null;

            // Changes are only ruled out where it says so.
            return new WriterRecoveryFile(location, name,
                !root.TryGetProperty(Modified, out JsonElement modified) || modified.ValueKind != JsonValueKind.False);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            // Cut short, or out of reach. The text is worth having without it.
            return null;
        }
    }

    /// <summary>Leaves the checkpoint a draft without a file. Nothing happens where it is one already.</summary>
    internal static void Forget(string checkpointPath) => File.Delete(PathBeside(checkpointPath));

    private static string? Text(JsonElement root, string key) =>
        root.TryGetProperty(key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static string Identify(ReadOnlySpan<byte> checkpoint) => Convert.ToHexString(SHA256.HashData(checkpoint));
}
