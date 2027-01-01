using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Label.Standard;
using Broiler.UI.Standard;
using Broiler.UI.Toolbar.Standard;

namespace Broiler.Writer;

/// <summary>Says what the control under the mouse does, next to it. Each window has one.</summary>
/// <remarks>
/// <para>
/// Broiler.UI's tooltip is a window among the others. It lies under every dialog, goes below its control
/// whatever is there, and comes back into the way of the next key or click. This one is drawn over the
/// finished frame and is no part of the window, so nothing covers it and the mouse never meets it.
/// </para>
/// <para>A screen reader has the same words without it, as the description of the control.</para>
/// </remarks>
internal sealed class WriterTooltip
{
    private const double MaximumWidth = 360;
    private const double PaddingX = 8;
    private const double PaddingY = 5;

    /// <summary>What is kept free between the control and its tooltip.</summary>
    private const double Gap = 6;

    /// <summary>What is kept free between a tooltip and the edge of the window.</summary>
    private const double Margin = 4;

    /// <summary>From here on something is an area, and its tooltip belongs to the mouse and not to its edge.</summary>
    private const double AreaWidth = 240;
    private const double AreaHeight = 100;

    /// <summary>How long the mouse has to stay.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    /// <summary>How long it has to stay when it comes from another control whose tooltip was shown.</summary>
    public static readonly TimeSpan NextDelay = TimeSpan.FromMilliseconds(100);

    /// <summary>How long it may be on its way there.</summary>
    private static readonly TimeSpan OnTheWay = TimeSpan.FromMilliseconds(400);

    private static readonly BFontStyle Font = new("Segoe UI", 12);

    private readonly UiSession _session;
    private readonly Action _invalidate;
    private readonly Action<bool>? _setTicking;
    private readonly Func<BRect>? _footer;
    private Tip? _tip;
    private BRect _spent = BRect.Empty;
    private TimeSpan _due;
    private TimeSpan? _lastShown;
    private bool _isTicking;
    private string[] _lines = [];

    /// <param name="invalidate">Asks for a new frame.</param>
    /// <param name="setTicking">
    /// Told when <see cref="Tick"/> has to be called regularly, and when that is over. A window that only draws
    /// when something has changed would never notice that the mouse has stayed long enough.
    /// </param>
    /// <param name="footer">The line at the bottom of the window, which is kept in sight.</param>
    public WriterTooltip(UiSession session, Action invalidate, Action<bool>? setTicking = null, Func<BRect>? footer = null)
    {
        _session = session;
        _invalidate = invalidate;
        _setTicking = setTicking;
        _footer = footer;
        session.SemanticChanged += (_, e) =>
        {
            if (e.Change == UiSemanticChangeKind.FocusChanged)
                Dismiss();
        };
    }

    /// <summary>What is said about a control, and where the control is.</summary>
    /// <param name="Region">Where the mouse is on it, as <see cref="RegionOf"/> has it.</param>
    /// <param name="Target">What the tooltip goes next to.</param>
    private sealed record Tip(UiElement Element, BRect Region, BRect Target, string Text);

    /// <summary>What the tooltip says, or null while there is none.</summary>
    public string? Text => IsShown ? _tip!.Text : null;

    /// <summary>Where the tooltip is, or nowhere while there is none.</summary>
    public BRect Bounds { get; private set; } = BRect.Empty;

    /// <summary>Whether the mouse is on something whose tooltip is still to come.</summary>
    public bool IsWaiting => _tip is not null && !IsShown;

    private bool IsShown => !Bounds.IsEmpty;

    private TimeSpan Now => _session.Clock.Now.Elapsed;

    /// <summary>Follows the mouse, and goes at everything else that is done.</summary>
    public void Track(UiInputEvent input)
    {
        if (input.Kind != UiInputEventKind.PointerMove)
        {
            Dismiss();
            return;
        }

        // The place counts and not the control, which may be behind a dialog in the meantime.
        if (_spent.Contains(input.Position))
            return;

        _spent = BRect.Empty;
        Tip? tip = TipAt(input.Position);
        if (tip?.Element != _tip?.Element)
            Begin(tip);
        else if (IsWaiting)
            _tip = tip;
    }

