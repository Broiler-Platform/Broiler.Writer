using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.UI;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Toolbar.Standard;

namespace Broiler.Writer;

/// <summary>
/// The font and the size on the toolbar. They say what the selected text or the caret has, and change
/// that and nothing else about it. The Font dialog has the rest.
/// </summary>
internal sealed class WriterFontControls
{
    private const double FamilyWidth = 140;
    private const double SizeWidth = 70;

    private readonly UiSession _session;
    private readonly StandardRichEdit _editor;
    private readonly Action<string> _changed;
    private StandardToolbar? _toolbar;

    /// <param name="height">The height of the other controls on the toolbar.</param>
    /// <param name="takesKeys">Whether the boxes have keys of their own, which a browser keeps for itself.</param>
    /// <param name="leave">Gives the keyboard back to the text.</param>
    /// <param name="changed">Told in words what was chosen, and expected to refresh the window.</param>
    public WriterFontControls(UiSession session, StandardRichEdit editor, double height, bool takesKeys, Action leave, Action<string> changed)
    {
        _session = session;
        _editor = editor;
        _changed = changed;
        Family = new WriterValueBox("Font", WriterShortcuts.FontFamily.Gesture, new Families(this), FamilyWidth, height, leave);
        Size = new WriterValueBox("Font size", takesKeys ? WriterShortcuts.FontSize.Gesture : string.Empty, new Sizes(this), SizeWidth, height, leave);
        Family.Next = Size;
        Size.Previous = Family;
        session.SemanticChanged += (_, change) =>
        {
            if (change.Change == UiSemanticChangeKind.FocusChanged)
                CloseIfLeft();
        };
    }

    public WriterValueBox Family { get; }

    public WriterValueBox Size { get; }

    /// <summary>Whether an input method is at work in one of the boxes, and has the keys.</summary>
    public bool IsComposing => Family.IsComposing || Size.IsComposing;

    /// <summary>Puts the boxes on a toolbar, as the beginning of a group.</summary>
    public void AddTo(StandardToolbar toolbar)
    {
        _toolbar = toolbar;
        toolbar.AddChild(Family);
        toolbar.AddChild(Size);
        toolbar.SetBreakBefore(Family, Broiler.UI.Toolbar.UiToolbarBreak.Gap);
    }

    /// <summary>Opens a box with the keyboard, wherever on the toolbar it is. False when it is on none.</summary>
    public bool Open(WriterValueBox box)
    {
        if (_toolbar is null)
            return false;

        // Behind the chevron it has no place of its own before the next frame has given it one.
        if (_toolbar.OverflowItems.Contains(box))
            _toolbar.OpenOverflow();
        return box.Open();
    }

    /// <summary>Brings the boxes in line with the text.</summary>
    public void Refresh(WriterFormatting formatting)
    {
        bool isEnabled = _editor.GetCommandState(RichEditCommand.SetFont).IsEnabled;
        Family.IsEnabled = Size.IsEnabled = isEnabled;
        Family.Value = formatting.Family;
        Size.Value = formatting.Size is { } points ? WriterFonts.DescribeSize(points) : null;
    }

    private void CloseIfLeft()
    {
        Family.CloseIfLeft();
        Size.CloseIfLeft();

        // What is behind the chevron is not there any longer than the keyboard is on the toolbar.
        if (_toolbar is { IsOverflowOpen: true } toolbar &&
            _session.FocusedElement is var focused && focused != toolbar && focused?.IsDescendantOf(toolbar) != true)
        {
            toolbar.CloseOverflow();
        }
    }

    private void Apply(RichEditCommand command, object value, string done)
    {
        bool ran = _editor.ExecuteCommand(command, value);
        _changed(ran ? done : "Font unavailable");
    }

    private sealed class Families(WriterFontControls owner) : WriterValues
    {
        public override IReadOnlyList<string> Choices(string? current) => WriterFonts.Families(current);

        public override string? Read(string typed, IReadOnlyList<string> choices) => WriterFonts.ReadFamily(typed, choices);

        public override string Explain(string typed) => "There is no font \"" + (typed.Length > 24 ? typed[..24] + "..." : typed) + "\" here.";

        public override int PlaceOf(string value, IReadOnlyList<string> choices) =>
            Math.Max(0, choices.ToList().FindIndex(choice => choice.Equals(value, StringComparison.OrdinalIgnoreCase)));

        public override void Choose(string value) => owner.Apply(RichEditCommand.SetFontFamily, value, "Font: " + value);
    }

    private sealed class Sizes(WriterFontControls owner) : WriterValues
    {
        public override IReadOnlyList<string> Choices(string? current) =>
            WriterFonts.Sizes(current is null ? null : Points(current));

        public override string? Read(string typed, IReadOnlyList<string> choices) =>
            WriterFonts.ReadSize(typed) is { } points ? WriterFonts.DescribeSize(points) : null;

        public override string Explain(string typed) =>
            $"Type a size from {WriterFonts.SmallestSize} to {WriterFonts.LargestSize} points.";

        /// <summary>The next larger size, which is where the arrow keys go on from.</summary>
        public override int PlaceOf(string value, IReadOnlyList<string> choices)
        {
            int place = choices.ToList().FindIndex(choice => Points(choice) >= Points(value));
            return place < 0 ? choices.Count : place;
        }

        public override void Choose(string value) => owner.Apply(RichEditCommand.SetFontSize, Points(value), "Font size: " + value);

        private static double Points(string size) => double.Parse(size, CultureInfo.InvariantCulture);
    }
}
