using System;
using System.Globalization;
using Broiler.Input.Keyboard;
using Broiler.UI;

namespace Broiler.Writer;

/// <summary>Gives a key that arrives as a number the name the Writer knows it by.</summary>
/// <remarks>
/// The Windows head numbers every key: F6 arrives there as "VirtualKey:117", where the Linux,
/// Android and browser heads say "F6". Page navigation, the table Tab, Ctrl+Shift+F3 and F6 all
/// ask for the name, so on Windows they were never answered. Naming the key once, where input
/// enters, keeps each of them from having to know both spellings.
///
/// Only keys that type nothing are named. A letter keeps its number because its code is not what
/// it types - on a Cyrillic layout the F key types another letter - and a list jumps to what a
/// one-letter name says. <see cref="UiInputEvent.IsKey"/> is the way to ask for a letter; it reads
/// either spelling.
/// </remarks>
internal static class WriterKeyNames
{
    private const string NumberPrefix = "VirtualKey:";

    private const int F1 = 0x70;
    private const int F24 = 0x87;

    /// <summary>The same event with its key named, or the event itself when there is nothing to name.</summary>
    public static UiInputEvent Normalize(UiInputEvent input)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Kind != UiInputEventKind.KeyboardKey ||
            input.KeyTransition is not { } transition ||
            input.KeyName is not { } given ||
            !given.StartsWith(NumberPrefix, StringComparison.Ordinal) ||
            !int.TryParse(given.AsSpan(NumberPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int code) ||
            NameOf(code) is not { } name)
        {
            return input;
        }

        return UiInputEvent.FromKeyboardKey(new KeyboardKeyEvent(
            input.Header,
            KeyboardKey.FromName(name),
            transition,
            input.KeyModifiers,
            input.NativeKeyCode,
            ScanCode: 0,
            RepeatCount: 1,
            IsExtended: false,
            WasDown: false,
            KeyboardKeyLocation.Standard,
            input.Source));
    }

    /// <summary>The names the Linux head gives the same keys, so both reach the same code.</summary>
    private static string? NameOf(int virtualKey) => virtualKey switch
    {
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x10 => "Shift",
        0x1B => "Escape",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        >= F1 and <= F24 => "F" + (virtualKey - F1 + 1).ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}
