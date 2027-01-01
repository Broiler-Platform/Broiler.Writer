using System;

namespace Broiler.Writer;

/// <summary>Shared desktop/browser layout policy for the editor and Formatting Codes pane.</summary>
public static class WriterFormatCodesLayout
{
    public const double SplitterThickness = 8;
    public const double MinimumEditorHeight = 120;
    public const double MinimumPaneHeight = 88;

    /// <summary>How much of the height the document gets until somebody says otherwise.</summary>
    internal const double DefaultEditorFraction = 0.68;

    /// <summary>The least the document can be left with, and the most.</summary>
    internal const double MinimumEditorFraction = 0.35;
    internal const double MaximumEditorFraction = 0.82;

    /// <summary>A share that was stored, or the usual one where that is not a share the splitter can have.</summary>
    internal static double ValidFraction(double stored) =>
        stored is >= MinimumEditorFraction and <= MaximumEditorFraction ? stored : DefaultEditorFraction;

    /// <summary>
    /// The share the document really gets at a height. In a low window it is not the one asked for,
    /// because neither of the two can do with less than a few lines.
    /// </summary>
    internal static double SeenFraction(double workspaceHeight, double editorFraction)
    {
        WriterFormatCodesLayoutResult seen = Calculate(workspaceHeight, editorFraction, paneVisible: true);
        return seen.PaneHeight <= 0 ? editorFraction
            : Math.Clamp(seen.EditorHeight / (seen.EditorHeight + seen.PaneHeight), MinimumEditorFraction, MaximumEditorFraction);
    }

    public static WriterFormatCodesLayoutResult Calculate(
        double workspaceHeight,
        double editorFraction,
        bool paneVisible)
    {
        workspaceHeight = Math.Max(0, workspaceHeight);
        if (!paneVisible || workspaceHeight < SplitterThickness + MinimumPaneHeight)
            return new WriterFormatCodesLayoutResult(workspaceHeight, 0, 0);

        double available = Math.Max(0, workspaceHeight - SplitterThickness);
        double editorMinimum = Math.Min(MinimumEditorHeight, available);
        double paneMinimum = Math.Min(MinimumPaneHeight, Math.Max(0, available - editorMinimum));
        double maximumEditor = Math.Max(editorMinimum, available - paneMinimum);
        double editor = Math.Clamp(available * editorFraction, editorMinimum, maximumEditor);
        return new WriterFormatCodesLayoutResult(editor, SplitterThickness, available - editor);
    }
}

public readonly record struct WriterFormatCodesLayoutResult(
    double EditorHeight,
    double SplitterHeight,
    double PaneHeight);
