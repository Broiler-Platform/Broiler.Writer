using System;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;
using Broiler.Input.Touch;
using Broiler.UI;
using Broiler.UI.RichEdit.Standard;

namespace Broiler.Writer;

internal static partial class WriterPageLayout
{
    /// <summary>
    /// What a finger does on the page. It used to count as a mouse, so drawing one over the page selected text, and
    /// there was no way to get to the next page with it.
    /// </summary>
    internal sealed partial class PageLayoutContent
    {
        /// <summary>How far a finger may roll and still be a touch.</summary>
        private const double FingerSlop = 10;

        /// <summary>How long it has to be still to be about a word, as elsewhere on a phone.</summary>
        private static readonly TimeSpan Hold = TimeSpan.FromMilliseconds(450);

        private Finger? _finger;

        private enum FingerUse { Undecided, Moves, Selects }

        /// <param name="Word">What was selected to begin with, where it selects.</param>
        private sealed record Finger(long Contact, BPoint From, TimeSpan Since, BPoint Last, FingerUse Use, RichTextRange Word);

        /// <summary>A finger moves the page, and a touch places the caret. One that is held still first is about the text.</summary>
        private void FollowFinger(UiInputEvent input)
        {
            TimeSpan now = input.Header.Timestamp.ToElapsedTime();
            if (input.TouchContactState == TouchContactState.Pressed)
            {
                // A second one has nothing to do here.
                _finger ??= new Finger(input.ContactId, input.Position, now, input.Position, FingerUse.Undecided, default);
                return;
            }

            if (_finger is not { } finger || finger.Contact != input.ContactId)
                return;

            bool isHeld = now - finger.Since >= Hold;
            if (input.TouchContactState == TouchContactState.Moved)
            {
                if (finger.Use == FingerUse.Undecided &&
                    Math.Abs(input.Position.X - finger.From.X) <= FingerSlop && Math.Abs(input.Position.Y - finger.From.Y) <= FingerSlop)
                    return;

                if (finger.Use == FingerUse.Undecided)
                    finger = isHeld && SelectWordAt(finger.From) is { } word
                        ? finger with { Use = FingerUse.Selects, Word = word }
                        : finger with { Use = FingerUse.Moves };
                if (finger.Use == FingerUse.Moves)
                    ScrollBy(finger.Last.X - input.Position.X, finger.Last.Y - input.Position.Y);
                else
                    SelectTo(finger.Word, input.Position);
                _finger = finger with { Last = input.Position };
                return;
            }

            _finger = null;
            if (input.TouchContactState != TouchContactState.Released || finger.Use != FingerUse.Undecided)
                return;
            if (isHeld && SelectWordAt(finger.From) is not null && _body is StandardRichEdit editor)
                ShowPageContextMenu(editor, finger.From);
            else
                Place(input);
        }

        private void ScrollBy(double right, double down)
        {
            _scrollX = Math.Clamp(_scrollX + right, 0, MaxScrollX);
            _scrollY = Math.Clamp(_scrollY + down, 0, MaxScrollY);
            SyncPageIndexToScroll();
            Invalidate(UiInvalidationKind.Arrange | UiInvalidationKind.Render);
        }

        /// <summary>The caret, or a picture, where the page is touched.</summary>
        private void Place(UiInputEvent input)
        {
            if (!SelectOnPage(input))
                Session?.SetFocus(this);

            // A mouse would go on to select from here.
            _dragAnchor = null;
            Session?.ReleaseInputCapture(this);
        }

        private RichTextPosition? PositionAt(BPoint point)
        {
            int page = FindEmbeddedPageAt(point, nearest: true);
            return page < 0 ? null
                : _pageGeometry.HitTest(page, PagePointFor(page, GetEmbeddedPageRect(page), point), RichEditHitTestMode.Nearest)?.Position;
        }

        /// <summary>Selects the word at a point and gives it back, or nothing where there is none.</summary>
        private RichTextRange? SelectWordAt(BPoint point)
        {
            if (PositionAt(point) is not { } position)
                return null;
            int paragraph = _snapshot.ParagraphIndexAt(position);
            (int start, int end) = WriterWords.At(_snapshot.Paragraphs[paragraph].Text, _snapshot.OffsetAt(position));
            var word = new RichTextRange(_snapshot.PositionAt(paragraph, start), _snapshot.PositionAt(paragraph, end));
            Select(word);
            return word;
        }

        /// <summary>Selects from the word the finger was held on to where it is now, on either side of it.</summary>
        private void SelectTo(RichTextRange word, BPoint point)
        {
            if (PositionAt(point) is not { } position)
                return;
            Select(position < word.Start ? new RichTextRange(word.End, position)
                : position > word.End ? new RichTextRange(word.Start, position) : word);
        }

        private void Select(RichTextRange range)
        {
            CancelComposition();
            WriterGraphics.Select(_body, null);
            _caretLine = null;
            _pageSelection = range;
            FocusTyping();
            PictureSelectionChanged?.Invoke(this, EventArgs.Empty);
            Invalidate(UiInvalidationKind.Render | UiInvalidationKind.Semantic);
        }
    }
}
