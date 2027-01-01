using System;
using Broiler.Graphics.Geometry;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

/// <summary>Coordinates document replacement with the same prompt on every Writer head.</summary>
public sealed class WriterDocumentChanges(
    UiWindow owner,
    Func<BSize> viewport,
    Func<bool> isModified,
    Func<string> documentName,
    Action<Action<bool>> save,
    string saveLabel = "Save",
    string detailText = "Discard will lose your unsaved changes.",
    bool showCloseButton = true)
{
    private bool _pending;

    public void Run(Action action)
    {
        if (_pending || owner.IsDisposed || owner.IsClosed || owner.Session?.ModalElement is not null ||
            owner.Session?.IsBlockedByExternalModal == true)
            return;

        if (!isModified())
        {
            action();
            return;
        }

        _pending = true;
        bool finished = false;
        StandardDialog dialog = WriterDialogs.Create("Unsaved changes");
        dialog.CanClose = showCloseButton;
        var saveButton = new StandardButton { Text = saveLabel };
        var discardButton = new StandardButton { Text = "Discard" };
        var cancelButton = new StandardButton { Text = "Cancel" };
        saveButton.Clicked += (_, _) => dialog.Accept();
        discardButton.Clicked += (_, _) => dialog.Reject();
        cancelButton.Clicked += (_, _) => dialog.Cancel();
        dialog.ResultCompleted += (_, e) =>
        {
            if (owner.IsDisposed || owner.IsClosed)
            {
                _pending = false;
                return;
            }

            if (e.Result.Kind == UiDialogResultKind.Accepted)
            {
                // A cancelled picker or failed write must never complete the pending action.
                save(success => Finish(success && !isModified()));
            }
            else
                Finish(e.Result.Kind == UiDialogResultKind.Rejected);
        };

        WriterDialogs.Show(dialog, new WriterForm(documentName(), "Save changes before continuing? " + detailText, [],
            [saveButton, discardButton, cancelButton]), owner, viewport(), WriterDialogs.QuestionWidth);

        void Finish(bool proceed)
        {
            if (finished)
                return;
            finished = true;
            _pending = false;
            if (proceed && !owner.IsDisposed && !owner.IsClosed)
                action();
        }
    }
}
