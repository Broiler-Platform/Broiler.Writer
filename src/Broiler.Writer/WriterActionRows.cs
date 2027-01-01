using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;

namespace Broiler.Writer;

/// <summary>
/// Lays out a dialog's buttons at the width their labels need, over as many rows as that takes.
/// </summary>
/// <remarks>
/// A row used to be divided evenly, so in a narrow window the longest label lost its end while the
/// shortest still had room to spare, and a wider font did the same in a window of any size. Here no
/// button is narrower than its label, and one with no room beside the others starts another row.
/// </remarks>
internal sealed class WriterActionRows
{
    private const double MinimumRowHeight = 30;
    private const double PaddingY = 5;

    private readonly StandardButton[] _actions;
    private readonly StandardButton[] _closing;
    private readonly Dictionary<StandardButton, string[]> _otherLabels = [];

    /// <param name="actions">The buttons that leave the dialog open, from the left.</param>
    /// <param name="closing">The buttons that end it, at the right of the last row.</param>
    public WriterActionRows(StandardButton[] actions, StandardButton[] closing)
    {
        _actions = actions;
        _closing = closing;
    }

    /// <summary>The space between two buttons, beside and below each other.</summary>
    public double Gap { get; init; } = 6;

    /// <summary>How high a row is at least. It grows with the font.</summary>
    public double RowHeight { get; init; } = MinimumRowHeight;

    /// <summary>
    /// Names the labels a button takes while the dialog is open. It is as wide as the widest of
    /// them from the start, so that pressing one button never moves the others.
    /// </summary>
    public void Reserve(StandardButton button, params string[] otherLabels) => _otherLabels[button] = otherLabels;

    /// <summary>The width at which every button fits on one row.</summary>
    public double SingleRowWidth => WidthOf([.. Shown(_actions), .. Shown(_closing)]);

    /// <summary>The height the rows take at <paramref name="width"/>, and nothing when no button is shown.</summary>
    public double HeightFor(double width)
    {
        List<Placement> placed = Place(width);
        return placed.Count == 0 ? 0 : ((placed[^1].Row + 1) * (Height + Gap)) - Gap;
    }

    /// <summary>Measures every button for the place it gets at <paramref name="width"/>.</summary>
    public void Measure(double width)
    {
        foreach (Placement place in Place(width))
            place.Button.Measure(new BSize(place.Width, Height));
    }

    /// <summary>Puts the rows at the top of <paramref name="bounds"/>.</summary>
    public void Arrange(BRect bounds)
    {
        double height = Height;
        foreach (Placement place in Place(bounds.Width))
        {
            place.Button.Arrange(new BRect(bounds.Left + place.Left,
                bounds.Top + (place.Row * (height + Gap)), place.Width, height));
        }
    }

    private double Height => Math.Max(RowHeight, _actions.Concat(_closing)
        .Select(button => BTextMeasurer.GetLineHeight(button.Font) + (2 * PaddingY))
        .DefaultIfEmpty(0).Max());

    private List<Placement> Place(double width)
    {
        var placed = new List<Placement>();
        int row = 0;
        double left = 0;
        foreach (StandardButton button in Shown(_actions))
        {
            double needed = Math.Min(WidthOf(button), width);
            if (left > 0 && left + needed > width)
            {
                row++;
                left = 0;
            }

            placed.Add(new Placement(button, row, left, needed));
            left += needed + Gap;
        }

        // The way out is always in the corner people look for it in. It shares the last row when
        // all of it fits there, and has rows of its own otherwise.
        StandardButton[] closing = [.. Shown(_closing)];
        if (left > 0 && left + WidthOf(closing) > width)
            row++;

        for (int first = 0; first < closing.Length;)
        {
            int count = 1;
            while (first + count < closing.Length && WidthOf(closing[first..(first + count + 1)]) <= width)
                count++;

            left = Math.Max(0, width - WidthOf(closing[first..(first + count)]));
            foreach (StandardButton button in closing[first..(first + count)])
            {
                double needed = Math.Min(WidthOf(button), width);
                placed.Add(new Placement(button, row, left, needed));
                left += needed + Gap;
            }

            first += count;
            row++;
        }

        return placed;
    }

    private double WidthOf(StandardButton[] buttons) =>
        buttons.Sum(WidthOf) + (Gap * Math.Max(0, buttons.Length - 1));

    private double WidthOf(StandardButton button)
    {
        double content = button.IconPainter is null
            ? _otherLabels.GetValueOrDefault(button, []).Append(button.Text)
                .Max(label => BTextMeasurer.Measure(label, button.Font).Size.Width)
            : button.IconExtent;
        return Math.Max(button.PreferredSize.Width, content + (2 * button.PaddingX));
    }

    private static IEnumerable<StandardButton> Shown(StandardButton[] buttons) =>
        buttons.Where(button => button.Visibility == UiVisibility.Visible);

    private readonly record struct Placement(StandardButton Button, int Row, double Left, double Width);
}
