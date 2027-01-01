using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.Button.Standard;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Menu;
using Broiler.UI.Standard;
using Broiler.UI.Toolbar;
using Broiler.UI.Toolbar.Standard;

namespace Broiler.Writer;

/// <summary>
/// Everything that says or changes how large the document is read: the entries of the View menu, the
/// picker on the toolbar and the commands behind them.
/// </summary>
/// <remarks>
/// The number belongs to the page surface, which also changes it by itself when the zoom follows the
/// window. All of this is told from there by <see cref="Refresh"/>, so none of it can disagree with
/// what is on screen.
/// </remarks>
internal sealed class WriterZoomControls
{
    /// <summary>The picker's width with a percentage in it.</summary>
    private const double PercentageWidth = 74;

    /// <summary>What the picker needs beside its text: the margin before it and the arrow after.</summary>
    private const double PickerChrome = 42;

    private static readonly WriterZoomFit[] Fits = [WriterZoomFit.Page, WriterZoomFit.Width, WriterZoomFit.Selection];

    private readonly WriterPageLayout.PageLayoutContent _pages;
    private readonly Action<string> _changed;
    private readonly WriterCommands _dispatcher;
    private readonly List<(UiMenuItem Item, double Level)> _levelItems = [];
    private readonly List<(UiMenuItem Item, WriterZoomFit Fit)> _fitItems = [];
    private UiMenuItem? _ladder;
    private StandardComboBox? _picker;
    private StandardButton[] _steps = [];
    private bool _refreshing;

    /// <param name="pages">The surface the document is read on.</param>
    /// <param name="dispatcher">Where the commands go, which is where the menu looks for them.</param>
    /// <param name="changed">Told in words what a command came to, and expected to refresh the window.</param>
    public WriterZoomControls(WriterPageLayout.PageLayoutContent pages, WriterCommands dispatcher, Action<string> changed)
    {
        _pages = pages;
        _dispatcher = dispatcher;
        _changed = changed;
    }

    /// <summary>What the zoom is called where there is room for one line: "Fit width · 87%".</summary>
    public string Description => Describe(_pages.Fit, _pages.Zoom);

    /// <summary>What the zoom follows, in words, or null for a percentage that was chosen.</summary>
    public string? FitName => _pages.Fit == WriterZoomFit.None ? null : NameOf(_pages.Fit);

    /// <summary>Adds the zoom's entries to the View menu, and the commands they run.</summary>
    public void AddTo(UiMenuItem view)
    {
        _dispatcher.Add(new StandardCommand("view.zoom.in", () => Step(WriterZoomStep.In)));
        _dispatcher.Add(new StandardCommand("view.zoom.out", () => Step(WriterZoomStep.Out)));
        _dispatcher.Add(new StandardCommand("view.zoom.reset", () => Step(WriterZoomStep.Reset)));
        view.Children.Add(new UiMenuItem("zoom-in", "Zoom in") { CommandName = "view.zoom.in", AccessKey = 'I', Accelerator = "Ctrl+plus" });
        view.Children.Add(new UiMenuItem("zoom-out", "Zoom out") { CommandName = "view.zoom.out", AccessKey = 'O', Accelerator = "Ctrl+minus" });
        view.Children.Add(new UiMenuItem("zoom-reset", "Actual size") { CommandName = "view.zoom.reset", AccessKey = 'A', Accelerator = "Ctrl+0" });

        foreach (WriterZoomFit fit in Fits)
        {
            _dispatcher.Add(new StandardCommand(CommandOf(fit), () => Fit(fit), () => _pages.CanFit(fit)));
            var item = new UiMenuItem("fit-" + fit.ToString().ToLowerInvariant(), NameOf(fit))
            {
                CommandName = CommandOf(fit),
                AccessKey = fit.ToString()[0],
                IsCheckable = true,
            };
            _fitItems.Add((item, fit));
            view.Children.Add(item);
        }

        _ladder = new UiMenuItem("zoom", "Zoom") { AccessKey = 'Z' };
        foreach (double level in WriterZoom.Levels)
        {
            _dispatcher.Add(new StandardCommand(CommandOf(level), () => Set(level)));
            var item = new UiMenuItem("zoom-" + Percent(level), WriterZoom.Describe(level))
            {
                CommandName = CommandOf(level),
                IsCheckable = true,
            };
            _levelItems.Add((item, level));
            _ladder.Children.Add(item);
        }

        view.Children.Add(_ladder);
        Refresh();
    }

    /// <summary>
    /// The toolbar's picker. It shows what the document is read at and drops down every other choice,
    /// which makes it the one control that answers "what am I looking at" without opening a menu.
    /// </summary>
    private StandardComboBox CreatePicker(bool compactMode)
    {
        _picker = new StandardComboBox
        {
            ToolTipText = "Zoom (Ctrl+wheel)",
            PreferredSize = new BSize(PercentageWidth, compactMode ? 40 : 30),
            // Every level, every fit, and a percentage that is neither.
            MaxDropDownItems = WriterZoom.Levels.Count + Fits.Length + 1,
            ItemHeight = compactMode ? 40 : 26,
            Font = new BFontStyle("Segoe UI", 13),
            Background = WriterPalette.ToolbarButton,
            Foreground = WriterPalette.Title,
            BorderColor = WriterPalette.ToolbarButtonBorder,
            PopupBackground = WriterPalette.MenuPopup,
            SelectedBackground = WriterPalette.MenuSelected,
            FocusRing = WriterPalette.Accent,
            CornerRadius = 5,
        };

        // Each entry is named after the command it stands for, so that choosing 150% here is the same
        // thing as choosing it in the menu. The picker is also moved to where the zoom has gone, which
        // is not a choice and must not be answered as one.
        _picker.SelectionChanged += (_, _) =>
        {
            if (!_refreshing && _picker.SelectedItem is { } chosen)
                _dispatcher.TryExecute(chosen.Id);
        };
        Refresh();
        return _picker;
    }

