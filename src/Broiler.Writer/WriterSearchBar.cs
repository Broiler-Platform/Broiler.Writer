using System;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Color;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Button;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.Label;
using Broiler.UI.Label.Standard;
using Broiler.UI.Standard;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer;

/// <summary>A strip over the document to find text in it, and to replace what was found.</summary>
/// <remarks>
/// It is not a dialog. One would lie over the very text that is being looked for, and the document
/// goes on being there to be read and edited while the strip is open.
/// </remarks>
internal sealed class WriterSearchBar : UiElement
{
    private const double Margin = 24;
    private const double NarrowMargin = 12;
    private const double NarrowWidth = 600;
    private const double Padding = 6;
    private const double RowGap = 6;
    private const double Gap = 8;
    private const double MaximumField = 280;
    private const double MinimumMessage = 92;

    /// <summary>What a search does not look at, which is worth knowing when it has found nothing.</summary>
    private const string NotSearched = "Headers, footers, notes and the text of shapes are not searched.";

    private readonly WriterSearch _search;
    private readonly Action _showCodes;
    private readonly Action _leave;
    private readonly double _rowHeight;
    private readonly StandardLabel _findLabel = CreateLabel("Find");
    private readonly StandardLabel _replaceLabel = CreateLabel("Replace with");
    private readonly StandardLabel _message = CreateLabel(string.Empty);
    private readonly StandardEdit _find;
    private readonly StandardEdit _replace;
    private readonly StandardButton _previous;
    private readonly StandardButton _next;
    private readonly StandardToggleButton _matchCase;
    private readonly StandardToggleButton _wholeWords;
    private readonly StandardComboBox _scope;
    private readonly StandardButton _replaceOne;
    private readonly StandardButton _replaceAll;
    private readonly StandardButton _close;
    private StandardEdit _field;
    private bool _showsReplace;
    private bool _isFilling;

    /// <param name="search">What the strip is the controls of.</param>
    /// <param name="compact">Whether the buttons have to be big enough for a finger.</param>
    /// <param name="showCodes">Opens the Formatting Codes, which cannot be searched while they are put away.</param>
    /// <param name="leave">Gives the keyboard back to the text.</param>
    public WriterSearchBar(WriterSearch search, bool compact, Action showCodes, Action leave)
    {
        _search = search;
        _showCodes = showCodes;
        _leave = leave;
        _rowHeight = compact ? 40 : 30;

        // In the order Tab visits them, which is the order they are read in.
        AddChild(_findLabel);
        _find = _field = Field("Find");
        _find.TextChanged += (_, _) =>
        {
            if (!_isFilling)
                _search.SetQuery(_search.Query with { Text = _find.Text });
        };
        _previous = Button("Previous", "Previous result", "Previous result (Shift+F3)", () => _search.Move(forward: false), WriterIcons.PreviousPage);
        _next = Button("Next", "Next result", "Next result (F3)", () => _search.Move(forward: true), WriterIcons.NextPage);
        AddChild(_message);
        _matchCase = Toggle("Match case", "Only find it with the same capital and small letters",
            query => query with { MatchCase = !query.MatchCase });
        _wholeWords = Toggle("Whole words", "Only find it where it is not part of a longer word",
            query => query with { WholeWords = !query.WholeWords });
        _scope = new StandardComboBox
        {
            PreferredSize = new BSize(150, _rowHeight),
            ItemHeight = compact ? 40 : 26,
            Font = new BFontStyle("Segoe UI", 13),
            Background = WriterPalette.ToolbarButton,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            PopupBackground = WriterPalette.MenuPopup,
            SelectedBackground = WriterPalette.MenuSelected,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };
        _scope.SetItems([new UiComboBoxItem("document", "Text and tables"), new UiComboBoxItem("codes", "Formatting Codes")]);
        _scope.SelectIndex(0);
        WriterAccessibleNames.NameWithValue(_scope, "Search in");
        _scope.SelectionChanged += (_, _) =>
        {
            if (_isFilling)
                return;
            var scope = (WriterSearchScope)_scope.SelectedIndex;
            if (scope == WriterSearchScope.FormattingCodes)
                _showCodes();
            _search.SetScope(scope);
        };
        AddChild(_scope);
        AddChild(_replaceLabel);
        _replace = Field("Replace with");
        _replaceOne = Button("Replace", "Replace", "Replace this one and go to the next", () => _search.Replace(_replace.Text));
        _replaceAll = Button("Replace all", "Replace all", "Replace every result. One undo takes all of it back.", () => _search.ReplaceAll(_replace.Text));
        _close = Button("Close", "Close", "Close (Escape)", Close, WriterIcons.Close);

        Visibility = UiVisibility.Collapsed;
        _search.Changed += (_, _) => Follow();
        Follow();
    }

