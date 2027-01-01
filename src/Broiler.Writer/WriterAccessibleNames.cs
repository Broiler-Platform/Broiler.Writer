using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.UI;
using Broiler.UI.ColorDialog.Standard;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Edit.Standard;
using Broiler.UI.FileDialog.Standard;
using Broiler.UI.FontDialog.Standard;
using Broiler.UI.Menu;
using Broiler.UI.PrintDialog.Standard;
using Broiler.UI.SpinBox.Standard;

namespace Broiler.Writer;

/// <summary>Tells a screen reader what a control is, where the control cannot say so itself.</summary>
/// <remarks>
/// Broiler.UI's dialogs paint their labels, so nothing ties "Size" to the box beside it, and a list
/// goes by the number of its rows. A combo box and a spin box have nowhere to put their value but
/// their name, so a name given to one has to carry the value with it.
/// </remarks>
internal static class WriterAccessibleNames
{
    public static void Apply(StandardFileDialog dialog)
    {
        dialog.PlacesList.AccessibleName = "Places";
        dialog.DirectoriesList.AccessibleName = "Folders";
        dialog.FilesList.AccessibleName = "Files";
        dialog.FileNameEdit.AccessibleName = "File name";
        NameWithValue(dialog.FileTypeComboBox, "File type");
    }

    public static void Apply(StandardFontDialog dialog)
    {
        dialog.FamilyList.AccessibleName = "Font family";
        NameWithValue(dialog.SizeSpin, "Size in points");
        NameWithValue(dialog.WeightCombo, "Weight");
    }

    /// <summary>The color dialog names its boxes, but not the part of each that is typed in.</summary>
    public static void Apply(StandardColorDialog dialog) => NameInnerFields(dialog);

    public static void Apply(StandardPrintDialog dialog)
    {
        NameWithValue(dialog.PrinterCombo, "Printer");
        NameWithValue(dialog.CopiesSpin, "Copies");
        dialog.PagesEdit.AccessibleName = "Pages";
        NameWithValue(dialog.PaperCombo, "Paper");
        NameWithValue(dialog.OrientationCombo, "Orientation");
        NameWithValue(dialog.ColorCombo, "Colour");
        NameWithValue(dialog.DuplexCombo, "Two-sided");
    }

    public static void NameWithValue(StandardComboBox box, string name)
    {
        Follow();
        box.SelectionChanged += (_, _) => Follow();

        void Follow() => box.AccessibleName = Join(name, box.SelectedItem?.Text);
    }

    public static void NameWithValue(StandardSpinBox box, string name)
    {
        NameInnerField(box, name);
        Follow();
        box.ValueChanged += (_, _) => Follow();

        void Follow() => box.AccessibleName = Join(name, box.ValueText);
    }

    /// <summary>What a tooltip calls its command, without the keys it names: "Bold (Ctrl+B)" is "Bold".</summary>
    public static string CommandIn(string toolTip)
    {
        int keys = toolTip.IndexOf(" (", StringComparison.Ordinal);
        return (keys < 0 ? toolTip : toolTip[..keys]).TrimEnd('.');
    }

    /// <summary>A menu entry in words, with what is drawn beside it: a submenu, a check mark, its keys.</summary>
    public static string Describe(UiMenuItem item, bool isTopLevel)
    {
        var words = new List<string> { item.Text.TrimEnd('.') + (isTopLevel ? " menu" : string.Empty) };
        if (!isTopLevel && item.Children.Count > 0)
            words.Add("submenu");
        if (item.IsCheckable)
            words.Add(item.IsChecked ? "checked" : "not checked");
        if (!item.IsEnabled)
            words.Add("unavailable");
        if (!string.IsNullOrEmpty(item.Accelerator))
            words.Add(item.Accelerator);
        return string.Join(", ", words);
    }

    /// <summary>The entry a menu's selection has reached, or null when there is none.</summary>
    public static UiMenuItem? SelectedIn(UiMenu menu)
    {
        IEnumerable<UiMenuItem> level = menu.Items;
        UiMenuItem? selected = null;
        foreach (int index in menu.SelectedPath)
        {
            selected = level.ElementAtOrDefault(index);
            if (selected is null)
                return null;
            level = selected.Children;
        }

        return selected;
    }

    private static void NameInnerFields(UiElement element)
    {
        if (element is StandardSpinBox { AccessibleName: { Length: > 0 } name } box)
            NameInnerField(box, name);
        foreach (UiElement child in element.Children)
            NameInnerFields(child);
    }

    /// <summary>
    /// The keyboard goes to the field inside a spin box, so that is what has to have the name. Its
    /// value is its text, which it offers like any other field.
    /// </summary>
    private static void NameInnerField(StandardSpinBox box, string name)
    {
        foreach (StandardEdit field in box.Children.OfType<StandardEdit>())
            field.AccessibleName = name;
    }

    private static string Join(string name, string? value) =>
        string.IsNullOrWhiteSpace(value) ? name : name + ": " + value;
}
