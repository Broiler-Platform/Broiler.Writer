# Writer UI and UX verification

The record milestone M7 of the [UI and UX roadmap](writer-ui-ux-roadmap.md) asks for: what was checked at the end, on what, with which result, and what is still open. The [baseline](writer-ui-ux-baseline.md) has the same for the beginning. Recorded on 1 January 2027.

## What was checked

| | |
| --- | --- |
| Commit | `0c4a755`, with [every job of this run](https://github.com/Broiler-Platform/Broiler.Writer/actions/runs/53205354041) green |
| Windows | Windows Server 2025, build 26100, on the runner of the continuous integration. The ordinary build and the published NativeAOT one, each used from outside. |
| Linux | Ubuntu 24.04 x64. The suite, and the real head with keys and a mouse |
| Android | Android 14 on an emulated Pixel 6, with Google's keyboard |
| Browser | The published WebAssembly build in Chromium |
| Packages | Those of the [baseline](writer-ui-ux-baseline.md#what-was-measured). No pin of them has changed since, and each head resolves one version of each package. NuGet knows of no vulnerability in those of Windows, Linux and the browser. Android's were not asked about. |

The roadmap changed nothing in Broiler.UI. What the Writer needed and Broiler.UI has not, it has of its own: a menu with columns, a box that can be typed into, a form for its dialogs, a tooltip. So no candidate package had to be tested.

## The checks

**The suite** sends input through the application and reads the frame that comes out. 1,376 tests pass on Linux and on Windows, where there were 437 at the beginning. None is skipped.

```bash
dotnet test Broiler.Writer.Tests.slnx -c Release
```

**From outside on Windows.** [These checks](../src/Broiler.Writer.Windows.Tests/WriterFromOutsideTests.cs) start the Writer like anybody does and reach it with real keys, the real mouse and UI Automation, the interface that Narrator and NVDA use. They go through the exit checks of the milestones, and they are what most of this record rests on. All pass, for the ordinary build and for the published one.

```bash
dotnet test Broiler.Windows.Writer.Tests.slnx -c Release
```

Leave the keyboard and the mouse alone while they run, because they use both, and the clipboard. The checks that change the whole desktop, which is its scale and its colors, run only on a machine that nobody works on.

**From outside on Android.** [These checks](../src/Broiler.Writer.Android.Tests/WriterOnAPhoneTests.cs) use the Writer on an emulator with adb: they tap the letters of the keyboard on the screen, turn the phone, end the Writer behind the home screen and save through Android's picker. To Android the Writer is one picture, so they read the text from the draft it keeps. They clear what the Writer has stored, and so they refuse a real phone.

```bash
dotnet test src/Broiler.Writer.Android.Tests/Broiler.Writer.Android.Tests.csproj -c Release
```

An emulator has to run, with the debug build of the Writer on it. Both sets of checks run with every pull request, and keep their pictures as `windows-pictures` and `android-pictures`.

**By hand, with a script.** The Linux head reads its keys from `/dev/input`, which the machine did not have. It was shown a made-up keyboard and mouse there, whose events have the form the kernel gives them. The browser was driven through its page. Neither script is in the repository.

## The matrix

| Surface | Check | Result |
| --- | --- | --- |
| Windows | 1120 × 780, 651 × 511, maximized, and resized | Pass. Nothing reaches out of the window or lies on anything else, with the codes, the search and its replacement open, and in Page Layout. |
| | Display scale 100%, 150% and 175%, set before the start and while it runs | Pass |
| | 200% | Untested on Windows, where the screen of the runner goes up to 175%. Under Wine everything was in its place. |
| | Keyboard, mouse, clipboard | Pass |
| | Files: save, undo back to it, leave, a failed save, a typed path, a name alone | Pass |
| | UI Automation | Pass, but for the place of text, which is [open](#what-is-open) |
| | NVDA 2026.3.3 | Pass. [What it says](#what-nvda-says) |
| | Narrator | Pass: the same way through a document. [What it says](#what-narrator-says) |
| | High contrast | Nothing is lost. The Writer keeps its own colors, which do not follow the theme. |
| | The print dialog | Pass: it names the printers of the machine. What a printer driver shows after that is untested. |
| | Touch | Untested. Windows passes a finger on as the mouse, so it selects, and does not move the page as it does on Android. |
| Editor views | Continuous and with pages, codes open and closed, 25% to 400%, the three fits | Pass in the suite, which looks at [the caret](../src/Broiler.Writer.FormatCodes.Tests/WriterReadingPlaceTests.cs) and [the fits](../src/Broiler.Writer.FormatCodes.Tests/WriterZoomFitTests.cs) at every zoom, in both views and at three sizes, with text on several pages, a table and a picture. From outside at 100%, 200% and 400%. |
| Linux | Keys, mouse, clipboard in both directions | Pass |
| | Dialogs inside the window, also at 651 × 511 | Pass |
| | Fonts, and the folders a file goes to | Pass |
| | The codes as they were left, after a restart | Pass |
| | Display scale | Fail. `Broiler.Graphics.Linux` reports 100% for every display, so nothing is enlarged. |
| Android | Typing with the keyboard on the screen: words, a correction in one, Enter, Backspace | Pass |
| | Keys of a real keyboard beside it | Pass |
| | A finger moves the page and selects nothing. A touch places the caret. | Pass |
| | A word held with a finger is selected, and more by moving on | Pass in the suite |
| | Back puts the keyboard away, and a touch brings it back | Pass |
| | Turned on its side and back | Pass |
| | Save through Android's picker, and leave that without saving | Pass |
| | The draft after Android has ended the Writer, and none after Discard | Pass |
| | A saved document after that, which goes to its file again, also when Android ends the Writer behind its picker or no longer gives access to the file | Pass, [since this record](#since-then) |
| | Compact controls | Pass: every command is in the menus, which a finger opens and scrolls |
| | Screen readers | Fail. The Writer is one picture to them. |
| | A real phone, another keyboard, a tablet | Untested |
| WebAssembly | One action for each key, one Undo, one download for Ctrl+S | Pass |
| | Export and confirmed write | Pass. After a download the title keeps its mark, because nobody knows whether it arrived. |
| | Ctrl and the wheel | Pass: the document is zoomed and the page is not |
| | Recovery after the tab was closed | Pass: the draft is offered and replaces nothing by itself |
| | Keys the browser keeps | They are not in the menus. The suite holds the menus to that. |
| | Screen readers | Fail. The page is one canvas with a name. The status line is read, and the text of the document is not. |

## What turned up

Real keys on a real Windows found what neither the suite nor Wine had, and fingers on a phone found more. All of it is fixed, each with a test of its own in the suite unless it says otherwise.

- **The Writer vanished behind another program** after one dialog had followed another, such as the question before a file is replaced. When the window of a dialog goes, Windows chooses the next one, and it chose wrong. The dialog gives the front back to the Writer first now. Only the checks from outside can see it.
- **A typed path was saved somewhere else.** The picker kept the name and dropped the folder without a word. `C:\Reports\June.rtf` went to whatever folder was shown, and was said to be saved.
- **On a phone most of what was typed got lost.** Android's keyboard marks a word it might correct, and the Writer selected it, so the next letter took its place. Of "Typed on a phone" three spaces and one letter were left. A word nobody had finished went with a touch or the Home button, and Enter did nothing. What is typed is in the document at once now.
- **The caret was gone after every space at the end of a line**, on every platform, until the next letter came. On a phone the keyboard went with it. A click beside the text put the caret in front of that space, and the next word was glued to the one before.
- **A phone that was turned went on showing the old picture**, with the rest of the screen black, and so it was where the keyboard had been. Android shows a new size only with the second frame. Only the checks from outside can see it.
- **The draft did not come back when Android had ended the Writer** to have its memory, which is what it is kept for. One that somebody had discarded did come back. This is in the Android head, and so it is checked from outside.
- **A finger could not move the page.** It counted as a mouse and selected text.
- **The Font dialog showed the wrong font** for a word selected from its end back to its beginning: that of the word in front. OK then gave the selection that font.
- **The arrows got stuck in a menu** that opened over the mouse. Windows reports a mouse that lies still, too, and each time the entry under it was marked again.
- **The Formatting Codes were off on machines without Cascadia Mono**, which are most Linux machines and many with Windows 10. The pane counts in letters of one width, and another font stood in whose letters have widths of their own. The caret, the selection and the mouse were beside the text.
- **Font, Print, the colors and About opened with the keyboard nowhere.** They begin at their first control now.
- **After Ctrl+B there was nothing to hear**, nor when the codes opened, nor in Narrator when a file had been opened. All of it is announced, and a search no longer repeats the same count with every letter.
- **The status line, the search and a failed save were read as "unavailable"**, because none of them said that it was not.
- **B, I, U and S were five pixels too low** in the toolbar on Windows, and "Graphics" and "Help" a pixel higher than the other titles of the menu bar.
- **A line between all selected words**, where the boxes that mark them shared a pixel.

## What NVDA says

From the checks on Windows. This is the exit check of M2 with a screen reader beside it, and what it says comes from its own log. The letters it repeats while somebody types are left out.

| What was done | What was said |
| --- | --- |
| Start | Untitled document — Broiler Writer. Document edit blank |
| Type "Plain and bold", then Ctrl+Shift+Left | bold selected |
| Ctrl+B | Bold on |
| Ctrl+Shift+F3 | Formatting Codes shown |
| F6 | Formatting Codes. Plain and , document text |
| Escape | Document edit Plain and bold |
| F6, F6 | Menu bar menu collapsed |
| Down, Right, Right, Down | File expanded. Edit expanded. Format expanded. Font |
| Enter | Font. Font family list. Segoe UI |
| Tab | Size in points: 12 spin button. Size in points edit selected 12 |
| Escape | Document edit Plain and bold |
| Ctrl+S | Save As. File name edit selected Untitled |
| A name and Enter | heard.rtf — Broiler Writer. Document edit Plain and bold. Saved heard.rtf |
| Ctrl+F | Find grouping. Find edit blank |
| Type "bold" | 1 of 1 |
| Type "!" | No results |
| Ctrl+O and a name that is not there | Open failed: Could not find file … |
| Ctrl+O, the name and Enter | heard.rtf — Broiler Writer. Document edit Plain and bold. Opened heard.rtf |
| Ctrl+Shift+Right | Plain selected |

## What Narrator says

The exit check of M2, word for word as the roadmap has it. Narrator keeps no record, but newer versions of Windows copy the last thing it said, and this is that after each step. It speaks, and it shows and reads out its own news when it likes, so the check that recorded this does not run with every pull request but where `BROILER_NARRATOR` is 1:

```powershell
$env:BROILER_NARRATOR = 1
dotnet test Broiler.Windows.Writer.Tests.slnx -c Release --filter Narrator
```

| What was done | What was said last |
| --- | --- |
| Start | Untitled document — Broiler Writer window, Document, edit |
| Type "Plain and bold", then Ctrl+Shift+Left | bold selected |
| Ctrl+B | Bold on |
| Home, Ctrl+Shift+F3 | Formatting Codes shown |
| F6 | Formatting Codes. Plain and , document text, format code view |
| End, Left | Formatting Codes. [Bold OFF], inline formatting code, format code view |
| Escape | Document, edit, Plain and bold |
| F6, F6 | Menu bar, collapsed, menu |
| Down, Right, Right | Format, menu item, expanded |
| Down | Font, menu item |
| Enter | Font window, Font family list, Segoe UI, 67 of 92, selected |
| Escape | Document, edit, Plain and bold |
| Ctrl+S | Save As window, File name, edit, Untitled |
| A name and Enter | told.rtf — Broiler Writer window, Document, edit, Plain and bold, Saved told.rtf |
| Ctrl+N | new line |
| Ctrl+O, the name and Enter | Opened told.rtf |
| Ctrl+Shift+Right | Plain selected |

## Responsiveness

A document of 700 paragraphs and 271,689 characters, with the Formatting Codes closed, in a window of 1120 × 780 without a screen. Both versions ran at the same time on one machine with four cores, twice. Each number is the median of 20 to 80 steps, and the two are those of the two runs. A step is the input and the frame that follows it.

| | M0 (`daa88a9`) | Now |
| --- | --- | --- |
| Open, to the first frame | 255 to 308 ms | 219 to 304 ms |
| Open, until nothing moves any more | 2.4 s | 2.4 s |
| Type a letter at the start | 270 to 276 ms | 149 to 162 ms |
| Type a letter in the middle | 288 to 289 ms | 186 to 295 ms |
| Type a letter at the end | 275 to 283 ms | 167 to 221 ms |
| Enter | 310 to 343 ms | 185 to 286 ms |
| Undo | 271 to 296 ms | 301 to 304 ms |
| Shift+Down | 2.0 to 2.4 ms | 1.6 to 2.0 ms |
| Draw a selection with the mouse | 1.7 to 1.9 ms | 1.3 to 1.7 ms |
| Turn the wheel | 0.7 to 0.8 ms | 0.7 to 0.9 ms |
| Zoom a step | 1.4 to 1.5 ms | 1.1 to 1.2 ms |
| Type a letter of a word to find, with 1,300 results | | 0.7 ms |
| Go to the next result | | 1.8 ms |
| Memory of the document, after opening and at the end | 41 and 42 MB | 41 and 42 MB |
| Highest working set | 426 MB | 449 MB |

Undo takes some 20 ms longer. Nothing else has become slower beyond what two runs of the same version differ by. Selecting reads nothing of the document again, and zooming does not lay out the pages again.

A letter in a document this long takes a sixth to a third of a second, as it did at M0. The profile says where: each letter lays out all pages again. The paginator is in Broiler.Documents and cannot begin in the middle. In a document of nine paragraphs a letter takes 2 to 7 ms.

## Since then

A document that was saved came back as a recovered draft without its name when Android had ended the Writer, and Save made a second copy of it. It comes back with its file now. That was open when this was recorded, and has [checks on the emulator](../src/Broiler.Writer.Android.Tests/WriterOnAPhoneTests.cs) of its own. One more thing turned up with it, in the Android head alone: after the notes on an imported DOC were accepted, Save still went to the file of the document before.

## What is open

| | Where it belongs |
| --- | --- |
| A screen reader that asks where a word is on the screen gets the place of the whole document, so a magnifier cannot follow the caret, and Narrator frames everything. The bridge has no geometry of the letters. Reading, moving and selecting work. | Broiler.Hosting.Windows, with Broiler.UI. Roadmap 2.3 |
| Every label of Broiler.UI is read as "unavailable". `UiLabel.CreateSemanticState` says that it is visible and read-only and leaves out that it is enabled, which its pictures and previews do say. | Broiler.UI |
| Captions with a letter that reaches down are a pixel higher than those without: "Apply" beside "Cancel". Broiler.UI centers each by its own ink. The Writer's own controls no longer do. | Broiler.UI |
| Nothing is enlarged on Linux with the scale of the display | Broiler.Graphics.Linux |
| The document cannot be read by a screen reader in the browser or on Android | Both heads |
| The window stands still while Windows looks for its printers, before the print dialog opens. On a machine that had just started that took 17 seconds once. | Writer, and not on the roadmap |
| The colors of a theme with high contrast are not taken over | Writer, and not on the roadmap |
| What the [baseline](writer-ui-ux-baseline.md#what-else-turned-up) lists as still open | Mostly Broiler.UI |
