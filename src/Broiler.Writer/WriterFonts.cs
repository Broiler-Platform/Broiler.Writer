using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Text;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

/// <summary>
/// The fonts and the sizes there are to choose from, what somebody means who types one, and what text has
/// that states neither.
/// </summary>
internal static class WriterFonts
{
    /// <summary>The smallest and the largest size in points, which are the editor's and the Font dialog's.</summary>
    public const double SmallestSize = 1;

    public const double LargestSize = 512;

    /// <summary>The font of a document that names none.</summary>
    private const string DefaultFamily = "Segoe UI";

    /// <summary>Windows 11 and every Windows, then what the usual Linux systems and Android have.</summary>
    private static readonly string[] Monospaced =
        ["Cascadia Mono", "Consolas", "Liberation Mono", "DejaVu Sans Mono", "Noto Sans Mono", "Ubuntu Mono", "Droid Sans Mono", "Courier New"];

    private static readonly double[] UsualSizes = [8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72];

    private static IReadOnlyList<string>? _families;

    /// <summary>
    /// The font of a style. The pages and the printer go by the document where a style names none, so
    /// that is what is said of it too.
    /// </summary>
    public static string FamilyOf(RichTextDocument document, InlineStyle style) =>
        !string.IsNullOrWhiteSpace(style.FontFamily) ? style.FontFamily : document.StyleDefaults.FontFamily ?? DefaultFamily;

    /// <summary>The size of a style in points, or the document's where it states none.</summary>
    public static double SizeOf(RichTextDocument document, InlineStyle style) =>
        style.FontSize is > 0 ? style.FontSize.Value : document.StyleDefaults.FontSizePoints;

    /// <summary>Lets a font dialog begin with what is selected, or with what is at the caret.</summary>
    /// <remarks>
    /// The editor answers for the letter before the caret. Somebody who has selected a word from its end back to its
    /// beginning got the font of the word in front of it, and with OK the word had that font.
    /// </remarks>
    public static void Show(StandardFontDialog dialog, UiRichEdit editor)
    {
        InlineStyle style = WriterFormatting.FirstOf(editor);
        dialog.SelectedFont = new BFontStyle(FamilyOf(editor.Document, style), SizeOf(editor.Document, style),
            style.Bold ? BFontWeight.Bold : BFontWeight.Normal, style.Italic ? BFontSlant.Italic : BFontSlant.Normal);
        dialog.Underline = style.Underline;
        dialog.Strikethrough = style.Strikethrough;
    }

    /// <summary>
    /// Shows text that states no font and no size in the document's own, as the pages do. Without that, the
    /// continuous view had a size of its own for it, and choosing 12 for text said to be 12 changed it.
    /// </summary>
    public static void FollowDocument(StandardRichEdit editor)
    {
        RichTextDocument document = editor.Document;
        var font = new BFontStyle(FamilyOf(document, InlineStyle.Default),
            BFontStyle.PointsToPixels(SizeOf(document, InlineStyle.Default)));
        if (editor.Font != font)
            editor.Font = font;
    }

    public static string DescribeSize(double points) => points.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>A font in which every letter is as wide as every other, for what is counted in letters.</summary>
    /// <remarks>
    /// It is measured and not looked up, because a font that is missing is answered with one that is there, whose
    /// letters have widths of their own. That is also why it is asked for with every layout: before the first
    /// frame Windows does not measure with the fonts it draws with.
    /// </remarks>
    public static BFontStyle OneWidth(double size) => OneWidth(size, BTextMeasurer.MeasureAdvance, () => Families(null));

    /// <param name="measure">How wide a text is in a font.</param>
    /// <param name="installed">The names of all fonts, for a machine that has none of the usual ones.</param>
    internal static BFontStyle OneWidth(double size, Func<string, BFontStyle, double> measure, Func<IEnumerable<string>> installed)
    {
        string? family = Monospaced.FirstOrDefault(IsOneWidth) ??
            installed().FirstOrDefault(name => name.Contains("Mono", StringComparison.OrdinalIgnoreCase) && IsOneWidth(name));
        return new BFontStyle(family ?? "monospace", size);

        bool IsOneWidth(string name)
        {
            var font = new BFontStyle(name, 100);
            BFontStyle bold = font with { Weight = BFontWeight.SemiBold };
            double width = measure("M", font);
            return Math.Abs(measure("i", font) - width) < 0.5 && Math.Abs(measure("M", bold) - width) < 0.5 && Math.Abs(measure("i", bold) - width) < 0.5;
        }
    }

    /// <summary>The fonts of the Font dialog, and <paramref name="current"/> if it is not one of them.</summary>
    public static IReadOnlyList<string> Families(string? current)
    {
        if (_families is null)
        {
            using var dialog = new StandardFontDialog();
            _families = [.. dialog.FontFamilies];
        }

        return current is null || _families.Contains(current, StringComparer.OrdinalIgnoreCase) ? _families
            : [current, .. _families];
    }

    /// <summary>The usual sizes, with <paramref name="current"/> in its place among them if it is not one.</summary>
    public static IReadOnlyList<string> Sizes(double? current) =>
        [.. UsualSizes.Concat(current is { } own ? [own] : []).Distinct().Order().Select(DescribeSize)];

    /// <summary>The font somebody means: the one of that name, or else the first that begins like that. Null for none.</summary>
    public static string? ReadFamily(string typed, IReadOnlyList<string> families)
    {
        typed = typed.Trim();
        return typed.Length == 0 ? null
            : families.FirstOrDefault(family => family.Equals(typed, StringComparison.OrdinalIgnoreCase)) ??
                families.FirstOrDefault(family => family.StartsWith(typed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The size somebody means, with a point or a comma in it and "pt" behind it or not. Null when it is no
    /// number or none there can be.
    /// </summary>
    /// <remarks>
    /// It comes to half a point, because a document file has no finer ones. 10.3 would be 10.5 when the file
    /// is opened again, so it is 10.5 from the beginning.
    /// </remarks>
    public static double? ReadSize(string typed)
    {
        typed = typed.Trim();
        if (typed.EndsWith("pt", StringComparison.OrdinalIgnoreCase))
            typed = typed[..^2].TrimEnd();
        return double.TryParse(typed.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double size) &&
            size is >= SmallestSize and <= LargestSize ? Math.Round(size * 2, MidpointRounding.AwayFromZero) / 2 : null;
    }
}