    public bool IsOpen => Visibility == UiVisibility.Visible;

    /// <summary>Whether the keyboard is in the strip.</summary>
    public bool HasFocus => Session?.FocusedElement?.IsDescendantOf(this) == true;

    /// <summary>Whether an input method is at work in one of the fields, and has the keys.</summary>
    public bool IsComposing => _find.CompositionText.Length > 0 || _replace.CompositionText.Length > 0;

    /// <summary>Opens the strip, or goes back to it when it is open.</summary>
    /// <param name="replace">Whether the second row is wanted.</param>
    /// <param name="text">What to look for, or null for what was looked for last.</param>
    public void Open(bool replace, WriterSearchScope scope, string? text)
    {
        bool isBack = IsOpen && HasFocus;
        _showsReplace = replace || IsOpen && _showsReplace;
        Visibility = UiVisibility.Visible;
        Fill(text ?? _search.Query.Text);
        if (isBack)
            _search.SetScope(scope);
        else
            _search.Open(scope, text);
        Follow();
        Invalidate(UiInvalidationKind.Measure | UiInvalidationKind.Arrange | UiInvalidationKind.Render);

        // What to look for is known when it was selected or is already there. The other field is next.
        FocusField(replace && _replace.IsEnabled && _find.Text.Length > 0 && (isBack || text is not null) ? _replace : _find);
    }

    /// <summary>Puts the strip away. What was shown last stays selected.</summary>
    public void Close()
    {
        if (!IsOpen)
            return;

        bool hadFocus = HasFocus;
        Visibility = UiVisibility.Collapsed;
        _search.Close();
        if (hadFocus)
            _leave();
    }

    /// <summary>Gives the keyboard to the field that had it last.</summary>
    public void FocusLastField() => Session?.SetFocus(_field);

    /// <summary>
    /// Acts on the keys that mean something in the strip, before the control that has the focus gets
    /// them. Call it with every input. True when <paramref name="input"/> was for that.
    /// </summary>
    public bool HandleKey(UiInputEvent input)
    {
        if (!IsOpen || Session is not { FocusedElement: { } focused } session || !focused.IsDescendantOf(this))
            return false;
        if (focused == _find || focused == _replace)
            _field = (StandardEdit)focused;

        const KeyboardModifierState chords = KeyboardModifierState.Control | KeyboardModifierState.Alt |
            KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;
        if (input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down ||
            (input.KeyModifiers & chords) != 0 || _scope.IsDropDownOpen || IsComposing)
        {
            return false;
        }

        bool shift = (input.KeyModifiers & KeyboardModifierState.Shift) != 0;
        if (input.IsKey(0x1B, "Escape"))
        {
            Close();
            return true;
        }

        if (input.IsKey(0x09, "Tab"))
            return new StandardFocusScope(session).MoveFocus(shift ? -1 : 1, this);
        if (!input.IsKey(0x0D, "Enter"))
            return false;

        if (focused == _find)
            _search.Move(forward: !shift);
        else if (focused == _replace && _search.CanReplace)
            _search.Replace(_replace.Text);
        else
            return false;
        return true;
    }

    protected override BSize MeasureCore(BSize availableSize) =>
        new(availableSize.Width, Lay(availableSize.Width, (element, place) => element.Measure(new BSize(place.Width, place.Height))));

    protected override void ArrangeCore(BRect bounds) => Lay(bounds.Width, (element, place) =>
        element.Arrange(place.IsEmpty ? BRect.Empty : new BRect(bounds.Left + place.Left, bounds.Top + place.Top, place.Width, place.Height)));

