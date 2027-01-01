# Broiler.Writer UI and UX roadmap

**Status** — In progress. M0, M1, M3 and M4 are done. M2 is connected and has been read by an outside client, but not yet on Windows itself, so its checkboxes stay open. Next are M5 and M6. The [baseline record](writer-ui-ux-baseline.md) says how each finding was reproduced, what else turned up, and which checks still need a native window.

## Scope and evidence

The review used the existing Windows Debug executable with a disposable document and inspected the Writer checkout at `44f9696`. The build was not independently matched to that commit. Reproduce the findings on a fresh build before changing behavior. Linux, Android and WebAssembly need separate verification.

| Evidence | Finding | Work |
| --- | --- | --- |
| Windows walkthrough | Ctrl+S, Ctrl+O and Ctrl+N did nothing. Clicking Save opened Save As in the launcher's working directory. Undoing all edits still triggered the close prompt. | M1 |
| Windows accessibility inspection | Windows exposed one unnamed client pane. Opening File, Font and Save As did not expose their controls. | M2 |
| Windows walkthrough | At 651 × 511, Page Layout action labels ran together, status text was cut off and 200% zoom left the editing area blank. | M3 |
| Windows walkthrough | Startup placed the caret after 307 characters of sample text. Formatting Codes took about a quarter of the window with no close button. | M4 |
| Windows walkthrough | Ctrl+F produced no search UI in the document or codes pane. The Edit menu lacked Find and Replace. | M5 |
| Windows walkthrough and design review | Font family and size required a dialog. Selection status gave no count. Menu shortcuts, state indicators, tooltips, grouping and dialog presentation need work. | M6 |
| Source inspection | Picture insertion can record a failure only in `_lastAction`, while the status bar displays `_problem`. Reproduce with a missing or unsupported picture. | M1 |

## Delivery sequence

Priorities and owners are proposed. P0 covers dependable editing and accessibility, P1 covers everyday writing workflows, and P2 covers visual refinements. Each task ID can become a separate issue. Check it off with a link to the change and its verification.

| Milestone | Priority | Lead | Can start when | Deliverable |
| --- | --- | --- | --- | --- |
| M0 · Reproduction | P0 | Writer tests | Immediately | Fixtures and repeatable checks |
| M1 · Files and edit history | P0 | Writer Core and RichEdit | M0 file cases ready | Reliable shortcuts, saving, feedback and undo |
| M2 · Windows accessibility | P0 | Windows host and Broiler.UI | Alongside M1 | Keyboard and screen reader access |
| M3 · Viewport and dialogs | P0 for lost caret and clipped actions, P1 for fit modes | Writer layout and Broiler.UI | M0 geometry cases ready | Stable zoom and usable small windows |
| M4 · Writing workspace | P1 | Writer shell and platform hosts | M1 document lifecycle and M3 sizing rules agreed | Blank start and remembered workspace |
| M5 · Find and Replace | P1 | Writer Core and RichEdit | Search model after M0, UI after M1–M3 contracts | Search, navigation and undoable replacement |
| M6 · Controls and visual design | P1 for controls, P2 for polish | Writer shell and Broiler.UI | M2 semantics and M3 layout rules agreed | Faster formatting and consistent controls |
| M7 · Release verification | All | Writer maintainers | Run per milestone, finish after M1–M6 | Evidence for each supported platform |

**First changes to merge** — Pair the Ctrl+S regression with its fix, then address folder selection and save feedback. In parallel, expose one real Windows control through UI Automation and reproduce the zoom issue with a geometry test. These changes can ship independently. Check every later control against M2 as it lands.

## M0 — Establish a reproducible baseline

