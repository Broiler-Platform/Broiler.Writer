using System;
using System.IO;
using System.Linq;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Database;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Hosting.Android;
using Broiler.UI;

namespace Broiler.Writer.Android;

[Activity(
    Label = "Broiler Writer",
    Theme = "@android:style/Theme.Material.Light.NoActionBar",
    MainLauncher = true,
    Exported = true,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize |
        ConfigChanges.SmallestScreenSize | ConfigChanges.ScreenLayout | ConfigChanges.UiMode |
        ConfigChanges.Density,
    WindowSoftInputMode = SoftInput.AdjustResize)]
public sealed class MainActivity : Activity
{
    private const int OpenDocumentRequest = 1001;
    private const int CreateDocumentRequest = 1002;
    private const string RecoveryFileName = "writer-recovery-v1.checkpoint";
    private const string LegacyRecoveryFileName = "writer-recovery.rtf";
    private const string SettingsFileName = "writer.settings.json";
    private const string PendingSaveNameKey = "pendingSaveName";
    private const string IsDocumentKeptKey = "isDocumentKept";
    private AndroidBroilerView? _view;
    private WriterKeyboardView? _keyboard;
    private BSize _drawnIn;
    private WriterUiHost? _host;
    private WriterApp? _app;
    private string _pendingSaveName = "Untitled.rtf";

    /// <summary>
    /// Told how a save ended. Null in an activity that Android has started again while its picker was open: what
    /// waited for the save has gone with the one before.
    /// </summary>
    private Action<bool>? _saveCompleted;

    /// <summary>Whether the document was kept as it is when the Writer was left the last time.</summary>
    private bool _isDocumentKept;

    /// <summary>Whether this activity goes on for another one, and without the document that one was left with.</summary>
    private bool _isDocumentLost;

    /// <summary>The file of the document. The Writer keeps it, so that it always is that of the document it shows.</summary>
    private global::Android.Net.Uri? CurrentDocumentUri =>
        _app?.DocumentLocation is string location ? global::Android.Net.Uri.Parse(location) : null;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetSoftInputMode(SoftInput.AdjustResize);

        // Composition root for fonts: this head draws through the software rasterizer, which
        // otherwise renders every family in the one face it discovered — so the font dialog would
        // list /system/fonts and then draw all of it the same. The Windows head needs no
        // equivalent, because Direct2D lays out through DirectWrite.
        Broiler.Graphics.Text.BSystemFonts.InstallFontFileResolver();
        Broiler.Graphics.Imaging.BImageCodecs.Use(new Broiler.Media.MediaCodecCatalog(
            Broiler.Media.Image.Managed.ManagedImageCodecs.CreateCodecs()));