    protected override void RenderCore(UiRenderContext context)
    {
        context.RenderList.FillRect(Bounds, WriterPalette.ToolbarSurface);
        context.RenderList.FillRect(new BRect(Bounds.Left, Bounds.Bottom - 1, Bounds.Width, 1), WriterPalette.MenuRule);
        base.RenderCore(context);
    }

    protected override UiSemanticNode GetSemanticNodeCore()
    {
        UiSemanticNode node = base.GetSemanticNodeCore();
        return node with
        {
            Role = UiSemanticRole.Group,
            Name = _showsReplace ? "Find and replace" : "Find",
            State = node.State | UiSemanticState.Enabled,
        };
    }

    /// <summary>
    /// Gives every control its place in a strip of a width, measured from its corner, and returns the
    /// height that takes. What does not fit beside the field gets a row of its own, and the message has
    /// whatever is left.
    /// </summary>
    private double Lay(double width, Action<UiElement, BRect> place)
    {
        double margin = width < NarrowWidth ? NarrowMargin : Margin;
        double inner = Math.Max(0, width - (2 * margin));
        double left = margin;
        double top = Padding;

        // A name over each field is the first thing a phone has no room for. Each has it for a hint.
        bool named = width >= NarrowWidth;
        double name = !named ? 0 : _showsReplace ? Math.Max(WidthOf(_findLabel), WidthOf(_replaceLabel)) : WidthOf(_findLabel);
        double indent = named ? name + Gap : 0;
        double icon = _rowHeight + 2;
        double cases = ButtonWidth(_matchCase.Text, _matchCase.Font);
        double words = ButtonWidth(_wholeWords.Text, _wholeWords.Font);
        double scope = _scope.PreferredSize.Width;
        double options = cases + words + scope + (3 * Gap);
        double room = inner - indent - (4 * Gap) - (3 * icon) - MinimumMessage + Gap;
        bool isOneRow = room - options >= MaximumField * 0.6;
        double free = isOneRow ? room - options : room;
        double field = Math.Clamp(free, 0, MaximumField);

        Put(_findLabel, named ? name : 0);
        Put(_find, field);
        Put(_previous, icon, gap: 2);
        Put(_next, icon);
        Put(_message, MinimumMessage + Math.Max(0, free - field));
        place(_close, new BRect(margin + inner - icon, top, icon, _rowHeight));
        if (!isOneRow)
        {
            NextRow(margin + indent);
            scope = Math.Min(scope, Math.Max(0, margin + inner - left - cases - words - (2 * Gap)));
        }

        Put(_matchCase, cases);
        Put(_wholeWords, words);
        Put(_scope, scope);

        if (_showsReplace)
        {
            NextRow(margin);
            double one = ButtonWidth(_replaceOne.Text, _replaceOne.Font);
            double all = ButtonWidth(_replaceAll.Text, _replaceAll.Font);
            Put(_replaceLabel, named ? name : 0);
            Put(_replace, Math.Clamp(inner - indent - one - all - (2 * Gap), 0, named ? field : MaximumField));
            Put(_replaceOne, one);
            Put(_replaceAll, all);
        }
        else
        {
            foreach (UiElement element in new UiElement[] { _replaceLabel, _replace, _replaceOne, _replaceAll })
                place(element, BRect.Empty);
        }

        return top + _rowHeight + Padding;

        void Put(UiElement element, double size, double gap = Gap)
        {
            if (size <= 0)
            {
                place(element, BRect.Empty);
                return;
            }

            // A label is as tall as its line, in the middle of the row.
            double height = element is StandardLabel label ? BTextMeasurer.GetLineHeight(label.Font) : _rowHeight;
            place(element, new BRect(left, top + ((_rowHeight - height) / 2), size, height));
            left += size + gap;
        }

        void NextRow(double from)
        {
            top += _rowHeight + RowGap;
            left = from;
        }
    }

