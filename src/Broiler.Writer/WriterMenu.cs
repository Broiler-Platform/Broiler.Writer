using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.Input.Keyboard;
using Broiler.Input.Mouse;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.Menu;

namespace Broiler.Writer;

/// <summary>The menu bar and the menus it drops down, or the one menu that comes up where the mouse is.</summary>
/// <remarks>
/// <para>
/// Broiler.UI's menu puts an "x " in front of what is on and a " >" behind what has more, as letters of the
/// label, and leaves the keys out. It is also cut off at the bottom of a low window. This one draws columns,
/// and scrolls.
/// </para>
/// <para>
/// The keyboard is really on the entry it has reached, so that a screen reader follows it. All of it is given
/// back when the menu closes, and the menu closes before a command runs: one that opens a dialog then finds
/// everything as it is to be when the dialog closes again.
/// </para>
/// </remarks>
internal sealed class WriterMenu : UiMenu, IUiExpandable
{
    private const double TitlePadding = 12;
    private const double LeastTitlePadding = 4;
    private const double TouchSlop = 8;

    private static readonly BFontStyle Font = new("Segoe UI", 14);

    private readonly double _rowHeight;
    private readonly bool _isCompact;
    private readonly bool _isContextMenu;
    private readonly List<WriterMenuEntry> _titles = [];
    private readonly List<WriterMenuPopup> _popups = [];
    private readonly HashSet<UiMenuItem> _partlyOn = [];
    private UiElement? _focusBefore;
    private BPoint _anchor;

    /// <summary>Where the mouse was seen last, or null while it has not been since a menu opened.</summary>
    private BPoint? _mouse;
    private bool _showsMore;
    private Press _press;
    private (long Contact, WriterMenuPopup Popup, double Start, double Last, bool Scrolls)? _touch;

    /// <summary>What the left button went down on.</summary>
    private enum Press
    {
        Nothing = 0,
        Title,
        Entry,
        Arrow,
    }

    /// <param name="commands">What the entries stand for, by their command names.</param>
    /// <param name="items">The menus of the bar.</param>
    /// <param name="compactMode">Whether it is worked with a finger, and without a keyboard.</param>
    public WriterMenu(WriterCommands commands, IReadOnlyList<UiMenuItem> items, bool compactMode)
    {
        CommandDispatcher = commands;
        MenuBarHeight = compactMode ? 40 : 30;
        _rowHeight = compactMode ? 44 : 28;
        _isCompact = compactMode;
        AccessibleName = "Menu bar";
        Focusable = true;
        PreferredSize = new BSize(0, MenuBarHeight);
        SetItems(items);
        Check(items);
        foreach (UiMenuItem item in items)
        {
            var title = new WriterMenuEntry(item, Font, isTitle: true, showsKeys: false, Expand);
            title.Clicked += (_, _) => PressTitle(_titles.IndexOf(title));
            _titles.Add(title);
            AddChild(title);
        }

        OpenStateChanged += (_, _) => Show();
    }

    /// <summary>A menu with no bar, for <see cref="OpenAt(BPoint)"/>.</summary>
    /// <param name="menu">What the entries are about, and the entries.</param>
    public WriterMenu(WriterCommands commands, UiMenuItem menu, bool compactMode)
        : this(commands, [menu], compactMode)
    {
        _isContextMenu = true;
        MenuBarHeight = 0;
        PreferredSize = default;
        AccessibleName = menu.Text;

        // There is no title to be seen, and nothing at all while it is closed.
        SetHiddenFromAccessibility(_titles[0], true);
        SetHiddenFromAccessibility(this, true);
        OpenStateChanged += (_, _) => SetHiddenFromAccessibility(this, !IsOpen);
    }

    /// <summary>An entry that names no command there is would be unavailable for ever, and nobody would know why.</summary>
    private void Check(IEnumerable<UiMenuItem> items)
    {
        foreach (UiMenuItem item in items)
        {
            if (!string.IsNullOrEmpty(item.CommandName) && !CommandDispatcher.Has(item.CommandName))
                throw new InvalidOperationException($"The menu entry '{item.Text}' names a command there is not, '{item.CommandName}'.");
            Check(item.Children);
        }
    }

