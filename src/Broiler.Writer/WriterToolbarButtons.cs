using System;
using System.Collections.Generic;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Text;
using Broiler.UI.Button.Standard;
using Broiler.UI.RichEdit;
using Broiler.UI.ToggleButton;
using Broiler.UI.ToggleButton.Standard;

namespace Broiler.Writer;

/// <summary>The commands on the toolbar, and how each of their states looks.</summary>
/// <remarks>
/// A command has no frame until there is something to say about it. What is on has one, with a bar at its
/// foot. What only some of the selected text has gets half a bar, and what has the keyboard a ring inside.
/// So each is told from the others by its shape, and not by its colour alone. The boxes that hold a value
/// are framed all the time, because they are there to be written in.
/// </remarks>
internal sealed class WriterToolbarButtons
{
    private readonly List<(StandardButton Button, RichEditCommand Command)> _commands = [];
    private readonly List<(StandardToggleButton Button, RichEditCommand Command)> _toggles = [];
    private readonly Action<Action> _act;
    private readonly Action<RichEditCommand> _run;
    private readonly double _iconExtent;

    /// <param name="compactMode">Whether the buttons have to be big enough for a finger.</param>
    /// <param name="act">Runs an action of the application.</param>
    /// <param name="run">Runs a command of the editor.</param>
    public WriterToolbarButtons(bool compactMode, Action<Action> act, Action<RichEditCommand> run)
    {
        _act = act;
        _run = run;
        Extent = ExtentOf(compactMode);
        _iconExtent = compactMode ? 22 : 16;
    }

    /// <summary>The side of a button.</summary>
    public double Extent { get; }

    /// <summary>The height of everything on a toolbar.</summary>
    public static double ExtentOf(bool compactMode) => compactMode ? 40 : 30;

    /// <summary>A button that does something to the document as a whole or to how it is shown.</summary>
    public StandardButton Action(string text, string tip, Action action, Action<BRenderList, BRect, BColor>? icon = null)
    {
        StandardButton button = Create(text, tip, icon);
        button.Clicked += (_, _) => _act(action);
        return button;
    }

    /// <summary>A button for a command of the editor.</summary>
    public StandardButton Command(string text, string tip, RichEditCommand command, Action<BRenderList, BRect, BColor> icon)
    {
        StandardButton button = Create(text, tip, icon);
        button.Clicked += (_, _) => _run(command);
        _commands.Add((button, command));
        return button;
    }

    /// <summary>A button for a command that turns something on or off.</summary>
    public StandardToggleButton Toggle(string text, string tip, RichEditCommand command, Action<BRenderList, BRect, BColor> icon)
    {
        var button = new StandardToggleButton
        {
            Text = text,
            AccessibleName = WriterAccessibleNames.CommandIn(tip),
            ToolTipText = tip,
            PreferredSize = new BSize(Extent, Extent),
            PaddingX = 0,
            PaddingY = 0,
            IconExtent = _iconExtent,
        };
        Style(button, icon, WriterPalette.ToolbarSurface);
        button.Clicked += (_, _) => _run(command);
        _toggles.Add((button, command));
        return button;
    }

    /// <summary>Gives a button that can be on its states. It is off to begin with.</summary>
    /// <param name="icon">What it shows, or null for its words.</param>
    /// <param name="ground">What is behind it.</param>
    public static void Style(StandardToggleButton button, Action<BRenderList, BRect, BColor>? icon, BColor ground)
    {
        button.IsThreeState = true;
        button.Background = BColor.Transparent;
        button.CheckedBackground = WriterPalette.ToolbarButtonActive;
        button.IndeterminateBackground = ground;
        button.HoverBackground = WriterPalette.ToolbarHover;
        button.PressedBackground = WriterPalette.ToolbarButtonPressed;
        button.Foreground = WriterPalette.Title;
        button.DisabledForeground = WriterPalette.Disabled;
        button.BorderColor = BColor.Transparent;
        button.FocusRing = WriterPalette.Accent;
        button.CornerRadius = 5;
        if (icon is null)
            return;

        button.IconPainter = (list, box, color) =>
        {
            icon(list, box, color);
            double width = button.ToggleState switch
            {
                UiToggleState.On => box.Width,
                UiToggleState.Indeterminate => box.Width / 2,
                _ => 0,
            };
            if (width > 0)
                list.FillRect(new BRect(box.Left + ((box.Width - width) / 2), button.Bounds.Bottom - 5, width, 2), WriterPalette.Accent);
        };
    }

    /// <summary>Shows what a button turns on as on, as off, or as on for some of the text, which is null.</summary>
    public static void Show(StandardToggleButton button, bool? isOn)
    {
        button.IsChecked = isOn;
        button.BorderColor = isOn switch
        {
            true => WriterPalette.Accent,
            null => WriterPalette.ToolbarButtonBorder,
            false => BColor.Transparent,
        };
    }

    /// <summary>Brings every button in line with the text.</summary>
    public void Refresh(UiRichEdit editor, WriterFormatting formatting)
    {
        foreach ((StandardButton button, RichEditCommand command) in _commands)
            button.IsEnabled = editor.GetCommandState(command).IsEnabled;
        foreach ((StandardToggleButton button, RichEditCommand command) in _toggles)
        {
            button.IsEnabled = editor.GetCommandState(command).IsEnabled;
            Show(button, formatting.IsOn(command));
        }
    }

    private StandardButton Create(string text, string tip, Action<BRenderList, BRect, BColor>? icon) => new()
    {
        // The caption stays set even when an icon is what gets drawn. A screen reader gets the command's
        // whole name, which "+" is not.
        Text = text,
        AccessibleName = WriterAccessibleNames.CommandIn(tip),
        ToolTipText = tip,
        PreferredSize = new BSize(Extent, Extent),
        Font = new BFontStyle("Segoe UI", 13),
        PaddingX = 0,
        PaddingY = 0,
        IconPainter = icon,
        IconExtent = _iconExtent,
        Background = BColor.Transparent,
        BorderColor = BColor.Transparent,
        Foreground = WriterPalette.Title,
        DisabledForeground = WriterPalette.Disabled,
        SecondaryHoverBackground = WriterPalette.ToolbarHover,
        SecondaryPressedBackground = WriterPalette.ToolbarButtonPressed,
        FocusRing = WriterPalette.Accent,
        CornerRadius = 5,
    };
}
