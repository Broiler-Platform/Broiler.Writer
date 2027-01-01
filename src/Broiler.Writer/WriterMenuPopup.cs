using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Menu;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>The entries that one title, or one entry with more behind it, drops down.</summary>
/// <remarks>
/// One that is taller than the window scrolls. Those of Format and Table are, in a window 511 pixels high.
/// They used to be laid over the menu bar there and still ran out at the bottom, so that "Table properties"
/// was nowhere to be clicked.
/// </remarks>
internal sealed class WriterMenuPopup : UiElement
{
    private const double Padding = 4;
    private const double SeparatorHeight = 9;
    private const double ArrowHeight = 20;
    private const double MinimumWidth = 190;

    /// <summary>What is kept free between a menu and the edge of the window.</summary>
    public const double Margin = 4;

    private readonly List<(WriterMenuEntry? Entry, double Top, double Height)> _rows = [];
    private double _scroll;

    public WriterMenuPopup(UiMenuItem parent, BFontStyle font, double rowHeight, bool showsKeys,
        Func<UiMenuItem, (bool IsEnabled, bool? IsOn)> stateOf, Func<WriterMenuEntry, bool, bool> expand, Action<WriterMenuEntry> pressed)
    {
        Item = parent;
        RowHeight = rowHeight;
        double top = Padding;
        foreach (UiMenuItem item in parent.Children)
        {
            WriterMenuEntry? entry = null;
            if (!item.IsSeparator)
            {
                entry = new WriterMenuEntry(item, font, isTitle: false, showsKeys, expand);
                (entry.IsEnabled, entry.IsOn) = stateOf(item);
                entry.Clicked += (_, _) => pressed(entry);
                AddChild(entry);
            }

            double height = entry is null ? SeparatorHeight : rowHeight;
            _rows.Add((entry, top, height));
            top += height;
        }

        WriterMenuEntry[] entries = [.. Entries];
        double label = entries.Select(entry => entry.LabelWidth).DefaultIfEmpty(0).Max();
        double keys = entries.Select(entry => entry.KeysWidth).DefaultIfEmpty(0).Max();
        foreach (WriterMenuEntry entry in entries)
            entry.KeysColumn = WriterMenuEntry.KeysColumnFor(label);
        Wanted = new BSize(Math.Max(MinimumWidth, WriterMenuEntry.WidthFor(label, keys, entries.Any(entry => entry.HasMore)) + (2 * Padding)), top + Padding);
    }

    /// <summary>What these entries belong to.</summary>
    public UiMenuItem Item { get; }

    /// <summary>Whether the menu this is the whole of says what it is, which need not be said twice.</summary>
    public bool IsSaidByMenu { get; init; }

    public double RowHeight { get; }

    /// <summary>The size that shows every entry whole.</summary>
    public BSize Wanted { get; }

    public IEnumerable<WriterMenuEntry> Entries => _rows.Select(row => row.Entry).OfType<WriterMenuEntry>();

    /// <summary>Whether there are more entries than can be seen.</summary>
    public bool IsScrollable => Bounds.Height < Wanted.Height - 0.5;

    private double LastScroll => Math.Max(0, Wanted.Height - Bounds.Height);

    private bool HasMoreAbove => _scroll > 0.5;

    private bool HasMoreBelow => _scroll < LastScroll - 0.5;

    /// <summary>The entry of an item's place among its siblings, which counts the lines between them. Null for such a line.</summary>
    public WriterMenuEntry? EntryAt(int index) => (uint)index < (uint)_rows.Count ? _rows[index].Entry : null;

    /// <summary>The place of the entry that can be seen at a point, or -1.</summary>
    public int IndexAt(BPoint point)
    {
        if (!Bounds.Contains(point) || ArrowAt(point) != 0)
            return -1;
        double y = point.Y - Bounds.Top + _scroll;
        return _rows.FindIndex(row => row.Entry is not null && y >= row.Top && y < row.Top + row.Height);
    }

