using System;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.FormatCodeView.Standard;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer;

/// <summary>Everything a search is worked with: the strip, the entries of the Edit menu and the keys.</summary>
internal sealed class WriterSearchControls : IDisposable
{
    private readonly UiSession _session;
    private readonly StandardRichEdit _editor;
    private readonly StandardFormatCodeView _codes;

    /// <param name="showCodes">Opens the Formatting Codes if they are put away.</param>
    /// <param name="leave">Gives the keyboard back to the text that was being worked on.</param>
    /// <param name="scheduler">Runs the searches of long documents. Null for another thread.</param>
    public WriterSearchControls(UiSession session, StandardRichEdit editor, WriterPageLayout.PageLayoutContent pages,
        StandardFormatCodeView codes, bool compactMode, Action showCodes, Action leave, IWriterSearchScheduler? scheduler = null)
    {
        _session = session;
        _editor = editor;
        _codes = codes;
        Search = new WriterSearch(editor, pages, codes, session.Dispatcher, scheduler);
        Bar = new WriterSearchBar(Search, compactMode, showCodes, leave);
        Search.Answered += (_, said) => _session.AnnounceStatus(Bar.IsOpen ? Bar : pages, said);

        // The codes know a request to search them, and have nothing of their own to ask for what.
        _codes.SearchRequested += (_, _) => Open(replace: false);
    }

    public WriterSearch Search { get; }

    public WriterSearchBar Bar { get; }

    /// <summary>
    /// What came of going on with a search whose strip is closed, for the line along the bottom. Null
    /// when there is nothing to say, or the strip says it.
    /// </summary>
    public string? Outcome => Bar.IsOpen || Search.Message.Length == 0 ? null : $"\"{Search.Query.Text}\": {Search.Message}";

    /// <summary>Adds the entries to the Edit menu, and the commands they run.</summary>
    /// <param name="run">Runs a command of a menu once the menu is out of the way.</param>
    public void AddTo(StandardCommandDispatcher dispatcher, UiMenuItem edit, Action<Action> run)
    {
        edit.Children.Add(new UiMenuItem("find-separator", "") { IsSeparator = true });
        Add("find", "Find...", WriterShortcuts.Find.Gesture, 'F', () => Open(replace: false));
        Add("find-next", "Find next", "F3", 'N', () => Again(forward: true));
        Add("find-previous", "Find previous", "Shift+F3", 'V', () => Again(forward: false));
        Add("replace", "Replace...", WriterShortcuts.Replace.Gesture, 'E', () => Open(replace: true));

        void Add(string id, string text, string keys, char accessKey, Action action)
        {
            edit.Children.Add(new UiMenuItem(id, text) { CommandName = "edit." + id, Accelerator = keys, AccessKey = accessKey });
            dispatcher.Add(new StandardCommand("edit." + id, () => run(action)));
        }
    }

    /// <summary>
    /// Opens the strip on the text the keyboard is in, with what is selected there if that could be
    /// something to look for.
    /// </summary>
    public void Open(bool replace)
    {
        bool isBack = Bar.HasFocus;
        bool isInCodes = !replace && (isBack ? Search.Scope == WriterSearchScope.FormattingCodes : _session.FocusedElement == _codes);
        string? text = isBack ? null
            : isInCodes ? WriterSearch.Short(_codes.GetSelectedText()) : WriterSearch.SelectedIn(_editor);
        Bar.Open(replace, isInCodes ? WriterSearchScope.FormattingCodes : WriterSearchScope.Document, text);
    }

    /// <summary>Goes on with the last search, whether its strip is open or not.</summary>
    public void Again(bool forward)
    {
        if (Search.Query.Text.Length == 0)
            Open(replace: false);
        else
            Search.Move(forward);
    }

    /// <summary>
    /// The keys of a search: F3 and Shift+F3 wherever the keyboard is, and the strip's own while it is
    /// in there. True when <paramref name="input"/> was one of them.
    /// </summary>
    public bool HandleKey(UiInputEvent input)
    {
        if (Bar.HandleKey(input))
            return true;

        const KeyboardModifierState chords = KeyboardModifierState.Control | KeyboardModifierState.Alt |
            KeyboardModifierState.LeftWindows | KeyboardModifierState.RightWindows;
        if (input.Kind != UiInputEventKind.KeyboardKey || input.KeyTransition != KeyboardKeyTransition.Down ||
            (input.KeyModifiers & chords) != 0 || !input.IsKey(0x72, "F3"))
        {
            return false;
        }

        Again(forward: (input.KeyModifiers & KeyboardModifierState.Shift) == 0);
        return true;
    }

    public void Dispose() => Search.Dispose();
}
