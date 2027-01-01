using System;
using System.Globalization;
using System.Text;
using Broiler.Documents.Model;

namespace Broiler.Writer;

/// <summary>Where words begin and end, and how many there are.</summary>
internal static class WriterWords
{
    /// <summary>
    /// Counts the words and the characters of a text. A word is what stands between two spaces or dashes
    /// and has a letter or a number in it, so "don't", "well-known" and "3.14" are one each, "yes—no" is
    /// two, and a dash or an ampersand by itself is none.
    /// </summary>
    /// <remarks>
    /// Chinese and Japanese put no spaces between words, and every character counts as one, as other word
    /// processors have it. Thai, Lao, Khmer and Burmese put none there either, and there it takes a
    /// dictionary to tell. What stands between two spaces counts as one in those, unless the text says
    /// where its words end with zero-width spaces.
    /// </remarks>
    public static WriterCounts Count(ReadOnlySpan<char> text)
    {
        int words = 0;
        int characters = 0;
        bool isInWord = false;
        while (!text.IsEmpty)
        {
            // Up to here there are no marks and no halves, so that one letter is one character.
            const char simple = '\u0300';
            bool isSimple = text[0] < simple && (text.Length == 1 || text[1] < simple);
            Rune.DecodeFromUtf16(text, out Rune rune, out _);
            text = text[(isSimple ? 1 : StringInfo.GetNextTextElementLength(text))..];

            if (Rune.IsWhiteSpace(rune) || IsDash(rune) || rune.Value is ZeroWidthSpace or InlineImage.Placeholder)
            {
                isInWord = false;
                if (!IsEndOfLine(rune) && rune.Value is not (ZeroWidthSpace or InlineImage.Placeholder))
                    characters++;
                continue;
            }

            // A place where a word may be broken, or a sign for the direction of writing. Nobody sees those.
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control)
                continue;

            characters++;
            if (!Rune.IsLetter(rune) && !Rune.IsNumber(rune))
                continue;
            bool isOwnWord = IsIdeographic(rune);
            if (isOwnWord || !isInWord)
                words++;
            isInWord = !isOwnWord;
        }

        return new WriterCounts(words, characters);
    }

    private const int ZeroWidthSpace = 0x200B;

    /// <summary>A dash that stands between words. A hyphen joins them, and a figure dash the parts of a number.</summary>
    private static bool IsDash(Rune character) => character.Value is 0x2013 or 0x2014 or 0x2015 or 0x2E3A or 0x2E3B;

    private static bool IsEndOfLine(Rune character) => character.Value is >= 0x0A and <= 0x0D or 0x85 or 0x2028 or 0x2029;

    /// <summary>
    /// The word at a place of a text, for somebody who points at it: also where that is the end of the word, and with
    /// the apostrophe in it. Start and end are the same where there is none.
    /// </summary>
    public static (int Start, int End) At(string text, int index)
    {
        int end = index;
        if (index < text.Length && IsPart(index))
        {
            end++;
            while (end < text.Length && IsInside(end))
                end++;
        }

        int start = index;
        if (index > 0 && IsPart(index - 1) && (end == index || IsInside(index)))
        {
            start--;
            while (start > 0 && IsInside(start))
                start--;
        }

        return (start, end);

        bool IsPart(int at) => char.IsLetterOrDigit(text, at) || char.IsSurrogate(text[at]) || text[at] == '_' || IsApostrophe(at);

        bool IsInside(int at) => char.IsLowSurrogate(text[at]) || !IsEdge(text, at) || IsApostrophe(at) || IsApostrophe(at - 1);

        bool IsApostrophe(int at) => text[at] is '\'' or '\u2019' && at > 0 && at + 1 < text.Length &&
            char.IsLetter(text[at - 1]) && char.IsLetter(text[at + 1]);
    }

    /// <summary>
    /// Whether a word can begin or end between the two characters at <paramref name="index"/>. It can
    /// unless a letter, a digit, a mark or an underscore is on both sides. An apostrophe and a hyphen
    /// are edges, so that looking for "harbour" as a whole word finds "harbour's" as well.
    /// </summary>
    /// <remarks>
    /// Chinese and Japanese are written without spaces, and every character there can begin a word.
    /// Taking them for letters like any others would find a word only where a sentence ends.
    /// </remarks>
    public static bool IsEdge(ReadOnlySpan<char> text, int index)
    {
        if (index <= 0 || index >= text.Length)
            return true;

        Rune.DecodeLastFromUtf16(text[..index], out Rune before, out _);
        Rune.DecodeFromUtf16(text[index..], out Rune after, out _);
        if (!IsPart(before) || !IsPart(after))
            return true;

        // A mark belongs to whatever it is written on.
        return !IsMark(after) && (IsIdeographic(before) || IsIdeographic(after));
    }

    /// <summary>Whether a character is part of a word rather than between two.</summary>
    public static bool IsPart(Rune character) => Rune.IsLetterOrDigit(character) || IsMark(character) ||
        Rune.GetUnicodeCategory(character) == UnicodeCategory.ConnectorPunctuation;

    /// <summary>Whether a character is a word, or a syllable of one, in a script that puts no spaces between them.</summary>
    public static bool IsIdeographic(Rune character) => character.Value is
        >= 0x2E80 and <= 0x2FDF or      // radicals
        >= 0x3005 and <= 0x3007 or      // iteration mark, closing mark, zero
        >= 0x3021 and <= 0x3029 or
        >= 0x3041 and <= 0x309F or      // hiragana
        >= 0x30A1 and <= 0x30FA or      // katakana
        >= 0x30FC and <= 0x30FF or
        >= 0x3105 and <= 0x312F or      // bopomofo
        >= 0x31F0 and <= 0x31FF or
        >= 0x3400 and <= 0x4DBF or      // Han
        >= 0x4E00 and <= 0x9FFF or
        >= 0xF900 and <= 0xFAFF or
        >= 0xFF66 and <= 0xFF9F or      // half-width katakana
        >= 0x20000 and <= 0x3FFFF;      // Han beyond the first plane

    private static bool IsMark(Rune character) => Rune.GetUnicodeCategory(character) is
        UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;
}
