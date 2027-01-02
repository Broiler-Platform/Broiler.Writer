using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.ScrollView;
using Broiler.UI.ScrollView.Standard;

namespace Broiler.Writer;

/// <summary>
/// What is in a dialog of the Writer's own: what it is about, the fields with a label over each, a line for
/// what is wrong, and the buttons.
/// </summary>
/// <remarks>
/// <para>
/// Every line is shown to its end. What has no room scrolls, which is how a long form fits on a phone whose
/// keyboard covers half of it. It used to be squeezed until its labels were cut.
/// </para>
/// <para>
/// Enter presses the main button from every field, and the keyboard is always on something in the form. On the
/// frame of the dialog, where a click on an empty spot used to leave it, Enter closed the dialog and applied
/// nothing of what had been typed.
/// </para>
/// </remarks>
internal sealed class WriterForm : UiElement
{
    private const double ActionGap = 12;
    private const double ErrorHeight = 20;
    private const double ErrorIndent = 22;

    private readonly Rows _rows;
    private readonly StandardScrollView _scroll;
    private readonly StandardLabel _error;
    private readonly WriterActionRows _actions;
    private readonly StandardButton _main;
    private readonly UiElement[] _fields;
    private readonly WriterDialogKeyboard _keyboard;
    private UiElement? _wrong;
    private (BColor Border, BColor Ring) _unmarked;

    /// <param name="heading">What it is about, where the title does not say so, or nothing.</param>
    /// <param name="introduction">What there is to know before filling it in, or nothing.</param>
    /// <param name="fields">The fields from the top, each with what stands over it. One that text is edited in takes the height that is left.</param>
    /// <param name="answers">
    /// The buttons that end the dialog, the way out last. The main one, which Enter presses, is the first, or
    /// the one that is marked as the default already, for a question whose other answers all lose something.
    /// </param>
    /// <param name="others">The buttons that do something else, at the left.</param>
    public WriterForm(string heading, string introduction, IReadOnlyList<(string Label, UiElement Field)> fields,
        StandardButton[] answers, params StandardButton[] others)
    {
        _fields = [.. fields.Select(field => field.Field)];
        _rows = new Rows(heading, introduction, fields);
        _scroll = new StandardScrollView
        {
            Constraint = UiScrollConstraint.ConstrainWidth,
            HorizontalScrollBarVisibility = UiScrollBarVisibility.Hidden,
            ScrollbarGap = 8,
        };
        _scroll.AddChild(_rows);
        _error = new StandardLabel { Font = WriterDialogs.LabelFont, Foreground = WriterPalette.ProblemMark, Wrapping = UiTextWrapping.Wrap };
        SetHiddenFromAccessibility(_error, true);
        _main = answers.FirstOrDefault(answer => answer.IsDefault) ?? answers[0];
        _main.IsDefault = true;
        foreach (StandardButton answer in answers)
            answer.PreferredSize = new BSize(Math.Max(88, answer.PreferredSize.Width), 0);
        _actions = new WriterActionRows(others, answers) { Gap = 8, RowHeight = 32 };
        _keyboard = new WriterDialogKeyboard(this, () => Start ?? _fields.FirstOrDefault(field => field.CanFocus) ?? _main, Begin);

        AddChild(_scroll);
        AddChild(_error);
        foreach (StandardButton button in others.Concat(answers))
            AddChild(button);

        foreach (UiElement field in _fields)
        {
            if (field is StandardEdit edit)
            {
                edit.Submitted += (_, _) => _main.Click();
                edit.TextChanged += (_, _) => Forgive();
            }
            else if (field is StandardComboBox list)
            {
                list.SelectionChanged += (_, _) => Forgive();
            }
        }
    }

    /// <summary>The field the keyboard starts in, if that is not the first.</summary>
    public UiElement? Start { get; init; }

    /// <summary>How wide the dialog is to be, where the window has the room.</summary>
    public double WantedWidth { get; set; } = WriterDialogs.Width;

    /// <summary>How high the dialog is at least, for one with text to read or to write.</summary>
    public double LeastHeight { get; set; }

    /// <summary>What is said to be wrong, or nothing.</summary>
    public string Error => _error.Text;

    /// <summary>The height at which everything can be seen at <paramref name="width"/>.</summary>
    public double HeightFor(double width) => _rows.HeightFor(width, tightness: 0) + ErrorHeight + ActionGap + _actions.HeightFor(width);

