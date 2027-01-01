using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Edit.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>What a <see cref="WriterValueBox"/> is for: which values there are, and what choosing one does.</summary>
internal abstract class WriterValues
{
    /// <summary>The values to choose from in their order, with <paramref name="current"/> among them.</summary>
    public abstract IReadOnlyList<string> Choices(string? current);

    /// <summary>The value somebody means by what they have typed, or null when it is none.</summary>
    public abstract string? Read(string typed, IReadOnlyList<string> choices);

    /// <summary>Why <paramref name="typed"/> is no value, in a few words.</summary>
    public abstract string Explain(string typed);

    /// <summary>Where a value that is not among the choices would be if it were.</summary>
    public abstract int PlaceOf(string value, IReadOnlyList<string> choices);

    public abstract void Choose(string value);
}

/// <summary>
/// A box that shows a value, takes another one typed into it and drops down the usual ones.
/// </summary>
/// <remarks>
/// <para>
/// Nothing can be typed into Broiler.UI's combo box, and pressing an arrow key a hundred times is no way
/// to get to a font whose name is known. So this one has a text field in it.
/// </para>
/// <para>
/// At rest it is one thing that says its value, which the arrow keys go past along the toolbar like past
/// a button. Once it has been pressed, or opened with a key, the list is down and the field has the
/// keyboard until a value has been chosen or Escape gives it up. Leaving it in any other way gives it up
/// as well: what was typed half is not done to a document because somebody clicked into it.
/// </para>
/// </remarks>
internal sealed class WriterValueBox : UiElement, IUiExpandable
{
    // The box looks like the zoom picker beside it, which is Broiler.UI's.
    private const double ArrowSlot = 20;
    private const double ArrowInset = 16;
    private const double TextInset = 8;
    private const double CornerRadius = 5;
    private const double RowHeight = 26;
    private const int MaximumRows = 12;
    private const double MaximumListWidth = 300;

    private static readonly BFontStyle Font = new("Segoe UI", 13);

    private readonly string _name;
    private readonly string _keys;
    private readonly WriterValues _values;
    private readonly BSize _size;
    private readonly Action _leave;
    private readonly StandardLabel _text;
    private readonly StandardEdit _field;
    private IReadOnlyList<string> _choices = [];
    private string? _value = string.Empty;
    private string? _problem;
    private bool _isEnabled = true;
    private bool _isOpen;
    private bool _isFilling;
    private bool _isHovered;
    private int _marked = -1;
    private int _pointed = -1;
    private int _firstRow;
    private double _wheel;
    private BRect _list = BRect.Empty;

    /// <param name="name">What the value is, for a tooltip and a screen reader.</param>
    /// <param name="keys">The keys that open the box, or nothing where there are none.</param>
    /// <param name="leave">Gives the keyboard back to the text.</param>
    public WriterValueBox(string name, string keys, WriterValues values, double width, double height, Action leave)
    {
        _name = name;
        _keys = keys;
        _values = values;
        _size = new BSize(width, height);
        _leave = leave;
        Focusable = true;
        _text = new StandardLabel { Font = Font, Foreground = WriterPalette.Title, Trimming = UiTextTrimming.CharacterEllipsis };
        _field = new StandardEdit
        {
            AccessibleName = name,
            PlaceholderText = Mixed,
            PreferredSize = new BSize(0, height),
            Font = Font,
            Foreground = WriterPalette.Title,
            Background = WriterPalette.ToolbarButton,

            // The frame and the ring go round the whole box, arrow and all.
            BorderColor = WriterPalette.ToolbarButton,
            FocusRing = WriterPalette.ToolbarButton,
            PaddingX = TextInset,
            CornerRadius = CornerRadius - 1,
        };
        _field.TextChanged += (_, _) => Follow();
        AddChild(_text);
        AddChild(_field);

        // At rest the box speaks for itself. The field is there while there is something to type.
        SetHiddenFromAccessibility(_text, true);
        SetHiddenFromAccessibility(_field, true);
        Value = null;
    }

    /// <summary>What is shown where the text has several values, which is more than an empty box says.</summary>
    public const string Mixed = "Mixed";

    /// <summary>The box that Tab goes on to, or null for the text.</summary>
    public WriterValueBox? Next { get; set; }

    /// <summary>The box that Shift+Tab goes back to, or null for the text.</summary>
    public WriterValueBox? Previous { get; set; }