    public WriterCommands CommandDispatcher { get; }

    public double MenuBarHeight { get; }

    /// <summary>The menus that are open, from the one under its title to the last beside another.</summary>
    public IReadOnlyList<WriterMenuPopup> Popups => _popups;

    /// <summary>The titles on the bar.</summary>
    public IReadOnlyList<WriterMenuEntry> Titles => _titles;

    /// <summary>The entry the keyboard has reached, or null when it is on a title or nothing is open.</summary>
    public WriterMenuEntry? Highlighted => !IsOpen || SelectedPath.Count < 2 || SelectedPath.Count - 2 >= _popups.Count
        ? null : _popups[SelectedPath.Count - 2].EntryAt(SelectedPath[^1]);

    public override BRect OverlayBounds
    {
        get
        {
            if (_popups.Count == 0)
                return BRect.Empty;
            double left = _popups.Min(popup => popup.Bounds.Left);
            double top = _popups.Min(popup => popup.Bounds.Top);
            return new BRect(left, top, _popups.Max(popup => popup.Bounds.Right) - left, _popups.Max(popup => popup.Bounds.Bottom) - top);
        }
    }

    /// <summary>Opens the first menu and takes the keyboard for it.</summary>
    public bool OpenPopup() => OpenTitle(0);

    /// <summary>Opens a menu that has no bar, with a corner at a point of the window.</summary>
    public bool OpenAt(BPoint point)
    {
        _anchor = point;
        return OpenTitle(0);
    }

    /// <summary>Closes every menu, and gives the keyboard back to what had it.</summary>
    public bool ClosePopup() => CloseAll(givesKeyboardBack: true);

    private bool CloseAll(bool givesKeyboardBack)
    {
        if (!IsOpen)
            return false;

        if (Session is { } session)
        {
            session.SemanticChanged -= FollowKeyboard;
            session.ReleaseInputCapture(this);

            // The entry that has the keyboard is about to go, and would take it along.
            if (givesKeyboardBack)
                session.SetFocus(_focusBefore is { } before && before.Session == session ? before : _isContextMenu ? null : this);
        }

        _focusBefore = null;
        _touch = null;
        _press = Press.Nothing;
        return Close();
    }

    /// <summary>
    /// Closes the menu when something else takes the keyboard, such as a dialog that was not asked for here.
    /// The menu would stay in front of it, and is no way back from it either.
    /// </summary>
    private void FollowKeyboard(object? sender, UiSemanticChangedEventArgs e)
    {
        if (e.Change == UiSemanticChangeKind.FocusChanged && Session?.FocusedElement is { } focused &&
            focused != this && !focused.IsDescendantOf(this))
        {
            CloseAll(givesKeyboardBack: false);
        }
    }

    /// <summary>Shows an entry as on, as off, or as on for only some of what it is about, which is null.</summary>
    public void Mark(UiMenuItem item, bool? isOn)
    {
        item.IsChecked = isOn == true;
        if (isOn is null)
            _partlyOn.Add(item);
        else
            _partlyOn.Remove(item);
    }

    /// <summary>Brings the entries that are shown in line with what their commands could do now.</summary>
    public void Refresh()
    {
        foreach (WriterMenuEntry entry in _popups.SelectMany(popup => popup.Entries))
            (entry.IsEnabled, entry.IsOn) = StateOf(entry.Item);
    }

    bool IUiExpandable.Expand() => OpenPopup();

    bool IUiExpandable.Collapse() => ClosePopup();

    private (bool IsEnabled, bool? IsOn) StateOf(UiMenuItem item) => (
        item.IsEnabled && (item.Children.Count > 0 || string.IsNullOrEmpty(item.CommandName) || CommandDispatcher.CanExecute(item.CommandName)),
        _partlyOn.Contains(item) ? null : item.IsChecked);