- [x] **0.1 Build and record the baseline.** Record the commit, resolved package versions, platform, display scale, window and client dimensions, and active view. Run the existing suite and record pre-existing failures separately. *[Recorded](writer-ui-ux-baseline.md#what-was-measured) at `daa88a9`: 437 passed, none failed.*
- [x] **0.2 Create disposable fixtures.** Include a blank document, a single long line, a three-page document with a table and inline image, and a paragraph where a repeated word crosses bold and plain runs. Include accented text, a combining sequence, emoji and right-to-left text. Use a temporary directory and a failing stream for file tests. *[WriterFixtures](../src/Broiler.Writer.FormatCodes.Tests/WriterFixtures.cs), which [a test of its own](../src/Broiler.Writer.FormatCodes.Tests/WriterFixturesTests.cs) holds to its names.*
- [x] **0.3 Capture regressions at the right level.** Dispatch keys through the application with the editor focused. Record the resulting dialog, selection, title and status. Compare the internal semantic tree with the Windows UI Automation tree. Capture compact and default layouts using the same fixture. *[WriterSession](../src/Broiler.Writer.FormatCodes.Tests/WriterSession.cs) sends keys and clicks through the application and reads the frame. The two trees were [compared](writer-ui-ux-baseline.md#checks-that-need-a-native-window) under Wine.*
- [x] **0.4 Protect existing behavior.** Keep coverage for selection and Formatting Codes synchronization, bold and undo, keyboard access to overflow items, page navigation, recovery, partial-save review and cancellation. *[The tests](writer-ui-ux-baseline.md#behavior-that-was-already-right) that do.*

**Exit check** — Every observed defect has a repeatable case or a recorded reason it could not be reproduced. Pair failing assertions with their fixes. Keep manual steps for checks that require a native window.

## M1 — Make file operations and edit history dependable

Start in [WriterApp](../src/Broiler.Writer/WriterApp.cs), [WriterDocumentChanges](../src/Broiler.Writer/WriterDocumentChanges.cs) and [WriterSavePolicy](../src/Broiler.Writer/WriterSavePolicy.cs).

- [x] **1.1 Route file shortcuts.** Bind Ctrl+N, Ctrl+O, Ctrl+S and Ctrl+Shift+S to the existing New, Open, Save and Save As commands. Use the same command metadata for menus and tooltips. Handle each keydown once, respect modal focus and avoid intercepting text composition. Preserve Ctrl+P and editor shortcuts. *[WriterShortcuts](../src/Broiler.Writer/WriterShortcuts.cs), verified by [WriterShortcutTests](../src/Broiler.Writer.FormatCodes.Tests/WriterShortcutTests.cs).*
- [x] **1.2 Choose a useful folder.** Prefer the current file's folder, then the last successful document folder, then the user's Documents folder and home directory. Skip unavailable locations. Keep picture browsing separate. Remember the folder only after success and allow users to choose another destination after a write failure. *[WriterFolders](../src/Broiler.Writer/WriterFolders.cs), verified by [WriterFoldersTests](../src/Broiler.Writer.FormatCodes.Tests/WriterFoldersTests.cs).*
- [x] **1.3 Track the saved revision.** Identify the clean document revision on New, Open and successful full save. Compare it with the current history position on edit, undo and redo. Distinguish branches at the same undo depth. Include formatting, tables and pictures. Preserve modified state after recovery, failed writes, cancelled saves and lossy exports. A delayed save must only mark the revision it actually wrote. *[WriterApp](../src/Broiler.Writer/WriterApp.cs) compares the document with the one it saved, verified by [WriterDocumentChangesTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDocumentChangesTests.cs). The browser shell counts changes instead, so undoing them all does not clear its mark.*
- [x] **1.4 Make outcomes visible.** Show a short confirmation after a completed save. Keep actionable errors visible through ordinary navigation, with a way to read long details, retry or choose a destination. Route picture, open, print and save failures through the same presentation. Clear resolved errors. Keep file-format warnings and their review choices intact. *[WriterProblemBar](../src/Broiler.Writer/WriterProblemBar.cs) and the status line, verified by [WriterOutcomeTests](../src/Broiler.Writer.FormatCodes.Tests/WriterOutcomeTests.cs).*
- [x] **1.5 Test the complete workflow.** Extend [document change tests](../src/Broiler.Writer.FormatCodes.Tests/WriterDocumentChangesTests.cs), [save review tests](../src/Broiler.Writer.FormatCodes.Tests/WriterSaveReviewTests.cs) and [shell tests](../src/Broiler.Writer.FormatCodes.Tests/WriterShellTests.cs). Cover both keyboard and pointer entry, blocked writes, cancelled pickers, repeated shortcuts and changes made during a save. *In the tests above and [WriterDialogFocusTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDialogFocusTests.cs).*

**Exit check** — Type in a new document and press Ctrl+S. One picker opens in a sensible location. Save, edit, undo and close without a redundant prompt. In separate runs, redo the edit or branch after undo and confirm the prompt returns. A failed save during New, Open or Close leaves the working document accessible and modified. *Passed with real key presses in the Windows build under Wine, and in the suite. To be repeated on Windows.*

## M2 — Expose the Windows editing experience to assistive technology

[WriterPageLayout](../src/Broiler.Writer/WriterPageLayout.cs) already publishes internal semantics. Trace them through [WriterUiHost](../src/Broiler.Writer/WriterUiHost.cs), [WriterWindowsUiHost](../src/Broiler.Writer.Windows/WriterWindowsUiHost.cs) and [WriterHostWindow](../src/Broiler.Writer.Windows/WriterHostWindow.cs). A passing internal semantic test alone cannot verify the native experience.

- [ ] **2.1 Prove the Windows connection.** Trace Broiler.UI's `IUiAccessibilityHost` snapshots and changes to a Windows UI Automation provider. Start with Save. Verify its role, accessible name, shortcut, enabled state and invocation from an external client. Check the Windows release build early for NativeAOT compatibility. *Connected. Under Wine a client in another process reads "Save" as an enabled button described as "Save (Ctrl+S)". The NativeAOT compiler finishes without a warning. Open: the same on Windows, invoking Save from that client, and the link step.*
- [ ] **2.2 Cover the shell and dialogs.** Expose menus, toolbar and overflow, combo boxes, splitter, codes pane, page navigation, status and owned dialogs. Support appropriate invoke, toggle, expand, selection and value actions. Give each field a label and keep password contents private. *Every control has a [name in words](../src/Broiler.Writer.FormatCodes.Tests/WriterAccessibilityTests.cs). Open: Broiler.UI does not describe the entries of a menu bar. The Writer says them aloud as the arrows reach them.*
- [ ] **2.3 Expose editable text.** Support reading, caret movement, selection ranges and screen bounds in paginated and continuous views. Update bounds after scrolling, resizing and zooming. Expose one active editor and avoid duplicate reading of hidden content or page previews. *One document is exposed, without its page beside it. Open: caret, selection and screen bounds through a native client.*
- [ ] **2.4 Make focus predictable.** Provide a visible focus marker. Verify menu arrows, F6 and Shift+F6, Tab order in dialogs, Escape, focus restoration and modal isolation. Announce failed saves and search results once without reading every status refresh. *Done but for the search that M5 brings: [WriterDialogFocusTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDialogFocusTests.cs) and [WriterFocusReturnTests](../src/Broiler.Writer.FormatCodes.Tests/WriterFocusReturnTests.cs).*
- [ ] **2.5 Verify outside the application.** Add native UI Automation checks and record a Narrator walkthrough. Repeat on the default and compact layouts and with a high-contrast system theme. Include M4–M6 controls as they arrive.

**Exit check** — Using the keyboard and Narrator, create a document, select and bold text, inspect Formatting Codes, open Font, cancel it, save and reopen the document. Confirm control names, states, selected text and focus changes are available throughout.

## M3 — Keep the caret and controls visible

Build on [WriterZoom](../src/Broiler.Writer/WriterZoom.cs), [WriterPageLayout](../src/Broiler.Writer/WriterPageLayout.cs) and the [editor layout plan](editor-layout-refactor.md). These changes can use the current layout adapters.

- [x] **3.1 Preserve the reading position.** Before zoom or resize, capture the visible caret or selection endpoint in document coordinates. If the user has scrolled away, preserve the visible page and reading position. Resolve the anchor after layout, clamp both scroll axes and reveal it without another keypress. *[WriterPageViewport](../src/Broiler.Writer/WriterPageViewport.cs), verified by [WriterReadingPlaceTests](../src/Broiler.Writer.FormatCodes.Tests/WriterReadingPlaceTests.cs).*
- [x] **3.2 Add Fit Page, Fit Width and Fit Selection.** Compute the available area after toolbars, pane and margins. Recalculate page and width fit on resize. Disable page fit in continuous view and selection fit for an empty selection. For a selection larger than the zoom limits allow, reveal its active end. Keep the existing 25–400% range. *[WriterPageZoom](../src/Broiler.Writer/WriterPageZoom.cs), verified by [WriterZoomFitTests](../src/Broiler.Writer.FormatCodes.Tests/WriterZoomFitTests.cs). In a document with pages of several sizes the one being read is fitted, and scrolling to another changes nothing until the window does.*
- [x] **3.3 Synchronize commands.** Display the active mode and effective percentage in View, the zoom picker and status. Manual zoom returns to a fixed percentage. Ctrl+0 restores 100%. Preserve selection, history, file state and print pagination. *[WriterZoomControls](../src/Broiler.Writer/WriterZoomControls.cs), which the browser shell uses as well, verified by the same tests.*
- [x] **3.4 Reflow dialog actions.** Replace the eight equal-width Page Layout button slots with measured groups that can wrap or use a labeled overflow menu. Reserve room for Close. Recheck Save As paths, folder instructions, Font, print, document warnings and formatting dialogs with long labels and scaled text. *[WriterActionRows](../src/Broiler.Writer/WriterActionRows.cs) and [WriterDialogFields](../src/Broiler.Writer/WriterDialogFields.cs), verified by [WriterDialogActionTests](../src/Broiler.Writer.FormatCodes.Tests/WriterDialogActionTests.cs), which opens every dialog the menu leads to. Broiler.UI's own Page setup form still cuts a label on a phone.*
- [x] **3.5 Adapt the footer and pane.** Keep errors, active counts, page navigation and zoom legible. Compact or move secondary details into an accessible disclosure before labels collide. Hide redundant navigation on a single page when space is tight. Keep the editor usable when the pane is expanded. *[WriterStatusBar](../src/Broiler.Writer/WriterStatusBar.cs), verified by [WriterStatusBarTests](../src/Broiler.Writer.FormatCodes.Tests/WriterStatusBarTests.cs).*

**Exit check** — At 651 × 511, place the caret near the end of the first line and choose 200% in View. The caret and nearby text remain visible immediately. Repeat on the last page, across a selection, with the codes pane toggled and after resizing. Every Page Layout action is readable and keyboard reachable. *Passed in the suite, and with real keys under Wine.* Extend [zoom tests](../src/Broiler.Writer.FormatCodes.Tests/WriterZoomTests.cs) and [paginated editor tests](../src/Broiler.Writer.FormatCodes.Tests/WriterPaginatedEditorTests.cs).

## M4 — Open a clean writing workspace

- [x] **4.1 Start blank.** Use the New document initialization path on ordinary startup. Start with an unmodified untitled document, empty history and an insertion point ready for typing. Give requested file opens and draft recovery precedence. Replace tests that implicitly depend on demo text with explicit fixtures. *Verified by [WriterStartTests](../src/Broiler.Writer.FormatCodes.Tests/WriterStartTests.cs). An untouched page that Android had put away comes back as one, and not as a recovered draft.*
- [x] **4.2 Keep the example available.** Add **Help → Open sample document**. Use the existing unsaved-changes guard before replacing a draft. Open an editable, untitled copy that explains shortcuts and Formatting Codes. *[WriterSampleDocument](../src/Broiler.Writer/WriterSampleDocument.cs). The same tests press every key it names and follow its steps.*
- [x] **4.3 Give the pane a visible control.** Add a labeled collapse button in the header and a discoverable way to reopen it. Keep View, Ctrl+Shift+F3, F6 and the control synchronized. Restore focus to the editor when hiding a focused pane. *"Hide" in the [header](../src/Broiler.Writer/WriterFormatCodesHeader.cs) and "Show codes" in the status line, verified by [WriterWorkspaceTests](../src/Broiler.Writer.FormatCodes.Tests/WriterWorkspaceTests.cs).*
- [x] **4.4 Remember the user's layout.** Proposed default for new profiles is a collapsed pane. Save visibility and the last useful split ratio per user through the host. Validate stored values using [WriterFormatCodesLayout](../src/Broiler.Writer/WriterFormatCodesLayout.cs). A temporary compact layout should preserve the preferred ratio. Fall back gracefully if storage is unavailable. *[WriterWorkspace](../src/Broiler.Writer/WriterWorkspace.cs), verified by the same tests. The browser shell keeps it in local storage, which was checked in Chromium.*
- [x] **4.5 Prioritize the page visually.** Reduce the prominence of secondary panels, borders and inactive controls while retaining a distinct page edge, legible codes and clear focus. Compare the same document with the pane open and closed. *The pages lie on the window instead of a lighter desk in it, and the pane, the splitter and the page buttons lost their tint and frames. [WriterLookTests](../src/Broiler.Writer.FormatCodes.Tests/WriterLookTests.cs) measures it. The toolbar follows with 6.3.*

**Exit check** — First launch accepts typing into a blank page. Resize the pane, restart and verify the preference. Shrink and restore the window. Opening the sample can be cancelled without losing a draft. Changing the workspace alone never marks the document modified. *Passed in the suite, and the first start, the pane and its memory in Chromium. To be repeated on Windows.*

## M5 — Find, navigate and replace text

- [ ] **5.1 Add search entry points.** Provide Edit commands, Ctrl+F for Find and Ctrl+H for Replace. Open a keyboard-accessible bar, prefill a short text selection, and support next, previous and Escape. Wire the existing Formatting Codes search request to an explicitly labeled scope.
- [ ] **5.2 Map matches to source ranges.** Start with literal body text including editable table cells and matches spanning style runs. Support case and whole-word options. Respect character boundaries. Keep generated labels and formatting tokens out of text replacements. Support navigation-only matches in the codes pane. Explain which document regions are searched.
- [ ] **5.3 Show results in context.** Highlight matches in both editor modes, distinguish the active match, announce the result count, and show wraparound or no results. Bring the active result into view. Search alone must preserve history and modified state.
- [ ] **5.4 Make replacement predictable.** Revalidate the selected range before replacing. Preserve surrounding formatting and use the first matched character's style for inserted text. Skip protected ranges and report skipped matches. Apply Replace All to the original non-overlapping matches in one undoable operation. Prevent replacement text from matching itself in the same pass.
- [ ] **5.5 Handle edits and large documents.** Invalidate stale results when the document changes. Cancel obsolete searches while typing. Exercise empty queries, identical replacement, replacement with an empty string, cross-run matches, Unicode, multi-page results, and read-only content.

**Exit check** — Find a word split across plain and bold runs, navigate to the next page, replace one occurrence, then replace all remaining occurrences. Verify count, styles, codes and saved content. One Undo reverses the batch and Redo reapplies it. Search and dismissal alone leave the document unchanged.

## M6 — Improve formatting controls and visual consistency

Start in [WriterApp](../src/Broiler.Writer/WriterApp.cs), [WriterPalette](../src/Broiler.Writer/WriterPalette.cs) and [WriterIcons](../src/Broiler.Writer/WriterIcons.cs). Keep reusable menu, toolbar, tooltip and dialog behavior in Broiler.UI where practical.

- [ ] **6.1 Put font family and point size on the toolbar.** Reflect the caret or selected text, show mixed values explicitly and retain the full Font dialog. Reuse point conversion and font commands. Validate typed sizes, preserve the selection and unrelated styles, and restore editor focus on commit or cancellation.
- [ ] **6.2 Show useful counts.** Display total words and selected words when applicable. Retain access to character and paragraph totals. Define and test counting for punctuation, tables, whitespace, combining marks and scripts without spaces. Cache counts by revision so caret movement does not rescan the document.
- [ ] **6.3 Clarify toolbar states and groups.** Group file actions, undo/redo, zoom, character formatting and paragraph controls. Use consistent spacing and a distinct shape or mark for checked and focused controls. Verify normal, hover, pressed, checked, mixed and disabled states. Keep grouped controls accessible in overflow.
- [ ] **6.4 Improve menu labels.** Align shortcut hints in a separate column, draw checkmarks and submenu chevrons in place of literal `x` and `>`, and expose equivalent states through accessibility. Show only shortcuts that work in the active host.
- [ ] **6.5 Fix tooltip placement and timing.** Prefer a position clear of the active text, target control and footer. Reposition near window edges. Dismiss on typing, click, focus change, menu opening or modal display. Replace generic container hints with specific command explanations.
- [ ] **6.6 Standardize dialogs.** Apply shared spacing, title hierarchy, labels, focus indicators, primary and secondary action ordering, validation and dismissal behavior. Check Save As, Font, Page Layout, print, picture and unsaved-change dialogs. Keep destructive choices explicit and preserve platform-specific picker behavior.

**Exit check** — Change font and size entirely by keyboard at compact width, then verify the dialog, toolbar, selection and saved text agree. Select part of a paragraph and verify both counts. Compare screenshots of enabled, disabled and active states at multiple scales. Repeat [toolbar overflow tests](../src/Broiler.Writer.FormatCodes.Tests/WriterToolbarOverflowTests.cs) with the added controls.

## M7 — Verify and release

- [ ] **7.1 Run the regression suite.** Build from the Writer root and run the shared tests. Exercise real input in addition to command-dispatch tests. Attach the build identifier, test results and any remaining failures to the milestone.

```powershell
dotnet build Broiler.Windows.Writer.slnx -c Release
dotnet test Broiler.Writer.Tests.slnx -c Release
```

- [ ] **7.2 Verify dependencies.** Writer normally consumes Broiler.UI packages. For shared control changes, test the affected UI projects and verify the resolved candidate packages in Writer before updating pins. The RichEdit source override alone does not replace the menu, toolbar or dialog packages. Retest the published configuration.
- [ ] **7.3 Run the matrix below.** Record pass, fail or untested for each relevant configuration. Include a short reproduction for every failure. Keep native accessibility results separate from internal semantic assertions.
- [ ] **7.4 Check responsiveness.** Compare long-document open, edit-to-paint, selection drag, search and zoom against M0 on the same machine and fixture. Record timings and memory. Investigate regressions, especially full-document scans during selection changes and repeated pagination during zoom.
- [ ] **7.5 Update product guidance.** Document working shortcuts, search scope, pane defaults, fit behavior and platform differences in the README and sample. Link the acceptance evidence beside each completed milestone. Keep unverified platforms explicitly open.

| Surface | Required verification |
| --- | --- |
| Windows desktop | Default 1120 × 780 client area, observed 651 × 511 outer window, maximized and resized. Check 100%, 150% and 200% display scales independently of document zoom. Test keyboard, pointer, Narrator and native dialogs. |
| Editor views | Continuous and paginated, pane open and closed, 25%, 100%, 200%, 400% and fit modes where supported. Include multi-page text, tables, pictures and mixed formatting. |
| Linux | Build and run the shared desktop workflows. Check keyboard routing, clipboard, dialog containment, fonts, file locations and layout under scaling. |
| Android | Check compact controls, touch selection, on-screen keyboard, rotation, provider save/cancel and draft restoration. Keep commands reachable without a hardware keyboard. |
| WebAssembly | Check [BrowserWriterDemo](../src/Broiler.Writer.WebAssembly/BrowserWriterDemo.cs) separately. It already handles file shortcuts. Verify one action per key, browser-reserved keys, export versus confirmed file writes, [recovery](browser-recovery.md), accessibility and [wheel zoom](browser-wheel-zoom.md). |

**Release decision** — Ship independent fixes as their exit checks pass. Close the roadmap when every review finding has a verified outcome, core editing and recovery checks pass, and the platform matrix identifies any remaining limitations. A failed save that loses work, an unreachable critical action or a missing editor in Windows UI Automation keeps the affected milestone open.
