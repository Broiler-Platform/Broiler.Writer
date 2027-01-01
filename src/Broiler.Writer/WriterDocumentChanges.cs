using System;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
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
        var dialog = new StandardDialog
        {
            Title = "Unsaved changes",
            PreferredSize = new BSize(460, 210),
            CanClose = showCloseButton,
        };
        var name = new StandardLabel
        {
            Text = documentName(),
            Font = new BFontStyle("Segoe UI", 15, BFontWeight.SemiBold),
            Trimming = UiTextTrimming.CharacterEllipsis,
        };
        var message = new StandardLabel
        {
            Text = "Save changes before continuing?",
            Font = new BFontStyle("Segoe UI", 14),
        };
        var detail = new StandardLabel
        {
            Text = detailText,
            Font = new BFontStyle("Segoe UI", 13),
        };
        var saveButton = new StandardButton { Text = saveLabel };
        var discardButton = new StandardButton { Text = "Discard" };
        var cancelButton = new StandardButton { Text = "Cancel" };
        saveButton.Clicked += (_, _) => dialog.Accept();
        discardButton.Clicked += (_, _) => dialog.Reject();
        cancelButton.Clicked += (_, _) => dialog.Cancel();
        dialog.AddChild(new PromptContent([name, message, detail], [saveButton, discardButton, cancelButton]));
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

        BSize size = viewport();
        double width = Math.Min(460, Math.Max(0, size.Width - 24));
        double height = Math.Min(210, Math.Max(0, size.Height - 24));
        dialog.ShowModal(owner, new BRect((size.Width - width) / 2, (size.Height - height) / 2, width, height));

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

    /// <summary>What is at stake from the top, and the three answers at the bottom right.</summary>
    private sealed class PromptContent : UiElement
    {
        private readonly StandardLabel[] _lines;
        private readonly WriterActionRows _answers;

        public PromptContent(StandardLabel[] lines, StandardButton[] answers)
        {
            _lines = lines;
            _answers = new WriterActionRows([], answers) { Gap = 8, RowHeight = 32 };
            foreach (StandardLabel line in lines)
                AddChild(line);
            foreach (StandardButton answer in answers)
                AddChild(answer);
        }

        protected override BSize MeasureCore(BSize availableSize)
        {
            foreach (StandardLabel line in _lines)
                line.Measure(availableSize);
            _answers.Measure(availableSize.Width);
            return availableSize;
        }

        protected override void ArrangeCore(BRect bounds)
        {
            for (int i = 0; i < _lines.Length; i++)
                _lines[i].Arrange(new BRect(bounds.Left, bounds.Top + i * 28, bounds.Width, 26));

            double height = _answers.HeightFor(bounds.Width);
            _answers.Arrange(new BRect(bounds.Left, bounds.Bottom - height, bounds.Width, height));
        }
    }
}
