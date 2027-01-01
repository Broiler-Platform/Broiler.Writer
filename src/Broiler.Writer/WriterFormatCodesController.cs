using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Documents.FormatCodes;
using Broiler.Documents.Model;
using Broiler.UI;
using Broiler.UI.FormatCodeView;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.RichEdit;
using Broiler.Writer.FormatCodes;

namespace Broiler.Writer;

/// <summary>
/// Keeps a Writer RichEdit and its Formatting Codes view synchronized. Structured
/// edits use typed intents and RichEdit's single transaction history.
/// </summary>
public sealed class WriterFormatCodesController : IDisposable
{
    private readonly UiRichEdit _editor;
    private readonly UiFormatCodeView _view;
    private readonly IUiDispatcher _dispatcher;
    private readonly FormatCodeProjector _projector;
    private readonly IWriterFormatCodesScheduler _scheduler;
    private readonly FormatCodeEditLimits _editLimits;
    private CancellationTokenSource? _projectionCancellation;
    private FormatCodeProjection? _projection;
    private RichTextDocument? _projectedDocument;
    private RichTextRange? _projectedSelectedImageRange;
    private DocumentShape? _projectedSelectedShape;
    private long _generation;
    private bool _synchronizing;
    private bool _disposed;
    private bool _isProjectionPending;
    private string _status = "Formatting Codes ready";

    public WriterFormatCodesController(
        UiRichEdit editor,
        UiFormatCodeView view,
        IUiDispatcher dispatcher,
        FormatCodeProjector? projector = null,
        IWriterFormatCodesScheduler? scheduler = null,
        FormatCodeEditLimits? editLimits = null)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _view = view ?? throw new ArgumentNullException(nameof(view));
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _projector = projector ?? new FormatCodeProjector();
        _scheduler = scheduler ?? new WriterFormatCodesScheduler();
        _editLimits = editLimits ?? FormatCodeEditLimits.Default;

