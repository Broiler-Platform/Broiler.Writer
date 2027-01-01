using System;
using System.Globalization;
using System.Linq;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;
using Broiler.UI;
using Broiler.UI.AboutDialog.Standard;
using Broiler.UI.Button.Standard;
using Broiler.UI.ColorDialog.Standard;
using Broiler.UI.Dialog;
using Broiler.UI.Dialog.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.PrintDialog.Standard;
using Broiler.UI.SpinBox.Standard;
using Broiler.UI.Standard;
using Broiler.UI.Window;

namespace Broiler.Writer;

/// <summary>What all dialogs have in common, the Writer's own and those that come with Broiler.UI.</summary>
/// <remarks>
/// Each used to bring a look of its own: a blue title here and a grey one there, labels as large as the text
/// or small and grey, and frames that were thick and blue or thin and grey.
/// </remarks>
internal static class WriterDialogs
{
    /// <summary>How wide a dialog with fields is, where the window has the room.</summary>
    public const double Width = 560;

    /// <summary>How wide one is that only asks something.</summary>
    public const double QuestionWidth = 460;

    public static readonly BFontStyle TitleFont = new("Segoe UI", 14, BFontWeight.SemiBold);

    /// <summary>What a dialog is about, where its title does not say so, such as the name of a file.</summary>
    public static readonly BFontStyle HeadingFont = new("Segoe UI", 15, BFontWeight.SemiBold);

    public static readonly BFontStyle TextFont = new("Segoe UI", 14);

    /// <summary>What stands over a field. Smaller and quieter than what is in it.</summary>
    public static readonly BFontStyle LabelFont = new("Segoe UI", 13);

    private const double Padding = 16;

    /// <summary>A dialog of the Writer's own, without anything in it yet.</summary>
    public static StandardDialog Create(string title) => new()
    {
        Title = title,
        TitleFont = TitleFont,
        TitleBarBackground = WriterPalette.DialogTitle,
        TitleForeground = WriterPalette.Title,
        BorderColor = WriterPalette.EditorBorder,

        // What has the keyboard has a ring, and that is always something in the dialog. Another one around all
        // of it says nothing.
        ActiveBorderColor = WriterPalette.EditorBorder,
        Padding = Padding,
        CanClose = !OperatingSystem.IsBrowser(),
    };

    /// <summary>Shows a dialog with a form in it.</summary>
    /// <param name="height">How high it is at least, for one with text to read or to write.</param>
    public static void Show(StandardDialog dialog, WriterForm form, UiWindow owner, BSize viewport, double width = Width, double height = 0)
    {
        (form.WantedWidth, form.LeastHeight) = (width, height);
        dialog.AddChild(form);
        Show(dialog, owner, viewport);
    }

    /// <summary>Shows a dialog that has in it what it is to have.</summary>
    public static void Show(StandardDialog dialog, UiWindow owner, BSize viewport) =>
        dialog.ShowModal(owner, Place(dialog, viewport));

    /// <summary>Where a dialog goes: to the middle of the window, as large as what is in it and no larger than the window.</summary>
    public static BRect Place(UiWindow dialog, BSize viewport) => StandardDialogPlacement.Center(viewport, SizeFor(dialog, viewport));

    /// <summary>
    /// Places the dialogs that are open again, for a window that has got another size. A phone takes half of it
    /// away when its keyboard comes up, and a dialog in the middle used to keep its place and lose its fields.
    /// </summary>
    /// <param name="placedIn">The size of the window that they are placed for so far, and from now on.</param>
    public static void Follow(UiWindow owner, BSize viewport, ref BSize placedIn)
    {
        // Not while something is held. A press on a button puts the keyboard of a phone away, and the button has
        // to be where it was when the finger comes up.
        if (viewport == placedIn || owner.Session?.CapturedElement is not null)
            return;

        foreach (UiWindow dialog in owner.OwnedWindows)
        {
            BRect place = Place(dialog, viewport);

            // One that was moved stays where it was put, as far as it fits there.
            if (dialog.Placement != Place(dialog, placedIn))
            {
                place = new BRect(
                    Math.Clamp(dialog.Placement.X, 0, Math.Max(0, viewport.Width - place.Width)),
                    Math.Clamp(dialog.Placement.Y, 0, Math.Max(0, viewport.Height - place.Height)), place.Width, place.Height);
            }

            dialog.SetPlacement(place);
        }

        placedIn = viewport;
    }

