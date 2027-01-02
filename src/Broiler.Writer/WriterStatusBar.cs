using System;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;

namespace Broiler.Writer;

/// <summary>What the line along the bottom has to say.</summary>
/// <param name="Paragraphs">How many paragraphs the document has.</param>
/// <param name="Text">How much text is in them.</param>
/// <param name="Selected">How much of it is selected, or null when nothing is.</param>
/// <param name="Style">The formatting under the caret.</param>
/// <param name="Zoom">The size the document is read at.</param>
/// <param name="Outcome">What the last thing done came to, for as long as that holds, or what it waits for, or null.</param>
/// <param name="Fit">What the zoom follows, or null for a percentage that was chosen.</param>
internal sealed record WriterStatus(
    int Paragraphs, WriterCounts Text, WriterCounts? Selected, string Style, string Zoom, string? Outcome, string? Fit = null)
{
    private const string Separator = " · ";

    /// <summary>What is in the document.</summary>
    public string Facts => ShortFacts + Separator + Count(Paragraphs, "paragraph");

    /// <summary>The same without the part that is missed the least.</summary>
    public string ShortFacts => Words + Separator + Count(Selected?.Characters, Text.Characters, "character");

    /// <summary>How many words there are, and how many of them are selected. That is the last of it to go.</summary>
    public string Words => Count(Selected?.Words, Text.Words, "word");

    /// <summary>The state it is being worked on in.</summary>
    public string State => Style + Separator + ShortState;

    /// <summary>The same without the formatting under the caret.</summary>
    public string ShortState => Fit is null ? Zoom : Fit + Separator + Zoom;

    /// <summary>All of it, for where there is always room: a tooltip and a screen reader.</summary>
    public string Everything => ShortFacts + (Selected is null ? string.Empty : " selected") + Separator +
        Count(Paragraphs, "paragraph") + Separator + (Outcome is null ? State : Outcome + Separator + State);

    private static string Count(int? selected, int all, string noun) =>
        selected is { } part ? Number(part) + " of " + Count(all, noun) : Count(all, noun);

    private static string Count(int number, string noun) => Number(number) + " " + noun + (number == 1 ? string.Empty : "s");

    private static string Number(int number) => number.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>
/// The line along the bottom of the window: what is in the document, the page shown, what the last
/// save came to, the state the document is being worked on in, and the way back to the Formatting
/// Codes while they are put away.
/// </summary>
/// <remarks>
/// These used to be given their places first and cut to fit them afterwards, so at 651 pixels the
/// counts ran out of room beside two buttons that had no page to turn to, and on a phone the zoom
/// did. The line says less before it cuts anything: it gives up the paragraphs, the page buttons where
/// there is one page or else their words, the characters, the style and what the zoom follows. What it
/// leaves out is still in its tooltip and in what it tells a screen reader, and the codes are in the
/// View menu whatever the width.
/// </remarks>
internal sealed class WriterStatusBar : UiElement
{
    private const double Gap = 16;
    private const double LabelHeight = 22;
    private const double ButtonHeight = 30;
    private const double CodesIconWidth = 32;
    private const string CodesText = "Show codes";

    private readonly StandardLabel _facts = CreateLabel();
    private readonly StandardLabel _outcome = CreateLabel();
    private readonly StandardLabel _state = CreateLabel();
    private readonly WriterPageNavigation? _navigation;
    private readonly StandardButton _codes;
    private WriterStatus _status = new(1, default, null, string.Empty, string.Empty, null);
    private bool _offersCodes;

    /// <param name="navigation">What turns the pages, or null for an editor without any.</param>
    /// <param name="showCodes">Opens the Formatting Codes.</param>
    public WriterStatusBar(WriterPageNavigation? navigation, Action showCodes)
    {
        _navigation = navigation;
        _codes = WriterQuietButton.Create(CodesText, "Show Formatting Codes",
            "Show the Formatting Codes (Ctrl+Shift+F3)", ButtonHeight, showCodes);
        AddChild(_facts);
        if (navigation is not null)
            AddChild(navigation);
        AddChild(_outcome);
        AddChild(_state);
        AddChild(_codes);
    }

    /// <summary>
    /// Whether the Formatting Codes are put away and this is where to open them. Open, they have a
    /// button of their own to put them away with.
    /// </summary>
    public bool OffersCodes
    {
        get => _offersCodes;
        set => SetAndInvalidate(ref _offersCodes, value,
            UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    public WriterStatus Status
    {
        get => _status;
        set
        {
            if (_status == value)
                return;

            _status = value;
            Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }
    }

    /// <summary>The height the line takes, which is more while there is a button on it.</summary>
    public double LineHeight => HasPages || OffersCodes ? ButtonHeight : LabelHeight;

    private bool HasPages => _navigation?.Visibility == UiVisibility.Visible;

    protected override BSize MeasureCore(BSize availableSize)
    {
        Fill(Fit(availableSize.Width));
        return new BSize(availableSize.Width, Math.Min(LineHeight, availableSize.Height));
    }

    protected override void ArrangeCore(BRect bounds)
    {
        Line line = Fit(bounds.Width);
        Fill(line);

        // What the line has room for can be read there.
        ToolTipText = line.Facts == _status.Facts && line.State == _status.State ? string.Empty : _status.Everything;

        // From both ends, and the page buttons in the middle or as near to it as the rest allows.
        double labelTop = bounds.Top + ((bounds.Height - LabelHeight) / 2);
        double left = bounds.Left;
        double right = bounds.Right;
        Place(_facts, WidthOf(line.Facts), fromLeft: true);
        _codes.Arrange(line.Codes > 0 ? new BRect(right - line.Codes, bounds.Top, line.Codes, bounds.Height) : BRect.Empty);
        if (line.Codes > 0)
            right -= line.Codes + Gap;
        Place(_state, WidthOf(line.State), fromLeft: false);

        double navigation = line.Navigation > 0 ? line.Navigation + Gap : 0;
        Place(_outcome, Math.Min(WidthOf(_outcome.Text), Math.Max(0, right - left - navigation)), fromLeft: false);

        double middle = bounds.Left + ((bounds.Width - line.Navigation) / 2);
        _navigation?.Arrange(line.Navigation > 0
            ? new BRect(Math.Clamp(middle, left, Math.Max(left, right - line.Navigation)), bounds.Top, line.Navigation, bounds.Height)
            : BRect.Empty);

        void Place(StandardLabel label, double width, bool fromLeft)
        {
            label.Arrange(new BRect(fromLeft ? left : right - width, labelTop, width, LabelHeight));
            if (width <= 0)
                return;
            if (fromLeft)
                left += width + Gap;
            else
                right -= width + Gap;
        }
    }

    protected override void RenderCore(UiRenderContext context)
    {
        foreach (UiElement child in Children)
        {
            if (!child.IsHiddenFromAccessibility)
                child.Render(context);
        }
    }

    protected override UiSemanticNode GetSemanticNodeCore()
    {
        UiSemanticNode node = base.GetSemanticNodeCore();
        return node with
        {
            Role = UiSemanticRole.Group,
            Name = "Status",
            Description = _status.Everything,
            // What does not say so is read out as unavailable.
            State = node.State | UiSemanticState.Enabled,
        };
    }

    /// <summary>The most that can be said in <paramref name="width"/> without cutting any of it.</summary>
    private Line Fit(double width)
    {
        double words = HasPages ? _navigation!.FullWidth : 0;
        double arrows = HasPages && !_navigation!.IsRedundant ? _navigation.CompactWidth : 0;
        double codes = OffersCodes ? WriterQuietButton.WidthOf(CodesText, _codes.Font) : 0;
        double icon = OffersCodes ? CodesIconWidth : 0;
        Line[] lines =
        [
            new(_status.Facts, words, _status.State, codes),
            new(_status.ShortFacts, words, _status.State, codes),
            new(_status.ShortFacts, arrows, _status.State, codes),
            new(_status.ShortFacts, arrows, _status.State, icon),
            new(_status.Words, arrows, _status.State, icon),
            new(_status.Words, arrows, _status.ShortState, icon),
            new(_status.Words, arrows, _status.Zoom, icon),
            new(_status.Words, arrows, _status.Zoom, 0),
            // What a save came to is the news of the moment, and it can be as long as a file's name.
            new(string.Empty, arrows, _status.Zoom, 0),
        ];
        return lines.FirstOrDefault(line => WidthOf(line) <= width, lines[^1]);
    }

    private double WidthOf(Line line)
    {
        double[] parts = [WidthOf(line.Facts), line.Navigation, WidthOf(_status.Outcome), WidthOf(line.State), line.Codes];
        return parts.Sum() + (Gap * Math.Max(0, parts.Count(part => part > 0) - 1));
    }

    // A whole pixel over, so that a label is never a rounding error short of its own text.
    private double WidthOf(string? text) =>
        string.IsNullOrEmpty(text) ? 0 : Math.Ceiling(BTextMeasurer.MeasureAdvance(text, _state.Font)) + 1;

    private void Fill(Line line)
    {
        Say(_facts, line.Facts);
        Say(_outcome, _status.Outcome);
        Say(_state, line.State);

        // A picture of the codes where the words do not fit. It keeps its name and its tooltip.
        SetHiddenFromAccessibility(_codes, line.Codes <= 0);
        _codes.IconPainter = line.Codes > CodesIconWidth ? null : WriterIcons.FormattingCodes;
        _codes.Measure(new BSize(line.Codes, ButtonHeight));
        if (_navigation is null)
            return;

        SetHiddenFromAccessibility(_navigation, line.Navigation <= 0);
        _navigation.Measure(new BSize(line.Navigation, ButtonHeight));
    }

    private void Say(StandardLabel label, string? text)
    {
        label.Text = text ?? string.Empty;
        SetHiddenFromAccessibility(label, string.IsNullOrEmpty(text));
        label.Measure(new BSize(WidthOf(text), LabelHeight));
    }

    private static StandardLabel CreateLabel() => new()
    {
        Font = new BFontStyle("Segoe UI", 13),
        Foreground = WriterPalette.Muted,
        Trimming = UiTextTrimming.CharacterEllipsis,
    };

    /// <summary>One way of filling the line. A part that is left out is empty, or has no width.</summary>
    private readonly record struct Line(string Facts, double Navigation, string State, double Codes);
}
