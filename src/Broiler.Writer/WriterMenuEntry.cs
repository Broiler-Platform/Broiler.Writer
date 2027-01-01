using System;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.Menu;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>
/// One line of a menu, or one title on the menu bar. It is drawn in columns: a mark for what is on, the
/// words, the keys that do the same, and an arrow where more entries follow.
/// </summary>
/// <remarks>
/// The menu itself deals with the mouse and the keyboard. This is an element of its own for the sake of a
/// screen reader, which only knows elements: it finds each entry with its name and its state, can press it,
/// and follows the keyboard, which really goes from one to the next.
/// </remarks>
internal sealed class WriterMenuEntry : UiButton, IUiExpandable
{
    private const double MarkColumn = 28;
    private const double KeysGap = 28;
    private const double ArrowColumn = 22;
    private const double Edge = 12;
    private const double MarkExtent = 14;
    private const double ArrowExtent = 12;

    private readonly BFontStyle _font;
    private readonly bool _isTitle;
    private readonly Func<WriterMenuEntry, bool, bool> _expand;
    private bool _isHighlighted;
    private bool _isPointedAt;
    private bool _isExpanded;
    private bool? _isOn;

    /// <param name="isTitle">Whether this is on the menu bar, and not on one of its menus.</param>
    /// <param name="showsKeys">Whether there is a keyboard the keys of a command are any use on.</param>
    /// <param name="expand">Shows or puts away the entries that follow this one. True when that changed anything.</param>
    public WriterMenuEntry(UiMenuItem item, BFontStyle font, bool isTitle, bool showsKeys, Func<WriterMenuEntry, bool, bool> expand)
    {
        Item = item;
        Text = item.Text;
        _font = font;
        _isTitle = isTitle;
        _expand = expand;
        Keys = showsKeys && !isTitle ? item.Accelerator ?? string.Empty : string.Empty;
        _isOn = item.IsChecked;

        // Tab goes through the window and not through a menu.
        IsTabStop = false;
    }

    public UiMenuItem Item { get; }

    /// <summary>The keys that do the same, or nothing where there are none.</summary>
    public string Keys { get; }

    public bool HasMore => Item.Children.Count > 0;

    /// <summary>Whether this is the entry that Enter chooses, or the title whose menu is open.</summary>
    public bool IsHighlighted
    {
        get => _isHighlighted;
        set => SetAndInvalidate(ref _isHighlighted, value, UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>Whether the mouse is over a title whose menu is closed.</summary>
    public bool IsPointedAt
    {
        get => _isPointedAt;
        set => SetAndInvalidate(ref _isPointedAt, value, UiInvalidationKind.Render);
    }

    /// <summary>Whether the entries that follow this one are shown.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetAndInvalidate(ref _isExpanded, value, UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>Whether what the entry turns on is on: for everything, for nothing, or for some of it, which is null.</summary>
    public bool? IsOn
    {
        get => _isOn;
        set => SetAndInvalidate(ref _isOn, value, UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>The width of the words, which begin in the same place on every line.</summary>
    public double LabelWidth => Math.Ceiling(BTextMeasurer.MeasureAdvance(Text, _font));

    public double KeysWidth => Keys.Length == 0 ? 0 : Math.Ceiling(BTextMeasurer.MeasureAdvance(Keys, _font));

    /// <summary>Where the column of the keys begins in a menu, whose longest words are to fit in front of it.</summary>
    public double KeysColumn { get; set; }

    /// <summary>How wide a menu has to be for its longest words, its longest keys and an arrow if it has any.</summary>
    public static double WidthFor(double label, double keys, bool hasArrows) =>
        MarkColumn + label + (keys > 0 ? KeysGap + keys : 0) + (hasArrows ? ArrowColumn : Edge);

    /// <summary>Where the keys begin in a menu with words of some width.</summary>
    public static double KeysColumnFor(double label) => MarkColumn + label + KeysGap;

    bool IUiExpandable.IsExpanded => IsExpanded;

    bool IUiExpandable.Expand() => HasMore && !IsExpanded && _expand(this, true);

    bool IUiExpandable.Collapse() => IsExpanded && _expand(this, false);

    protected override void RenderCore(UiRenderContext context)
    {
        BRenderList list = context.RenderList;
        BColor ink = IsEnabled ? WriterPalette.Title : WriterPalette.Disabled;
        if (_isHighlighted || _isPointedAt)
        {
            StandardControlPaint.FillRounded(list, StandardControlPaint.Inset(Bounds, _isTitle ? 2 : 1),
                _isHighlighted ? WriterPalette.MenuSelected : WriterPalette.ToolbarHover, 4);
        }

        double top = Bounds.Top + Math.Max(0, (Bounds.Height - BTextMeasurer.GetLineHeight(_font)) / 2);
        if (_isTitle)
        {
            Draw(Text, Bounds.Left + Math.Max(0, (Bounds.Width - LabelWidth) / 2), ink);
            return;
        }

        if (Item.IsCheckable && _isOn != false)
        {
            BRect mark = Square(Bounds.Left + ((MarkColumn - MarkExtent) / 2), MarkExtent);
            if (_isOn == true)
                WriterIcons.Check(list, mark, ink);
            else
                WriterIcons.PartlyChecked(list, mark, ink);
        }

        Draw(Text, Bounds.Left + MarkColumn, ink);

        // Quieter than the words. Somebody who is looking for a command reads those.
        Draw(Keys, Bounds.Left + KeysColumn, IsEnabled ? WriterPalette.Muted : WriterPalette.Disabled);
        if (HasMore)
            WriterIcons.NextPage(list, Square(Bounds.Right - Edge - (ArrowExtent / 2), ArrowExtent), ink);

        void Draw(string text, double left, BColor color)
        {
            if (text.Length > 0)
                StandardControlPaint.DrawText(list, text, _font, color, new BPoint(left, top), context.Host.Scale);
        }

        BRect Square(double left, double extent) => new(left, Bounds.Top + ((Bounds.Height - extent) / 2), extent, extent);
    }

    protected override UiSemanticNode GetSemanticNodeCore()
    {
        UiSemanticState state = CreateSemanticState();
        if (_isHighlighted)
            state |= UiSemanticState.Selected;
        if (Item.IsCheckable && _isOn != false)
            state |= _isOn == true ? UiSemanticState.Checked : UiSemanticState.Indeterminate;
        if (HasMore)
            state |= _isExpanded ? UiSemanticState.Expanded : UiSemanticState.Collapsed;
        return base.GetSemanticNodeCore() with
        {
            Role = UiSemanticRole.MenuItem,
            Name = WriterAccessibleNames.Of(Item, _isOn, Keys),
            State = state,
        };
    }
}