    /// <summary>
    /// Puts the tooltip away until the mouse has been somewhere else. Whoever types or clicks has read it or
    /// does not want it, and a mouse that is only shaken a little does not ask for it again.
    /// </summary>
    public void Dismiss()
    {
        _spent = _tip?.Region ?? _spent;
        Begin(null);
        _lastShown = null;
    }

    /// <summary>Shows the tooltip if it is time.</summary>
    public void Tick()
    {
        if (_session.IsDisposed || _tip is not { } tip || IsShown)
            return;

        if (!IsStillThere(tip))
        {
            Begin(null);
        }
        else if (Now >= _due)
        {
            _lines = Wrap(tip.Text, Math.Min(MaximumWidth, _session.Host.ViewportSize.Width - (2 * Margin)) - (2 * PaddingX));
            Bounds = Place(SizeOf(_lines), tip.Target);
            SetTicking(false);
            _invalidate();
        }
    }

    /// <summary>Draws the tooltip over a finished frame, if there is one.</summary>
    public void Draw(BRenderList list)
    {
        if (!IsShown)
            return;
        if (!IsStillThere(_tip!))
        {
            // This frame already goes without it.
            _tip = null;
            Bounds = BRect.Empty;
            return;
        }

        StandardControlPaint.FillRounded(list, Bounds, WriterPalette.MenuPopup, 4);
        StandardControlPaint.StrokeRounded(list, Bounds, WriterPalette.EditorBorder, 4, 1);
        double top = Bounds.Top + PaddingY;
        foreach (string line in _lines)
        {
            StandardControlPaint.DrawText(list, line, Font, WriterPalette.Title, new BPoint(Bounds.Left + PaddingX, top), _session.Host.Scale);
            top += BTextMeasurer.GetLineHeight(Font);
        }
    }

    private void Begin(Tip? tip)
    {
        bool wasShown = IsShown;
        if (wasShown)
            _lastShown = Now;
        _tip = tip;
        Bounds = BRect.Empty;
        _due = Now + (_lastShown is { } last && Now - last <= OnTheWay ? NextDelay : Delay);
        SetTicking(tip is not null);
        if (wasShown)
            _invalidate();
    }

    private void SetTicking(bool wanted)
    {
        if (_isTicking == wanted)
            return;
        _isTicking = wanted;
        _setTicking?.Invoke(wanted);
    }

    // --- What there is to say --------------------------------------------------------

    private Tip? TipAt(BPoint point)
    {
        for (UiElement? element = _session.HitTest(point); element is not null; element = element.Parent)
        {
            string text = element is StandardToolbar ? "More tools" : element.ToolTipText;
            BRect region = RegionOf(element);
            if (text.Length > 0 && region.Contains(point) && !IsReadable(element))
                return Usable(new Tip(element, region, TargetIn(region, point), text));
        }

        return null;

        Tip? Usable(Tip tip) => IsStillThere(tip) ? tip : null;
    }

    /// <summary>
    /// Where a control has something to say. That is all of it, but for the toolbar, which draws the arrow to
    /// what it has no room for itself and is otherwise only the space between its controls.
    /// </summary>
    private static BRect RegionOf(UiElement element) => element is StandardToolbar toolbar ? toolbar.OverflowButtonBounds : element.Bounds;

    /// <summary>Whether a tooltip would only say again what is there to be read.</summary>
    private static bool IsReadable(UiElement element) => element is StandardLabel label && label.Text == label.ToolTipText &&
        BTextMeasurer.MeasureAdvance(label.Text, label.Font) <= label.Bounds.Width + 0.5;

    /// <summary>A control is what the tooltip goes next to. Of a wide or a tall area it is where the mouse is.</summary>
    private static BRect TargetIn(BRect bounds, BPoint point)
    {
        bool isTall = bounds.Height > AreaHeight;
        bool isWide = bounds.Width > AreaWidth;
        return new BRect(
            isTall || isWide ? point.X : bounds.Left,
            isTall ? point.Y : bounds.Top,
            isTall || isWide ? 1 : bounds.Width,
            isTall ? 18 : bounds.Height);
    }

