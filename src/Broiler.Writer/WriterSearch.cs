using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Broiler.Documents.Model;
using Broiler.UI;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>Where a search looks.</summary>
internal enum WriterSearchScope
{
    /// <summary>In what has been written, which can also be replaced.</summary>
    Document = 0,

    /// <summary>In the Formatting Codes, with the codes themselves. That is for finding one's way about only.</summary>
    FormattingCodes,
}

/// <summary>Runs a search that takes longer than a frame may. A test can hold one back.</summary>
internal interface IWriterSearchScheduler
{
    Task<List<WriterMatch>> Schedule(Func<List<WriterMatch>> search, CancellationToken cancellation);
}

/// <summary>Searches on another thread, once the typing has paused.</summary>
internal sealed class WriterSearchScheduler : IWriterSearchScheduler
{
    /// <summary>About the time between two letters, so that a word typed in one go is looked for once.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(120);

    public async Task<List<WriterMatch>> Schedule(Func<List<WriterMatch>> search, CancellationToken cancellation)
    {
        await Task.Delay(Pause, cancellation).ConfigureAwait(false);
        return await Task.Run(search, cancellation).ConfigureAwait(false);
    }
}

/// <summary>
/// A search while it goes on: what is looked for, where it was found and which of the places is shown.
/// </summary>
/// <remarks>
/// <para>
/// The place that is shown is selected in the document, as if somebody had selected it by hand. That
/// is all a search does to a document, so nothing has to be undone or saved after one.
/// </para>
/// <para>
/// What was found belongs to the document it was found in, and to what was looked for. The model never
/// changes a document, it makes another, so a result is out of date exactly when the editor shows another
/// one, and then it is neither drawn nor replaced but looked for again.
/// </para>
/// </remarks>
internal sealed class WriterSearch : IDisposable
{
    /// <summary>
    /// The most text that is searched at every letter, some thirty pages of it. The search itself is
    /// quick enough for ten times that. But the results are marked, and the continuous view has to be
    /// laid out a second time to know where, which should not happen between two letters of a word.
    /// </summary>
    internal const int MaximumAtOnce = 60_000;

    private readonly StandardRichEdit _editor;
    private readonly WriterPageLayout.PageLayoutContent _pages;
    private readonly StandardFormatCodeView _codes;
    private readonly IUiDispatcher _dispatcher;
    private readonly IWriterSearchScheduler _scheduler;

    private List<WriterMatch> _matches = [];
    private Subject _searched;
    private CancellationTokenSource? _running;
    private Subject _searching;
    private Then _then;
    private RichTextRange _origin;
    private (int Start, int End) _originInCodes;
    private string? _notice;
    private bool _isNoticeAll;
    private string _said = string.Empty;
    private bool _isBusy;

    /// <summary>What was looked for and in what. Anything else has other places in it.</summary>
    private readonly record struct Subject(object? Source, WriterSearchedView View, WriterSearchQuery Query)
    {
        /// <summary>A document is the same one or it is not. Comparing two would take longer than searching one.</summary>
        public bool Equals(Subject other) =>
            ReferenceEquals(Source, other.Source) && View == other.View && Query == other.Query;

        public override int GetHashCode() => HashCode.Combine(View, Query);
    }

    /// <summary>What to do once the places are known.</summary>
    private enum Then
    {
        /// <summary>Only count them. Somebody is working on the text.</summary>
        Nothing = 0,

        /// <summary>Count them, and say how many there are.</summary>
        Tell,

        /// <summary>Show the first one from where the search began.</summary>
        First,
        Next,
        Previous,
    }

    public WriterSearch(StandardRichEdit editor, WriterPageLayout.PageLayoutContent pages, StandardFormatCodeView codes,
        IUiDispatcher dispatcher, IWriterSearchScheduler? scheduler = null)
    {
        _editor = editor;
        _pages = pages;
        _codes = codes;
        _dispatcher = dispatcher;
        _scheduler = scheduler ?? new WriterSearchScheduler();
        _editor.DocumentChanged += OnDocumentChanged;
        _editor.SelectionChanged += OnSelectionChanged;
    }

