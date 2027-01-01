using System;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>
/// A strip under the toolbar that says what went wrong, with what can be done about it beside it.
/// </summary>
/// <remarks>
/// A problem used to share the status line with the style and the zoom, where a path of any length
/// was cut off in the middle and pushed everything else out. It is not a dialog either: nothing
/// about a failed save should stop someone from copying their text out first. So it has a row of
/// its own that stays while the user goes on working, and goes when the problem is resolved or
/// dismissed. Every kind of failure is shown here, in the same words and with the same buttons.
/// </remarks>
internal sealed class WriterProblemBar : UiElement
{
    private const double Margin = 24;
    private const double NarrowMargin = 12;
    private const double NarrowWidth = 600;
    private const double MarkWidth = 4;
    private const double TextHeight = 22;
    private const double Padding = 5;
    private const double Gap = 6;

    private readonly StandardLabel _text;
    private readonly StandardButton _retry;
    private readonly StandardButton _another;
    private readonly StandardButton _details;
    private readonly StandardButton _dismiss;
    private readonly Action _leave;
    private readonly double _buttonHeight;
    private WriterProblem? _problem;
    private bool _stacked;

    /// <param name="compact">Whether the buttons have to be big enough for a finger.</param>
    /// <param name="showDetails">Shows all of a problem's text.</param>
    /// <param name="dismiss">Takes the problem away at the user's request.</param>
    /// <param name="leave">Gives the keyboard back to the document.</param>
    public WriterProblemBar(bool compact, Action<WriterProblem> showDetails, Action dismiss, Action leave)
    {
        _leave = leave;
        _buttonHeight = compact ? 40 : 28;
        _text = new StandardLabel
        {
            Font = new BFontStyle("Segoe UI", 13),
            Foreground = WriterPalette.Title,
            Trimming = UiTextTrimming.CharacterEllipsis,
        };
        _retry = Button("Try again", "Do the same again", () => _problem?.Retry?.Invoke());
        _another = Button("Save as...", "", () => _problem?.ChooseAnother?.Invoke());
        _details = Button("Details...", "Read everything that was reported", () =>
        {
            if (_problem is { } problem)
                showDetails(problem);
        });
        _dismiss = Button("Dismiss", "Dismiss this message", dismiss);
        _dismiss.PreferredSize = new BSize(_buttonHeight, _buttonHeight);
        _dismiss.PaddingX = 0;
        _dismiss.IconPainter = WriterIcons.Close;
        _dismiss.IconExtent = compact ? 16 : 12;
        _dismiss.Background = WriterPalette.ProblemSurface;
        _dismiss.BorderColor = WriterPalette.ProblemSurface;

        AddChild(_text);
        AddChild(_retry);
        AddChild(_another);
        AddChild(_details);
        AddChild(_dismiss);

        // The strip reports the same words as its own name, and hearing them twice helps nobody.
        SetHiddenFromAccessibility(_text, true);
        Visibility = UiVisibility.Collapsed;
    }

