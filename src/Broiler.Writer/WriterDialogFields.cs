using System;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer;

/// <summary>A dialog's labels and fields above its buttons, with every label shown to its end.</summary>
/// <remarks>
/// Many of these labels say what may be typed in the field below them, so one that is cut off hides
/// the choices themselves. A label takes as many lines as it needs, and the buttons as many rows.
/// It also names its field to a screen reader, which otherwise reads out only what is in it.
/// </remarks>
internal sealed class WriterDialogFields : UiElement
{
    private const double RowHeight = 30;
    private const double RowGap = 4;
    private const double LabelPadding = 8;
    private const double SmallestField = 22;

    private readonly UiElement[] _rows;
    private readonly UiElement? _stretchRow;
    private readonly WriterActionRows _actions;

    /// <param name="rows">The labels and the fields, from the top.</param>
    /// <param name="buttons">The buttons, in reading order.</param>
    /// <param name="stretchRow">The row that takes the height nothing else needs.</param>
    public WriterDialogFields(UiElement[] rows, StandardButton[] buttons, UiElement? stretchRow = null)
    {
        _rows = rows;
        _stretchRow = stretchRow;
        _actions = new WriterActionRows([], buttons);
        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] is StandardLabel label)
            {
                label.Wrapping = UiTextWrapping.Wrap;
                if (i + 1 < rows.Length && rows[i + 1] is not StandardLabel)
                    label.Target = rows[i + 1];
            }

            AddChild(rows[i]);
        }

        foreach (StandardButton button in buttons)
            AddChild(button);
    }

    /// <summary>The height at which every line has all the room it wants at <paramref name="width"/>.</summary>
    public double HeightFor(double width) =>
        _rows.Sum(row => WantedHeight(row, width) + RowGap) + _actions.HeightFor(width);

    protected override BSize MeasureCore(BSize availableSize)
    {
        double[] heights = RowHeights(availableSize);
        for (int i = 0; i < _rows.Length; i++)
            _rows[i].Measure(new BSize(availableSize.Width, heights[i]));
        _actions.Measure(availableSize.Width);
        return availableSize;
    }

    protected override void ArrangeCore(BRect finalRect)
    {
        double[] heights = RowHeights(finalRect.Size);
        double top = finalRect.Top;
        for (int i = 0; i < _rows.Length; i++)
        {
            _rows[i].Arrange(new BRect(finalRect.Left, top, finalRect.Width, heights[i]));
            top += heights[i] + RowGap;
        }

        double buttons = _actions.HeightFor(finalRect.Width);
        _actions.Arrange(new BRect(finalRect.Left, finalRect.Bottom - buttons, finalRect.Width, buttons));
    }

    /// <summary>
    /// What each row gets. Short of height, every row gives up the space around its text before
    /// any of them loses a part of the text.
    /// </summary>
    private double[] RowHeights(BSize size)
    {
        double[] wanted = [.. _rows.Select(row => WantedHeight(row, size.Width))];
        double[] needed = [.. _rows.Select(row => NeededHeight(row, size.Width))];
        double room = Math.Max(0, size.Height - _actions.HeightFor(size.Width) - (RowGap * _rows.Length));
        if (room >= wanted.Sum())
        {
            int stretch = _stretchRow is null ? -1 : Array.IndexOf(_rows, _stretchRow);
            if (stretch >= 0)
                wanted[stretch] += room - wanted.Sum();
            return wanted;
        }

        double least = needed.Sum();
        if (room <= least)
            return [.. needed.Select(height => height * room / least)];

        double share = (room - least) / (wanted.Sum() - least);
        return [.. wanted.Zip(needed, (most, height) => height + ((most - height) * share))];
    }

    private static double WantedHeight(UiElement row, double width) => row is StandardLabel
        ? Math.Max(RowHeight, NeededHeight(row, width) + LabelPadding)
        : RowHeight;

    private static double NeededHeight(UiElement row, double width) => row is StandardLabel label
        ? label.Measure(new BSize(width, double.PositiveInfinity)).Height
        : SmallestField;
}
