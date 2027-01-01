using System;
using Broiler.UI;
using Broiler.UI.Dialog;

namespace Broiler.Writer;

/// <summary>Keeps the keyboard on what is in a dialog, and off its frame.</summary>
/// <remarks>
/// The frame gets it when the dialog opens, and again whenever its title or an empty spot is pressed. There
/// what is typed goes nowhere, and Enter closes the dialog as if it had been answered.
/// </remarks>
/// <param name="content">What is in the dialog.</param>
/// <param name="first">Says where the keyboard goes when the dialog opens.</param>
/// <param name="opened">Is told what has the keyboard once it has gone there.</param>
internal sealed class WriterDialogKeyboard(UiElement content, Func<UiElement> first, Action<UiElement>? opened = null)
{
    private UiSession? _session;
    private UiElement? _last;

    /// <summary>
    /// Goes along with the content into a session, and out of it with null. On Windows a dialog gets a window
    /// of its own while it opens, and with that another session.
    /// </summary>
    public void Follow(UiSession? session)
    {
        if (_session is not null)
            _session.SemanticChanged -= Keep;
        _session = session;
        if (_session is not null)
            _session.SemanticChanged += Keep;
    }

    private void Keep(object? sender, UiSemanticChangedEventArgs e)
    {
        if (e.Change != UiSemanticChangeKind.FocusChanged || _session?.FocusedElement is not { } focused)
            return;

        if (ReferenceEquals(focused, content) || focused.IsDescendantOf(content))
        {
            if (!ReferenceEquals(focused, _last))
                WriterDialogs.Leave(_last);
            _last = focused;
        }
        else if (focused is UiDialog && content.IsDescendantOf(focused))
        {
            bool opens = _last is null;
            UiElement next = _last is { IsDisposed: false, CanFocus: true } last && ReferenceEquals(last.Session, _session) ? last : first();
            _session.SetFocus(next);
            if (opens)
                opened?.Invoke(next);
        }
    }
}
