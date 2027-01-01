using System;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer;

/// <summary>The line over the Formatting Codes: what they are, and the button that puts them away.</summary>
internal sealed class WriterFormatCodesHeader : UiElement
{
    private const double Gap = 12;

    private readonly StandardLabel _title = new()
    {
        Font = new BFontStyle("Segoe UI", 12, BFontWeight.SemiBold),
        Foreground = WriterPalette.Muted,
        Trimming = UiTextTrimming.CharacterEllipsis,
    };

    private readonly StandardButton _hide;

    /// <param name="compactMode">Whether the button is pressed with a finger.</param>
    /// <param name="hide">Puts the pane away.</param>
    public WriterFormatCodesHeader(bool compactMode, Action hide)
    {
        LineHeight = compactMode ? 36 : 24;
        _hide = WriterQuietButton.Create("Hide", "Hide Formatting Codes",
            "Hide the Formatting Codes (Ctrl+Shift+F3)", LineHeight, hide);
        Title = "Formatting Codes";
        AddChild(_title);
        AddChild(_hide);
    }

    /// <summary>The height the line takes.</summary>
    public double LineHeight { get; }

    /// <summary>What the pane shows.</summary>
    public string Title
    {
        get => _title.Text;
        set => _title.Text = _title.ToolTipText = value;
    }

    protected override BSize MeasureCore(BSize availableSize)
    {
        _hide.Measure(new BSize(WriterQuietButton.WidthOf(_hide), LineHeight));
        _title.Measure(new BSize(TitleWidth(availableSize.Width), LineHeight));
        return new BSize(availableSize.Width, Math.Min(LineHeight, availableSize.Height));
    }

    protected override void ArrangeCore(BRect bounds)
    {
        double button = WriterQuietButton.WidthOf(_hide);
        double line = BTextMeasurer.GetLineHeight(_title.Font);
        _title.Arrange(new BRect(bounds.Left, bounds.Top + Math.Max(0, (bounds.Height - line) / 2), TitleWidth(bounds.Width), line));
        _hide.Arrange(new BRect(Math.Max(bounds.Left, bounds.Right - button), bounds.Top, button, bounds.Height));
    }

    private double TitleWidth(double width) => Math.Max(0, width - WriterQuietButton.WidthOf(_hide) - Gap);
}