    /// <summary>Whether a control is where it was and can be used: not behind a dialog, and not under a menu or during a drag.</summary>
    private bool IsStillThere(Tip tip)
    {
        UiElement element = tip.Element;
        if (element.IsDisposed || element.Session != _session || RegionOf(element) != tip.Region || _session.IsBlockedByExternalModal)
            return false;
        for (UiElement? part = element; part is not null; part = part.Parent)
        {
            if (part.Visibility != UiVisibility.Visible)
                return false;
        }

        return (_session.ModalElement is not { } dialog || element == dialog || element.IsDescendantOf(dialog)) &&
            (_session.CapturedElement is not { } captured || element.IsDescendantOf(captured));
    }

    // --- Where it goes ---------------------------------------------------------------

    /// <summary>
    /// Under the control, or else over it, or else beside it: the first place that is in the window and leaves
    /// both the line that is being worked on and the footer in sight. Where there is none, the one that covers
    /// the least of them.
    /// </summary>
    private BRect Place(BSize size, BRect target)
    {
        BSize window = _session.Host.ViewportSize;
        double middle = target.Top + ((target.Height - size.Height) / 2);
        BRect[] places =
        [
            new(InWidth(target.Left), target.Bottom + Gap, size.Width, size.Height),
            new(InWidth(target.Left), target.Top - Gap - size.Height, size.Width, size.Height),
            new(target.Right + Gap, InHeight(middle), size.Width, size.Height),
            new(target.Left - Gap - size.Width, InHeight(middle), size.Width, size.Height),
        ];
        BRect[] inWindow = [.. places.Where(place => place.Left >= 0 && place.Top >= 0 && place.Right <= window.Width && place.Bottom <= window.Height)];
        if (inWindow.Length == 0)
            return new BRect(InWidth(target.Left), InHeight(target.Bottom + Gap), size.Width, size.Height);

        BRect[] keptInSight = [.. KeptInSight(target)];
        return inWindow.MinBy(place => keptInSight.Sum(part => Area(place.Intersect(part))));

        double InWidth(double left) => Math.Max(0, Math.Min(left, window.Width - Margin - size.Width));
        double InHeight(double top) => Math.Max(0, Math.Min(top, window.Height - Margin - size.Height));
        static double Area(BRect part) => part.IsEmpty ? 0 : part.Width * part.Height;
    }

    private IEnumerable<BRect> KeptInSight(BRect target)
    {
        // All of the line with the caret, as far as the text it is in reaches.
        if (_session.Host is IWriterCaretHost { LastCaret: { } caret })
        {
            BRect text = caret.Owner.Bounds;
            yield return new BRect(text.Left, caret.Bounds.Top - 2, text.Width, caret.Bounds.Height + 4).Intersect(text);
        }

        if (_footer?.Invoke() is { } footer && footer.Intersect(target).IsEmpty)
            yield return footer;
    }

    // --- Its text --------------------------------------------------------------------

    private static BSize SizeOf(string[] lines) => new(
        Math.Ceiling(lines.Max(line => BTextMeasurer.MeasureAdvance(line, Font))) + (2 * PaddingX),
        Math.Ceiling(lines.Length * BTextMeasurer.GetLineHeight(Font)) + (2 * PaddingY));

    /// <summary>Breaks a text between its words, and a word only when it has no line to itself, such as a path.</summary>
    private static string[] Wrap(string text, double width)
    {
        var lines = new List<string>();
        string line = string.Empty;
        foreach (string word in text.ReplaceLineEndings(" ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string longer = line.Length == 0 ? word : line + " " + word;
            if (Fits(longer))
            {
                line = longer;
                continue;
            }

            if (line.Length > 0)
                lines.Add(line);
            line = word;
            while (!Fits(line))
            {
                int length = line.Length - 1;
                while (length > 1 && !Fits(line[..length]))
                    length--;
                lines.Add(line[..length]);
                line = line[length..];
            }
        }

        lines.Add(line);
        return [.. lines];

        bool Fits(string candidate) => candidate.Length < 2 || BTextMeasurer.MeasureAdvance(candidate, Font) <= width;
    }
}
