using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Broiler.Documents.Model;

namespace Broiler.Writer;

/// <summary>What is being looked for.</summary>
internal sealed record WriterSearchQuery(string Text, bool MatchCase = false, bool WholeWords = false)
{
    public static WriterSearchQuery Empty { get; } = new(string.Empty);
}

/// <summary>A place where it is.</summary>
/// <param name="Paragraph">The paragraph, in a table's cell or outside one.</param>
/// <param name="Start">Where in the paragraph's text it starts.</param>
/// <param name="Length">How much of that text it is, which need not be as long as what was looked for.</param>
/// <param name="IsProtected">
/// Whether it can be found and not replaced. Its text is worked out by the document, such as the number
/// of a page, or it holds something that is not shown and would be lost without anybody seeing it go.
/// </param>
internal readonly record struct WriterMatch(int Paragraph, int Start, int Length, bool IsProtected = false)
{
    public int End => Start + Length;

    public RichTextRange RangeIn(RichTextDocument document) =>
        new(document.PositionAt(Paragraph, Start), document.PositionAt(Paragraph, End));
}

/// <summary>What of a document can be seen, which is what there is to search.</summary>
internal readonly record struct WriterSearchedView(bool HiddenText, bool HiddenSections, bool DeletedText);

/// <summary>
/// Finds text in a document: in its paragraphs, lists and tables, whatever formatting it goes on
/// across. Headers, footers, notes and the text of shapes are documents of their own and are not
/// searched. Nor are the numbers of a list, which are drawn and not written.
/// </summary>
internal static class WriterTextSearch
{
    /// <summary>Every place <paramref name="query"/> is, in reading order. None overlaps the one before.</summary>
    public static List<WriterMatch> Find(RichTextDocument document, WriterSearchQuery query, WriterSearchedView view,
        CancellationToken cancellation = default)
    {
        var found = new List<WriterMatch>();
        var matcher = new WriterTextMatcher(query);
        if (matcher.IsEmpty)
            return found;

        HashSet<int> computed = ComputedCells(document.Tables);
        for (int index = 0; index < document.ParagraphCount; index++)
        {
            cancellation.ThrowIfCancellationRequested();
            RichTextParagraph paragraph = document.Paragraphs[index];
            if (paragraph.Length == 0 || !IsShown(document, index, view))
                continue;

            Func<int, WriterCharacter>? characters = paragraph.Runs.Any(run => KindOf(run.Style, view) != WriterCharacter.Text)
                ? offset => KindOf(paragraph.StyleAt(offset), view) : null;
            foreach ((int start, int length) in matcher.In(paragraph.Text, characters))
                found.Add(new WriterMatch(index, start, length, computed.Contains(index) || HoldsMoreThanText(paragraph, start, length, view)));
        }

        return found;
    }

    /// <summary>Whether a paragraph is in a section that can be seen.</summary>
    internal static bool IsShown(RichTextDocument document, int paragraph, WriterSearchedView view) =>
        view.HiddenSections || document.Sections.Count == 0 || DocumentSection.Containing(document.Sections, paragraph)?.Hidden != true;

    internal static WriterCharacter KindOf(InlineStyle style, WriterSearchedView view)
    {
        if (style.Hidden && !view.HiddenText || style.Revision is { IsDeletion: true } && !view.DeletedText)
            return WriterCharacter.Unseen;

        // What is drawn there is not the character that stands for it.
        return style.Image is not null || style.Note is not null || style.IsSymbolCharacter
            ? WriterCharacter.Object : WriterCharacter.Text;
    }

    /// <summary>
    /// Whether any of a match is a field, a control, a drawing's own text or something struck out, and
    /// so not text to type over. What is not seen in the middle of it counts as well.
    /// </summary>
    private static bool HoldsMoreThanText(RichTextParagraph paragraph, int start, int length, WriterSearchedView view)
    {
        int position = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            if (position >= start + length)
                break;
            if (position + run.Length > start && (KindOf(run.Style, view) != WriterCharacter.Text ||
                run.Style is { PageField: not null } or { StyleReference: not null } or { IsFormElement: true } or
                    { IsFormControl: true } or { IsShapeText: true } or { Revision.IsDeletion: true }))
            {
                return true;
            }

            position += run.Length;
        }

        return false;
    }

    /// <summary>The paragraphs of cells that a formula fills in.</summary>
    private static HashSet<int> ComputedCells(IReadOnlyList<DocumentTable> tables)
    {
        var paragraphs = new HashSet<int>();
        Collect(tables);
        return paragraphs;

        void Collect(IEnumerable<DocumentTable> among)
        {
            foreach (TableCell cell in among.SelectMany(table => table.Rows).SelectMany(row => row.Cells))
            {
                if (!string.IsNullOrEmpty(cell.Formula))
                    paragraphs.UnionWith(Enumerable.Range(cell.ParagraphIndex, cell.ParagraphCount));
                Collect(cell.Tables);
            }
        }
    }
}

/// <summary>What a character of a paragraph is to somebody reading it.</summary>
internal enum WriterCharacter
{
    Text = 0,

    /// <summary>Not there. What is on either side of it reads as if it touched.</summary>
    Unseen,

    /// <summary>Something between the words that is not a letter, such as a picture.</summary>
    Object,
}

