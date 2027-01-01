using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;

namespace Broiler.Writer;

/// <summary>What replacing came to.</summary>
/// <param name="Document">The document afterwards, which is the one before when nothing in it changed.</param>
/// <param name="Selection">Where the selection went.</param>
/// <param name="Replaced">How many places read as they were asked to now.</param>
/// <param name="Skipped">How many could not be changed.</param>
internal sealed record WriterReplacement(RichTextDocument Document, RichTextRange Selection, int Replaced, int Skipped)
{
    /// <summary>
    /// Puts <paramref name="text"/> in place of each of <paramref name="matches"/>, which were found in
    /// <paramref name="document"/> and do not overlap. Nothing that is put in is looked at again, so a
    /// text that contains what it replaces is not replaced in turn.
    /// </summary>
    /// <remarks>
    /// What is put in has the style of the first character it replaces. Everything around it keeps its
    /// own, and everything the document has beside its paragraphs is the same as it was: there are as
    /// many paragraphs as before, so no table, shape or section has to move.
    /// </remarks>
    public static WriterReplacement Apply(RichTextDocument document, IEnumerable<WriterMatch> matches, string text, RichTextRange selection)
    {
        // A field has one line, and a paragraph's text has no breaks in it.
        text = text.ReplaceLineEndings(" ");
        int replaced = 0;
        int skipped = 0;
        RichTextParagraph[] paragraphs = [.. document.Paragraphs];
        bool changed = false;
        var moved = new List<WriterMatch>();
        foreach (IGrouping<int, WriterMatch> group in matches.GroupBy(match => match.Paragraph))
        {
            WriterMatch[] places = [.. group];
            paragraphs[group.Key] = ChangeEach(paragraphs[group.Key], places, (paragraph, index, start) =>
            {
                WriterMatch match = places[index];
                if (match.IsProtected)
                {
                    skipped++;
                    return paragraph;
                }

                replaced++;
                if (paragraph.Text.AsSpan(start, match.Length).SequenceEqual(text))
                    return paragraph;

                changed = true;
                moved.Add(match);
                return paragraph.RemoveRange(start, match.Length).InsertText(start, text, paragraph.StyleAt(start));
            });
        }

        if (!changed)
            return new WriterReplacement(document, selection, replaced, skipped);

        RichTextDocument updated = WithParagraphs(document, paragraphs);
        return new WriterReplacement(updated, new RichTextRange(Move(selection.Anchor), Move(selection.Focus)), replaced, skipped);

        // The same place in the text, or the end of what was put there.
        RichTextPosition Move(RichTextPosition position)
        {
            int paragraph = document.ParagraphIndexAt(position);
            int offset = document.OffsetAt(position);
            int by = 0;
            foreach (WriterMatch match in moved.Where(match => match.Paragraph == paragraph && match.Start < offset))
                by += match.End <= offset ? text.Length - match.Length : match.Start + text.Length - offset;
            return updated.PositionAt(paragraph, offset + by);
        }
    }

    /// <summary>Changes each of some places of one paragraph, which are in order and do not overlap.</summary>
    /// <remarks>
    /// Every change makes another paragraph out of all of this one. In a long one with thousands of
    /// places, which a text file without line breaks is, that takes most of a minute. So it is taken
    /// apart between the places first, until each part has only a few.
    /// </remarks>
    /// <param name="change">
    /// Changes one place, given a part of the paragraph, which place it is and where that starts in the
    /// part. They come from the last to the first, so that the ones to come are still where they were.
    /// </param>
    public static RichTextParagraph ChangeEach(RichTextParagraph paragraph, IReadOnlyList<WriterMatch> places,
        Func<RichTextParagraph, int, int, RichTextParagraph> change)
    {
        return ChangePart(paragraph, from: 0, first: 0, places.Count);

        RichTextParagraph ChangePart(RichTextParagraph part, int from, int first, int count)
        {
            const int few = 16;
            if (count > few)
            {
                int half = count / 2;
                int middle = places[first + half].Start;
                (RichTextParagraph head, RichTextParagraph tail) = part.SplitAt(middle - from);
                tail = ChangePart(tail, middle, first + half, count - half);
                return ChangePart(head, from, first, half).Append(tail);
            }

            for (int index = first + count - 1; index >= first; index--)
                part = change(part, index, places[index].Start - from);
            return part;
        }
    }

    /// <summary>The same document with other paragraphs, one for each it had.</summary>
    public static RichTextDocument WithParagraphs(RichTextDocument document, IReadOnlyList<RichTextParagraph> paragraphs)
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(paragraphs.Count, document.ParagraphCount);
        return RichTextDocument.FromParagraphs(paragraphs).WithTables(document.Tables).WithShapes(document.Shapes)
            .WithSections(document.Sections).WithPageGeometry(document.PageGeometry).WithRunningContent(document.RunningContent)
            .WithPageBackground(document.PageBackground).WithStyleDefaults(document.StyleDefaults)
            .WithNoteNumbering(document.NoteNumbering).WithShowsRevisions(document.ShowsRevisions);
    }
}