        _view = new AndroidBroilerView(this, WriterPalette.Canvas);
        _host = new WriterUiHost(
            () => _view.ViewportSize,
            () => _view.Scale,
            _view.InvalidateFrame,
            _view.Present,
            _view.GetClipboardText,
            _view.SetClipboardText,
            caret => _keyboard?.Follow(caret),
            getRenderer: () => _view.Renderer);
        _app = new WriterApp(
            _host,
            Finish,
            RequestOpenDocument,
            RequestSaveDocument,
            compactMode: true,
            printHost: new AndroidPrintHost(this),
            openUrl: url => StartActivity(new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url.AbsoluteUri))),
            // Android schedules a frame for the thread that asks, and a thread of the pool has no
            // frames. A long document's Formatting Codes are ready on one of those.
            wakeUiThread: () => _view.PostToUiThread(_view.InvalidateFrame),
            settings: FilesDir?.AbsolutePath is string files ? new WriterSettingsFile(Path.Combine(files, SettingsFileName)) : null);

        _view.RenderFrame = RenderFrame;
        _view.GetSession = () => _app.Session;
        _view.Focusable = false;
        _view.FocusableInTouchMode = false;
        _keyboard = new WriterKeyboardView(this, new WriterScreenKeyboard(() => _app?.Session.FocusedElement as IUiTextEditor, _app.Dispatch));
        _view.DispatchInput = input =>
        {
            _app.Dispatch(input);
            _keyboard.Touched(input);
        };
        var content = new AndroidInsetLayout(this);
        content.AddView(_keyboard, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));
        content.AddView(_view, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.MatchParent));
        SetContentView(content);

        // Android may end an application nobody looks at, and starts it with a saved state then. Nothing of the document
        // is in that. That holds for the time its own picker is open, too, which returns what was chosen to this activity.
        bool restored = RestoreRecovery();
        if (savedInstanceState is not null)
        {
            _pendingSaveName = savedInstanceState.GetString(PendingSaveNameKey) ?? _pendingSaveName;
            _isDocumentLost = !restored || !savedInstanceState.GetBoolean(IsDocumentKeptKey);
        }
    }

    protected override void OnSaveInstanceState(Bundle outState)
    {
        // Comes after OnPause, which has kept the document or could not.
        outState.PutString(PendingSaveNameKey, _pendingSaveName);
        outState.PutBoolean(IsDocumentKeptKey, _isDocumentKept);
        base.OnSaveInstanceState(outState);
    }

    private BRenderList? RenderFrame()
    {
        BRenderList? frame = _app?.RenderFrame();

        // After the phone was turned, or its keyboard came or went, the first frame is still drawn on a surface of the
        // size before. Android cuts it off or does not show it at all, and shows the next one.
        if (_view is { } view && view.ViewportSize != _drawnIn)
        {
            _drawnIn = view.ViewportSize;
            view.InvalidateFrame();
        }

        return frame;
    }

    protected override void OnResume()
    {
        base.OnResume();
        _view?.SetResumed(true);
    }

    protected override void OnPause()
    {
        // Somebody who leaves has been asked, and has saved the draft or does not want it. It came back all the same.
        if (IsFinishing)
            DeleteRecovery();
        else
            _isDocumentKept = SaveRecovery();
        _view?.SetResumed(false);
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        _view?.Dispose();
        _app?.Dispose();
        _host?.Dispose();
        _app = null;
        _host = null;
        _keyboard = null;
        _view = null;
        base.OnDestroy();
    }

    public override bool DispatchKeyEvent(KeyEvent? e)
    {
        if (e is not null && _view?.ProcessKeyEvent(e) == true)
            return true;
        return base.DispatchKeyEvent(e);
    }

    public override void OnBackPressed() => _app?.GoBack();

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (resultCode != Result.Ok || data?.Data is not global::Android.Net.Uri uri || _app is null)
        {
            if (requestCode == CreateDocumentRequest)
                CompleteSave(false);
            return;
        }

        TakePersistablePermission(data, uri);
        if (requestCode == OpenDocumentRequest)
        {
            using Stream? input = ContentResolver?.OpenInputStream(uri);
            if (input is not null)
                _app.LoadDocument(input, ResolveDisplayName(uri), uri.ToString());
        }
        else if (requestCode == CreateDocumentRequest)
        {
            string name = ResolveDisplayName(uri);
            if (_saveCompleted is null && _isDocumentLost)
                ReportSaveFailure(_app, $"Android has ended the Writer meanwhile, and what was to go to {name} could not be brought back.");
            else
                SaveToUri(uri, name);
        }

        _view?.InvalidateFrame();
    }

    private void RequestOpenDocument()
    {
        var intent = new Intent(Intent.ActionOpenDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("*/*");
        intent.PutExtra(Intent.ExtraMimeTypes, new[]
        {
            "application/rtf",
            "text/rtf",
            "application/msword",
            "application/vnd.oasis.opendocument.text",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            "text/html",
            "text/markdown",
            "text/plain",
        });
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantPersistableUriPermission);
        StartActivityForResult(intent, OpenDocumentRequest);
    }

    private void RequestSaveDocument(string suggestedName, bool saveAs, Action<bool> completed)
    {
        _saveCompleted = completed;
        _pendingSaveName = EnsureSupportedExtension(suggestedName);
        if (!saveAs && CurrentDocumentUri is { } uri)
        {
            SaveToUri(uri, _pendingSaveName);
            return;
        }

        if (saveAs)
        {
            ChooseSaveFormat();
            return;
        }

        ShowCreateDocument();
    }

    private void ChooseSaveFormat()
    {
        var formats = WriterDocumentFormats.CreateDefault().Formats.Where(format => format.CanSave).ToArray();
        bool selected = false;
        using var builder = new AlertDialog.Builder(this);
        var dialog = builder.SetTitle("Save as")!
            .SetItems(formats.Select(format => format.FilterName).ToArray(), (_, choice) =>
            {
                selected = true;
                var format = formats[choice.Which];
                if (!format.MatchesExtension(Path.GetExtension(_pendingSaveName)))
                    _pendingSaveName = Path.ChangeExtension(_pendingSaveName, format.DefaultExtension);
                ShowCreateDocument();
            })!
            .SetNegativeButton("Cancel", (_, _) => { })!
            .Create()!;
        dialog.DismissEvent += (_, _) =>
        {
            if (!selected)
                CompleteSave(false);
        };
        dialog.Show();
    }

    private void ShowCreateDocument()
    {
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType(MimeTypeFor(_pendingSaveName));
        intent.PutExtra(Intent.ExtraTitle, _pendingSaveName);
        intent.AddFlags(ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
        StartActivityForResult(intent, CreateDocumentRequest);
    }

    private void SaveToUri(global::Android.Net.Uri uri, string displayName)
    {
        if (_app is not WriterApp app)
        {
            CompleteSave(false);
            return;
        }

        app.ReviewSave(EnsureSupportedExtension(displayName),
            save => CommitToUri(app, uri, save),
            () => RequestSaveDocument(displayName, true, _saveCompleted ?? (static _ => { })),
            () => CompleteSave(false));
    }

    private void CommitToUri(WriterApp app, global::Android.Net.Uri uri, WriterPreparedSave save)
    {
        bool saved = false;
        try
        {
            // What was kept of the document the last time is not what the file holds after this.
            if (RecoveryPath is string checkpoint)
                WriterRecoveryFile.Forget(checkpoint);
            using (Stream? output = ContentResolver?.OpenOutputStream(uri, "wt"))
            {
                if (output is null)
                    throw new IOException("Could not open the document for writing.");
                output.Write(save.Bytes);
                output.Flush();
            }
            app.FinishReviewedSave(save, uri.ToString());
            saved = true;
        }
        catch (global::Java.Lang.SecurityException)
        {
            // Comes before the file is opened, so it is as it was. Some document providers give access for one run of
            // the application only, and others take it back.
            string reason = $"Android does not let the Writer write to {save.Name} any more. Choose a place for it.";
            app.ReportSaveRefused(reason);
            Toast.MakeText(this, reason, ToastLength.Long)?.Show();
            _pendingSaveName = save.Name;
            ShowCreateDocument();
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Java.Lang.Exception)
        {
            saved = false;
            ReportSaveFailure(app, ex.Message);
        }
        CompleteSave(saved);
        _view?.InvalidateFrame();
    }

    private void ReportSaveFailure(WriterApp app, string message)
    {
        app.ReportSaveFailure(message);
        Toast.MakeText(this, "Save failed: " + message, ToastLength.Long)?.Show();
    }

    private void CompleteSave(bool saved)
    {
        Action<bool>? completed = _saveCompleted;
        _saveCompleted = null;
        completed?.Invoke(saved);
    }

    private string? RecoveryPath => FilesDir?.AbsolutePath is string directory ? Path.Combine(directory, RecoveryFileName) : null;

    private bool SaveRecovery()
    {
        if (_app is null || RecoveryPath is not string path)
            return false;
        try
        {
            _app.WriteRecoveryCheckpoint(path);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("Broiler.Writer", "Recovery checkpoint was not replaced. " + error.Message);
            return false;
        }
    }

    private void DeleteRecovery()
    {
        if (FilesDir?.AbsolutePath is not string directory)
            return;
        try
        {
            WriterRecoveryFile.Forget(Path.Combine(directory, RecoveryFileName));
            File.Delete(Path.Combine(directory, RecoveryFileName));
            File.Delete(Path.Combine(directory, LegacyRecoveryFileName));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("Broiler.Writer", "Recovery checkpoint was not removed. " + error.Message);
        }
    }

    /// <summary>Brings back what was kept, and says whether there was anything and it could be.</summary>
    private bool RestoreRecovery()
    {
        if (_app is null || FilesDir?.AbsolutePath is not string directory)
            return false;
        string path = Path.Combine(directory, RecoveryFileName);
        bool legacyRtf = !File.Exists(path);
        if (legacyRtf)
            path = Path.Combine(directory, LegacyRecoveryFileName);
        if (!File.Exists(path))
            return false;
        try
        {
            _app.RestoreRecoveryCheckpoint(path, legacyRtf);
            return true;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("Broiler.Writer", "Recovery checkpoint could not be restored. " + error.Message);
            return false;
        }
    }

    private string ResolveDisplayName(global::Android.Net.Uri uri)
    {
        using ICursor? cursor = ContentResolver?.Query(uri, new[] { IOpenableColumns.DisplayName }, null, null, null);
        if (cursor?.MoveToFirst() == true)
        {
            int index = cursor.GetColumnIndex(IOpenableColumns.DisplayName);
            if (index >= 0)
                return cursor.GetString(index) ?? _pendingSaveName;
        }

        return uri.LastPathSegment ?? _pendingSaveName;
    }

    private void TakePersistablePermission(Intent data, global::Android.Net.Uri uri)
    {
        ActivityFlags requested = data.Flags &
            (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        try
        {
            ContentResolver?.TakePersistableUriPermission(uri, requested);
        }
        catch (global::Java.Lang.SecurityException)
        {
            // Some document providers grant access only for the current process.
        }
    }

    private static string EnsureSupportedExtension(string name) =>
        Path.GetExtension(name).ToLowerInvariant() is ".rtf" or ".doc" or ".docx" or ".odt" or ".html" or ".htm" or ".md" or ".markdown"
            ? name
            : name + ".rtf";

    private static string MimeTypeFor(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".doc" => "application/msword",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".odt" => "application/vnd.oasis.opendocument.text",
        ".html" or ".htm" => "text/html",
        ".md" or ".markdown" => "text/markdown",
        _ => "application/rtf",
    };
}
