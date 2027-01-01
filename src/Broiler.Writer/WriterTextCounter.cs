using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Broiler.Documents.Model;

namespace Broiler.Writer;

/// <summary>How much text there is.</summary>
/// <param name="Words">The words, as <see cref="WriterWords.Count"/> counts them.</param>
/// <param name="Characters">The characters as a reader counts them, with the spaces and without the ends of lines.</param>
internal readonly record struct WriterCounts(int Words, int Characters)
{
    public static WriterCounts operator +(WriterCounts one, WriterCounts other) =>
        new(one.Words + other.Words, one.Characters + other.Characters);
}

/// <summary>Counts the text of a document, and of what is selected in it.</summary>
/// <remarks>
/// <para>
/// What is counted is the text that is printed: the paragraphs, lists and tables. Hidden text and text
/// that has been marked as deleted are not in it, nor are headers, footers and notes.
/// </para>
/// <para>
/// The line along the bottom asks at every move of the caret, so the answer is kept until there is another
/// document. An edit makes one that still has nearly all of its paragraphs from the one before, and only
/// the others are read again: one for a letter, none for moving the caret.
/// </para>
/// </remarks>
internal sealed class WriterTextCounter
{
    private static readonly WriterSearchedView Printed = new(HiddenText: false, HiddenSections: false, DeletedText: false);

    private RichTextDocument? _document;
    private WriterCounts[] _paragraphs = [];
    private WriterCounts _total;
    private RichTextRange _selection;
    private WriterCounts _selected;

    /// <summary>How often a paragraph has been read so far, which is what all of this keeps low.</summary>
    internal int ParagraphsRead { get; private set; }

    public WriterCounts Count(RichTextDocument document)
    {
        if (!ReferenceEquals(_document, document))
            Read(document);
        return _total;
    }

    /// <summary>What a selection has in it. Part of a word is a word.</summary>
    public WriterCounts Count(RichTextDocument document, RichTextRange selection)
    {
        if (!ReferenceEquals(_document, document))
            Read(document);
        if (_selection == selection)
            return _selected;

        int first = document.ParagraphIndexAt(selection.Start);
        int last = document.ParagraphIndexAt(selection.End);
        int from = document.OffsetAt(selection.Start);
        int to = document.OffsetAt(selection.End);
        var selected = default(WriterCounts);
        for (int index = first; index <= last; index++)
        {
            if (!WriterTextSearch.IsShown(document, index, Printed))
                continue;

            RichTextParagraph paragraph = document.Paragraphs[index];
            int start = index == first ? from : 0;
            int end = index == last ? to : paragraph.Length;
            selected += start == 0 && end == paragraph.Length ? _paragraphs[index] : Read(paragraph, start, end);
        }

        (_selection, _selected) = (selection, selected);
        return selected;
    }

    private void Read(RichTextDocument document)
    {
        IReadOnlyList<RichTextParagraph> before = _document?.Paragraphs ?? [];
        IReadOnlyList<RichTextParagraph> now = document.Paragraphs;
        var counts = new WriterCounts[now.Count];

        // Whatever was done, what comes before it and after it is the same as it was.
        int most = Math.Min(before.Count, now.Count);
        int head = 0;
        while (head < most && ReferenceEquals(before[head], now[head]))
        {
            counts[head] = _paragraphs[head];
            head++;
        }

        int tail = 0;
        while (tail < most - head && ReferenceEquals(before[before.Count - 1 - tail], now[now.Count - 1 - tail]))
        {
            counts[now.Count - 1 - tail] = _paragraphs[before.Count - 1 - tail];
            tail++;
        }

        for (int index = head; index < now.Count - tail; index++)
            counts[index] = Read(now[index], 0, now[index].Length);

        var total = default(WriterCounts);
        for (int index = 0; index < counts.Length; index++)
        {
            if (WriterTextSearch.IsShown(document, index, Printed))
                total += counts[index];
        }

        (_document, _paragraphs, _total) = (document, counts, total);
        (_selection, _selected) = (RichTextRange.Caret(RichTextDocument.Start), default);
    }

    private WriterCounts Read(RichTextParagraph paragraph, int start, int end)
    {
        if (start >= end)
            return default;

        ParagraphsRead++;
        if (paragraph.Runs.All(run => WriterTextSearch.KindOf(run.Style, Printed) == WriterCharacter.Text))
            return WriterWords.Count(paragraph.Text.AsSpan(start, end - start));

        // What is not printed is left out and what is around it reads as one. A picture is between words.
        var text = new StringBuilder();
        int at = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            int from = Math.Max(at, start);
            int to = Math.Min(at + run.Length, end);
            WriterCharacter kind = WriterTextSearch.KindOf(run.Style, Printed);
            if (to > from && kind == WriterCharacter.Text)
                text.Append(paragraph.Text, from, to - from);
            else if (to > from && kind == WriterCharacter.Object)
                text.Append(InlineImage.Placeholder);
            at += run.Length;
        }

        return WriterWords.Count(text.ToString());
    }
}
