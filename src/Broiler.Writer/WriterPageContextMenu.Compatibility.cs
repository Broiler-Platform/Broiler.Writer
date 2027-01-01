#if !BROILER_UI_HOSTED_RICH_EDIT_MENU
using System;
using Broiler.Graphics.Geometry;
using Broiler.Input.Keyboard;
using Broiler.UI;
using Broiler.UI.Menu;
using Broiler.UI.RichEdit;
using Broiler.UI.RichEdit.Standard;
using Broiler.UI.Standard;

namespace Broiler.Writer;

internal static partial class WriterPageLayout
{
    internal sealed partial class PageLayoutContent
    {
        // Broiler.UI's editor can show a menu of its own over the page by now. Switch to that one, and remove this,
        // once its entries are elements that UI Automation finds, as these are.
        private WriterMenu? _contextMenu;

        /// <summary>The menu of the right mouse button, while it is open.</summary>
        internal WriterMenu? ContextMenu => _contextMenu is { IsOpen: true } menu ? menu : null;

        /// <summary>Whether that menu is open, which then has the keys.</summary>
        internal bool IsContextMenuOpen => ContextMenu is not null;

        private bool OpenLegacyPageContextMenu(StandardRichEdit editor, BPoint point)
        {
            if (_contextMenu is null)
                AddChild(_contextMenu = CreateContextMenu(editor));
            _contextMenu.Arrange(new BRect(point.X, point.Y, 0, 0));
            return _contextMenu.OpenAt(point);
        }

        /// <summary>The menu key, or Shift+F10 on a keyboard without one. The mouse was the only way to this menu.</summary>
        private bool HandleLegacyPageContextMenuKey(UiInputEvent input)
        {
            bool isShifted = (input.KeyModifiers & (KeyboardModifierState.Shift | KeyboardModifierState.Control | KeyboardModifierState.Alt)) == KeyboardModifierState.Shift;
            return input.Kind == UiInputEventKind.KeyboardKey && input.KeyTransition == KeyboardKeyTransition.Down &&
                (input.IsKey(0x5D, "ContextMenu") || input.IsKey(0x5D, "Apps") || isShifted && input.IsKey(0x79, "F10")) &&
                IsFocused && _body is StandardRichEdit { IsEnabled: true } editor && ShowPageContextMenu(editor, PageContextMenuAnchor(editor));
        }

        private WriterMenu CreateContextMenu(StandardRichEdit editor)
        {
            var commands = new WriterCommands();
            var menu = new UiMenuItem("context", "Context menu");
            Add(RichEditCommand.Cut, "Cut", 'T', "Ctrl+X");
            Add(RichEditCommand.Copy, "Copy", 'C', "Ctrl+C");
            Add(RichEditCommand.Paste, "Paste", 'P', "Ctrl+V");
            menu.Children.Add(new UiMenuItem("separator", "") { IsSeparator = true });
            Add(RichEditCommand.SelectAll, "Select all", 'A', "Ctrl+A");
            return new WriterMenu(commands, menu, UsesTouch);

            void Add(RichEditCommand command, string text, char accessKey, string keys)
            {
                string name = command.ToString();
                commands.Add(new StandardCommand(name, () => editor.InvokeContextMenuCommand(command),
                    () => WriterClipboard.CanRun(editor, command, Session?.Host)));
                menu.Children.Add(new UiMenuItem(name, text) { CommandName = name, AccessKey = accessKey, Accelerator = keys });
            }
        }
    }
}
#endif