    /// <summary>Brings the controls in line with the search.</summary>
    private void Follow()
    {
        bool isLooking = _search.Query.Text.Length > 0;
        _previous.IsEnabled = _next.IsEnabled = isLooking;
        _replace.IsEnabled = _search.CanReplace;
        _replaceOne.IsEnabled = _replaceAll.IsEnabled = isLooking && _search.CanReplace;
        foreach ((StandardToggleButton button, bool isOn) in new[] { (_matchCase, _search.Query.MatchCase), (_wholeWords, _search.Query.WholeWords) })
        {
            button.IsChecked = isOn;
            button.BorderColor = isOn ? WriterPalette.Accent : WriterPalette.ToolbarButtonBorder;
        }

        _isFilling = true;
        _scope.SelectIndex((int)_search.Scope);
        _isFilling = false;
        _scope.ToolTipText = _search.Scope == WriterSearchScope.Document ? "Where to look. " + NotSearched
            : "Where to look. What is found in the codes can be gone to and not replaced.";

        bool isNothing = _search.Message == "No results";
        _message.Text = _search.Message;
        _message.Foreground = isNothing ? WriterPalette.ProblemMark : WriterPalette.Muted;
        _message.ToolTipText = isNothing && _search.Scope == WriterSearchScope.Document
            ? "No results. " + NotSearched : _search.Message;
        SetHiddenFromAccessibility(_message, _search.Message.Length == 0);
        foreach (UiElement element in new UiElement[] { _replaceLabel, _replace, _replaceOne, _replaceAll })
            element.Visibility = _showsReplace ? UiVisibility.Visible : UiVisibility.Collapsed;
        Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    private void Fill(string text)
    {
        _isFilling = true;
        _find.Text = text;
        _isFilling = false;
    }

    private void FocusField(StandardEdit field)
    {
        _field = field;
        Session?.SetFocus(field);
        field.SelectAll();
    }

    private StandardEdit Field(string name)
    {
        var field = new StandardEdit
        {
            AccessibleName = name,
            PlaceholderText = name,
            PreferredSize = new BSize(MaximumField, _rowHeight),
            Font = new BFontStyle("Segoe UI", 13),
            BorderColor = WriterPalette.ToolbarButtonBorder,
            Foreground = WriterPalette.Title,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };
        AddChild(field);
        return field;
    }

    private StandardButton Button(string text, string name, string toolTip, Action action, Action<BRenderList, BRect, BColor>? icon = null)
    {
        StandardButton button = WriterQuietButton.Create(text, name, toolTip, _rowHeight, action, icon);
        if (icon is null)
        {
            button.Background = WriterPalette.ToolbarButton;
            button.BorderColor = WriterPalette.ToolbarButtonBorder;
        }

        button.Clicked += (_, pressed) => ReturnAfter(pressed.Reason);
        AddChild(button);
        return button;
    }

    private StandardToggleButton Toggle(string text, string toolTip, Func<WriterSearchQuery, WriterSearchQuery> change)
    {
        var button = new StandardToggleButton
        {
            Text = text,
            ToolTipText = toolTip,
            PreferredSize = new BSize(0, _rowHeight),
            Font = new BFontStyle("Segoe UI", 13),
            PaddingX = 7,
            PaddingY = 0,
            Background = WriterPalette.ToolbarButton,
            CheckedBackground = WriterPalette.ToolbarButtonActive,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            HoverBackground = WriterPalette.ToolbarButtonHover,
            PressedBackground = WriterPalette.ToolbarButtonPressed,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };
        button.Clicked += (_, pressed) =>
        {
            _search.SetQuery(change(_search.Query));
            Follow();
            ReturnAfter(pressed.Reason);
        };
        AddChild(button);
        return button;
    }

    /// <summary>
    /// Somebody who works with the mouse goes on typing in the field. Somebody who came to a button with
    /// the keyboard wants to press it again.
    /// </summary>
    private void ReturnAfter(UiButtonActivationReason reason)
    {
        if (reason == UiButtonActivationReason.Pointer && IsOpen)
            FocusLastField();
    }

    private static double ButtonWidth(string text, BFontStyle font) => WriterQuietButton.WidthOf(text, font);

    private static double WidthOf(StandardLabel label) => Math.Ceiling(BTextMeasurer.MeasureAdvance(label.Text, label.Font)) + 1;

    private static StandardLabel CreateLabel(string text) => new()
    {
        Text = text,
        Font = new BFontStyle("Segoe UI", 13),
        Foreground = WriterPalette.Muted,
        Trimming = UiTextTrimming.CharacterEllipsis,
    };
}
