using System;
using System.Linq;
using Broiler.UI;
using Broiler.UI.ComboBox;
using Broiler.UI.ComboBox.Standard;
using Broiler.UI.Edit.Standard;

namespace Broiler.Writer;

/// <summary>A field of a form: something to type, or one of several things to choose from.</summary>
/// <param name="Label">What stands over it.</param>
/// <param name="Value">What is in it to begin with.</param>
internal sealed record WriterFormField(string Label, string Value)
{
    /// <summary>What the choice that changes nothing goes by in a list, which has no entry without a word.</summary>
    private const string Unchanged = "unchanged";

    /// <summary>What is shown in a field that is empty, such as what it was before.</summary>
    public string Placeholder { get; init; } = string.Empty;

    /// <summary>What there is to choose from: the word for the program and the name for the reader.</summary>
    public (string Word, string Name)[] Choices { get; init; } = [];

    /// <summary>
    /// One of several things. All of these had to be typed, as "nextPage" or "topandbottom", and a letter too
    /// many was an error.
    /// </summary>
    public static WriterFormField Choice(string label, string word, params (string Word, string Name)[] choices) => new(label, word)
    {
        // What the document has is there to choose even if it is nothing one would choose.
        Choices = choices.Any(choice => Is(choice.Word, word)) ? choices : [.. choices, (word, word)],
    };

    public static WriterFormField YesOrNo(string label, bool value) => Choice(label, value ? "yes" : "no", ("yes", "Yes"), ("no", "No"));

    /// <summary>Yes, no, or as it is, for paragraphs that may differ.</summary>
    public static WriterFormField YesOrNo(string label) => Choice(label, string.Empty, (string.Empty, "Unchanged"), ("yes", "Yes"), ("no", "No"));

    public UiElement Create()
    {
        if (Choices.Length == 0)
            return new StandardEdit { Text = Value, PlaceholderText = Placeholder };

        // Nothing on an open list says that there is more to scroll to.
        var list = new StandardComboBox { MaxDropDownItems = Choices.Length };
        list.SetItems(Choices.Select(choice => new UiComboBoxItem(choice.Word.Length == 0 ? Unchanged : choice.Word, choice.Name)));
        list.SelectIndex(Array.FindIndex(Choices, choice => Is(choice.Word, Value)));
        return list;
    }

    /// <summary>What is in a field that <see cref="Create"/> has made.</summary>
    public static string Read(UiElement field) => field is StandardComboBox list
        ? list.SelectedItem?.Id is { } word and not Unchanged ? word : string.Empty
        : ((StandardEdit)field).Text;

    private static bool Is(string word, string other) => word.Equals(other, StringComparison.OrdinalIgnoreCase);
}

/// <summary>Why a form cannot be applied, and which of its fields is to blame, or -1 if it is none of them.</summary>
internal sealed record WriterRefusal(string Text, int Field = -1);