    /// <summary>Which of the two arrows is at a point: -1 for the one to what is above, 1 for what is below, 0 for none.</summary>
    public int ArrowAt(BPoint point) => !Bounds.Contains(point) ? 0
        : HasMoreAbove && point.Y < Bounds.Top + ArrowHeight ? -1
        : HasMoreBelow && point.Y >= Bounds.Bottom - ArrowHeight ? 1 : 0;

    /// <summary>Puts the menu somewhere, and every entry in it.</summary>
    public void Place(BRect bounds)
    {
        Measure(new BSize(bounds.Width, bounds.Height));
        Arrange(bounds);
    }

    public void ScrollBy(double distance)
    {
        double scroll = Math.Clamp(_scroll + distance, 0, LastScroll);
        if (scroll == _scroll)
            return;
        _scroll = scroll;
        PlaceRows(Bounds);
        Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>Moves on by what can be seen, less a line to hold on to.</summary>
    public void Page(int direction) => ScrollBy(direction * Math.Max(RowHeight, Bounds.Height - (2 * ArrowHeight) - RowHeight));

    /// <summary>Scrolls no further than it takes to show an entry clear of the arrows.</summary>
    public void Reveal(int index)
    {
        if (!IsScrollable || (uint)index >= (uint)_rows.Count)
            return;

        (_, double top, double height) = _rows[index];
        double first = index == 0 ? 0 : top - ArrowHeight;
        double last = index == _rows.Count - 1 ? Wanted.Height : top + height + ArrowHeight;
        if (first < _scroll)
            ScrollBy(first - _scroll);
        else if (last > _scroll + Bounds.Height)
            ScrollBy(last - _scroll - Bounds.Height);
    }

    protected override void ArrangeCore(BRect finalRect)
    {
        _scroll = Math.Clamp(_scroll, 0, Math.Max(0, Wanted.Height - finalRect.Height));
        PlaceRows(finalRect);
    }

    private void PlaceRows(BRect bounds)
    {
        foreach ((WriterMenuEntry? entry, double top, double height) in _rows)
            entry?.Arrange(new BRect(bounds.Left + Padding, bounds.Top + top - _scroll, Math.Max(0, bounds.Width - (2 * Padding)), height));
    }

    protected override void RenderCore(UiRenderContext context)
    {
        BRenderList list = context.RenderList;
        StandardControlPaint.FillRounded(list, Bounds, WriterPalette.MenuPopup, 6);
        list.PushClip(new BRect(Bounds.Left, Bounds.Top + 1, Bounds.Width, Math.Max(0, Bounds.Height - 2)));
        foreach ((WriterMenuEntry? entry, double top, double height) in _rows)
        {
            double y = Bounds.Top + top - _scroll;
            if (y + height <= Bounds.Top || y >= Bounds.Bottom)
                continue;
            if (entry is not null)
                entry.Render(context);
            else
                list.FillRect(new BRect(Bounds.Left + 10, Math.Floor(y + (height / 2)), Math.Max(0, Bounds.Width - 20), 1), WriterPalette.MenuRule);
        }

        if (HasMoreAbove)
            Arrow(Bounds.Top + 1, isUp: true);
        if (HasMoreBelow)
            Arrow(Bounds.Bottom - ArrowHeight - 1, isUp: false);
        list.PopClip();
        StandardControlPaint.StrokeRounded(list, Bounds, WriterPalette.EditorBorder, 6, 1);

        void Arrow(double top, bool isUp)
        {
            list.FillRect(new BRect(Bounds.Left + 1, top, Math.Max(0, Bounds.Width - 2), ArrowHeight), WriterPalette.MenuPopup);
            double middle = Bounds.Left + (Bounds.Width / 2);
            double y = top + (ArrowHeight / 2);
            double tip = isUp ? -3 : 3;
            list.FillTriangle(new BPoint(middle - 5, y - tip), new BPoint(middle + 5, y - tip), new BPoint(middle, y + tip), WriterPalette.Muted);
        }
    }

    protected override UiSemanticNode GetSemanticNodeCore() => base.GetSemanticNodeCore() with
    {
        Role = IsSaidByMenu ? UiSemanticRole.Generic : UiSemanticRole.Menu,
        Name = IsSaidByMenu ? string.Empty : Item.Text,
        State = UiSemanticState.Visible | UiSemanticState.Enabled,
    };
}
