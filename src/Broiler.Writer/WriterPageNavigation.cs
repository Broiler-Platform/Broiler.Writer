using System;
using System.Globalization;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer;

/// <summary>The buttons that turn the page, and which page is shown.</summary>
/// <remarks>
/// Short of width the buttons show arrows in place of their words, and the page only its numbers.
/// All three keep their names, which is what a screen reader says.
/// </remarks>
internal sealed class WriterPageNavigation : UiElement
{
    private const double ArrowWidth = 32;
    private const double ButtonPadding = 10;
    private const double ButtonGap = 4;
    private const double CaptionGap = 8;

    private readonly StandardButton _previous;
    private readonly StandardButton _next;
    private readonly StandardLabel _caption;
    private int _page;
    private int _count;

    public WriterPageNavigation(StandardButton previous, StandardButton next)
    {
        _previous = previous;
        _next = next;
        _previous.AccessibleName = _previous.ToolTipText = "Previous page";
        _next.AccessibleName = _next.ToolTipText = "Next page";
        _caption = new StandardLabel { Font = new BFontStyle("Segoe UI", 13), Foreground = WriterPalette.Muted };
        AddChild(previous);
        AddChild(next);
        AddChild(_caption);
    }

    /// <summary>The width with the buttons' words.</summary>
    public double FullWidth => WidthOf(_previous) + ButtonGap + WidthOf(_next) + CaptionGap + CaptionWidth(arrows: false);

    /// <summary>The width with arrows in their place.</summary>
    public double CompactWidth => (2 * ArrowWidth) + ButtonGap + CaptionGap + CaptionWidth(arrows: true);

    /// <summary>Whether there is no page to turn to, and with that nothing here to know.</summary>
    public bool IsRedundant => _count <= 1;

    /// <summary>Says which page is shown, counted from one.</summary>
    public void Show(int page, int count)
    {
        if (_page == page && _count == count)
            return;

        _page = page;
        _count = count;
        _caption.Text = _caption.AccessibleName = Describe(page, count);
        Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange);
    }

    protected override BSize MeasureCore(BSize availableSize)
    {
        // A hair under is a rounding error and not a lack of room.
        bool arrows = availableSize.Width < FullWidth - 0.01;
        _previous.IconPainter = arrows ? WriterIcons.PreviousPage : null;
        _next.IconPainter = arrows ? WriterIcons.NextPage : null;
        _caption.Text = Caption(_page, arrows);
        _previous.Measure(new BSize(ButtonWidth(_previous), availableSize.Height));
        _next.Measure(new BSize(ButtonWidth(_next), availableSize.Height));
        _caption.Measure(new BSize(CaptionWidth(arrows), availableSize.Height));
        return new BSize(Math.Min(arrows ? CompactWidth : FullWidth, availableSize.Width), availableSize.Height);
    }

    protected override void ArrangeCore(BRect bounds)
    {
        double left = bounds.Left;
        Place(_previous, ButtonWidth(_previous), ButtonGap);
        Place(_next, ButtonWidth(_next), CaptionGap);
        Place(_caption, Math.Max(0, bounds.Right - left), 0);

        void Place(UiElement element, double width, double gap)
        {
            element.Arrange(new BRect(left, bounds.Top, width, bounds.Height));
            left += width + gap;
        }
    }

    // As wide as the last page's number, so that turning the pages moves nothing.
    private double CaptionWidth(bool arrows) => Math.Ceiling(BTextMeasurer.MeasureAdvance(Caption(_count, arrows), _caption.Font));

    private string Caption(int page, bool arrows) => arrows
        ? string.Create(CultureInfo.InvariantCulture, $"{page} / {_count}")
        : Describe(page, _count);

    private static double ButtonWidth(StandardButton button) => button.IconPainter is null ? WidthOf(button) : ArrowWidth;

    private static double WidthOf(StandardButton button) =>
        BTextMeasurer.Measure(button.Text, button.Font).Size.Width + (2 * ButtonPadding);

    private static string Describe(int page, int count) =>
        string.Create(CultureInfo.InvariantCulture, $"Page {page} of {count}");
}