    // --- What is shown -----------------------------------------------------------

    private bool OpenTitle(int title)
    {
        if (IsOpen || Session is not { } session || (uint)title >= (uint)_titles.Count)
            return false;

        _focusBefore = session.FocusedElement;
        _mouse = null;
        SetSelectedPath([title]);
        _showsMore = true;
        session.CaptureInput(this);
        if (!Open())
            return false;
        session.SemanticChanged += FollowKeyboard;
        return true;
    }

    /// <param name="showsMore">Whether the entries behind the last one of <paramref name="path"/> are shown with it.</param>
    private void Select(IReadOnlyList<int> path, bool showsMore)
    {
        SetSelectedPath(path);
        _showsMore = showsMore;
        Show();
    }

    /// <summary>Brings the menus, the marks and the keyboard in line with the path that is selected.</summary>
    private void Show()
    {
        int[] path = IsOpen ? [.. SelectedPath] : [];
        var parents = new List<UiMenuItem>();
        for (int length = 1; length <= path.Length; length++)
        {
            UiMenuItem? item = GetItem(path[..length]);
            bool isLast = length == path.Length;
            if (item is null || item.Children.Count == 0 || isLast && length > 1 && !_showsMore)
                break;
            parents.Add(item);
        }

        int kept = 0;
        while (kept < _popups.Count && kept < parents.Count && ReferenceEquals(_popups[kept].Item, parents[kept]))
            kept++;
        WriterMenuPopup[] gone = [.. _popups.Skip(kept)];
        _popups.RemoveRange(kept, gone.Length);
        foreach (UiMenuItem parent in parents.Skip(kept))
        {
            var popup = new WriterMenuPopup(parent, Font, _rowHeight, showsKeys: !_isCompact, StateOf, Expand, PressEntry)
            {
                IsSaidByMenu = _isContextMenu && _popups.Count == 0,
            };
            _popups.Add(popup);
            AddChild(popup);
        }

        PlacePopups();

        // A menu without a bar has no title that could take the keyboard before an entry does.
        UiElement? reached = _isContextMenu && IsOpen ? this : null;
        for (int index = 0; index < _titles.Count; index++)
        {
            bool isOpen = path.Length > 0 && path[0] == index;
            _titles[index].IsHighlighted = _titles[index].IsExpanded = isOpen;
            if (isOpen)
                reached ??= _titles[index];
        }

        for (int depth = 0; depth < _popups.Count; depth++)
        {
            WriterMenuEntry? selected = depth + 1 < path.Length ? _popups[depth].EntryAt(path[depth + 1]) : null;
            foreach (WriterMenuEntry entry in _popups[depth].Entries)
            {
                entry.IsHighlighted = entry == selected;
                entry.IsExpanded = entry == selected && depth + 1 < _popups.Count;
            }

            reached = selected ?? reached;
        }

        if (reached is not null)
            Session?.SetFocus(reached);
        foreach (WriterMenuPopup popup in gone)
        {
            RemoveChild(popup);
            popup.Dispose();
        }

        Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render | UiInvalidationKind.Semantic);
    }

    private void PlacePopups()
    {
        if (_popups.Count == 0 || Session is not { } session)
            return;

        BSize window = session.Host.ViewportSize;
        for (int depth = 0; depth < _popups.Count; depth++)
        {
            WriterMenuPopup popup = _popups[depth];
            double width = Math.Min(popup.Wanted.Width, Math.Max(0, window.Width - WriterMenuPopup.Margin));
            if (depth == 0 && _isContextMenu)
            {
                // Below the point, or above it where that has the room, and over it where neither has.
                double tall = Math.Min(popup.Wanted.Height, window.Height - (2 * WriterMenuPopup.Margin));
                double top = _anchor.Y + tall + WriterMenuPopup.Margin <= window.Height ? _anchor.Y
                    : _anchor.Y - tall >= WriterMenuPopup.Margin ? _anchor.Y - tall : window.Height - WriterMenuPopup.Margin - tall;
                popup.Place(new BRect(LeftFor(_anchor.X, width), top, width, tall));
                continue;
            }

            if (depth == 0)
            {
                // Under the bar whatever there is room for. What is not in view can be scrolled to, and the
                // other titles stay where they can be pressed.
                double room = window.Height - WriterMenuPopup.Margin - Bounds.Bottom;
                popup.Place(new BRect(LeftFor(_titles[SelectedPath[0]].Bounds.Left, width), Bounds.Bottom,
                    width, Math.Min(popup.Wanted.Height, Math.Max(3 * _rowHeight, room))));
                continue;
            }

            BRect row = _popups[depth - 1].EntryAt(SelectedPath[depth])?.Bounds ?? _popups[depth - 1].Bounds;
            BRect parent = _popups[depth - 1].Bounds;
            double height = Math.Min(popup.Wanted.Height, Math.Max(_rowHeight, window.Height - Bounds.Bottom - WriterMenuPopup.Margin));
            double lowest = window.Height - WriterMenuPopup.Margin - height;
            if (parent.Right + width - 3 <= window.Width - WriterMenuPopup.Margin)
                popup.Place(new BRect(parent.Right - 3, Math.Max(Bounds.Bottom, Math.Min(row.Top - 4, lowest)), width, height));
            else if (parent.Left - width + 3 >= 0)
                popup.Place(new BRect(parent.Left - width + 3, Math.Max(Bounds.Bottom, Math.Min(row.Top - 4, lowest)), width, height));
            else
                popup.Place(new BRect(LeftFor(window.Width, width), Math.Max(Bounds.Bottom, Math.Min(row.Bottom, lowest)), width, height));
        }

        double LeftFor(double wanted, double width) => Math.Max(0, Math.Min(wanted, window.Width - WriterMenuPopup.Margin - width));
    }

    // --- What is asked for -------------------------------------------------------

    private void PressTitle(int index)
    {
        if (!IsOpen)
            OpenTitle(index);
        else if (SelectedPath[0] == index)
            ClosePopup();
        else
            Select([index], showsMore: true);
    }

    /// <summary>What a screen reader does to an entry it has found by itself.</summary>
    private void PressEntry(WriterMenuEntry entry)
    {
        if (PathOf(entry) is not { } path)
            return;
        Select(path, showsMore: true);
        Choose();
    }

    private bool Expand(WriterMenuEntry entry, bool isExpanded)
    {
        int title = _titles.IndexOf(entry);
        if (title >= 0)
        {
            bool isOpen = IsOpen && SelectedPath[0] == title;
            if (isOpen == isExpanded)
                return false;
            PressTitle(title);
            return true;
        }

        if (PathOf(entry) is not { } path)
            return false;
        Select(path, showsMore: isExpanded);
        return true;
    }

    private int[]? PathOf(WriterMenuEntry entry)
    {
        for (int depth = 0; depth < _popups.Count; depth++)
        {
            int index = _popups[depth].Item.Children.IndexOf(entry.Item);
            if (index >= 0)
                return [.. SelectedPath.Take(depth + 1), index];
        }

        return null;
    }

    /// <summary>Runs what the highlighted entry stands for, if it stands for something that can be done.</summary>
    private void Choose()
    {
        if (Highlighted is not { IsEnabled: true, HasMore: false } entry)
            return;

        ClosePopup();
        if (!string.IsNullOrEmpty(entry.Item.CommandName))
            CommandDispatcher.TryExecute(entry.Item.CommandName);

        // Exit may have taken the window away, and the menu with it.
        if (IsDisposed)
            return;
        entry.Item.Invoke();
        InvokeSelected();
    }

    // --- The keyboard --------------------------------------------------------------

    protected override bool OnInput(UiInputEvent input)
    {
        bool isDone = input.Kind switch
        {
            UiInputEventKind.KeyboardKey => HandleKey(input),
            UiInputEventKind.TextInput => HandleLetter(input.Text),
            UiInputEventKind.PointerMove => HandleMove(input.Position),
            UiInputEventKind.PointerButton => HandleButton(input),
            UiInputEventKind.PointerWheel => HandleWheel(input),
            UiInputEventKind.TouchContact => HandleTouch(input),
            _ => false,
        };

        if (input.Kind == UiInputEventKind.PointerButton)
            _mouse = input.Position;

        // An open menu has the input for itself. What it has no use for would go on to the page that the menu
        // is a part of, and that lets go of a selected picture at any key. A finger comes again as the mouse.
        return isDone || IsOpen && input.Kind != UiInputEventKind.TouchContact;
    }

    private bool HandleKey(UiInputEvent input)
    {
        if (input.KeyTransition != KeyboardKeyTransition.Down)
            return false;

        bool isEnter = input.IsKey(0x0D, "Enter") || input.IsKey(0x20, "Space");
        if (!IsOpen)
            return (isEnter || input.IsKey(0x28, "Down")) && OpenPopup();

        bool isInSubmenu = SelectedPath.Count > 2;
        if (input.IsKey(0x1B, "Escape"))
        {
            if (isInSubmenu)
                StepBack();
            else
                ClosePopup();
        }
        else if (input.IsKey(0x25, "Left"))
        {
            if (isInSubmenu)
                StepBack();
            else
                MoveTitle(-1);
        }
        else if (input.IsKey(0x27, "Right"))
        {
            if (Highlighted is { HasMore: true, IsEnabled: true })
                StepIn();
            else
                MoveTitle(1);
        }
        else if (input.IsKey(0x28, "Down"))
            MoveWithin(1, SelectedPath.Count < 2 ? -1 : SelectedPath[^1]);
        else if (input.IsKey(0x26, "Up"))
            MoveWithin(-1, SelectedPath.Count < 2 ? 0 : SelectedPath[^1]);
        else if (input.IsKey(0x24, "Home"))
            MoveWithin(1, -1);
        else if (input.IsKey(0x23, "End"))
            MoveWithin(-1, 0);
        else if (isEnter && SelectedPath.Count < 2)
            MoveWithin(1, -1);
        else if (isEnter && Highlighted is { HasMore: true })
            StepIn();
        else if (isEnter)
            Choose();
        else
            return false;
        return true;
    }

    /// <summary>Goes to the next entry that begins with a letter, or has it for its own.</summary>
    private bool HandleLetter(string? text)
    {
        if (!IsOpen || string.IsNullOrEmpty(text) || CurrentPopup is not { } popup)
            return false;

        char letter = char.ToUpperInvariant(text[0]);
        int count = popup.Item.Children.Count;
        int from = SelectedPath.Count < 2 ? -1 : SelectedPath[^1];
        for (int step = 1; step <= count; step++)
        {
            int index = (from + step + count) % count;
            if (popup.EntryAt(index) is { IsEnabled: true } entry &&
                (entry.Item.AccessKey is { } key && char.ToUpperInvariant(key) == letter || entry.Text.Length > 0 && char.ToUpperInvariant(entry.Text[0]) == letter))
            {
                GoTo(index);
                return true;
            }
        }

        return false;
    }

    /// <summary>The menu the keyboard is in.</summary>
    private WriterMenuPopup? CurrentPopup => _popups.ElementAtOrDefault(Math.Max(0, SelectedPath.Count - 2));

    private void MoveTitle(int by) =>
        Select([(SelectedPath[0] + by + _titles.Count) % _titles.Count], showsMore: true);

    private void MoveWithin(int by, int from)
    {
        if (CurrentPopup is not { } popup)
            return;

        int count = popup.Item.Children.Count;
        for (int step = 1; step <= count; step++)
        {
            int index = (from + (by * step) + (count * 2)) % count;
            if (popup.EntryAt(index) is { IsEnabled: true })
            {
                GoTo(index);
                return;
            }
        }
    }

    private void GoTo(int index)
    {
        Select([.. SelectedPath.Take(Math.Max(1, SelectedPath.Count - 1)), index], showsMore: false);
        CurrentPopup?.Reveal(index);
    }

    private void StepIn()
    {
        Select([.. SelectedPath], showsMore: true);
        WriterMenuPopup popup = _popups[^1];
        int first = Enumerable.Range(0, popup.Item.Children.Count).FirstOrDefault(index => popup.EntryAt(index) is { IsEnabled: true }, -1);
        if (first >= 0)
            Select([.. SelectedPath, first], showsMore: false);
    }

    private void StepBack() => Select([.. SelectedPath.SkipLast(1)], showsMore: false);

    // --- The mouse, and a finger ---------------------------------------------------

    /// <summary>The menu sees to all of it, so that what is pressed and what is pointed at are decided in one place.</summary>
    protected override bool ShouldHitTestChildren(BPoint point) => false;

    private int TitleAt(BPoint point) => _isContextMenu ? -1 : _titles.FindIndex(title => title.Bounds.Contains(point));

    /// <summary>The menu at a point. One that lies over another is asked first.</summary>
    private int PopupAt(BPoint point) => _popups.FindLastIndex(popup => popup.Bounds.Contains(point));

    private bool HandleMove(BPoint point)
    {
        int title = TitleAt(point);
        for (int index = 0; index < _titles.Count; index++)
            _titles[index].IsPointedAt = index == title && !_isCompact;
        if (!IsOpen)
            return false;

        // Windows reports a mouse that lies still, too, whenever something has changed under it. Whoever goes
        // through a menu with the arrows would be taken back to where it lies each time.
        bool hasMoved = _mouse is { } last && last != point;
        _mouse = point;
        if (!hasMoved)
            return true;

        int depth = PopupAt(point);
        if (depth >= 0)
            PointAt(depth, _popups[depth].IndexAt(point));
        else if (title >= 0 && SelectedPath[0] != title)
            Select([title], showsMore: true);
        return true;
    }

    private void PointAt(int depth, int index)
    {
        if (_popups[depth].EntryAt(index) is not { } entry)
            return;

        int[] path = [.. SelectedPath.Take(depth + 1), .. entry.IsEnabled ? new[] { index } : []];
        if (!_showsMore || !SelectedPath.SequenceEqual(path))
            Select(path, showsMore: true);
    }

    private bool HandleButton(UiInputEvent input)
    {
        int title = TitleAt(input.Position);
        int depth = PopupAt(input.Position);
        if (input.MouseButton != MouseButton.Left)
        {
            // Beside the menu it is the end of this one, and may be the beginning of another.
            if (title < 0 && depth < 0 && input.MouseButtonTransition == MouseButtonTransition.Down)
                ClosePopup();
            return IsOpen;
        }

        if (input.MouseButtonTransition == MouseButtonTransition.Up)
        {
            // Also for a press that began on a title and was held all the way down to an entry.
            bool isChoice = _press is Press.Title or Press.Entry && depth >= 0 && _popups[depth].IndexAt(input.Position) >= 0;
            _press = Press.Nothing;
            if (!IsOpen)
                return false;
            if (isChoice)
                ChooseAt(depth, input.Position);
            return true;
        }

        if (input.MouseButtonTransition != MouseButtonTransition.Down)
            return IsOpen;

        if (depth < 0 && title >= 0)
        {
            _press = Press.Title;
            PressTitle(title);
            return true;
        }

        if (!IsOpen)
            return false;
        if (depth < 0)
        {
            _press = Press.Nothing;
            ClosePopup();
        }
        else if (_popups[depth].ArrowAt(input.Position) is not 0 and int direction)
        {
            _press = Press.Arrow;
            _popups[depth].Page(direction);
            PlacePopups();
        }
        else
        {
            _press = Press.Entry;
            PointAt(depth, _popups[depth].IndexAt(input.Position));
        }

        return true;
    }

    private void ChooseAt(int depth, BPoint point)
    {
        WriterMenuPopup popup = _popups[depth];
        int index = popup.IndexAt(point);
        PointAt(depth, index);
        if (popup.EntryAt(index) is { } entry && entry == Highlighted)
            Choose();
    }

    private bool HandleWheel(UiInputEvent input)
    {
        if (!IsOpen || input.WheelAxis != MouseWheelAxis.Vertical)
            return IsOpen;

        int depth = PopupAt(input.Position);
        if (depth >= 0)
        {
            _popups[depth].ScrollBy(-3 * _rowHeight * input.WheelDeltaNotches);
            PlacePopups();
        }

        return true;
    }

    /// <summary>A finger drags a long menu along, or chooses what it taps. The bar is left to the mouse's ways.</summary>
    private bool HandleTouch(UiInputEvent input)
    {
        if (input.TouchContactState == TouchContactState.Pressed)
        {
            int depth = PopupAt(input.Position);
            if (!IsOpen || depth < 0 && TitleAt(input.Position) >= 0)
                return false;
            if (depth < 0)
                return ClosePopup();
            _touch = (input.ContactId, _popups[depth], input.Position.Y, input.Position.Y, false);
            return true;
        }

        if (_touch is not { } touch || touch.Contact != input.ContactId)
            return false;

        if (input.TouchContactState == TouchContactState.Moved)
        {
            bool scrolls = touch.Scrolls || touch.Popup.IsScrollable && Math.Abs(input.Position.Y - touch.Start) > TouchSlop;
            if (scrolls)
            {
                touch.Popup.ScrollBy(touch.Last - input.Position.Y);
                PlacePopups();
            }

            _touch = touch with { Last = scrolls ? input.Position.Y : touch.Last, Scrolls = scrolls };
            return true;
        }

        _touch = null;
        int tapped = _popups.IndexOf(touch.Popup);
        if (input.TouchContactState == TouchContactState.Released && !touch.Scrolls && tapped >= 0)
        {
            if (touch.Popup.ArrowAt(input.Position) is not 0 and int direction)
            {
                touch.Popup.Page(direction);
                PlacePopups();
            }
            else
            {
                ChooseAt(tapped, input.Position);
            }
        }

        return true;
    }

    // --- Layout and drawing ------------------------------------------------------

    protected override BSize MeasureCore(BSize availableSize) => ConstrainSize(new BSize(availableSize.Width, MenuBarHeight), availableSize);

    protected override void ArrangeCore(BRect finalRect)
    {
        // Seven titles are wider than a phone. They move together before any of them is out of reach.
        double words = _titles.Sum(title => title.LabelWidth);
        double padding = Math.Clamp((finalRect.Width - words) / (2 * Math.Max(1, _titles.Count)), LeastTitlePadding, TitlePadding);
        double left = finalRect.Left;
        foreach (WriterMenuEntry title in _titles)
        {
            double width = title.LabelWidth + (2 * padding);
            title.Arrange(new BRect(left, finalRect.Top, width, finalRect.Height));
            left += width;
        }

        PlacePopups();
    }

    protected override void RenderCore(UiRenderContext context)
    {
        if (!_isContextMenu)
        {
            context.RenderList.FillRect(Bounds, WriterPalette.MenuSurface);
            foreach (WriterMenuEntry title in _titles)
                title.Render(context);
        }

        if (_popups.Count > 0)
            context.Defer(RenderPopups);
    }

    private void RenderPopups(UiRenderContext context)
    {
        foreach (WriterMenuPopup popup in _popups)
            popup.Render(context);
    }

    protected override UiSemanticNode GetSemanticNodeCore() => base.GetSemanticNodeCore() with
    {
        Bounds = _isContextMenu ? OverlayBounds : Bounds,
        Children = [.. Children.Where(child => !child.IsHiddenFromAccessibility).Select(child => child.GetSemanticNode())],
    };
}
