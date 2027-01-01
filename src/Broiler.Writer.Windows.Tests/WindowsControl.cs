using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using global::Windows.Win32.Foundation;
using global::Windows.Win32.UI.Accessibility;

namespace Broiler.Writer.Windows.Tests;

/// <summary>A control of the Writer as UI Automation hands it to another program, such as Narrator or NVDA.</summary>
/// <remarks>
/// Everything is asked for anew. One that is gone by then answers with a <see cref="COMException"/>, which
/// <see cref="WindowsWriter.Until{T}(Func{T}, Func{T, bool}, Func{string}, TimeSpan?)"/> knows as a reason to ask again.
/// </remarks>
internal sealed unsafe class WindowsControl(IUIAutomationElement element)
{
    private static readonly (UIA_PROPERTY_ID Property, string Name)[] Actions =
    [
        (UIA_PROPERTY_ID.UIA_IsInvokePatternAvailablePropertyId, "press"),
        (UIA_PROPERTY_ID.UIA_IsTogglePatternAvailablePropertyId, "toggle"),
        (UIA_PROPERTY_ID.UIA_IsExpandCollapsePatternAvailablePropertyId, "open"),
        (UIA_PROPERTY_ID.UIA_IsValuePatternAvailablePropertyId, "value"),
        (UIA_PROPERTY_ID.UIA_IsSelectionItemPatternAvailablePropertyId, "choose"),
        (UIA_PROPERTY_ID.UIA_IsTextPatternAvailablePropertyId, "text"),
    ];

    public static IUIAutomation5 Automation { get; } = (IUIAutomation5)new CUIAutomation8();

    /// <summary>What has the keyboard, in whatever program.</summary>
    public static WindowsControl Focused => new(Automation.GetFocusedElement());

    public string Name => Take(element.CurrentName);

    /// <summary>What is said after the name, such as the keys of a button or what is wrong with a field.</summary>
    public string Description => element.GetCurrentPropertyValue(UIA_PROPERTY_ID.UIA_FullDescriptionPropertyId) as string ?? string.Empty;

    /// <summary>What kind of control it is, in the words of UI Automation: "Button", "Edit", "MenuItem".</summary>
    public string Kind => element.CurrentControlType.ToString().Replace("UIA_", string.Empty).Replace("ControlTypeId", string.Empty);

    public bool IsEnabled => element.CurrentIsEnabled;

    public bool HasKeyboard => element.CurrentHasKeyboardFocus;

    public bool IsPassword => element.CurrentIsPassword;

    public bool TakesKeyboard => element.CurrentIsKeyboardFocusable;

    public int Process => element.CurrentProcessId;

    /// <summary>Where it is on the screen, in pixels.</summary>
    public Rectangle Place => element.CurrentBoundingRectangle;

    /// <summary>Whether it is on, such as bold text. Null where some of the selection is.</summary>
    public bool? IsOn => Pattern<IUIAutomationTogglePattern>(UIA_PATTERN_ID.UIA_TogglePatternId).CurrentToggleState switch
    {
        ToggleState.ToggleState_On => true,
        ToggleState.ToggleState_Off => false,
        _ => null,
    };

    public string Value => Take(Pattern<IUIAutomationValuePattern>(UIA_PATTERN_ID.UIA_ValuePatternId).CurrentValue);

    public string Text => Lines(Take(TextPattern.DocumentRange.GetText(-1)));

    public string SelectedText
    {
        get
        {
            IUIAutomationTextRangeArray ranges = TextPattern.GetSelection();
            return Lines(string.Concat(Enumerable.Range(0, ranges.Length).Select(index => Take(ranges.GetElement(index).GetText(-1)))));
        }
    }

    /// <summary>How many characters are before the caret, or before what is selected.</summary>
    public int Caret
    {
        get
        {
            IUIAutomationTextRange before = TextPattern.DocumentRange.Clone();
            before.MoveEndpointByRange(TextPatternRangeEndpoint.TextPatternRangeEndpoint_End, TextPattern.GetSelection().GetElement(0),
                TextPatternRangeEndpoint.TextPatternRangeEndpoint_Start);
            return Take(before.GetText(-1)).Length;
        }
    }

