using System;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.UI;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

internal static partial class WriterPageLayout
{
    internal sealed partial class PageLayoutContent
    {
        /// <summary>Whether the window is worked with a finger, which needs larger entries.</summary>
        internal bool UsesTouch { get; init; }

        private bool OpenPageContextMenu(BPoint point)
        {
            if (!_embedded || _body is not StandardRichEdit editor || !editor.IsEnabled ||
                !Bounds.Contains(point) || _preview.PageCount == 0 || !_preview.PageBounds.Contains(point))
                return false;

            CancelComposition();
            BPoint position = PagePoint(point);
            if (!_pageGeometry.GetSelectionBounds(_preview.PageIndex, editor.Selection, PageClip(Bounds)).Any(box => box.Contains(position)) &&
                _pageGeometry.HitTest(_preview.PageIndex, position, RichEditHitTestMode.Nearest) is { } hit)
            {
                RememberCaretLine(hit.Position, hit.Line);
                editor.Selection = RichTextRange.Caret(hit.Position);
            }

            return ShowPageContextMenu(editor, point);
        }

        private bool ShowPageContextMenu(StandardRichEdit editor, BPoint point)
        {
            _dragAnchor = null;
            FocusEditor();
#if BROILER_UI_HOSTED_RICH_EDIT_MENU
            return editor.OpenContextMenu(point, this);
#else
            return OpenLegacyPageContextMenu(editor, point);
#endif
        }

        /// <summary>Where the keyboard opens the menu: under the caret, or at the corner of the page while that is not shown.</summary>
        private BPoint PageContextMenuAnchor(StandardRichEdit editor)
        {
            var caret = CaretGeometry(editor.Selection.Focus);
            BRect paper = _preview.PageBounds;
            if (paper.IsEmpty || caret is not { } geometry || geometry.Bounds.IsEmpty || geometry.Line.Fragment != _preview.PageIndex)
                return Bounds.Location;

            double scale = _preview.Zoom;
            return new BPoint(
                Math.Clamp(paper.Left + geometry.Bounds.Left * scale, Bounds.Left, Bounds.Right),
                Math.Clamp(paper.Top + geometry.Bounds.Bottom * scale + 2, Bounds.Top, Bounds.Bottom));
        }

        private void ClosePageContextMenu()
        {
#if BROILER_UI_HOSTED_RICH_EDIT_MENU
            if (_embedded && _body is StandardRichEdit editor)
                editor.CloseContextMenu();
#else
            if (_contextMenu is { IsDisposed: false, IsOpen: true } menu)
                menu.ClosePopup();
#endif
        }

#if BROILER_UI_HOSTED_RICH_EDIT_MENU
        /// <summary>Whether the menu of the right mouse button is open, which then has the keys.</summary>
        internal bool IsContextMenuOpen => _embedded && _body is StandardRichEdit { IsContextMenuOpen: true };

        private bool HandleHostedPageContextMenu(UiInputEvent input)
        {
            if (_body is not StandardRichEdit editor)
                return false;

            // The page stays focused and owns capture. Forward modal input before page
            // scroll, selection, or keyboard routing can act on it.
            if (editor.IsContextMenuOpen)
                return editor.DispatchInput(input);
            if (!IsFocused || !editor.IsEnabled || !StandardRichEdit.IsContextMenuRequest(input))
                return false;

            CancelComposition();
            return ShowPageContextMenu(editor, PageContextMenuAnchor(editor));
        }
#endif
    }
}
