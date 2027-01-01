using System;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI.Button.Standard;

namespace Broiler.Writer;

/// <summary>
/// The buttons around the page that are needed now and then: words without a frame until they are
/// pointed at, so that they can be found and do not compete with the text.
/// </summary>
internal static class WriterQuietButton
{
    private const double Padding = 8;

    /// <param name="text">What it says.</param>
    /// <param name="name">What a screen reader calls it, where the words alone would not do.</param>
    /// <param name="toolTip">What it does and the key that does the same.</param>
    public static StandardButton Create(string text, string name, string toolTip, double height, Action clicked,
        Action<BRenderList, BRect, BColor>? icon = null)
    {
        var button = new StandardButton
        {
            Text = text,
            AccessibleName = name,
            ToolTipText = toolTip,
            PreferredSize = new BSize(0, height),
            Font = new BFontStyle("Segoe UI", 13),
            PaddingX = Padding,
            PaddingY = 0,
            IconPainter = icon,
            IconExtent = 16,
            Background = BColor.Transparent,
            BorderColor = BColor.Transparent,
            Foreground = WriterPalette.Title,
            DisabledForeground = WriterPalette.Disabled,
            SecondaryHoverBackground = WriterPalette.ToolbarButtonHover,
            SecondaryPressedBackground = WriterPalette.ToolbarButtonPressed,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 4,
        };
        button.Clicked += (_, _) => clicked();
        return button;
    }

    /// <summary>As wide as its words need, or its picture.</summary>
    public static double WidthOf(StandardButton button) =>
        button.IconPainter is null ? WidthOf(button.Text, button.Font) : button.IconExtent + (2 * Padding);

    /// <summary>The same for words it does not have yet.</summary>
    public static double WidthOf(string text, BFontStyle font) =>
        Math.Ceiling(BTextMeasurer.Measure(text, font).Size.Width) + (2 * Padding);
}