    /// <summary>The value there is now, or null when what it is about has several.</summary>
    public string? Value
    {
        get => _value;
        set
        {
            if (_value == value)
                return;

            _value = value;
            _text.Text = value ?? Mixed;
            _text.Foreground = value is null ? WriterPalette.Muted : WriterPalette.Title;
            ToolTipText = _name + ": " + (value ?? Mixed.ToLowerInvariant()) + (_keys.Length == 0 ? string.Empty : " (" + _keys + ")");
            Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (!value)
                Close();
            SetAndInvalidate(ref _isEnabled, value, UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }
    }

    /// <summary>Whether the list is down and the field has the keyboard.</summary>
    public bool IsOpen => _isOpen;

    /// <summary>What is written in the field while the box is open.</summary>
    public string Typed => _field.Text;

    /// <summary>The rows of the list.</summary>
    public IReadOnlyList<string> Choices => _choices;

    /// <summary>The row that Enter takes, or -1 when it takes what is typed.</summary>
    public int MarkedIndex => _marked;

    /// <summary>What is wrong with what is typed, or null.</summary>
    public string? Problem => _problem;

    public bool IsComposing => _field.CompositionText.Length > 0;

    public override bool CanFocus => base.CanFocus && IsEnabled;

    /// <summary>The list, while it is down. A toolbar hands on what happens there.</summary>
    public override BRect OverlayBounds => _isOpen ? _list : BRect.Empty;

    private bool HasFocus => Session?.FocusedElement?.IsDescendantOf(this) == true;

    private int RowsShown => Math.Max(1, (int)((_list.Height / RowHeight) + 0.001));

    bool IUiExpandable.IsExpanded => _isOpen;

    bool IUiExpandable.Expand() => Open();

    bool IUiExpandable.Collapse()
    {
        if (!_isOpen)
            return false;
        GiveUp();
        return true;
    }

    /// <summary>Drops the list down and gives the field the keyboard, with everything in it selected.</summary>
    public bool Open()
    {
        if (!IsEnabled || _isOpen || Session is not { } session)
            return false;

        _choices = _values.Choices(_value);
        _marked = _value is null ? -1 : IndexOf(_value);
        _pointed = -1;
        _wheel = 0;
        _problem = null;
        _isOpen = true;
        Fill(_value ?? string.Empty);
        SetHiddenFromAccessibility(_field, false);
        PlaceList(Bounds);
        ShowRow(_marked, centred: true);
        session.SetFocus(_field);
        _field.SelectAll();
        session.CaptureInput(this);
        Redraw();
        return true;
    }

    /// <summary>Puts the list away without choosing anything, and leaves the keyboard where it is.</summary>
    public void Close()
    {
        if (!_isOpen)
            return;

        _isOpen = false;
        SetHiddenFromAccessibility(_field, true);
        Session?.ReleaseInputCapture(this);
        Redraw();
    }

    /// <summary>Gives up if the keyboard has gone somewhere else, which the box is not told by itself.</summary>
    public void CloseIfLeft()
    {
        if (_isOpen && !HasFocus)
            Close();
    }

    // --- What is asked for -------------------------------------------------------

    private void GiveUp()
    {
        Close();
        _leave();
    }

    /// <summary>Takes the marked row, or else what is typed, if that is a value. True when the box is done with.</summary>
    private bool Take(Action leave)
    {
        string? chosen = _marked >= 0 ? _choices[_marked]
            : string.IsNullOrWhiteSpace(_field.Text) ? _value
            : _values.Read(_field.Text, _choices);
        if (chosen is null && !string.IsNullOrWhiteSpace(_field.Text))
        {
            _problem = _values.Explain(_field.Text.Trim());
            _field.SelectAll();
            Session?.AnnounceStatus(_field, _problem);
            Redraw();
            return false;
        }

        // The keyboard goes back first, so that what is chosen is done to the text it is meant for.
        bool isNew = chosen is not null && !string.Equals(chosen, _value, StringComparison.OrdinalIgnoreCase);
        Close();
        leave();
        if (isNew)
            _values.Choose(chosen!);
        return true;
    }

    private void Mark(int row)
    {
        if (_choices.Count == 0)
            return;

        _marked = Math.Clamp(row, 0, _choices.Count - 1);
        _problem = null;
        Fill(_choices[_marked]);
        _field.SelectAll();
        ShowRow(_marked);

        // The field says what it holds when it is asked, and nobody asks at every press of an arrow key.
        Session?.AnnounceStatus(_field, _choices[_marked]);
        Redraw();
    }

    /// <summary>Finds what has been typed so far in the list.</summary>
    private void Follow()
    {
        if (_isFilling || !_isOpen)
            return;

        string typed = _field.Text;
        string? value = string.IsNullOrWhiteSpace(typed) ? null : _values.Read(typed, _choices);
        _marked = value is null ? -1 : IndexOf(value);
        _problem = value is null && !string.IsNullOrWhiteSpace(typed) ? _values.Explain(typed.Trim()) : null;

        // At the top, with the others that begin like that under it.
        if (value is not null)
            ScrollTo(_marked >= 0 ? _marked : _values.PlaceOf(value, _choices));
        Redraw();
    }

    // --- Input -------------------------------------------------------------------

    /// <summary>The box sees to its field itself, which would otherwise take the clicks that open the list.</summary>
    protected override bool ShouldHitTestChildren(BPoint point) => false;

    protected override bool OnInput(UiInputEvent input) => IsEnabled && input.Kind switch
    {
        UiInputEventKind.KeyboardKey => HandleKey(input),
        UiInputEventKind.TextInput or UiInputEventKind.TextComposition => HandleText(input),
        UiInputEventKind.PointerMove => HandleMove(input),
        UiInputEventKind.PointerButton => HandleButton(input),
        UiInputEventKind.PointerWheel => HandleWheel(input),
        _ => false,
    };

    private bool HandleKey(UiInputEvent input)
    {
        const KeyboardModifierState chords = KeyboardModifierState.Control | KeyboardModifierState.Alt |
            KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;
        bool isPlain = input.KeyTransition == KeyboardKeyTransition.Down && (input.KeyModifiers & chords) == 0;
        if (!_isOpen)
        {
            if (!isPlain)
                return false;
            if (input.IsKey(0x1B, "Escape"))
            {
                _leave();
                return true;
            }

            return (input.IsKey(0x0D, "Enter") || input.IsKey(0x20, "Space") || input.IsKey(0x28, "Down") || input.IsKey(0x26, "Up")) && Open();
        }

        // An input method has the keys for as long as it is at work.
        if (!isPlain || IsComposing)
            return Hand(input);
        if (input.IsKey(0x1B, "Escape"))
            GiveUp();
        else if (input.IsKey(0x0D, "Enter"))
            Take(_leave);
        else if (input.IsKey(0x09, "Tab"))
            Take(((input.KeyModifiers & KeyboardModifierState.Shift) == 0 ? Next : Previous) is { } box ? () => box.Open() : _leave);
        else if (input.IsKey(0x28, "Down"))
            Mark(_marked >= 0 ? _marked + 1 : PlaceOfTyped());
        else if (input.IsKey(0x26, "Up"))
            Mark((_marked >= 0 ? _marked : PlaceOfTyped()) - 1);
        else if (input.IsKey(0x22, "PageDown"))
            Mark((_marked >= 0 ? _marked : PlaceOfTyped()) + RowsShown - 1);
        else if (input.IsKey(0x21, "PageUp"))
            Mark((_marked >= 0 ? _marked : PlaceOfTyped()) - RowsShown + 1);
        else
            return Hand(input);
        return true;
    }

    private int PlaceOfTyped() =>
        _values.Read(_field.Text, _choices) is { } value ? _values.PlaceOf(value, _choices) : 0;

    private bool HandleText(UiInputEvent input)
    {
        // Typing at a box that is only selected starts on a new value, as it does in a table of numbers.
        if (!_isOpen && !Open())
            return false;
        return Hand(input);
    }

    private bool Hand(UiInputEvent input) => _field.DispatchInput(input);

    private bool HandleMove(UiInputEvent input)
    {
        bool isHovered = Bounds.Contains(input.Position);
        if (_isHovered != isHovered)
        {
            _isHovered = isHovered;
            Redraw();
        }

        int pointed = _isOpen ? RowAt(input.Position) : -1;
        if (_pointed != pointed)
        {
            _pointed = pointed;
            Redraw();
        }

        return _isOpen;
    }

    private bool HandleButton(UiInputEvent input)
    {
        if (input.MouseButton != MouseButton.Left)
            return _isOpen;
        if (input.MouseButtonTransition != MouseButtonTransition.Down)
            return _isOpen && Hand(input);
        if (!_isOpen)
            return Bounds.Contains(input.Position) && Open();

        if (RowAt(input.Position) is >= 0 and int row)
        {
            _marked = row;
            Take(_leave);
        }
        else if (_field.Bounds.Contains(input.Position))
        {
            // The field takes the input for itself to follow a drag. The list needs it more.
            Hand(input);
            Session?.CaptureInput(this);
        }
        else if (!_list.Contains(input.Position))
        {
            GiveUp();
        }

        return true;
    }

    private bool HandleWheel(UiInputEvent input)
    {
        if (!_isOpen || input.WheelAxis != MouseWheelAxis.Vertical)
            return false;

        // Three rows a notch. A touchpad reports fractions of one, which gather until they make a row.
        _wheel += input.WheelDeltaNotches * 3;
        int rows = (int)_wheel;
        _wheel -= rows;
        ScrollTo(_firstRow - rows);
        _pointed = RowAt(input.Position);
        Redraw();
        return true;
    }

    // --- The list ----------------------------------------------------------------

    private int IndexOf(string value)
    {
        for (int index = 0; index < _choices.Count; index++)
        {
            if (string.Equals(_choices[index], value, StringComparison.OrdinalIgnoreCase))
                return index;
        }

        return -1;
    }

    private int RowAt(BPoint point)
    {
        if (!_list.Contains(point) || _problem is not null)
            return -1;
        int row = _firstRow + (int)((point.Y - _list.Top) / RowHeight);
        return row < Math.Min(_choices.Count, _firstRow + RowsShown) ? row : -1;
    }

    private void ShowRow(int row, bool centred = false)
    {
        if (row < 0)
            ScrollTo(0);
        else if (centred)
            ScrollTo(row - (RowsShown / 2));
        else
            ScrollTo(Math.Min(row, Math.Max(_firstRow, row - RowsShown + 1)));
    }

    private void ScrollTo(int row) => _firstRow = Math.Clamp(row, 0, Math.Max(0, _choices.Count - RowsShown));

    /// <summary>Under the box, or over it where that has more room, and never out of the window.</summary>
    private void PlaceList(BRect box)
    {
        if (!_isOpen || box.IsEmpty || Session is not { } session)
        {
            _list = BRect.Empty;
            return;
        }

        BSize window = session.Host.ViewportSize;
        double widest = _choices.Count == 0 ? 0 : _choices.Max(choice => BTextMeasurer.MeasureAdvance(choice, Font));
        double width = Math.Min(window.Width, Math.Max(box.Width, Math.Min(MaximumListWidth, Math.Ceiling(widest) + (2 * TextInset) + 10)));
        double below = Math.Max(0, window.Height - box.Bottom);
        double above = Math.Max(0, box.Top);
        double wanted = Math.Min(_choices.Count, MaximumRows) * RowHeight;
        bool isBelow = below >= wanted || below >= above;
        double height = Math.Max(RowHeight, Math.Floor(Math.Min(wanted, isBelow ? below : above) / RowHeight) * RowHeight);
        _list = new BRect(Math.Clamp(box.Left, 0, Math.Max(0, window.Width - width)), isBelow ? box.Bottom : box.Top - height, width, height);
        ScrollTo(_firstRow);
    }

    // --- Layout and drawing ------------------------------------------------------

    protected override BSize MeasureCore(BSize availableSize)
    {
        var inner = new BSize(Math.Max(0, _size.Width - ArrowSlot), _size.Height);
        _field.Measure(inner);
        _text.Measure(new BSize(Math.Max(0, inner.Width - TextInset), _size.Height));
        return ConstrainSize(_size, availableSize);
    }

    protected override void ArrangeCore(BRect finalRect)
    {
        double inner = Math.Max(0, finalRect.Width - ArrowSlot);
        double line = BTextMeasurer.GetLineHeight(Font);
        _field.Arrange(_isOpen && !finalRect.IsEmpty
            ? new BRect(finalRect.Left + 1, finalRect.Top + 1, Math.Max(0, inner - 1), Math.Max(0, finalRect.Height - 2)) : BRect.Empty);
        _text.Arrange(finalRect.IsEmpty ? BRect.Empty
            : new BRect(finalRect.Left + TextInset, finalRect.Top + Math.Max(0, (finalRect.Height - line) / 2), Math.Max(0, inner - TextInset), line));
        PlaceList(finalRect);
    }

    protected override void RenderCore(UiRenderContext context)
    {
        BRenderList list = context.RenderList;
        StandardControlPaint.FillRounded(list, Bounds, _isHovered && IsEnabled && !_isOpen ? WriterPalette.ToolbarButtonHover : WriterPalette.ToolbarButton, CornerRadius);
        if (_isOpen)
        {
            context.Defer(RenderList);
            _field.Render(context);
            StandardControlPaint.StrokeRounded(list, Bounds, _problem is null ? WriterPalette.Accent : WriterPalette.ProblemMark, CornerRadius, 2);
        }
        else
        {
            _text.Foreground = !IsEnabled ? WriterPalette.Disabled : _value is null ? WriterPalette.Muted : WriterPalette.Title;
            _text.Render(context);
            StandardControlPaint.StrokeRounded(list, Bounds, WriterPalette.ToolbarButtonBorder, CornerRadius, 1);
            if (IsFocused && Session?.IsFocusVisible == true)
                StandardControlPaint.StrokeRounded(list, StandardControlPaint.Inset(Bounds, 2), WriterPalette.Accent, CornerRadius - 2, 1);
        }

        double top = Bounds.Top + Math.Max(0, (Bounds.Height - BTextMeasurer.GetLineHeight(Font)) / 2);
        StandardControlPaint.DrawText(list, _isOpen ? "^" : "v", Font, IsEnabled ? WriterPalette.Title : WriterPalette.Disabled,
            new BPoint(Bounds.Right - ArrowInset, top), context.Host.Scale);
    }

    private void RenderList(UiRenderContext context)
    {
        if (!_isOpen || _list.IsEmpty)
            return;

        BRenderList list = context.RenderList;
        double inset = (RowHeight - BTextMeasurer.GetLineHeight(Font)) / 2;
        if (_problem is { } problem)
        {
            // In the place of the list, because there is nothing in it to choose.
            double width = Math.Max(_list.Width, Math.Ceiling(BTextMeasurer.MeasureAdvance(problem, Font)) + (2 * TextInset));
            BSize window = context.Host.ViewportSize;
            var box = new BRect(Math.Clamp(_list.Left, 0, Math.Max(0, window.Width - width)),
                _list.Top >= Bounds.Bottom ? _list.Top : Bounds.Top - RowHeight, width, RowHeight);
            StandardControlPaint.FillRounded(list, box, WriterPalette.ProblemSurface, CornerRadius);
            StandardControlPaint.StrokeRounded(list, box, WriterPalette.ProblemMark, CornerRadius, 1);
            StandardControlPaint.DrawText(list, problem, Font, WriterPalette.Title, new BPoint(box.Left + TextInset, box.Top + inset), context.Host.Scale);
            return;
        }

        StandardControlPaint.FillRounded(list, _list, WriterPalette.MenuPopup, CornerRadius);
        list.PushClip(_list);
        int rows = RowsShown;
        for (int row = _firstRow; row < Math.Min(_choices.Count, _firstRow + rows); row++)
        {
            var place = new BRect(_list.Left, _list.Top + ((row - _firstRow) * RowHeight), _list.Width, RowHeight);
            if (row == _marked || row == _pointed)
                list.FillRect(StandardControlPaint.Inset(place, 2), row == _marked ? WriterPalette.MenuSelected : WriterPalette.ToolbarButtonHover);
            StandardControlPaint.DrawText(list, _choices[row], Font, WriterPalette.Title, new BPoint(place.Left + TextInset, place.Top + inset), context.Host.Scale);
        }

        // How far down a long list this is.
        if (_choices.Count > rows)
        {
            double height = Math.Max(16, _list.Height * rows / _choices.Count);
            double top = _list.Top + ((_list.Height - height) * _firstRow / (_choices.Count - rows));
            StandardControlPaint.FillRounded(list, new BRect(_list.Right - 7, top + 2, 4, Math.Max(0, height - 4)), WriterPalette.ToolbarButtonBorder, 2);
        }

        list.PopClip();
        StandardControlPaint.StrokeRounded(list, _list, WriterPalette.ToolbarButtonBorder, CornerRadius, 1);
    }

    protected override UiSemanticNode GetSemanticNodeCore()
    {
        UiSemanticState state = Visibility == UiVisibility.Visible ? UiSemanticState.Visible : UiSemanticState.None;
        if (IsEnabled)
            state |= UiSemanticState.Enabled;
        if (IsFocused)
            state |= UiSemanticState.Focused;
        state |= _isOpen ? UiSemanticState.Expanded : UiSemanticState.Collapsed;
        return base.GetSemanticNodeCore() with
        {
            Role = UiSemanticRole.ComboBox,
            Name = _name + ": " + (_value ?? Mixed.ToLowerInvariant()),
            State = state,
            Description = _problem,
        };
    }

    private void Fill(string text)
    {
        _isFilling = true;
        _field.Text = text;
        _isFilling = false;
    }

    private void Redraw() =>
        Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
}
