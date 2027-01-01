# Writer UI and UX baseline

The record milestone M0 of the [UI and UX roadmap](writer-ui-ux-roadmap.md) asks for: what the Writer did before the work began, how each finding of the review can be seen again, and what it does now. Recorded on 1 January 2027.

## What was measured

| | |
| --- | --- |
| Commit | `daa88a9`. Against the reviewed `44f9696` it changes package pins and documentation, and no source. |
| Machine | Ubuntu 24.04 x64, .NET SDK 10.0.116, display scale 100% |
| Views | Paginated with the Formatting Codes open, which is how the Writer starts, and continuous |
| Sizes | 1120 × 780, 651 × 511 and 635 × 472, which is the client area a 651 × 511 window leaves on Windows 11. For a phone 420 × 780 and 360 × 640 with the compact toolbar. |
| Test suite | 437 passed, 0 failed, 0 skipped. There were no failures to carry over. |

| Packages | Version |
| --- | --- |
| Broiler.UI, 46 packages | `0.1.0-preview.37` |
| Broiler.Documents.Model, Pagination, FormatCodes | `0.1.0-preview.44` |
| Broiler.Documents and its codecs | `0.1.0-preview.42` |
| Broiler.Documents.Pdf | `0.1.0-preview.41` |
| Broiler.Graphics, Graphics.Windows | `0.1.0-preview.25` |
| Broiler.Graphics.Linux, Graphics.WebAssembly | `0.1.0-preview.20` |
| Broiler.Hosting, each platform | `0.1.0-preview.18` |

Three ways of looking at it were used, because each shows something the others cannot:

- **Offscreen.** `WriterSession` in the test project sends input through `WriterApp.Dispatch` and reads the frame that comes out. It runs with the suite, in every size, and it is where a regression is caught.
- **The Windows build under Wine 9.** Published for `win-x64` on the ordinary runtime, driven by real key presses, and read by a UI Automation client in a process of its own. It has the message loop, the Direct2D windows and the native focus that the first way leaves out.
- **The browser build in Chromium.** Driven through its page.

None of these is Windows. That came at the end, with milestone M7, and so did the screen readers, other display scales, the Linux head with real keys and the Android app. The [verification](writer-ui-ux-verification.md) has the results.

## The review's findings

Every finding could be reproduced.

| Finding | At the baseline | Repeatable case | Now |
| --- | --- | --- | --- |
| Ctrl+S, Ctrl+O and Ctrl+N did nothing | Nothing opened, offscreen or under Wine | [WriterShortcutTests](../src/Broiler.Writer.FormatCodes.Tests/WriterShortcutTests.cs) | Fixed (1.1) |
| Save As opened in the launcher's folder | The picker started in the process's working directory | [WriterFoldersTests](../src/Broiler.Writer.FormatCodes.Tests/WriterFoldersTests.cs) | Fixed (1.2) |
| Undoing every edit still triggered the close prompt | The title kept its mark and the prompt appeared | [WriterDocumentChangesTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDocumentChangesTests.cs) | Fixed (1.3) |
| A failed picture was recorded and never shown | The message was set and drawn nowhere | [WriterOutcomeTests](../src/Broiler.Writer.FormatCodes.Tests/WriterOutcomeTests.cs) | Fixed (1.4) |
| Windows exposed one unnamed client pane | The client found `Pane ''` and nothing in it | [The checks from outside](../src/Broiler.Writer.Windows.Tests/WriterFromOutsideTests.cs) | Fixed (2.1) |
| File, Font and Save As did not expose their controls | The same cause, in the dialogs' own windows | [WriterAccessibilityTests](../src/Broiler.Writer.FormatCodes.Tests/WriterAccessibilityTests.cs) for the names, and the checks from outside | Fixed (2.1, 2.2) |
| At 651 × 511 Page Layout's labels ran together | Eight slots of 75 pixels for labels of up to 109 | [WriterDialogActionTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDialogActionTests.cs) | Fixed (3.4) |
| Status text was cut off | The counts ended in an ellipsis beside two disabled page buttons | [WriterStatusBarTests](../src/Broiler.Writer.FormatCodes.Tests/WriterStatusBarTests.cs) | Fixed (3.5) |
| 200% zoom left the editing area blank | The caret was at 313 in an editor that ends at 305, and at 400% at 545 | [WriterReadingPlaceTests](../src/Broiler.Writer.FormatCodes.Tests/WriterReadingPlaceTests.cs) | Fixed (3.1) |
| Startup placed the caret after 307 characters of sample text | 307 characters | [WriterStartTests](../src/Broiler.Writer.FormatCodes.Tests/WriterStartTests.cs) | Fixed (4.1) |
| Formatting Codes took a quarter of the window without a close button | 190 of 780 pixels | [WriterWorkspaceTests](../src/Broiler.Writer.FormatCodes.Tests/WriterWorkspaceTests.cs) | Fixed (4.3) |
| Ctrl+F produced no search | No command by that name | [WriterSearchTests](../src/Broiler.Writer.FormatCodes.Tests/WriterSearchTests.cs) | Fixed (5.1) |
| Font family and size need a dialog | As described | [WriterFontControlsTests](../src/Broiler.Writer.FormatCodes.Tests/WriterFontControlsTests.cs) | Fixed (6.1) |
| The selection has no count | The line said "selection" | [WriterTextCounterTests](../src/Broiler.Writer.FormatCodes.Tests/WriterTextCounterTests.cs) | Fixed (6.2) |
| Menus show no shortcuts | As described | [WriterMenuTests](../src/Broiler.Writer.FormatCodes.Tests/WriterMenuTests.cs) | Fixed (6.4) |