        _editor.DocumentChanged += EditorDocumentChanged;
        _editor.SelectionChanged += EditorSelectionChanged;
        _editor.CommandExecuted += EditorCommandExecuted;
        WriterGraphics.SelectionChanged += GraphicsObjectSelectionChanged;
        _view.SelectionChanged += ViewSelectionChanged;
        _view.NavigationRequested += ViewNavigationRequested;
        _view.EditRequested += ViewEditRequested;
        _view.UndoRequested += ViewUndoRequested;
        _view.RedoRequested += ViewRedoRequested;
        SynchronizeEditableState();
        Refresh();
    }

    public event EventHandler? ProjectionChanged;

    public event EventHandler? StatusChanged;

    public event EventHandler? GraphicsSelectionChanged;

    public FormatCodeProjection? Projection => _projection;

    public bool IsProjectionPending => _isProjectionPending;

    public string Status => _status;

    public long Generation => _generation;

    public Task? CurrentWork { get; private set; }

    public void Refresh()
    {
        ThrowIfDisposed();
        StartProjection();
    }

    public void RefreshSelection()
    {
        ThrowIfDisposed();
        if (_synchronizing)
            return;
        if (SelectionRequiresReprojection())
            StartProjection();
        else
            SynchronizeEditorSelection();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _projectionCancellation?.Cancel();
        _projectionCancellation?.Dispose();
        _projectionCancellation = null;
        _editor.DocumentChanged -= EditorDocumentChanged;
        _editor.SelectionChanged -= EditorSelectionChanged;
        _editor.CommandExecuted -= EditorCommandExecuted;
        WriterGraphics.SelectionChanged -= GraphicsObjectSelectionChanged;
        _view.SelectionChanged -= ViewSelectionChanged;
        _view.NavigationRequested -= ViewNavigationRequested;
        _view.EditRequested -= ViewEditRequested;
        _view.UndoRequested -= ViewUndoRequested;
        _view.RedoRequested -= ViewRedoRequested;
    }

    /// <summary>Executes a validated structured intent through RichEdit.</summary>
    public bool ExecuteIntent(FormatCodeEditIntent intent)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(intent);
        SynchronizeEditableState();
        if (!_view.IsEditable || !ProjectionMatchesEditor())
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT100");
            return false;
        }

        FormatCodeEditValidationResult validation =
            FormatCodeEditValidator.Validate(_editor.Document, intent, _editLimits);
        if (!validation.IsValid)
        {
            SetStatus($"Formatting Codes edit rejected: {validation.ErrorCode}");
            return false;
        }

        bool changed = intent switch
        {
            ReplaceFormatCodeTextIntent replace =>
                _editor.ReplaceTextRange(replace.Range, replace.Text),
            ApplyFormatCodeInlineIntent inline =>
                _editor.ApplyInlineStyleRange(inline.Range, inline.Delta, inline.Range),
            ApplyFormatCodeParagraphIntent paragraph =>
                _editor.ApplyParagraphStyleRange(paragraph.Range, paragraph.Delta, paragraph.Range),
            RemoveFormatCodeShapeIntent removeShape =>
                removeShape.ShapeIndex >= 0 && removeShape.ShapeIndex < _editor.Document.Shapes.Count &&
                WriterGraphics.Apply(_editor, _editor.Document, _editor.Document.Shapes[removeShape.ShapeIndex], null),
            _ => false,
        };

        // Empty-range inline edits change pending caret style without changing
        // the document snapshot or raising DocumentChanged.
        if (!changed && intent is ApplyFormatCodeInlineIntent { Range.IsEmpty: true })
            StartProjection();
        SetStatus(changed
            ? "Formatting Codes edit applied"
            : "Formatting Codes edit made no document change");
        return changed || intent is ApplyFormatCodeInlineIntent { Range.IsEmpty: true };
    }

    public bool ExecutePaletteEntry(FormatCodePaletteEntry entry, object? value = null)
    {
        ThrowIfDisposed();
        FormatCodeEditIntent intent;
        try
        {
            intent = FormatCodeInsertPalette.Create(entry, _editor.Selection, value);
        }
        catch (ArgumentException)
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT101");
            return false;
        }
        return ExecuteIntent(intent);
    }

    /// <summary>
    /// The code that a command to remove one is about: the one at the caret of <paramref name="view"/>, or the
    /// one its selection begins in. Null when that is none, or none that can be removed.
    /// </summary>
    public FormatCodeToken? FindRemovable(StandardFormatCodeView view)
    {
        if (view.CurrentToken is { EditDescriptor: not null } current)
            return current;
        if (!view.HasSelection || Projection is not { } projection)
            return null;

        int start = view.SelectionStart;
        return projection.Tokens.FirstOrDefault(token => token.EditDescriptor is not null &&
            token.ProjectedStart <= start && start < token.ProjectedStart + token.ProjectedLength);
    }

    public bool ClearFormatting() => ExecuteIntent(
        new ApplyFormatCodeInlineIntent(_editor.Selection, InlineStyleDelta.Clear));

    public bool RemoveTokenFormatting(FormatCodeToken token)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(token);
        if (!ProjectionMatchesEditor() || !ProjectionContainsToken(token) ||
            token.EditDescriptor is not FormatCodeTokenEditDescriptor descriptor)
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT102");
            return false;
        }
        return ExecuteIntent(descriptor.RemovalIntent);
    }

    /// <summary>Changes the typed property represented by a projected code token.</summary>
    public bool EditTokenProperty(FormatCodeToken token, object? value)
    {
        ThrowIfDisposed();
        ArgumentNullException.ThrowIfNull(token);
        if (!ProjectionMatchesEditor() || !ProjectionContainsToken(token) ||
            token.EditDescriptor is not FormatCodeTokenEditDescriptor descriptor)
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT102");
            return false;
        }

        RichTextRange range = descriptor.RemovalIntent.Range;
        if (value is false && descriptor.Property is >= FormatCodeProperty.Bold and <= FormatCodeProperty.Strikethrough)
            return ExecuteIntent(descriptor.RemovalIntent);
        if (descriptor.Property == FormatCodeProperty.Capitalization && value is TextCapitalization.None)
            return ExecuteIntent(descriptor.RemovalIntent);

        try
        {
            FormatCodePaletteEntry entry = descriptor.Property switch
            {
                FormatCodeProperty.Bold => FormatCodePaletteEntry.Bold,
                FormatCodeProperty.Italic => FormatCodePaletteEntry.Italic,
                FormatCodeProperty.Underline => FormatCodePaletteEntry.Underline,
                FormatCodeProperty.Strikethrough => FormatCodePaletteEntry.Strikethrough,
                FormatCodeProperty.FontFamily => FormatCodePaletteEntry.FontFamily,
                FormatCodeProperty.FontSize => FormatCodePaletteEntry.FontSize,
                FormatCodeProperty.Foreground => FormatCodePaletteEntry.Foreground,
                FormatCodeProperty.Background => FormatCodePaletteEntry.Background,
                FormatCodeProperty.Link => FormatCodePaletteEntry.Link,
                FormatCodeProperty.Capitalization when value is TextCapitalization.AllCaps => FormatCodePaletteEntry.AllCaps,
                FormatCodeProperty.Capitalization when value is TextCapitalization.SmallCaps => FormatCodePaletteEntry.SmallCaps,
                FormatCodeProperty.Hidden => FormatCodePaletteEntry.Hidden,
                FormatCodeProperty.BaselineShift => FormatCodePaletteEntry.BaselineShift,
                FormatCodeProperty.Language => FormatCodePaletteEntry.Language,
                FormatCodeProperty.CharacterStyle => FormatCodePaletteEntry.CharacterStyle,
                FormatCodeProperty.Alignment when value is TextAlignment.Left => FormatCodePaletteEntry.AlignLeft,
                FormatCodeProperty.Alignment when value is TextAlignment.Center => FormatCodePaletteEntry.AlignCenter,
                FormatCodeProperty.Alignment when value is TextAlignment.Right => FormatCodePaletteEntry.AlignRight,
                FormatCodeProperty.ListKind when value is ListKind.Bullet => FormatCodePaletteEntry.BulletList,
                FormatCodeProperty.ListKind when value is ListKind.Numbered => FormatCodePaletteEntry.NumberedList,
                FormatCodeProperty.IndentLevel => FormatCodePaletteEntry.Indent,
                FormatCodeProperty.LineSpacing => FormatCodePaletteEntry.LineSpacing,
                FormatCodeProperty.SpacingBefore => FormatCodePaletteEntry.SpacingBefore,
                FormatCodeProperty.SpacingAfter => FormatCodePaletteEntry.SpacingAfter,
                _ => throw new ArgumentException("The value does not match the token property.", nameof(value)),
            };
            return ExecuteIntent(FormatCodeInsertPalette.Create(entry, range, value));
        }
        catch (ArgumentException)
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT101");
            return false;
        }
    }

    private void EditorDocumentChanged(object? sender, RichEditDocumentChangedEventArgs e)
    {
        if (_disposed || _synchronizing)
            return;
        _editor.SecondarySelection = null;
        StartProjection();
    }

    private void EditorSelectionChanged(object? sender, RichEditSelectionChangedEventArgs e)
    {
        if (_disposed || _synchronizing)
            return;
        _editor.SecondarySelection = null;
        bool hasPendingStyle = _editor.Selection.IsEmpty &&
            _editor.Document.InlineStyleAt(_editor.Selection.Focus) != _editor.CaretInlineStyle;
        if (hasPendingStyle || _projection?.PendingTokens.Count > 0 || SelectionRequiresReprojection())
            StartProjection();
        else
            SynchronizeEditorSelection();
    }

    private void EditorCommandExecuted(object? sender, RichEditCommandExecutedEventArgs e)
    {
        if (_disposed || _synchronizing)
            return;

        // Only caret-only inline commands change pending style without a DocumentChanged event.
        if (_editor.Selection.IsEmpty && IsPendingStyleCommand(e.Command))
            StartProjection();
    }

    private void GraphicsObjectSelectionChanged(object? sender, UiRichEdit editor)
    {
        if (_disposed || _synchronizing || !ReferenceEquals(editor, _editor))
            return;
        RefreshSelection();
    }

    private void ViewSelectionChanged(object? sender, FormatCodeViewSelectionChangedEventArgs e)
    {
        if (_disposed || _synchronizing || !ProjectionMatchesEditor())
            return;

        bool reproject = false;
        bool graphicsChanged = false;
        RunSynchronized(() =>
        {
            FormatCodeMappedPosition anchor = _projection!.MapProjectedOffset(e.Anchor);
            FormatCodeMappedPosition focus = _projection.MapProjectedOffset(e.Focus);
            DocumentShape? previousShape = WriterGraphics.Selected(_editor);
            DocumentShape? shape = e.Anchor == e.Focus ? ShapeAtToken(focus.Caret.TokenIndex) : null;
            if (shape is not null)
            {
                WriterGraphics.Select(_editor, shape);
                _editor.Selection = RichTextRange.Caret(focus.DocumentPosition);
                _editor.SecondarySelection = null;
                graphicsChanged = !ReferenceEquals(previousShape, shape);
                reproject = !ReferenceEquals(_projectedSelectedShape, shape);
                return;
            }

            if (previousShape is not null)
            {
                WriterGraphics.Select(_editor, null);
                graphicsChanged = true;
            }
            RichTextRange? pictureRange = e.Anchor == e.Focus && focus.AffectedRange is { } candidate && IsPictureRange(candidate)
                ? candidate : null;
            _editor.Selection = pictureRange ?? new RichTextRange(anchor.DocumentPosition, focus.DocumentPosition);
            _editor.SecondarySelection = e.Anchor == e.Focus ? focus.AffectedRange : null;
            reproject = SelectionRequiresReprojection();
        });
        if (graphicsChanged)
            GraphicsSelectionChanged?.Invoke(this, EventArgs.Empty);
        if (reproject)
            StartProjection();
        SetStatus("Formatting Codes selection mapped to document");
    }

    private void ViewNavigationRequested(object? sender, FormatCodeNavigationRequestedEventArgs e)
    {
        if (_disposed || !ProjectionMatchesEditor())
            return;

        bool reproject = false;
        bool graphicsChanged = false;
        RunSynchronized(() =>
        {
            DocumentShape? previousShape = WriterGraphics.Selected(_editor);
            DocumentShape? shape = ShapeFromToken(e.Token);
            if (shape is not null)
            {
                WriterGraphics.Select(_editor, shape);
                _editor.Selection = RichTextRange.Caret(e.Mapping.DocumentPosition);
                _editor.SecondarySelection = null;
                graphicsChanged = !ReferenceEquals(previousShape, shape);
                reproject = !ReferenceEquals(_projectedSelectedShape, shape);
                return;
            }

            if (previousShape is not null)
            {
                WriterGraphics.Select(_editor, null);
                graphicsChanged = true;
            }
            _editor.Selection = e.Mapping.AffectedRange is { } pictureRange && IsPictureRange(pictureRange)
                ? pictureRange : RichTextRange.Caret(e.Mapping.DocumentPosition);
            _editor.SecondarySelection = e.Mapping.AffectedRange;
            reproject = SelectionRequiresReprojection();
        });
        if (graphicsChanged)
            GraphicsSelectionChanged?.Invoke(this, EventArgs.Empty);
        if (reproject)
            StartProjection();
        SetStatus(e.Token is null
            ? "Formatting Codes navigation"
            : $"Formatting Codes: {e.Token.DisplayText}");
    }

    private void ViewEditRequested(object? sender, FormatCodeEditRequestedEventArgs e)
    {
        if (_disposed || !ProjectionMatchesEditor())
            return;
        if (e.Token is not null && !ProjectionContainsToken(e.Token))
        {
            SetStatus("Formatting Codes edit rejected: FCEDIT102");
            return;
        }
        ExecuteIntent(e.Intent);
    }

    private void ViewUndoRequested(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        SynchronizeEditableState();
        if (_view.IsEditable)
            _editor.ExecuteCommand(RichEditCommand.Undo);
    }

    private void ViewRedoRequested(object? sender, EventArgs e)
    {
        if (_disposed)
            return;
        SynchronizeEditableState();
        if (_view.IsEditable)
            _editor.ExecuteCommand(RichEditCommand.Redo);
    }

    private void StartProjection()
    {
        CurrentWork = null;
        _projectionCancellation?.Cancel();
        _projectionCancellation?.Dispose();
        var cancellation = new CancellationTokenSource();
        _projectionCancellation = cancellation;

        long generation = ++_generation;
        RichTextDocument document = _editor.Document;
        RichTextRange? selectedImageRange = SelectedInlineImageRange();
        DocumentShape? selectedShape = WriterGraphics.Selected(_editor);
        var options = new FormatCodeProjectionOptions
        {
            PendingStyle = _editor.Selection.IsEmpty
                ? new FormatCodePendingStyle(_editor.Selection.Focus, _editor.CaretInlineStyle)
                : null,
            SelectedRange = selectedImageRange,
            SelectedShape = selectedShape,
        };

        if (!FormatCodeProjectionPolicy.RecommendBackgroundProjection(document))
        {
            try
            {
                PublishProjection(
                    generation,
                    document,
                    FormatCodeProjector.Project(document, options, cancellation.Token),
                    selectedImageRange,
                    selectedShape);
            }
            catch (OperationCanceledException)
            {
                // A newer generation owns the view.
            }
            catch (Exception exception)
            {
                PublishFailure(generation, document, exception);
            }
            return;
        }

        SetProjectionPending(true);
        SetStatus("Formatting Codes updating...");
        CurrentWork = ProjectInBackgroundAsync(generation, document, options, selectedImageRange, selectedShape, cancellation.Token);
    }

    private async Task ProjectInBackgroundAsync(
        long generation,
        RichTextDocument document,
        FormatCodeProjectionOptions options,
        RichTextRange? selectedImageRange,
        DocumentShape? selectedShape,
        CancellationToken cancellationToken)
    {
        try
        {
            FormatCodeProjection result = await _scheduler.Schedule(
                () => FormatCodeProjector.Project(document, options, cancellationToken),
                cancellationToken).ConfigureAwait(false);
            _dispatcher.Post(() =>
            {
                try
                {
                    PublishProjection(generation, document, result, selectedImageRange, selectedShape);
                }
                catch (Exception exception)
                {
                    PublishFailure(generation, document, exception);
                }
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded projections intentionally disappear without publishing.
        }
        catch (Exception exception)
        {
            _dispatcher.Post(() => PublishFailure(generation, document, exception));
        }
    }

    private void PublishProjection(
        long generation,
        RichTextDocument document,
        FormatCodeProjection projection,
        RichTextRange? selectedImageRange,
        DocumentShape? selectedShape)
    {
        if (!CanPublish(generation, document))
            return;

        _projection = projection;
        _projectedDocument = document;
        _projectedSelectedImageRange = selectedImageRange;
        _projectedSelectedShape = selectedShape;
        SynchronizeEditableState();
        RunSynchronized(() => _view.Projection = projection);
        SetProjectionPending(false);
        SynchronizeEditorSelection();
        SetStatus(projection.Diagnostics.Count == 0
            ? "Formatting Codes synchronized"
            : $"Formatting Codes synchronized with {projection.Diagnostics.Count} diagnostic(s)");
        ProjectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void PublishFailure(long generation, RichTextDocument document, Exception exception)
    {
        if (!CanPublish(generation, document))
            return;
        SetProjectionPending(false);
        SetStatus($"Formatting Codes unavailable: {exception.Message}");
    }

    private void SynchronizeEditorSelection()
    {
        if (_synchronizing || !ProjectionMatchesEditor())
            return;

        if (WriterGraphics.Selected(_editor) is { } selectedShape &&
            FindShapeToken(selectedShape) is { } shapeToken)
        {
            RunSynchronized(() => _view.SetSelection(
                shapeToken.ProjectedStart,
                shapeToken.ProjectedStart + shapeToken.ProjectedLength));
            return;
        }

        RichTextRange selection = _editor.Selection;
        bool forward = selection.Anchor <= selection.Focus;
        FormatCodeBoundaryAffinity anchorAffinity = selection.IsEmpty
            ? FormatCodeBoundaryAffinity.After
            : forward ? FormatCodeBoundaryAffinity.After : FormatCodeBoundaryAffinity.Before;
        FormatCodeBoundaryAffinity focusAffinity = selection.IsEmpty
            ? FormatCodeBoundaryAffinity.After
            : forward ? FormatCodeBoundaryAffinity.Before : FormatCodeBoundaryAffinity.After;
        int anchor = _projection!.GetProjectedOffset(
            _projection.MapDocumentPosition(selection.Anchor, anchorAffinity));
        int focus = _projection.GetProjectedOffset(
            _projection.MapDocumentPosition(selection.Focus, focusAffinity));
        RunSynchronized(() => _view.SetSelection(anchor, focus));
    }

    private bool ProjectionMatchesEditor() =>
        _projection is not null && ReferenceEquals(_projectedDocument, _editor.Document);

    private RichTextRange? SelectedInlineImageRange() =>
        IsPictureRange(_editor.Selection) ? _editor.Selection : null;

    private bool SelectionRequiresReprojection() =>
        SelectedInlineImageRange() != _projectedSelectedImageRange ||
        !ReferenceEquals(WriterGraphics.Selected(_editor), _projectedSelectedShape);

    private DocumentShape? ShapeAtToken(int tokenIndex) =>
        _projection is not null && tokenIndex >= 0 && tokenIndex < _projection.Tokens.Count
            ? ShapeFromToken(_projection.Tokens[tokenIndex])
            : null;

    private DocumentShape? ShapeFromToken(FormatCodeToken? token) =>
        token?.EditDescriptor?.RemovalIntent is RemoveFormatCodeShapeIntent remove &&
        remove.ShapeIndex >= 0 && remove.ShapeIndex < _editor.Document.Shapes.Count
            ? _editor.Document.Shapes[remove.ShapeIndex]
            : null;

    private FormatCodeToken? FindShapeToken(DocumentShape shape)
    {
        if (_projection is null)
            return null;
        foreach (FormatCodeToken token in _projection.Tokens)
        {
            if (ReferenceEquals(ShapeFromToken(token), shape))
                return token;
        }
        return null;
    }

    private bool IsPictureRange(RichTextRange range)
    {
        var document = _editor.Document;
        int paragraph = document.ParagraphIndexAt(range.Start);
        int offset = document.OffsetAt(range.Start);
        return document.ParagraphIndexAt(range.End) == paragraph && document.OffsetAt(range.End) == offset + 1 &&
            offset < document.Paragraphs[paragraph].Length &&
            document.Paragraphs[paragraph].Text[offset] == InlineImage.Placeholder &&
            document.Paragraphs[paragraph].StyleAt(offset).Image is not null;
    }

    private bool ProjectionContainsToken(FormatCodeToken token)
    {
        if (_projection is null)
            return false;
        foreach (FormatCodeToken candidate in _projection.Tokens)
        {
            if (ReferenceEquals(candidate, token))
                return true;
        }
        foreach (FormatCodeToken candidate in _projection.PendingTokens)
        {
            if (ReferenceEquals(candidate, token))
                return true;
        }
        return false;
    }

    private void SynchronizeEditableState() =>
        _view.IsEditable = _editor.IsEnabled && !_editor.IsReadOnly;

    private bool CanPublish(long generation, RichTextDocument document) =>
        !_disposed && generation == _generation && ReferenceEquals(document, _editor.Document);

    private void RunSynchronized(Action action)
    {
        bool previous = _synchronizing;
        _synchronizing = true;
        try
        {
            action();
        }
        finally
        {
            _synchronizing = previous;
        }
    }

    private void SetProjectionPending(bool value)
    {
        if (_isProjectionPending == value)
            return;
        _isProjectionPending = value;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetStatus(string value)
    {
        if (StringComparer.Ordinal.Equals(_status, value))
            return;
        _status = value;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private static bool IsPendingStyleCommand(RichEditCommand command) => command is
        RichEditCommand.Bold or RichEditCommand.Italic or RichEditCommand.Underline or
        RichEditCommand.Strikethrough or RichEditCommand.AllCaps or RichEditCommand.SmallCaps or RichEditCommand.SetForeground or
        RichEditCommand.SetBackground or RichEditCommand.SetFontFamily or
        RichEditCommand.SetFontSize or RichEditCommand.SetFont or RichEditCommand.ClearFormatting;

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}