    public IEnumerable<WindowsControl> Children
    {
        get
        {
            IUIAutomationTreeWalker walker = Automation.ControlViewWalker;
            for (IUIAutomationElement? child = walker.GetFirstChildElement(element); child is not null; child = walker.GetNextSiblingElement(child))
                yield return new WindowsControl(child);
        }
    }

    /// <summary>All that it gives away of itself: its name, what is said of it, its value and its text.</summary>
    public string Everything => string.Join(" ", new[] { () => Name, () => Description, () => Value, () => Text, () => SelectedText }.Select(part =>
    {
        try
        {
            return part();
        }
        catch (InvalidOperationException)
        {
            // It has none.
            return string.Empty;
        }
    }));

    /// <summary>Everything that is in it.</summary>
    public IReadOnlyList<WindowsControl> All => Found(Automation.CreateTrueCondition());

    private IUIAutomationTextPattern TextPattern => Pattern<IUIAutomationTextPattern>(UIA_PATTERN_ID.UIA_TextPatternId);

    public static WindowsControl Of(HWND window) => new(Automation.ElementFromHandle(window));

    public IReadOnlyList<WindowsControl> Named(string name) =>
        Found(Automation.CreatePropertyCondition(UIA_PROPERTY_ID.UIA_NamePropertyId, name));

    /// <summary>Presses it without the keyboard or the mouse, as somebody does with a screen reader or with the voice.</summary>
    public void Press() => Pattern<IUIAutomationInvokePattern>(UIA_PATTERN_ID.UIA_InvokePatternId).Invoke();

    /// <summary>Turns it on or off in the same way.</summary>
    public void Toggle() => Pattern<IUIAutomationTogglePattern>(UIA_PATTERN_ID.UIA_TogglePatternId).Toggle();

    /// <summary>Selects text where it is found first.</summary>
    public void Select(string text)
    {
        var wanted = new BSTR((char*)Marshal.StringToBSTR(text));
        try
        {
            (TextPattern.DocumentRange.FindText(wanted, false, false) ?? throw new InvalidOperationException($"There is no '{text}' in '{Text}'.")).Select();
        }
        finally
        {
            Marshal.FreeBSTR((nint)wanted.Value);
        }
    }

    /// <summary>It and everything in it, a line for each, as a screen reader finds them on its way.</summary>
    public string Describe()
    {
        var text = new StringBuilder();
        Add(this, 0);
        return text.ToString();

        void Add(WindowsControl control, int depth)
        {
            try
            {
                text.Append(' ', depth * 2).AppendLine(control.Say());
                foreach (WindowsControl child in control.Children)
                    Add(child, depth + 1);
            }
            catch (COMException exception)
            {
                text.Append(' ', depth * 2).AppendLine("(gone: " + exception.Message + ")");
            }
        }
    }

    public override string ToString()
    {
        try
        {
            return Say();
        }
        catch (COMException)
        {
            return "(gone)";
        }
    }

    private string Say()
    {
        string description = Description;
        string actions = string.Join(", ", Actions.Where(action => element.GetCurrentPropertyValue(action.Property) is true).Select(action => action.Name));
        return $"{Kind} '{Name}'" + (description.Length == 0 ? "" : $" ({description})") + (actions.Length == 0 ? "" : $" [{actions}]")
            + (IsEnabled ? "" : " disabled") + (HasKeyboard ? " HAS THE KEYBOARD" : "");
    }

    private IReadOnlyList<WindowsControl> Found(IUIAutomationCondition condition)
    {
        IUIAutomationElementArray all = element.FindAll(TreeScope.TreeScope_Descendants, condition);
        return [.. Enumerable.Range(0, all.Length).Select(index => new WindowsControl(all.GetElement(index)))];
    }

    private T Pattern<T>(UIA_PATTERN_ID pattern) where T : class =>
        element.GetCurrentPattern(pattern) as T ?? throw new InvalidOperationException($"{Kind} '{Name}' has no {pattern}.");

    private static string Lines(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');

    private static string Take(BSTR text)
    {
        try
        {
            return text.ToString() ?? string.Empty;
        }
        finally
        {
            Marshal.FreeBSTR((nint)text.Value);
        }
    }
}