    /// <summary>What is being shown, or null when nothing is wrong and the strip takes no room.</summary>
    public WriterProblem? Problem
    {
        get => _problem;
        set
        {
            if (ReferenceEquals(_problem, value))
                return;

            _problem = value;
            if (value is null)
            {
                // The button that was pressed is about to go, and the focus would go with it.
                if (Session?.FocusedElement?.IsDescendantOf(this) == true)
                    _leave();
            }
            else
            {
                _text.Text = value.Text;
                _text.ToolTipText = value.Text;
                _retry.Visibility = Shown(value.Retry is not null);
                _another.Visibility = Shown(value.ChooseAnother is not null);
                _another.Text = value.ChooseAnotherLabel;
            }

            Visibility = Shown(value is not null);
            Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);

            static UiVisibility Shown(bool shown) => shown ? UiVisibility.Visible : UiVisibility.Collapsed;
        }
    }

    /// <summary>Puts the keyboard on the first thing that can be done. False when there is nothing to do.</summary>
    public bool FocusActions() =>
        Visibility == UiVisibility.Visible && Session is { } session &&
        new StandardFocusScope(session).MoveFocus(1, this);

    protected override BSize MeasureCore(BSize availableSize)
    {
        double buttons = 0;
        foreach (StandardButton button in VisibleButtons())
            buttons += Gap + button.Measure(new BSize(double.PositiveInfinity, _buttonHeight)).Width;

        double text = _text.Measure(new BSize(double.PositiveInfinity, TextHeight)).Width;
        double width = double.IsFinite(availableSize.Width)
            ? availableSize.Width
            : text + buttons + (2 * Margin);
        double room = width - (2 * MarginFor(width)) - buttons;

        // The reason is the part nobody can guess, so it gets a row of its own before it is cut.
        _stacked = room < text;
        return new BSize(width, (2 * Padding) + _buttonHeight + (_stacked ? TextHeight : 0));
    }

    protected override void ArrangeCore(BRect finalRect)
    {
        double margin = MarginFor(finalRect.Width);
        double right = finalRect.Right - margin;
        double buttonTop = finalRect.Top + Padding + (_stacked ? TextHeight : 0);
        foreach (StandardButton button in VisibleButtons().Reverse())
        {
            double width = button.DesiredSize.Width;
            right -= width;
            button.Arrange(new BRect(right, buttonTop, width, _buttonHeight));
            right -= Gap;
        }

        double left = finalRect.Left + margin;
        double textRight = _stacked ? finalRect.Right - margin : right;
        double textTop = _stacked ? finalRect.Top + Padding : finalRect.Top + ((finalRect.Height - TextHeight) / 2);
        _text.Arrange(new BRect(left, textTop, Math.Max(0, textRight - left), TextHeight));
    }

    protected override void RenderCore(UiRenderContext context)
    {
        context.RenderList.FillRect(Bounds, WriterPalette.ProblemSurface);
        context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Top, MarkWidth, Bounds.Height), WriterPalette.ProblemMark);
        context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Bottom - 1, Bounds.Width, 1), WriterPalette.ProblemRule);
        base.RenderCore(context);
    }

    /// <summary>The arrows and Tab move between the buttons, and Escape goes back to the document.</summary>
    protected override bool OnInput(UiInputEvent input)
    {
        if (input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down ||
            Session is not { } session)
        {
            return base.OnInput(input);
        }

        if (input.IsKey(0x1B, "Escape"))
        {
            _leave();
            return true;
        }

        bool shift = (input.KeyModifiers & KeyboardModifierState.Shift) != 0;
        int step = input.IsKey(0x27, "Right") ? 1
            : input.IsKey(0x25, "Left") ? -1
            : input.IsKey(0x09, "Tab") ? (shift ? -1 : 1)
            : 0;
        return step != 0 ? new StandardFocusScope(session).MoveFocus(step, this) : base.OnInput(input);
    }

    protected override UiSemanticNode GetSemanticNodeCore()
    {
        UiSemanticNode node = base.GetSemanticNodeCore();
        return _problem is null ? node : node with
        {
            Role = UiSemanticRole.StatusAnnouncement,
            Name = _problem.Text,
            State = node.State | UiSemanticState.Invalid,
        };
    }

    private StandardButton[] VisibleButtons() =>
        [.. new[] { _retry, _another, _details, _dismiss }.Where(button => button.Visibility == UiVisibility.Visible)];

    private static double MarginFor(double width) => width < NarrowWidth ? NarrowMargin : Margin;

    private StandardButton Button(string text, string tip, Action action)
    {
        var button = new StandardButton
        {
            Text = text,
            ToolTipText = tip,
            // As wide as its words. The default is made for a dialog, where three buttons have a
            // row to themselves; here they share it with a sentence.
            PreferredSize = new BSize(0, _buttonHeight),
            Font = new BFontStyle("Segoe UI", 13),
            PaddingX = 10,
            PaddingY = 0,
            Background = WriterPalette.ToolbarButton,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ProblemRule,
            SecondaryHoverBackground = WriterPalette.ToolbarButtonHover,
            SecondaryPressedBackground = WriterPalette.ToolbarButtonPressed,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };
        button.Clicked += (_, _) => action();
        return button;
    }
}