    /// <summary>
    /// Says why the form cannot be applied, and goes to the field that is to blame, if it is one. What is wrong
    /// used to take the place of the introduction, in the same letters, and named no field.
    /// </summary>
    /// <param name="field">Which field, counted from the top, or -1 if it is none.</param>
    public void Refuse(string error, int field = -1)
    {
        Forgive();
        _error.Text = error;
        SetHiddenFromAccessibility(_error, false);
        if (field >= 0)
        {
            _wrong = _fields[field];
            _unmarked = Mark(_wrong, WriterPalette.ProblemMark, WriterPalette.ProblemMark);

            // A screen reader says it again for whoever comes back to the field.
            _wrong.ToolTipText = error;
            Session?.SetFocus(_wrong);
            (_wrong as StandardEdit)?.SelectAll();
            _wrong.BringIntoView();
        }

        Session?.AnnounceStatus(_error, error);
        Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>Takes back what was said to be wrong, as soon as something is changed.</summary>
    private void Forgive()
    {
        if (_wrong is not null)
        {
            Mark(_wrong, _unmarked.Border, _unmarked.Ring);
            _wrong.ToolTipText = string.Empty;
            _wrong = null;
        }

        if (_error.Text.Length == 0)
            return;
        _error.Text = string.Empty;
        SetHiddenFromAccessibility(_error, true);
        Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    /// <summary>Gives a field a frame in these colors, and returns those it had.</summary>
    private static (BColor Border, BColor Ring) Mark(UiElement field, BColor border, BColor ring)
    {
        (BColor, BColor) before = default;
        if (field is StandardEdit edit)
        {
            before = (edit.BorderColor, edit.FocusRing);
            (edit.BorderColor, edit.FocusRing) = (border, ring);
        }
        else if (field is StandardComboBox list)
        {
            before = (list.BorderColor, list.FocusRing);
            (list.BorderColor, list.FocusRing) = (border, ring);
        }

        return before;
    }

    // --- The keyboard ----------------------------------------------------------------

    protected override void OnAttached()
    {
        base.OnAttached();
        _keyboard.Follow(Session);
    }

    protected override void OnDetached()
    {
        _keyboard.Follow(null);
        base.OnDetached();
    }

    /// <param name="first">What has the keyboard to begin with.</param>
    private void Begin(UiElement first)
    {
        // What is typed first takes the place of what is there.
        (first as StandardEdit)?.SelectAll();

        // What a question says is no part of its buttons, which is all a screen reader would read out.
        if (_fields.Length == 0)
            Session?.AnnounceStatus(this, _rows.Text);
    }

    protected override bool OnInput(UiInputEvent input)
    {
        if (input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down && input.IsKey(0x0D, "Enter"))
        {
            _main.Click();
            return true;
        }

        // A press beside the fields is for nothing, and leaves the keyboard where it is.
        return input.Kind == UiInputEventKind.PointerButton && input.MouseButton == MouseButton.Left || base.OnInput(input);
    }

    // --- Layout and drawing ------------------------------------------------------------

    protected override BSize MeasureCore(BSize availableSize)
    {
        (double rows, double error) = HeightsIn(availableSize);
        _scroll.Measure(new BSize(availableSize.Width, rows));
        _error.Measure(new BSize(Math.Max(0, availableSize.Width - ErrorIndent), error));
        _actions.Measure(availableSize.Width);
        return availableSize;
    }

    protected override void ArrangeCore(BRect bounds)
    {
        (double rows, double error) = HeightsIn(bounds.Size);
        var room = new BRect(bounds.Left, bounds.Top, bounds.Width, rows);
        bool isLess = rows < _scroll.Bounds.Height;
        _scroll.Arrange(room);

        // A phone shows its keyboard over half of the window once a field is pressed, and the field may be there.
        if (isLess && Session?.FocusedElement is { } focused && focused.IsDescendantOf(_rows))
        {
            focused.BringIntoView();
            _scroll.Arrange(room);
        }

        _error.Arrange(new BRect(bounds.Left + ErrorIndent, bounds.Top + rows, Math.Max(0, bounds.Width - ErrorIndent), error));
        double actions = _actions.HeightFor(bounds.Width);
        _actions.Arrange(new BRect(bounds.Left, bounds.Bottom - actions, bounds.Width, actions));
    }

    /// <summary>What is left for the fields, and what the line under them needs.</summary>
    private (double Rows, double Error) HeightsIn(BSize size)
    {
        double error = _error.Text.Length == 0 ? ErrorHeight
            : Math.Max(ErrorHeight, _error.Measure(new BSize(Math.Max(0, size.Width - ErrorIndent), double.PositiveInfinity)).Height);
        double rows = Math.Max(0, size.Height - _actions.HeightFor(size.Width) - ActionGap - error);

        _rows.FitInto(size.Width, rows);
        return (rows, error);
    }

    protected override void RenderCore(UiRenderContext context)
    {
        base.RenderCore(context);
        if (_error.Text.Length == 0)
            return;

        // The color alone says nothing to whoever cannot tell it from the others.
        WriterIcons.Problem(context.RenderList, new BRect(_error.Bounds.Left - ErrorIndent, _error.Bounds.Top + 1, 16, 16), WriterPalette.ProblemMark);
    }

    /// <summary>The heading, the introduction and the fields, which scroll together.</summary>
    private sealed class Rows : UiElement
    {
        private const double TextHeight = 96;

        private readonly List<(StandardLabel? Label, UiElement? Field)> _rows = [];
        private double _tightness;

        public Rows(string heading, string introduction, IReadOnlyList<(string Label, UiElement Field)> fields)
        {
            Text = string.Join(" ", new[] { heading, introduction }.Where(part => part.Length > 0));
            if (heading.Length > 0)
                Add(heading, WriterDialogs.HeadingFont, WriterPalette.Title, null);
            if (introduction.Length > 0)
                Add(introduction, WriterDialogs.TextFont, WriterPalette.Title, null);
            foreach ((string label, UiElement field) in fields)
                Add(label, WriterDialogs.LabelFont, WriterPalette.Muted, field);
        }

        /// <summary>The heading and the introduction.</summary>
        public string Text { get; }

        /// <summary>
        /// Moves the rows together as far as <paramref name="height"/> asks for, and no closer than they can be
        /// read. What has no room even then is scrolled to.
        /// </summary>
        public void FitInto(double width, double height)
        {
            double loose = HeightFor(width, tightness: 0);
            double given = loose - HeightFor(width, tightness: 1);
            double tightness = given > 0 ? Math.Clamp((loose - height) / given, 0, 1) : 0;
            SetAndInvalidate(ref _tightness, tightness, UiInvalidationKind.Measure | UiInvalidationKind.Arrange);
        }

        /// <param name="tightness">How close together the rows are, from 0 to 1.</param>
        public double HeightFor(double width, double tightness) =>
            _rows.Sum(row => HeightOf(row, width, tightness) + RowGap(tightness)) - RowGap(tightness);

        private static double FieldHeight(double tightness) => 30 - (4 * tightness);

        private static double LabelGap(double tightness) => 4 - (2 * tightness);

        private static double RowGap(double tightness) => 12 - (6 * tightness);

        private void Add(string text, BFontStyle font, BColor color, UiElement? field)
        {
            StandardLabel? label = text.Length == 0 ? null : new StandardLabel { Text = text, Font = font, Foreground = color, Wrapping = UiTextWrapping.Wrap };
            _rows.Add((label, field));
            if (label is not null)
                AddChild(label);
            if (field is null)
                return;

            // A list has nowhere to put its value but its name.
            if (field is StandardComboBox list)
                WriterAccessibleNames.NameWithValue(list, text);
            else if (label is not null)
                label.Target = field;
            AddChild(field);
        }

        private static double LabelHeight(StandardLabel? label, double width) =>
            label is null ? 0 : Math.Ceiling(label.Measure(new BSize(width, double.PositiveInfinity)).Height);

        private static double HeightOf((StandardLabel? Label, UiElement? Field) row, double width, double tightness) =>
            LabelHeight(row.Label, width) + (row.Label is null || row.Field is null ? 0 : LabelGap(tightness)) +
            (row.Field is null ? 0 : row.Field is UiRichEdit ? TextHeight : FieldHeight(tightness));

        protected override BSize MeasureCore(BSize availableSize)
        {
            double height = HeightFor(availableSize.Width, _tightness);
            foreach ((_, UiElement? field) in _rows)
                field?.Measure(new BSize(availableSize.Width, field is UiRichEdit ? TextHeight : FieldHeight(_tightness)));
            return new BSize(availableSize.Width, height);
        }

        protected override void ArrangeCore(BRect bounds)
        {
            double more = Math.Max(0, bounds.Height - HeightFor(bounds.Width, _tightness));
            double top = bounds.Top;
            foreach ((StandardLabel? label, UiElement? field) in _rows)
            {
                if (label is not null)
                {
                    double height = LabelHeight(label, bounds.Width);
                    label.Arrange(new BRect(bounds.Left, top, bounds.Width, height));
                    top += height + (field is null ? 0 : LabelGap(_tightness));
                }

                if (field is not null)
                {
                    double height = field is UiRichEdit ? TextHeight + more : FieldHeight(_tightness);
                    field.Measure(new BSize(bounds.Width, height));
                    field.Arrange(new BRect(bounds.Left, top, bounds.Width, height));
                    top += height;
                }

                top += RowGap(_tightness);
            }
        }
    }
}
