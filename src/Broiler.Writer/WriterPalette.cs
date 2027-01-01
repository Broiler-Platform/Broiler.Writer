using Broiler.Graphics;
using Broiler.Graphics.Color;

namespace Broiler.Writer;

internal static class WriterPalette
{
    // The canvas is a step darker than the page rather than a shade off it. That one step is what
    // makes the document read as a sheet lying on a surface instead of as a panel inset into one.
    // It is also the only reason the editor can afford a hairline border: the contrast does the work
    // the border used to. The pages lie directly on it. They used to have a desk of their own, and
    // that was lighter: a box in the window with the page in it, and half the step to the paper.
    public static readonly BColor Canvas = BColor.FromArgb(0xFF, 0xE7, 0xEB, 0xF0);
    public static readonly BColor Page = BColor.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    public static readonly BColor Title = BColor.FromArgb(0xFF, 0x1E, 0x2A, 0x36);

    // As light as small text on the canvas may be and still be read, which is 4.5 to 1.
    public static readonly BColor Muted = BColor.FromArgb(0xFF, 0x59, 0x67, 0x76);

    /// <summary>A command there is nothing for just now. Lighter than what is only unimportant.</summary>
    public static readonly BColor Disabled = BColor.FromArgb(0xFF, 0x9A, 0xA5, 0xB1);
    public static readonly BColor Accent = BColor.FromArgb(0xFF, 0x2A, 0x73, 0xC5);
    public static readonly BColor WindowBorder = BColor.FromArgb(0xFF, 0xC8, 0xD2, 0xDC);
    // Neutral, not blue. The blue frame was the loudest thing in the window, and a border that is
    // already accent-coloured has nothing left to say when the editor actually takes focus.
    public static readonly BColor EditorBorder = BColor.FromArgb(0xFF, 0xCC, 0xD2, 0xD8);
    /// <summary>The strip with the title of a dialog.</summary>
    public static readonly BColor DialogTitle = BColor.FromArgb(0xFF, 0xF2, 0xF6, 0xFB);
    public static readonly BColor MenuSurface = BColor.FromArgb(0xFF, 0xFB, 0xFC, 0xFE);
    public static readonly BColor MenuPopup = BColor.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    public static readonly BColor MenuSelected = BColor.FromArgb(0xFF, 0xDF, 0xEC, 0xFA);
    public static readonly BColor MenuRule = BColor.FromArgb(0xFF, 0xD8, 0xE0, 0xE8);
    public static readonly BColor ToolbarSurface = BColor.FromArgb(0xFF, 0xF0, 0xF4, 0xF8);
    public static readonly BColor ToolbarButton = BColor.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);
    public static readonly BColor ToolbarButtonHover = BColor.FromArgb(0xFF, 0xF2, 0xF7, 0xFF);

    /// <summary>What is pointed at on the toolbar, where a command has no frame that would stand out.</summary>
    public static readonly BColor ToolbarHover = BColor.FromArgb(0xFF, 0xDD, 0xE5, 0xEE);
    public static readonly BColor ToolbarButtonPressed = BColor.FromArgb(0xFF, 0xD8, 0xE8, 0xFC);
    public static readonly BColor ToolbarButtonActive = BColor.FromArgb(0xFF, 0xDF, 0xEC, 0xFA);
    public static readonly BColor ToolbarButtonBorder = BColor.FromArgb(0xFF, 0xC4, 0xD2, 0xE0);
    // A problem is the one thing in the window allowed to be red, and only its edge is: the words
    // have to stay as readable as the rest, and they say what the colour can only hint at.
    public static readonly BColor ProblemSurface = BColor.FromArgb(0xFF, 0xFD, 0xF2, 0xF1);
    public static readonly BColor ProblemRule = BColor.FromArgb(0xFF, 0xE4, 0xBF, 0xBB);
    public static readonly BColor ProblemMark = BColor.FromArgb(0xFF, 0xB4, 0x23, 0x18);

    // What a search found. Laid over the text, so it lets the letters through.
    public static readonly BColor Match = BColor.FromArgb(0x55, 0xFF, 0xB4, 0x00);

    // The codes are beside the page and not another one: nearer to the canvas than the paper is, and
    // without a tint. The colour in the pane is that of the codes, which is the part that says something.
    public static readonly BColor FormatCodesSurface = BColor.FromArgb(0xFF, 0xF3, 0xF5, 0xF8);
    public static readonly BColor FormatCodesBorder = BColor.FromArgb(0xFF, 0xD5, 0xDB, 0xE1);
    public static readonly BColor FormatCodesInline = BColor.FromArgb(0xFF, 0x69, 0x3A, 0xA8);
    public static readonly BColor FormatCodesParagraph = BColor.FromArgb(0xFF, 0x0D, 0x72, 0x74);
    public static readonly BColor FormatCodesStructure = BColor.FromArgb(0xFF, 0x9A, 0x58, 0x00);
    public static readonly BColor FormatCodesEscape = BColor.FromArgb(0xFF, 0xB4, 0x23, 0x18);
    public static readonly BColor FormatCodesPending = BColor.FromArgb(0xFF, 0x1E, 0x7A, 0x46);
}