/// <summary>Finds one query in strings, the way a reader would.</summary>
/// <remarks>
/// <para>
/// A text can hold the same words in more than one way. An accent is part of its letter or a mark after
/// it, a space may be one a line is not to break at, and a hyphen may only be there for when one does.
/// None of that can be seen, so none of it keeps two texts apart here. What can be seen does: a curly
/// quotation mark is not a straight one.
/// </para>
/// <para>
/// A match is made of whole characters as a reader counts them. Looking for "e" does not find the one
/// under an accent, nor half of an emoji, which replacing it would leave a fragment of.
/// </para>
/// </remarks>
internal sealed class WriterTextMatcher
{
    private readonly string _pattern;
    private readonly bool _matchCase;
    private readonly bool _wholeWords;
    private readonly bool _isPlain;

    public WriterTextMatcher(WriterSearchQuery query)
    {
        _matchCase = query.MatchCase;
        _wholeWords = query.WholeWords;
        _pattern = new Folded(query.Text.Replace(InlineImage.PlaceholderText, string.Empty), _matchCase, null).Text;
        _isPlain = Ascii.IsValid(_pattern);
    }

    /// <summary>Whether there is nothing to look for.</summary>
    public bool IsEmpty => _pattern.Length == 0;

    /// <summary>Where the query is in <paramref name="text"/>. None overlaps the one before.</summary>
    /// <param name="characters">What each character is, or null where all of them are text.</param>
    public IEnumerable<(int Start, int Length)> In(string text, Func<int, WriterCharacter>? characters = null)
    {
        if (IsEmpty || text.Length == 0)
            return [];

        // Nearly every text there is, and as fast as it can be.
        return _isPlain && characters is null && Ascii.IsValid(text) ? InPlain(text) : InFolded(text, characters);
    }

    private IEnumerable<(int Start, int Length)> InPlain(string text)
    {
        StringComparison comparison = _matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int at = text.IndexOf(_pattern, comparison); at >= 0; at = Next(text, at, comparison))
        {
            if (IsWanted(text, at))
                yield return (at, _pattern.Length);
        }

        int Next(string within, int at, StringComparison by)
        {
            int from = at + (IsWanted(within, at) ? _pattern.Length : 1);
            return from >= within.Length ? -1 : within.IndexOf(_pattern, from, by);
        }
    }

    private IEnumerable<(int Start, int Length)> InFolded(string text, Func<int, WriterCharacter>? characters)
    {
        var folded = new Folded(text, _matchCase, characters);
        int from = 0;
        while (from < folded.Text.Length && folded.Text.IndexOf(_pattern, from, StringComparison.Ordinal) is int at and >= 0)
        {
            int last = at + _pattern.Length - 1;
            if (!folded.Starts(at) || !folded.Ends(last) || !IsWanted(folded.Text, at))
            {
                from = at + 1;
                continue;
            }

            int start = folded.SourceStart(at);
            yield return (start, folded.SourceEnd(last) - start);
            from = last + 1;
        }
    }

    private bool IsWanted(string text, int at) => !_wholeWords ||
        WriterWords.IsEdge(text, at) && WriterWords.IsEdge(text, at + _pattern.Length);

    /// <summary>A text with everything made the same that cannot be told apart, and where each part of it came from.</summary>
    private sealed class Folded
    {
        private readonly List<(int Start, int End)> _sources = [];

        public Folded(string text, bool matchCase, Func<int, WriterCharacter>? characters)
        {
            var folded = new StringBuilder(text.Length);
            for (int at = 0; at < text.Length;)
            {
                int length = StringInfo.GetNextTextElementLength(text.AsSpan(at));
                int end = at + length;
                WriterCharacter kind = characters?.Invoke(at) ?? WriterCharacter.Text;
                if (kind == WriterCharacter.Object)
                    Append(InlineImage.PlaceholderText);
                else if (kind == WriterCharacter.Text && !IsUnseen(text, at, length))
                    Append(FoldElement(text, at, length, matchCase));
                at = end;

                void Append(string part)
                {
                    folded.Append(part);
                    for (int i = 0; i < part.Length; i++)
                        _sources.Add((at, end));
                }
            }

            Text = folded.ToString();
        }

        public string Text { get; }

        /// <summary>Whether a character of the text, as a reader counts them, starts here.</summary>
        public bool Starts(int index) => index == 0 || _sources[index - 1].Start != _sources[index].Start;

        public bool Ends(int index) => index == _sources.Count - 1 || _sources[index + 1].Start != _sources[index].Start;

        public int SourceStart(int index) => _sources[index].Start;

        public int SourceEnd(int index) => _sources[index].End;

        /// <summary>A hyphen for when the line breaks, and the characters that only allow or forbid a break.</summary>
        private static bool IsUnseen(string text, int at, int length) =>
            length == 1 && text[at] is '\u00AD' or '\u200B' or '\u2060' or '\uFEFF';

        private static string FoldElement(string text, int at, int length, bool matchCase)
        {
            string element = text.Substring(at, length);
            if (length == 1 && element[0] is '\u00A0' or '\u2007' or '\u202F')
                return " ";

            if (!Ascii.IsValid(element))
            {
                try
                {
                    element = element.Normalize(NormalizationForm.FormC);
                }
                catch (Exception error) when (error is ArgumentException or PlatformNotSupportedException)
                {
                    // Half of a surrogate pair, or a platform without the tables. It is still itself.
                }
            }

            return matchCase ? element : element.ToUpperInvariant();
        }
    }
}