    private static BSize SizeFor(UiWindow dialog, BSize viewport)
    {
        switch (dialog)
        {
            case StandardDialog own when own.Children is [WriterForm form]:
                // In a narrow window labels and buttons take more lines.
                double width = StandardDialogPlacement.Center(viewport, new BSize(form.WantedWidth, 1)).Width - (2 * Padding);
                return new BSize(form.WantedWidth, Math.Max(form.LeastHeight, form.HeightFor(width) + own.TitleBarHeight + (2 * Padding)));
            case StandardDialog own:
                return own.PreferredSize;
            case StandardFileDialog files:
                return files.PreferredSize;
            case StandardFontDialog fonts:
                return fonts.PreferredSize;
            case StandardPrintDialog print:
                return print.PreferredSize;
            case StandardColorDialog colors:
                return colors.PreferredSize;
            case StandardAboutDialog about:
                return about.PreferredSize;
            default:
                return dialog.Placement.Size;
        }
    }

    /// <summary>
    /// Gives the keyboard to a control of a dialog of Broiler.UI's, which opens with it itself. It has no use
    /// for it, and a screen reader says no more than the title.
    /// </summary>
    /// <param name="first">The control, or null for the first there is.</param>
    public static void Begin(UiDialog dialog, UiElement? first = null)
    {
        // Asked of the dialog: one with a window of its own has a session of its own too.
        if (dialog.Session is not { } session || session.FocusedElement != dialog)
            return;

        if (first is null)
            new StandardFocusScope(session).MoveFocus(1, dialog);
        else
            session.SetFocus(first);
    }

    /// <summary>
    /// The color that a button of the color dialog stands for, or null for OK, Cancel and Reset. Its tooltip is the
    /// one place that says it.
    /// </summary>
    public static BColor? ColorOf(StandardButton button) =>
        button.ToolTipText is { Length: > 7 } tip && tip[^7] == '#' &&
        uint.TryParse(tip[^6..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint color)
            ? BColor.FromArgb(0xFF000000 | color) : null;

    /// <summary>The button that Enter presses, which is the one that stands out.</summary>
    public static StandardButton? MainButton(UiElement element) =>
        element.Visibility != UiVisibility.Visible ? null
            : element is StandardButton { IsDefault: true } button ? button
            : element.Children.Select(MainButton).FirstOrDefault(found => found is not null);

    /// <summary>
    /// Takes the selection out of a field that no longer has the keyboard. It is drawn there just the same, and
    /// two of them do not show where one is typing.
    /// </summary>
    public static void Leave(UiElement? field)
    {
        if (field is StandardEdit { IsDisposed: false, HasSelection: true } edit)
            edit.SetSelection(edit.Text.Length, 0);
    }

    public static void Style(StandardFileDialog dialog)
    {
        dialog.TitleFont = TitleFont;
        dialog.TitleForeground = WriterPalette.Title;
        dialog.TitleBarBackground = WriterPalette.DialogTitle;
        dialog.BorderColor = WriterPalette.EditorBorder;
        dialog.LabelFont = dialog.HeaderFont = LabelFont;
        dialog.LabelForeground = dialog.HeaderForeground = WriterPalette.Muted;
    }

    public static void Style(StandardFontDialog dialog)
    {
        dialog.TitleFont = TitleFont;
        dialog.TitleForeground = WriterPalette.Title;
        dialog.TitleBarBackground = WriterPalette.DialogTitle;
        dialog.BorderColor = WriterPalette.EditorBorder;
        dialog.LabelFont = LabelFont;
        dialog.LabelForeground = WriterPalette.Muted;
        SkipFrames(dialog);
    }

    public static void Style(StandardPrintDialog dialog)
    {
        dialog.TitleFont = TitleFont;
        dialog.TitleForeground = WriterPalette.Title;
        dialog.TitleBarBackground = WriterPalette.DialogTitle;
        dialog.BorderColor = WriterPalette.EditorBorder;
        dialog.LabelFont = LabelFont;
        dialog.LabelForeground = WriterPalette.Muted;
        SkipFrames(dialog);
    }

    /// <summary>All but the labels, which this one paints in a font and a color that nothing outside can set.</summary>
    public static void Style(StandardColorDialog dialog)
    {
        dialog.TitleFont = TitleFont;
        dialog.TitleForeground = WriterPalette.Title;
        dialog.TitleBarBackground = WriterPalette.DialogTitle;
        dialog.BorderColor = WriterPalette.EditorBorder;
        SkipFrames(dialog);
    }

    public static void Style(StandardAboutDialog dialog)
    {
        dialog.TitleForeground = WriterPalette.Title;
        dialog.TitleBarBackground = WriterPalette.DialogTitle;
        dialog.BorderColor = WriterPalette.EditorBorder;
    }

    /// <summary>
    /// Takes the frames of the spin boxes out of the way of Tab. Each was a stop before the field that is in
    /// it, looked the same with the keyboard as that, and did nothing with a number typed there.
    /// </summary>
    private static void SkipFrames(UiElement element)
    {
        if (element is StandardSpinBox box)
            box.IsTabStop = false;
        foreach (UiElement child in element.Children)
            SkipFrames(child);
    }
}