    /// <summary>Raised when there is something else to show.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised with what came of something that was asked for, which is worth saying aloud once.</summary>
    public event EventHandler<string>? Answered;

    /// <summary>Whether the places found are marked in the document.</summary>
    public bool IsOpen { get; private set; }

    public WriterSearchQuery Query { get; private set; } = WriterSearchQuery.Empty;

    public WriterSearchScope Scope { get; private set; }

    /// <summary>Whether a long document is being looked through just now.</summary>
    public bool IsSearching => _running is not null;

    /// <summary>The places found, or none while they are not known.</summary>
    public IReadOnlyList<WriterMatch> Matches => IsCurrent ? _matches : [];

    /// <summary>Which of them is shown, or -1 when something else is selected.</summary>
    public int Active { get; private set; } = -1;

    /// <summary>
    /// What there is to say about it. Once the search is closed that is only ever the answer to the
    /// last thing asked, until something else is done.
    /// </summary>
    public string Message { get; private set; } = string.Empty;

    /// <summary>Whether what is found can be replaced: text, in a document that may be changed.</summary>
    public bool CanReplace => Scope == WriterSearchScope.Document && _editor.IsEnabled && !_editor.IsReadOnly;

    private bool IsCurrent => _searched == Wanted;

    private Subject Wanted => new(Scope == WriterSearchScope.Document ? _editor.Document : _codes.Text, View, Query);

    /// <summary>Pages leave out what is not printed. Without them the editor shows what it is told to.</summary>
    private WriterSearchedView View => _pages.IsPaginationEnabled
        ? new WriterSearchedView(HiddenText: false, HiddenSections: false, _editor.Document.ShowsRevisions)
        : new WriterSearchedView(_editor.ShowHiddenText, HiddenSections: true, DeletedText: true);

    /// <summary>
    /// What is selected in the document, if that could be something to look for: some of one paragraph,
    /// and not so much that it must have been selected for another reason.
    /// </summary>
    public static string? SelectedIn(StandardRichEdit editor)
    {
        RichTextRange selection = editor.Selection;
        RichTextDocument document = editor.Document;
        int paragraph = document.ParagraphIndexAt(selection.Start);
        if (selection.IsEmpty || paragraph != document.ParagraphIndexAt(selection.End))
            return null;

        int start = document.OffsetAt(selection.Start);
        return Short(document.Paragraphs[paragraph].Text[start..document.OffsetAt(selection.End)]);
    }

    /// <summary>A selection as something to look for, or null when it is too long or has no text in it.</summary>
    public static string? Short(string selected) =>
        selected.Length is > 0 and <= 100 && !new WriterTextMatcher(new WriterSearchQuery(selected)).IsEmpty &&
        !selected.AsSpan().ContainsAny('\n', '\r', InlineImage.Placeholder) ? selected : null;

    /// <summary>
    /// Starts marking what is found. It takes nobody anywhere: that is for a letter or a key to ask for,
    /// and closing the search again at once leaves everything as it was.
    /// </summary>
    public void Open(WriterSearchScope scope, string? text)
    {
        IsOpen = true;
        Scope = scope;
        _notice = null;
        if (text is not null)
            Query = Query with { Text = text };
        StartFromHere();
        Search(Then.Tell);
    }

    /// <summary>Stops marking, and leaves the selection on what was shown last.</summary>
    public void Close()
    {
        IsOpen = false;
        Stop();
        _notice = null;
        Refresh();
    }

    public void Dispose()
    {
        Stop();
        _editor.DocumentChanged -= OnDocumentChanged;
        _editor.SelectionChanged -= OnSelectionChanged;
    }

    /// <summary>Looks for something else, and goes back to where the search began to do it.</summary>
    public void SetQuery(WriterSearchQuery query)
    {
        if (query == Query)
            return;

        Query = query;
        _notice = null;
        Search(Then.First);
    }