    /// <summary>Puts the picker on a toolbar between two buttons that go a step down and up, as a group.</summary>
    public void AddTo(StandardToolbar toolbar, StandardButton zoomOut, StandardButton zoomIn, bool compactMode)
    {
        _steps = [zoomOut, zoomIn];
        toolbar.AddChild(zoomOut);
        toolbar.AddChild(CreatePicker(compactMode));
        toolbar.AddChild(zoomIn);
        toolbar.SetBreakBefore(zoomOut, UiToolbarBreak.Gap);
    }

    /// <summary>
    /// Takes the two steps off a toolbar that is too narrow for everything on it. The picker beside them
    /// has all of the levels, and what they make room for would be behind the chevron otherwise.
    /// </summary>
    public void MakeRoomOn(StandardToolbar toolbar, double width)
    {
        if (_steps.Length == 0 || _picker is null)
            return;

        bool areShown = _steps[0].Visibility == UiVisibility.Visible;
        double wanted = toolbar.Measure(new BSize(double.PositiveInfinity, double.PositiveInfinity)).Width;
        if (!areShown)
            wanted += _steps.Sum(step => step.PreferredSize.Width + toolbar.Spacing);
        bool show = wanted <= width;
        if (show == areShown)
            return;

        foreach (UiElement step in _steps)
            step.Visibility = show ? UiVisibility.Visible : UiVisibility.Collapsed;

        // The gap in front of the group stays where it is, whoever comes first in it.
        toolbar.SetBreakBefore(_picker, show ? UiToolbarBreak.None : UiToolbarBreak.Gap);
    }

    public void Step(WriterZoomStep step) => Set(WriterZoom.Apply(_pages.Zoom, step));

    /// <summary>Reads the document at a percentage, which is also how a fit is ended.</summary>
    public void Set(double zoom)
    {
        bool changed = _pages.Fit != WriterZoomFit.None || !WriterZoom.Same(WriterZoom.Normalize(zoom), _pages.Zoom);
        _pages.SetZoom(zoom);
        _changed((changed ? "Zoom " : "Zoom already ") + WriterZoom.Describe(_pages.Zoom));
    }

    public void Fit(WriterZoomFit fit)
    {
        _pages.FitTo(fit);
        _changed(Description);
    }

    /// <summary>Brings every control in line with the zoom the document is read at.</summary>
    public void Refresh()
    {
        WriterZoomFit current = _pages.Fit;
        foreach ((UiMenuItem item, WriterZoomFit fit) in _fitItems)
        {
            item.IsEnabled = _pages.CanFit(fit);
            item.IsChecked = fit == current;
        }

        foreach ((UiMenuItem item, double level) in _levelItems)
            item.IsChecked = current == WriterZoomFit.None && WriterZoom.Same(level, _pages.Zoom);

        // The one line of the menu that says the percentage whatever it came from.
        if (_ladder is not null)
            _ladder.Text = "Zoom: " + WriterZoom.Describe(_pages.Zoom);

        RefreshPicker(current);
    }

    private void RefreshPicker(WriterZoomFit current)
    {
        if (_picker is null)
            return;

        var items = new List<UiComboBoxItem>();
        int selected = -1;

        // A selection was fitted at a percentage of its own. It has a place among the levels while the
        // document is read at it.
        IEnumerable<double> levels = WriterZoom.Levels;
        if (current == WriterZoomFit.None && WriterZoom.IndexOf(_pages.Zoom) < 0)
            levels = levels.Append(_pages.Zoom).Order();
        foreach (double level in levels)
        {
            if (current == WriterZoomFit.None && WriterZoom.Same(level, _pages.Zoom))
                selected = items.Count;
            items.Add(new UiComboBoxItem(CommandOf(level), WriterZoom.Describe(level)));
        }

        // Last, because they come and go with the selection and the view, and would move the levels.
        foreach (WriterZoomFit fit in Fits.Where(_pages.CanFit))
        {
            if (fit == current)
                selected = items.Count;
            items.Add(new UiComboBoxItem(CommandOf(fit), fit == current ? Description : NameOf(fit)));
        }

        _refreshing = true;
        try
        {
            if (!items.SequenceEqual(_picker.Items))
                _picker.SetItems(items);
            _picker.SelectIndex(selected);
        }
        finally
        {
            _refreshing = false;
        }

        // As wide as the longest percentage makes it, so that the toolbar does not move about while the
        // window is being dragged.
        double width = current == WriterZoomFit.None ? PercentageWidth
            : Math.Ceiling(BTextMeasurer.MeasureAdvance(Describe(current, WriterZoom.Maximum), _picker.Font)) + PickerChrome;
        if (_picker.PreferredSize.Width != width)
            _picker.PreferredSize = new BSize(width, _picker.PreferredSize.Height);
        _picker.AccessibleName = "Zoom: " + Description;
    }

    private static string Describe(WriterZoomFit fit, double zoom) =>
        fit == WriterZoomFit.None ? WriterZoom.Describe(zoom) : NameOf(fit) + " · " + WriterZoom.Describe(zoom);

    private static string NameOf(WriterZoomFit fit) => "Fit " + fit.ToString().ToLowerInvariant();

    private static string CommandOf(WriterZoomFit fit) => "view.fit." + fit.ToString().ToLowerInvariant();

    private static string CommandOf(double level) => "view.zoom." + Percent(level);

    private static string Percent(double level) =>
        Math.Round(level * 100).ToString("0", CultureInfo.InvariantCulture);
}