## What else turned up

Fixed along the way, each with a test unless it says otherwise:

- Tab did nothing in any dialog, and typing into the Save As picker went nowhere. Every dialog opened with the focus on its own frame.
- Windows numbers its keys and names none of them, so F6 and Ctrl+Shift+F3 worked everywhere but there.
- On Windows a dialog ignored the keyboard until it was clicked, because its window kept the native focus from the child that answers keys. Only the run under Wine could show this.
- After a command from the menu or the toolbar the keyboard stayed with the menu or the button, and the next thing typed was lost.
- Page Layout's three editing modes take Tab for themselves, which left Apply and the Finish buttons to the mouse. Ctrl+Tab reaches them.
- "Clear language" was cut at every size, and so were two instructions that list what may be typed.
- The Formatting Codes of a long document were written into the window from another thread. On Android that thread also asked for the next frame, which fails there and would leave the window without any. Found by reading, and not tried on a device.
- The tooltips of the alignment buttons named keys that nothing answered.
- With text selected that was partly bold, bold came on or went off depending on its last letter. The same went for italic, underline, strikethrough and lists.
- The Font dialog gave 12.75 points for text that states no size. It is printed in 12, and the continuous view had drawn it in 12.75.
- At 651 × 511 the Format and Table menus covered the menu bar and still ran out at the bottom, so "Paragraph" and "Table properties" could not be clicked. At 360 pixels "Help" was past the edge.
- Every table command looked as if it could be used outside of a table, and choosing one did nothing. The same went for Print without a printer and for notes that there are none of.
- The menu of the right mouse button could not be opened with the keyboard.
- A selected picture was let go by any key that came up, such as the Escape that had closed a menu.
- In the browser "Justify" did nothing, and Ctrl+V pasted twice once the browser was allowed to read the clipboard. Checked in Chromium.
- No tooltip was ever seen in a dialog, because it was drawn under it, and on Windows a dialog in a window of its own had none. The colours to choose from are named nowhere else.
- No head was told that the mouse had left the window. A control went on looking pointed at, and showed its tooltip half a second later. On Linux nothing counted the half second either, so a tooltip came with the next key or click at best.
- Zooming with the keys or the wheel, and Ctrl+Shift+F3, left a tooltip standing.
- The browser shell had the same faults in its own copy of the code. They were checked in Chromium and have no automated test.
- Save As replaced an existing file without asking. So did **Try again** after a failed save, where a file of that name had turned up since, such as on a drive that was not there before, and **Save anyway**, where one had turned up while the format changes were being read.
- Save As wrote the old format again when another was chosen for a document that had a file: DOCX for `report.rtf` wrote `report.rtf`. And it suggested `Report 31.12.rtf` as `Report 31.12`, which the save then refused.
- A click on an empty spot of a dialog left the keyboard on its frame. What was typed then went nowhere, and Enter closed the dialog as if it had been answered: a form without applying it, and the review of a save that loses something by saving anyway.
- Escape in Page Layout's text editor closed all of it, and the text was gone.
- A size typed in the Font dialog could not be confirmed with Enter, and Tab stopped on the frame of the box first, where a number typed did nothing. The same went for Print and for the color dialog.
- Sixteen dialogs wanted words typed, such as `nextPage`, `topandbottom` or `upperRoman`, and an error took the place of the line that listed them.
- On Android nothing came of Back while a dialog was open, and with a menu open it left the Writer. Found by reading, and not tried on a device.
- A dialog kept its place when the window got lower. With the keyboard of a phone up, hardly more than the title and the buttons of a short form could be seen, and a long one was squeezed until its labels were cut.