    public void SetScope(WriterSearchScope scope)
    {
        if (scope == Scope)
            return;

        Scope = scope;
        _notice = null;
        StartFromHere();
        Search(Then.First);
    }

    /// <summary>
    /// Goes back to the text because the codes are being put away. Nobody asked to be taken anywhere by
    /// that either.
    /// </summary>
    public void LeaveCodes()
    {
        if (Scope != WriterSearchScope.FormattingCodes)
            return;

        Scope = WriterSearchScope.Document;
        _notice = null;
        StartFromHere();
        if (IsOpen)
            Search(Then.Nothing);
        else
            Stop();
    }

    /// <summary>Looks again if what there is to see has changed without the document having done so.</summary>
    public void ViewChanged()
    {
        if (IsSearching ? _searching != Wanted : IsOpen && !IsCurrent)
            Search(IsSearching ? _then : Then.Nothing);
    }

    /// <summary>Shows the next place, or the one before, and goes round when there are no more.</summary>
    public void Move(bool forward)
    {
        _notice = null;
        if (IsSearching)
            _then = forward ? Then.Next : Then.Previous;
        else if (IsCurrent)
            Show(forward ? Then.Next : Then.Previous);
        else
            Search(forward ? Then.Next : Then.Previous);
    }

    /// <summary>
    /// Replaces the place that is shown and goes on to the next. When none is, it shows one first, so
    /// that nobody replaces something they have not seen.
    /// </summary>
    public void Replace(string text)
    {
        if (!CanReplace)
            return;

        FindNow();
        _notice = null;
        if (Active < 0)
        {
            Show(Then.Next);
            return;
        }

        RichTextDocument document = _editor.Document;
        WriterMatch match = _matches[Active];
        if (match.IsProtected)
        {
            (_notice, _isNoticeAll) = (Left(1), false);
            Show(Then.Next);
            return;
        }

        WriterReplacement result = WriterReplacement.Apply(document, [match], text,
            RichTextRange.Caret(match.RangeIn(document).End));
        if (!Apply(document, result))
        {
            Show(Then.Next);
            return;
        }

        // From behind what was put there, which may contain what it replaced.
        (_notice, _isNoticeAll) = (Replaced(1), false);
        Search(Then.Next);
    }

    /// <summary>Replaces every place there is now, as one edit.</summary>
    public void ReplaceAll(string text)
    {
        if (!CanReplace)
            return;

        FindNow();
        _notice = null;
        if (_matches.Count == 0)
        {
            Say(Then.Next);
            return;
        }

        RichTextDocument document = _editor.Document;
        WriterReplacement result = WriterReplacement.Apply(document, _matches, text, _editor.Selection);
        bool changed = Apply(document, result);
        string left = result.Skipped > 0 ? Left(result.Skipped) : string.Empty;
        _notice = !changed && result.Skipped == 0 ? "Nothing to change"
            : result.Replaced == 0 ? left
            : left.Length == 0 ? Replaced(result.Replaced) : Replaced(result.Replaced) + Separator + left;

        // That is all there is to say. What may still be found is another search.
        _isNoticeAll = true;
        Search(Then.Nothing);
        Answered?.Invoke(this, _notice);
    }

    private const string Separator = " · ";

    private static string Replaced(int count) => "Replaced " + Number(count);

    /// <summary>What was found and not changed: a page number, a form's field, struck out text.</summary>
    private static string Left(int count) => Number(count) + " left as " + (count == 1 ? "it is" : "they are");

    private static string Number(int count) => count.ToString("N0", CultureInfo.InvariantCulture);

    private bool Apply(RichTextDocument document, WriterReplacement result)
    {
        if (ReferenceEquals(result.Document, document))
            return false;

        _isBusy = true;
        try
        {
            return _editor.ApplyDocumentEdit(document, result.Document, result.Selection);
        }
        finally
        {
            _isBusy = false;
            StartFromHere();
        }
    }

    /// <summary>Takes what is selected now for the place a search starts from, and comes back to if it finds nothing.</summary>
    private void StartFromHere() => (_origin, _originInCodes) = (_editor.Selection, (_codes.SelectionStart, _codes.SelectionEnd));

    private void OnDocumentChanged(object? sender, EventArgs e)
    {
        if (_isBusy)
            return;

        _notice = null;
        StartFromHere();
        if (IsOpen)
            Search(Then.Nothing);
        else if (Message.Length > 0)
            Refresh();
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_isBusy)
            return;

        // Somebody else selected something, which is where a search goes on from now.
        StartFromHere();
        int active = IndexOfSelection();
        bool isNews = IsOpen ? active != Active || _notice is not null : Message.Length > 0;
        Active = active;
        if (!isNews)
            return;
        _notice = null;
        Refresh();
    }

    /// <summary>The text of the Formatting Codes is another one now.</summary>
    public void CodesChanged()
    {
        if (!_isBusy && IsOpen && Scope == WriterSearchScope.FormattingCodes)
            Search(Then.Nothing);
    }

    private void Stop()
    {
        _running?.Cancel();
        _running?.Dispose();
        _running = null;
    }

    private void Search(Then then)
    {
        Stop();
        _then = then;
        Subject wanted = Wanted;
        if (new WriterTextMatcher(Query).IsEmpty || !IsLong(wanted))
        {
            Publish(wanted, Find(wanted, CancellationToken.None));
            return;
        }

        var running = new CancellationTokenSource();
        (_running, _searching) = (running, wanted);
        Refresh();
        _ = SearchLater(wanted, running.Token);
    }

    private static List<WriterMatch> Find(Subject wanted, CancellationToken cancellation) => wanted.Source is string codes
        ? [.. new WriterTextMatcher(wanted.Query).In(codes).Select(place => new WriterMatch(0, place.Start, place.Length, IsProtected: true))]
        : WriterTextSearch.Find((RichTextDocument)wanted.Source!, wanted.Query, wanted.View, cancellation);

    private static bool IsLong(Subject wanted)
    {
        if (wanted.Source is string codes)
            return codes.Length > MaximumAtOnce;

        int length = 0;
        foreach (RichTextParagraph paragraph in ((RichTextDocument)wanted.Source!).Paragraphs)
        {
            length += paragraph.Length;
            if (length > MaximumAtOnce)
                return true;
        }

        return false;
    }

    private async Task SearchLater(Subject wanted, CancellationToken cancellation)
    {
        try
        {
            List<WriterMatch> found = await _scheduler.Schedule(() => Find(wanted, cancellation), cancellation).ConfigureAwait(false);
            _dispatcher.Post(() =>
            {
                // Another search may have begun between its end and this.
                if (cancellation.IsCancellationRequested)
                    return;
                Stop();
                Publish(wanted, found);
            });
        }
        catch (OperationCanceledException)
        {
            // Nobody wants to know any more.
        }
    }

    /// <summary>Makes sure the places are known before something is done to them.</summary>
    private void FindNow()
    {
        if (IsSearching || !IsCurrent)
        {
            Stop();
            _searched = Wanted;
            _matches = Find(_searched, CancellationToken.None);
        }

        Active = IndexOfSelection();
    }

    private void Publish(Subject wanted, List<WriterMatch> found)
    {
        (_searched, _matches) = (wanted, found);
        Active = IndexOfSelection();
        if (_then == Then.Nothing || !IsCurrent)
            Refresh();
        else if (_then == Then.Tell)
            Say(_then);
        else
            Show(_then);
    }

    private void Show(Then then)
    {
        // In the codes somebody can have gone elsewhere without the document being any different.
        Active = IndexOfSelection();
        bool isRound = false;
        int next = -1;
        if (_matches.Count > 0)
        {
            next = then switch
            {
                Then.First => FirstFrom(Origin),
                Then.Next => Active >= 0 ? Active + 1 : FirstFrom(EndOfSelection()),
                _ => Active >= 0 ? Active - 1 : FirstFrom(StartOfSelection()) - 1,
            };
            isRound = next < 0 || next >= _matches.Count;
            next = next < 0 ? _matches.Count - 1 : next % _matches.Count;
        }

        Active = next;
        _isBusy = true;
        try
        {
            if (next >= 0)
                Select(_matches[next]);
            else if (then == Then.First)
                GoBack();
        }
        finally
        {
            _isBusy = false;
        }

        // Somebody who went on is there now. Another letter looks from here and not from the beginning.
        if (then != Then.First)
            StartFromHere();
        Say(then, isRound);
    }

    private void Say(Then then, bool isRound = false)
    {
        Refresh(isRound && then != Then.First ? then == Then.Next ? "from the top" : "from the end" : null, isAnswer: true);

        // With every letter it is looked again. What came of it is said again only if it is something else.
        if (Message.Length > 0 && (then != Then.First || Message != _said))
            Answered?.Invoke(this, Message);
        _said = Message;
    }

    private void Select(WriterMatch match)
    {
        if (Scope == WriterSearchScope.Document)
            _pages.SelectInContext(match.RangeIn(_editor.Document));
        else
            _codes.SetSelection(match.Start, match.End);
    }

    /// <summary>Selects what was selected when the search began.</summary>
    private void GoBack()
    {
        if (Scope == WriterSearchScope.Document)
            _pages.SelectInContext(_origin);
        else
            _codes.SetSelection(_originInCodes.Start, _originInCodes.End);
    }

    private void Refresh(string? round = null, bool isAnswer = false)
    {
        string count = IsSearching ? "Searching..."
            : new WriterTextMatcher(Query).IsEmpty || !IsCurrent ? string.Empty
            : _matches.Count == 0 ? "No results"
            : Active >= 0 ? Number(Active + 1) + " of " + Number(_matches.Count)
            : Number(_matches.Count) + (_matches.Count == 1 ? " result" : " results");
        Message = !IsOpen && !isAnswer ? string.Empty
            : string.Join(Separator, new[] { _notice, _notice is not null && _isNoticeAll ? null : count, round }
                .Where(part => !string.IsNullOrEmpty(part)));
        _pages.Highlights = IsOpen && IsCurrent && Scope == WriterSearchScope.Document && _matches.Count > 0
            ? new WriterHighlights(_editor.Document, _matches, Active) : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // --- Places, in the document or in the text of the codes ------------------

    private int IndexOfSelection()
    {
        if (!IsCurrent || _matches.Count == 0)
            return -1;

        (int Paragraph, int Offset) start = StartOfSelection();
        int index = FirstFrom(start);
        if (index >= _matches.Count)
            return -1;
        WriterMatch match = _matches[index];
        return (match.Paragraph, match.Start) == start && (match.Paragraph, match.End) == EndOfSelection() ? index : -1;
    }

    private (int Paragraph, int Offset) Origin =>
        Scope == WriterSearchScope.Document ? PlaceOf(_origin.Start) : (0, _originInCodes.Start);

    private (int Paragraph, int Offset) StartOfSelection() =>
        Scope == WriterSearchScope.Document ? PlaceOf(_editor.Selection.Start) : (0, _codes.SelectionStart);

    private (int Paragraph, int Offset) EndOfSelection() =>
        Scope == WriterSearchScope.Document ? PlaceOf(_editor.Selection.End) : (0, _codes.SelectionEnd);

    private (int Paragraph, int Offset) PlaceOf(RichTextPosition position) =>
        (_editor.Document.ParagraphIndexAt(position), _editor.Document.OffsetAt(position));

    /// <summary>The first match that does not start before a place, or one past the last.</summary>
    private int FirstFrom((int Paragraph, int Offset) place)
    {
        int low = 0;
        int high = _matches.Count;
        while (low < high)
        {
            int middle = low + ((high - low) / 2);
            if ((_matches[middle].Paragraph, _matches[middle].Start).CompareTo(place) < 0)
                low = middle + 1;
            else
                high = middle;
        }

        return low;
    }
}