Still open:

| Observation | Where it belongs |
| --- | --- |
| Broiler.UI's file picker leaves 46 pixels for the name in a window of 360, and at 651 cuts the line that says what to do. | Broiler.UI |
| The color dialog has Cancel before OK, where all others have the main button first, and paints its labels in a font and a color that cannot be set. Font, Print and the file picker draw no close button. | Broiler.UI |
| A list that is open does not show that there is more to scroll to. The Writer's own lists show all they have. | Broiler.UI |
| Without pages the menu of the right mouse button is the editor's own. Its entries are drawn and not exposed to UI Automation. | Broiler.UI, 2.2 |
| On Linux the picker lists every mounted file system, all of them as "File system". | Broiler.UI |
| A document file does not say what text was written in that names no font. It comes back in Calibri 11 from DOCX, in Times New Roman from DOC and in Liberation Serif from ODT. Text whose font and size were chosen comes back as it was. | Broiler.Documents |

## Behavior that was already right

Roadmap item 0.4 asks for the coverage that keeps it that way. All of it existed at the baseline and still passes. Three of the existing tests were changed: two find toolbar buttons by the names they have now, such as "Bold" for "B", and a zoom test holds Ctrl on the wheel event itself, as both desktop heads deliver it.

| Behavior | Tests |
| --- | --- |
| Selection and Formatting Codes stay in step | `WriterFormatCodesControllerTests`, `WriterPaginatedEditorTests` |
| Bold, undo and the editor's other keys | `WriterCharacterFormattingTests`, `WriterPageLayoutTests`, `WriterShortcutTests` |
| Everything in the toolbar's overflow can be reached | `WriterToolbarOverflowTests` |
| Page navigation | `WriterPageLayoutTests`, `WriterShellTests` |
| Recovery of a draft | `WriterRecoveryCheckpointTests`, `BrowserDocumentStateTests` |
| Review before a save that loses something, and cancelling it | `WriterSaveReviewTests`, `WriterDocumentChangesTests` |

## Checks that need a native window

Written down while there was only Wine, where those with a result were done. Milestone M7 has done them on Windows, [from outside](../src/Broiler.Writer.Windows.Tests/WriterFromOutsideTests.cs) and for the published build as well. Of item 8, 200% is left. What they found is in the [verification](writer-ui-ux-verification.md#what-turned-up).

1. Start the Writer and open it in a UI Automation inspector. The window holds one child with the toolbar, the document, the Formatting Codes, the status line and the menu bar. *Under Wine the client read them all: "Save" is an enabled button described as "Save (Ctrl+S)", and the document has the focus. A press arriving on another thread opened the picker in 0.2 seconds, and its window could be read the same way. An open menu was read entry by entry, as "Bold, checked, Ctrl+B", with the focus on the one the arrows had reached.*
2. Type into a new document and press Ctrl+S. Type a name without touching the mouse and press Enter. Type a character, undo it and press Alt+F4: the Writer closes without a question. Repeat with a redo in between: it asks. *Passed under Wine, as did zooming to 200% and resizing at 635 × 472 with the caret in view.*
3. Search for a word with Ctrl+F, go on with Enter and F3, and replace one with Ctrl+H. Select everything and give it a font and a size with Ctrl+Shift+F, Tab and Enter. Open the Formatting Codes, save, close and start again: the pane is open, as it was left. *Passed under Wine, and the saved file had the font, the size and no stray characters from the keys.*
4. Press a button from the inspector. Wine's client cannot, so this has only been tried from inside the process.
5. With Narrator, create a document, select and bold text, open Font, cancel it, save and reopen. Listen for the names, the menu entries, the results of a search and a failed save.
6. Rest the mouse on Save until it says so, and leave the window in one movement: the tooltip and the mark on the button go. *Under Wine the frame without them is painted at once, and the virtual display shows it with the next event. On Linux both are gone at once.*
7. Open **Insert table**, type a letter for the number of columns and press Enter: the field is marked, keeps the keyboard and says why. Put it right and press Enter. Type a size in the Font dialog and press Enter. Save under the name of a file that is there: **Cancel**, Enter and Escape go back to the picker, and only **Replace** writes. Do that on the way out with Alt+F4: the window stays until the document is saved. Type in Page Layout's text editor and press Escape: it asks. *Passed under Wine. The client read the field as "Columns", with the focus, described as "A table has 1 to 32 columns."*
8. Repeat at 150% and 200% display scale and with a high-contrast theme.
9. Publish with NativeAOT. *The compiler step finishes for `win-x64` without a warning. The link step needs Windows.*
