# Broiler.Writer

[![CI](https://github.com/Broiler-Platform/Broiler.Writer/actions/workflows/ci.yml/badge.svg)](https://github.com/Broiler-Platform/Broiler.Writer/actions/workflows/ci.yml)
[![License: Apache 2.0](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)

Broiler.Writer is the word processor of the [Broiler](https://github.com/Broiler-Platform/Broiler)
managed-code application stack for .NET. It holds the four platform heads — Windows, Linux,
Android and WebAssembly — the shared `Broiler.Writer.Core` application they have in common,
and `Broiler.Writer.FormatCodes`, the UI-independent projection scheduler. Core owns the
reveal-codes controller that keeps the structured view in sync with the editing surface.

Everything below the application — document codecs, DOM, graphics, media, input and the UI
toolkit — lives in its own repository and is consumed here as a submodule.

> **Preview release.** `0.1.0-preview.1` is the first preview of this repository. Public
> APIs, repository layout and persisted behaviour are not frozen and may change before
> `1.0`. The document codecs parse untrusted input — RTF control words, Open XML packages,
> HTML and PDF object graphs — and must be treated as security-sensitive; no fuzzing
> campaign, dependency scan or independent security audit is recorded for this revision.
> Substantial implementation work was AI-assisted, and this repository carries no
> `HUMAN_REVIEW.md` yet, so no checkout of it should be described as human-approved.
>
> This preview is intended for evaluation, testing and contribution — not production,
> security-critical or safety-critical use.

## Getting started

The dependency components are submodules, so they have to be checked out:

```bash
git clone --recurse-submodules https://github.com/Broiler-Platform/Broiler.Writer.git
```

If you already cloned without them:

```bash
git submodule update --init
```

`--recursive` is no longer needed. Each component repository carries nested checkouts of its
own dependencies, but nothing this repository builds reaches them — see
[How the composition holds together](#how-the-composition-holds-together).

Build and run the Windows head:

```bash
dotnet build Broiler.Windows.Writer.slnx -c Release
```

```bash
dotnet run --project src/Broiler.Writer.Windows/Broiler.Writer.Windows.csproj -c Release
```

It opens an empty page. **Help → Open sample document** has something to try it on: the keys that
work, and what the Formatting Codes are for.

Run the tests:

```bash
dotnet test Broiler.Writer.Tests.slnx -c Release
```

### Prerequisites

- **.NET SDK 10.0** or later. The repository is developed against 10.0.400.
- **Windows head** — builds on Windows; targets `net10.0-windows` and renders through the
  Direct2D graphics backend.
- **Linux head** — targets `net10.0`, with X11 clipboard and input coordination. The
  `Debug-Linux` and `Release-Linux` configurations pin `linux-x64`; the plain
  `Debug`/`Release` configurations build framework-dependent.
- **Android head** — needs the `android` workload (`dotnet workload install android`).
  Targets `net10.0-android36.0` with a minimum SDK of 24, builds `android-arm64` and
  `android-x64`, and produces an `.aab` in `Release` and an `.apk` otherwise. Override
  `BroilerAndroidAbis` to package a single ABI.
- **WebAssembly head** — needs the `wasm-tools` workload
  (`dotnet workload install wasm-tools`). It publishes trimmed on every publish path;
  publishing this app untrimmed crashes the mono runtime at boot.

## Document formats

`Broiler.Writer.Core` registers the RTF, DOC, DOCX, ODT, HTML and Markdown codecs for both opening
and saving. PDF is deliberately **not** part of the shared set: the Windows and Linux heads
register `Broiler.Documents.Pdf` themselves, for **opening only**, so that no head acquires
the codec transitively. `Broiler.Writer.FormatCodes.Tests` asserts that this separation
holds. Both heads compose three of the codec's optional providers: the JPEG decoder, the
sfnt font-program reader, and the ICC colour-profile reader. Each head's
`CreatePdfServices` says why.

An opened PDF can be saved in any of the save formats with its pictures. The PDF reader
hands them over as decoded pixels, but every save format needs an encoded picture, so a
save encodes each one as PNG first (`WriterPictureEncoding`). PNG is lossless and keeps
transparency. The document in the editor is not changed.

**Legacy DOC (.doc).** Open and Save As support the codec’s subset of unencrypted
binary Word documents. In the browser, export with a `.doc` filename. On
Android, select **DOC Document** before choosing where to save. Writer shows
conversion notes for formatting changes. Use DOCX or ODT for documents with
embedded pictures or other content the DOC writer cannot export.

The Windows and Linux heads can still opt into XLS import by setting
`BroilerLegacyOfficePreviewVersion` to a version available from the configured
NuGet feed. With an export-capable package version, set
`BroilerXlsWritePreview=true` to add XLS to Save As.

## Dialogs

New, Open and File → Exit ask what to do with unsaved edits: **Save**, **Discard** or
**Cancel**. A document that has been undone back to the way it was saved has none, and nothing
asks. Escape and the prompt's close button cancel the action. Saving continues the
action only after the write succeeds; cancelling Save As or a platform picker keeps the
document open. The Windows title-bar close button and Alt+F4 use the same prompt. On Android,
Back closes what is open in front of the document, and where nothing is it requests a guarded
close. The browser uses the shared prompt for New/Open and the browser's own warning when
leaving a modified document.

Broiler.UI's existing modal dialog, buttons and result events supply the prompt; no toolkit
change is needed. Linux's File → Exit is guarded and Escape dismisses dialogs. Its native
window-manager close still bypasses confirmation because the current graphics package exposes
only a latched close flag, without a cancellation/reset API.

Open and Save As start in the folder of the open document, then in the one a document was last opened
from or saved to, and otherwise in Documents. Pictures have a folder of their own. A folder is
remembered once something has been read from it or written to it, and one that is gone is passed over.
A whole path can be typed or pasted into the name box as well, with quotes or without. A folder is gone
to, and one that is not there is said to be missing and not made.

Saving under the name of another file asks whether to replace it, and **Cancel** goes back to the
picker, for another name or another format. A New, Open or Exit that waits for the save goes on
waiting. The file a document was opened from or last saved to is its own, and nothing asks about it.
A save that would lose something shows what, after that question if there was one. **Enter** never
does either: it goes back to the picker. **Replace** and **Save anyway** have to be pressed for
themselves. On Android and in the browser, what happens to a file of the same name is left to their
own pickers.

Android may end the Writer while nobody looks at it. The document comes back then as it was left, with its
file, its name and the mark for unsaved changes, and **Save** goes to that file again. Without a file it
comes back as a draft. Where Android no longer lets the Writer write to the file, **Save** says so and asks
for another place.

A save is confirmed in the status line until the document changes. What goes wrong — a save, an
open, a picture, a print job — is shown in a strip under the toolbar that stays until it is resolved
or dismissed. It offers to try again or choose another file, and shows the whole message on request.

Dialogs work without a mouse. **Tab** and **Shift+Tab** move between the controls, and **Ctrl+Tab**
leaves a field that types its tabs, such as the text editor of Page Layout. What Tab arrives at is
selected, so typing replaces it. **Enter** presses the main button, the one in blue, from every field
and from every drop-down list, which opens with **Space** or an arrow. In the color dialog it takes the
color the keyboard is at. **Escape** leaves without changing anything. In Page Layout, Escape and the
close button leave the text editor first, and ask if something was typed there.

A form that cannot be applied says why under its fields, marks the one that is to blame and puts the
keyboard there. It scrolls where the window is too low for it, and a dialog finds its place again
when the window changes its size, as it does when the keyboard of a phone comes up. Buttons are as
wide as their labels and wrap in a narrow window rather than being cut.

`WriterForm` is what is in every dialog of the Writer's own, and `WriterDialogs` says how all of them
look and where they go. Those that Broiler.UI brings get the same title, frame and labels, as far as
they can be set from outside.

Help → About Broiler Writer opens Broiler.UI's `StandardAboutDialog`, showing Writer's
assembly informational version, the embedded `About.png` artwork, the
[Broiler website](https://broiler-platform.github.io/), and a snapshot of loaded component versions.
`Directory.Build.props` supplies the application version (including its preview label);
Android's display version uses the same value. The About dialog omits commit-hash build metadata.
Override Writer's version with `-p:BroilerWriterVersion=0.2.0-preview.1`; this keeps source
dependencies on their own versions, whereas the global `-p:Version` also overrides dependencies.

Writer uses the published Broiler.UI controls. To test RichEdit changes from a sibling checkout,
set `-p:UseBroilerUiSource=true`. Set `-p:BroilerUiSourceRoot=<path>` if the checkout is elsewhere.

Open, Save As, Insert Picture, Font and About are **real top-level OS windows** on the Windows head:
each can be moved onto another monitor, is ordered by the window manager, and carries the one
title bar Broiler.UI draws for it rather than a second native caption. Broiler.UI calls this
breaking out (its ADR 0025 and 0026) and makes it the default for every owned window and
dialog; the Windows head supplies the `IUiWindowHost` capability that makes it possible, in
`WriterWindowsUiHost`, and each broken-out dialog gets its own `WriterHostWindow` — a second
Direct2D window that does not own the message loop, so closing a dialog never quits the Writer.

The Linux, Android and WebAssembly heads do not offer the capability, so their dialogs stay
logical subwindows rendered inside the main viewport. That is the documented fallback rather
than a failure: a head either answers `IUiWindowHost` or does not, and Broiler.UI keeps the
dialog inside its owner when it does not.

## Printing

File → Print... and Ctrl+P print the document as it stands. `Broiler.Documents.Pagination` lays it out
on the page it states (a DOCX's or ODT's page size and margins), or on A4 with one-inch margins, and
Broiler.UI's print dialog shows the printers, copies, page range, paper, orientation, colour and
two-sided choices beside a live preview that is laid out again whenever the paper or orientation
changes. The pages that were previewed are the pages printed.

Each head passes its own print host: the Windows head prints through the spooler
(`WindowsPrintHost`), the Linux head through CUPS when libcups is installed
(`LinuxCupsPrintHost`, handed PDF written by `PdfRasterPageWriter`), and the Android head through
the system print UI, which takes the place of the dialog (`AndroidPrintHost`). The WebAssembly head
has no print host yet, so it offers no Print. The status line says when the job is done, and the
strip under the toolbar says when it failed.

## Fonts

The font dialog lists the fonts this machine has, not a fixed set of well-known names. Where the
list comes from is a graphics question, so `Broiler.Graphics` answers it through `BSystemFonts`:
the Direct2D backend registers DirectWrite's system font collection, and every other head falls
back to reading family names out of the files in the platform's font directories.

The two do not agree about what a family is, and on Windows only DirectWrite's answer is one the
renderer can honour. It groups faces into weight-stretch-style families, so "Arial Black" is not a
family — it is Arial at weight 900, reached through the dialog's weight box. A name the file scan
produces but `CreateTextFormat` cannot resolve is silently replaced with Segoe UI, which is what
about sixty of the file scan's 270 names would be here.

The Formatting Codes are counted in letters that are all equally wide. `WriterFonts.OneWidth` takes the
first font for them that is so when it is measured, because one that is missing is answered with
another, and then the caret would be beside the text.

The Linux and Android heads draw through the software rasterizer, which resolves a family to a
file rather than to a host font service. Both call `BSystemFonts.InstallFontFileResolver()` in
their composition root, so a family picked in the dialog is drawn in its own face instead of in
the one fallback face the rasterizer discovered. The Windows head needs no equivalent: Direct2D
lays every run out through DirectWrite.

## Toolbar

The boxes for the font and its size say what the caret or everything selected has in common, and
**Mixed** where that differs. Press one, or **Ctrl+Shift+F** and **Ctrl+Shift+P**, and type: the
beginning of a font's name is enough, and a size can be any from 1 to 512 points, to half a point
because a document file holds no finer ones. **Enter** and **Tab** apply it to the selection, or to
what is typed next, and change nothing else about it. **Escape** and a click anywhere else give it up.
**Format → Font** has the whole dialog, which is also what the compact Android toolbar leads to. Text
that states neither font nor size has the document's own, and that is what the boxes, the dialog, the
pages and the continuous view all go by.

A command has no frame until there is something to say about it. One that is on has a frame with a bar at
its foot. One that only some of the selected text has gets half a bar, and pressing it turns it on for all
of it, whatever the last letter has; **Ctrl+B**, **Ctrl+I** and **Ctrl+U** do the same. Whatever has the
keyboard has a ring inside. `WriterToolbarButtons` draws all of this for the desktop and the browser.

Rest the mouse on a control to read what it does and its keys. That goes under the control, or over it
or beside it where it would cover the line with the caret or the status line. Any key, a click or a dialog
sends it away until the mouse has been somewhere else. `WriterTooltip` draws it over the finished frame,
so it works in the dialogs too, where it names the colours to choose from.

The window a head opens has room for the whole toolbar. A narrower one does not, and the toolbar does
not wrap. First the two buttons that step the zoom leave it, because the picker beside them has every
level. What still does not fit moves into a drop-down behind a `»` chevron at its end rather than being drawn past the edge
and clipped away — `StandardToolbar` overflows by default now (`UiToolbarOverflow.Menu`), and
`UiToolbarOverflow.Clip` is the old behaviour for a host that guarantees its own width.

Everything from the first item that does not fit onward moves, so the order in the drop-down
is the order on the bar, and the drop-down flows into columns rather than growing taller than
the window. Arrowing along the bar still reaches every item it holds: focus landing on an
overflowed one brings the drop-down with it. A control with a list of its own — the zoom
picker, the font and its size — works from inside the drop-down as it does on the bar.

## Zoom

The document view reads at 25% to 400% of the size the document states. The toolbar carries
the picker and its two steps, and **View → Zoom** offers the same ladder with the current
level checked; **Ctrl+plus**, **Ctrl+minus**, **Ctrl+0** and **Ctrl+wheel** reach it from the
keyboard and mouse. The compact Android toolbar has no room for the group and reaches zoom
through the View menu, as it does alignment and lists.

Zoom is a property of the view. `StandardRichEdit.Zoom` scales every measurement layout takes
from the document — font sizes, indents, tab stops, picture sizes, the page and its margins —
and nothing it takes from the control, so the text grows inside chrome that stays where it is
and wraps to the column the window actually has. Nothing scaled is written back: a document
saves at the size it was authored at whatever it is being read at. `WriterZoom` holds the
ladder and the key policy, and `WriterZoomControls` the menu entries and the picker, shared by the
desktop and browser heads.

**View → Fit page**, **Fit width** and **Fit selection** zoom to the largest whole percentage that
shows all of it. The first two go on fitting when the window, the Formatting Codes or the page change
size. The selection is fitted once, and one that is too long for any zoom shows the end the caret is
at. Choosing a percentage or a step ends a fit, and **Ctrl+0** goes back to 100%. The continuous view
has no page to fit; its width is the sheet of a document that states one, and otherwise as much text
as a line has on paper. The View menu, the picker and the status line all say what is being fitted
and the percentage that came to.

Zooming, resizing the window and opening the Formatting Codes keep your place. A caret that was in
view stays in view, and someone who had scrolled away from it stays on the lines they were reading.

## Formatting Codes

The pane under the page spells out what the text is made of. It is put away until it is asked for:
**Show codes** in the status line, **View → Formatting Codes** and **Ctrl+Shift+F3** open it, and
**Hide** in its header or the same key puts it away. Whether it was open and how the height was shared
are remembered for the next start, in `writer.settings.json` beside the launcher's settings:
`%APPDATA%\Broiler` on Windows, `~/.config/Broiler` on Linux, the app's own folder on Android, and
local storage in the browser. Where nothing can be kept, the Writer starts the same way every time. A
window too low for the share that was chosen shows what it can, and does not change the choice.

## Find and replace

**Ctrl+F** opens a strip over the document, and **Ctrl+H** adds a second row to it for what to put
instead. It starts with what is selected, if that is part of one paragraph. Every result is marked while
the strip is open, the one being shown has a frame as well, and the strip counts them. **Enter** and
**Shift+Enter** go to the next and the one before, and say so when they go round the end. **F3** and
**Shift+F3** do the same from anywhere, also after **Escape** has closed the strip; the status line then
says what came of it. A search selects what it shows and does nothing else to a document.

It looks for exactly what is typed, in the text and the tables of the document, across changes of
formatting and with or without **Match case** and **Whole words**. What the view does not show is not
found either, such as hidden text on a page. Headers, footers, notes and the text of shapes are not
searched, which the strip says as well when it finds nothing. The box in the strip, or **Ctrl+F** in the
pane, looks in the Formatting Codes, where `[Bold` can be found and gone to. Codes are not replaced.

What is put in has the formatting of the first character it replaces, and everything around it keeps its
own. **Replace all** is one step to undo, and never replaces again what it has just put in. A page
number, a form's field and text marked as deleted are found, left as they are, and counted.

`WriterTextSearch` finds, `WriterReplacement` replaces, and neither knows of a window. `WriterSearch` is
a search while it goes on. A result belongs to one immutable document, so another document makes it out
of date, and a document of more than some thirty pages is searched on another thread once the typing has
paused.

## Word count

The status line counts the text, and how much of it is selected: `37 of 220 words · 165 of 1,178
characters · 29 paragraphs`. A narrow window keeps the words, and the line's tooltip has all of it.

A word is what stands between two spaces or dashes and has a letter or a number in it. *don't*,
*well-known* and *3.14* are one each, *yes—no* is two, and a dash by itself is none. Every Chinese and
Japanese character counts as one. Thai, Lao, Khmer and Burmese put no spaces between words either, and
are counted from one space to the next, because telling their words apart takes a dictionary. Characters
are counted as a reader counts them, with the spaces and without the ends of lines: an accent is part of
its letter, and an emoji is one.

What is counted is what is printed on the page itself. Hidden text, text marked as deleted, headers,
footers and notes are not.

## Keyboard

| Keys | What they do |
|---|---|
| **Ctrl+N**, **Ctrl+O**, **Ctrl+S**, **Ctrl+Shift+S**, **Ctrl+P** | New, Open, Save, Save As, Print |
| **Ctrl+Z**, **Ctrl+Y** | Undo, Redo |
| **Ctrl+X**, **Ctrl+C**, **Ctrl+V**, **Ctrl+A** | Cut, Copy, Paste, Select all |
| **Ctrl+F**, **Ctrl+H** | Find, Replace |
| **F3**, **Shift+F3** | The next result, the one before |
| **Ctrl+B**, **Ctrl+I**, **Ctrl+U** | Bold, Italic, Underline |
| **Ctrl+Shift+F**, **Ctrl+Shift+P** | Type a font, a size |
| **Ctrl+L**, **Ctrl+E**, **Ctrl+R**, **Ctrl+J** | Align left, centre, right, justify |
| **Ctrl+plus**, **Ctrl+minus**, **Ctrl+0** | Zoom in, out, back to 100% |
| **F6**, **Shift+F6** | Move between the document, the Formatting Codes, the menu, a message and the search |
| **Shift+F10**, or the menu key | Cut, Copy, Paste and Select all at the caret |
| **Ctrl+Shift+F3** | Show or hide the Formatting Codes |

`WriterShortcuts` is the one table behind the menu, the tooltips and the key handler, so a key that
is named is a key that is answered. In the browser **Ctrl+N**, **Ctrl+P**, **Ctrl+Shift+P** and the
alignment keys are the browser's own, and the menus there do not name them.

On Android a finger drawn over the page moves the page, and a touch places the caret. Holding a word
selects it and offers to cut, copy and paste, and moving on from there selects more. On Windows and in
the browser a finger is the mouse.

In the menu bar **Down** opens a menu. **Right** goes into the entries behind another one and **Left**
comes back, a letter goes to the entry that begins with it, and **Escape** goes back a step. An entry
that would do nothing is grey, and the arrows pass over it. A menu that is longer than its window
scrolls: with the keyboard, the wheel, a finger, or the arrows at its ends. `WriterMenu` draws all of
this for every head, and the menu of the right mouse button as well.

## Accessibility

Every control of the window and its dialogs says in words what it is. On Windows they reach screen
readers through UI Automation: the main window and each dialog's window carry
`WindowsAutomationBridge` from `Broiler.Hosting.Windows`. Questions from another process arrive on
other threads, and `WriterUiDispatcher` keeps them until the window's own loop takes them.

The entries of a menu are elements like any other. Each has its name, whether it is on, and its keys,
as in *Bold, checked, Ctrl+B*, and the keyboard really goes from one to the next, which is what a
screen reader follows. What a command does to the formatting is announced, as is what became of a save,
an open or a search.

[What NVDA](docs/writer-ui-ux-verification.md#what-nvda-says) and [Narrator
say](docs/writer-ui-ux-verification.md#what-narrator-says) on the way through a document is written
down, and for NVDA it is checked again with every pull request. Where a word is on the screen cannot be
asked for yet, and in the browser and on Android the text of the document cannot be read at all.

## Where the platforms differ

| | Windows | Linux | Android | Browser |
|---|---|---|---|---|
| Dialogs | Windows of their own | Inside the window | Inside the window | Inside the page |
| Files | The Writer's picker | The Writer's picker | The system's picker | The browser's picker, or a download |
| After a save | The document is saved | The document is saved | The document is saved | A download leaves it marked as changed, because nobody knows whether it arrived |
| A document that was not saved | Asked about on leaving | Asked about on File → Exit, and not when the window manager closes the window | Comes back with the app | Offered when the page is opened again |
| Printing | Yes | With CUPS | The system's print dialog | No |
| Keys | All of the above | All of the above | With a keyboard | Without those the browser keeps |
| The scale of the display | Followed, also while it runs | Not followed | Followed | Followed |
| Screen readers | Narrator, NVDA and others | No | No | The status line only |

## UI and UX roadmap

The [Writer UI and UX roadmap](docs/writer-ui-ux-roadmap.md) tracks improvements
to file commands, accessibility, zoom, the writing workspace, search and formatting.
Each milestone includes implementation tasks and acceptance checks. The
[baseline](docs/writer-ui-ux-baseline.md) records what was found and how to see it again, and the
[verification](docs/writer-ui-ux-verification.md) what was checked at the end, where, and what is still
open.

## Solutions

Each head has a focused solution containing exactly its transitive closure, so opening one
does not drag in another platform's backends.

| Solution | Entry point | Projects |
|---|---|---|
| `Broiler.Windows.Writer.slnx` | `src/Broiler.Writer.Windows` | 58 |
| `Broiler.Linux.Writer.slnx` | `src/Broiler.Writer.Linux` | 60 |
| `Broiler.Android.Writer.slnx` | `src/Broiler.Writer.Android` | 59 |
| `Broiler.WebAssembly.Writer.slnx` | `src/Broiler.Writer.WebAssembly` | 51 |
| `Broiler.Writer.Tests.slnx` | `src/Broiler.Writer.FormatCodes.Tests` | 55 |
| `Broiler.Windows.Writer.Tests.slnx` | `src/Broiler.Writer.Windows.Tests` | 4 |

The solutions are **generated, not hand-edited**. `eng/solutions.json` declares each entry
point and the platform boundaries it must not cross; `scripts/update-solutions.ps1` walks the
real project-reference graph and writes the `.slnx` files from it:

```bash
pwsh scripts/update-solutions.ps1
```

`-Verify` fails instead of writing, which is the form CI should run:

```bash
pwsh scripts/update-solutions.ps1 -Verify
```

A hand-edit to a `.slnx` is silently reverted by the next generator run. Add or remove
projects by changing the reference graph, then regenerate.

## Continuous integration

[`ci.yml`](.github/workflows/ci.yml) runs on every push to `main` and every pull request:

- **Solution manifest** — `scripts/update-solutions.ps1 -Verify`, which fails if a
  checked-in `.slnx` no longer matches the reference graph. This is what catches a new
  `ProjectReference` that was never folded into a solution.
- **Build** — the Windows head on `windows-latest`, the Linux head on `ubuntu-latest`.
- **Tests** — the suite on both hosts, because the shared Writer core does clipboard and
  file-dialog work that is easy to make accidentally platform-specific.
- **Windows head from outside** — the Writer, started on the desktop of a Windows machine and used
  with real keys, the mouse and UI Automation, with NVDA beside it. It keeps pictures of what there was
  to see as `windows-pictures`. What only happens there, such as a window that vanishes behind another,
  no other job can see.
- **Android head from outside** — the same on an emulator of a phone: fingers on the keyboard of the
  screen, turning it, leaving the Writer and coming back, and Android's own file picker. It keeps
  `android-pictures`.
- **Android head** and **WebAssembly head** — separate jobs, since each pays for a
  workload the others should not. The WebAssembly job publishes as well as builds: this app
  must publish trimmed, and only a publish exercises that.
- **Publish** — `Release-Windows` and `Release-Linux`, the runtime-identifier-pinned
  configurations. They are project-level builds by necessity: the solutions declare only
  `Debug` and `Release`, so a solution-level build with either fails `MSB4126`. The NativeAOT
  executable for Windows is then used from outside like the other one, because trimming takes away what
  nothing seems to call, and what calls the accessibility of a window is Windows.

[`publish.yml`](.github/workflows/publish.yml) is dispatch-only. It publishes the Windows and
Linux Writer in two variants each, and the Android Writer as a signed app bundle and APK:

- **self-contained** — NativeAOT. The artifact is a single executable, which is the whole
  application: no .NET runtime to install and nothing beside it.
- **framework-dependent** — a plain `dotnet publish --self-contained false` for the same
  runtime identifier. The artifact is the publish folder: the executable plus the
  application's managed assemblies, running on an installed .NET 10 runtime.

Nothing is pushed to a feed. Each run also drafts a GitHub pre-release, *Broiler Writer
<version>*, with every desktop artifact zipped as
`Broiler.Writer-<version>-<rid>-<variant>.zip` (for example
`Broiler.Writer-<version>-win-x64-self-contained.zip`) and the Android packages attached.
It stays a draft until someone publishes it under Releases;
[`eng/release-draft.sh`](eng/release-draft.sh) builds it and can be run by hand from a run's
artifacts.

| Artifact | Contents |
| --- | --- |
| `broiler-writer-win-x64-self-contained-<version>` | `Broiler.Writer.Windows.exe` |
| `broiler-writer-win-x64-framework-dependent-<version>` | `Broiler.Writer.Windows.exe` with its assemblies and runtimeconfig |
| `broiler-writer-linux-x64-self-contained-<version>` | `Broiler.Writer.Linux` (`chmod +x` after unzipping; artifact zips drop file modes) |
| `broiler-writer-linux-x64-framework-dependent-<version>` | `Broiler.Writer.Linux` with its assemblies and runtimeconfig (`chmod +x` likewise) |
| `broiler-writer-android-<version>` | `Broiler.Writer-<version>.aab` (arm64 + x86_64) and `Broiler.Writer-<version>-arm64.apk`, both release-signed |

The draft release carries the same `.aab` and `.apk` as assets, and the Linux executable in
its release zips keeps its executable bit.

The run fails if a self-contained publish ever emits anything beside the executable other
than symbols or XML docs, because an artifact without that file would be broken, and if a
framework-dependent publish lacks its executable, assembly or runtimeconfig or carries a
.NET runtime of its own. The framework-dependent artifact drops symbols and assembly XML docs
and ships everything else.

Its one input is an optional `version-suffix` such as `preview.7`. Every dependency restores
exactly as `NuGet.config` says, from nuget.org; there is no other feed.

Each run takes the next preview version: `BroilerWriterVersion` in `Directory.Build.props` is
the floor, raised past every earlier run's `writer-v*` tag. A run tags its commit only after
every platform built, so preview numbers only ever increase and a failed run leaves its
number free. The version is stamped into every build, and its preview number becomes the
Android `versionCode`, so each release installs over the one before it. The logic is
[`eng/resolve-preview-version.mjs`](eng/resolve-preview-version.mjs), with tests beside it.

Android builds on Mono, not NativeAOT, and is signed with the Broiler release key by
[`eng/sign-android-packages.ps1`](eng/sign-android-packages.ps1), copied unchanged from the
monorepo: `jarsigner` for the bundle, `zipalign` and `apksigner` for the APK, each verified
against the release certificate, whose SHA-256 fingerprint the release notes quote. The key
comes from four repository secrets — `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD`,
`ANDROID_KEY_ALIAS`, `ANDROID_KEY_PASSWORD` — the same ones the monorepo's *Prepare Broiler
Preview Package* workflow uses. A run checks them before it builds anything and stops with a
message naming what is missing.

## NativeAOT

The self-contained variant of the two desktop heads publishes with NativeAOT, so those `win-x64`
and `linux-x64` artifacts are
**a single self-contained native binary that runs with no .NET runtime installed** — 9.2 MB
for the Windows head, against a 162-file framework-dependent drop.

This works because nothing in the Writer's closure needs the reflection AOT cannot see
through. In particular the Direct2D backend dispatches COM through manual vtable offsets
and `delegate* unmanaged` function pointers rather than `ComImport` interfaces, which is the
one pattern that would otherwise rule it out. An AOT publish of the Windows head reports
**zero `IL2xxx`/`IL3xxx` warnings**, and the Linux head reports zero under the trim, AOT and
single-file analyzers.

Keep it that way: reflection, `Activator.CreateInstance`, and reflection-based serialization
in a head or in `Broiler.Writer.Core` will break the AOT publish while leaving an ordinary
build green. CI publishes both desktop heads with AOT for exactly that reason.

The other two heads are not published with NativeAOT. **Android** — the Android SDK raises
`XA1040` (the NativeAOT runtime on Android is still experimental), and the head keeps
`PublishTrimmed=false` for its Mono build. **WebAssembly** — NativeAOT emits a native binary
for a desktop OS and does not apply; the wasm analogue is mono's own
`-p:RunAOTCompilation=true`, a separate feature that is not enabled.

The nested-submodule set the Writer needs is defined once, in
[`.github/actions/setup-broiler`](.github/actions/setup-broiler/action.yml).

## Build configuration

[`Directory.Build.props`](Directory.Build.props) decomposes the four-configuration scheme the
desktop heads declare. `Debug`/`Release` build framework-dependent; `Debug-Windows`,
`Release-Windows`, `Debug-Linux` and `Release-Linux` pin a runtime identifier and are what
the publish paths use. MSBuild understands only `Debug` and `Release` on its own, so without
this file a `-c Release-Linux` publish builds **unoptimized and with neither `RELEASE` nor
`LINUX` defined**.

It also carries the suppressed-warning list, with a documented reason and a measurement for
every code. Nothing in that list is authored in this repository: the codes come from the
component submodules. The list is measured against a clean
rebuild of all five solutions rather than inherited, and it is worth re-measuring after a
submodule bump — a code that no longer fires costs the signal the warning is meant to carry.

There is no `Directory.Build.targets`. Broiler.Browser uses one solely to rewrite
`Broiler.HTML`'s stale component paths, and the Writer does not consume `Broiler.HTML`.

NuGet package versions are managed centrally in
[`Directory.Packages.props`](Directory.Packages.props): projects name a package without a
`Version`, and each Broiler component family shares one version property there.
`BroilerWriterVersion` in `Directory.Build.props` is the application's own version, not a
package version.

The platform hosting glue — the Win32 clipboard and window sizing, the X11 clipboard and evdev
input coordination, and the Android view, canvas renderer and inset layout — comes from the
`Broiler.Hosting.Windows`, `Broiler.Hosting.Linux` and `Broiler.Hosting.Android` packages, the same
ones the other Broiler applications use. The connection to the keyboard of a phone is the Writer's
own. `WriterKeyboardView` in the Android head has it, and `WriterScreenKeyboard` in the core does what
the keyboard says, where the suite can test it.

## Repository layout

| Path | Contents |
|---|---|
| `src/Broiler.Writer` | Shared application (`Broiler.Writer.Core`) — window, dialogs, menu, toolbar, icons, RichEdit surface, palette, format registry, reveal-codes controller, pane layout, shortcuts and zoom |
| `src/Broiler.Writer.FormatCodes` | UI-independent Formatting Codes projection scheduler; depends only on `Broiler.Documents.FormatCodes` |
| `src/Broiler.Writer.FormatCodes.Tests` | xUnit suite — format codes, document load, image render, PDF policy, zoom, desktop host smoke, and whole sessions in `WriterSession` |
| `src/Broiler.Writer.Windows.Tests` | The Windows head from outside — keys, mouse, UI Automation and NVDA. It uses the keyboard, the mouse and the clipboard of the machine while it runs |
| `src/Broiler.Writer.Windows` | Windows head — `WinExe`, Direct2D, Win32 clipboard, and the break-out host that gives each dialog its own OS window |
| `src/Broiler.Writer.Linux` | Linux head — X11 clipboard and input coordination |
| `src/Broiler.Writer.Android.Tests` | The Android head from outside, on an emulator, with adb. It clears what the Writer has stored there |
| `src/Broiler.Writer.Android` | Android head — activity, keyboard, manifest, resources |
| `src/Broiler.Writer.WebAssembly` | Browser head — direct-Canvas 2D backend, browser file picker and download |
| `eng/`, `scripts/` | Solution manifest and generator |
| `.github/` | CI and release workflows, and the `setup-broiler` composite action |
| `Directory.Build.props` | Configuration decomposition and the documented warning suppressions |

## Dependencies

Six components are submodules, pinned to `main`:

| Component | Purpose |
|---|---|
| `Broiler.Documents` | Document model and the RTF, DOC, DOCX, ODT, HTML, Markdown and PDF codecs |
| `Broiler.DOM` | Canonical DOM, HTML tokenization, parsing, traversal, serialization |
| `Broiler.Graphics` | Managed bitmap/codec/raster core plus platform backends |
| `Broiler.Media` | Image, audio and video abstractions and managed codecs |
| `Broiler.Input` | Keyboard, mouse, pen, touch and text input abstractions |
| `Broiler.UI` | Platform-neutral retained-mode UI toolkit |

Each of those repositories carries nested checkouts of the components *it* depends on, so
that it still builds standalone. At the revisions pinned here, nothing in this repository's
project closure reaches those nested copies, so `--recursive` costs some disk and nothing
else; a plain `git submodule update --init` is enough to build and test.

### How the composition holds together

`Broiler.UI`, `Broiler.Documents` and `Broiler.Graphics` reach their own dependencies through
`$(BroilerDocumentsRoot)`, `$(BroilerGraphicsRoot)`, `$(BroilerInputRoot)` and
`$(BroilerDomRoot)`, which [`Directory.Build.props`](Directory.Build.props) points at this
repository's top-level checkouts. That single indirection is what keeps one copy of each
assembly in the build, and it is load-bearing in three places at once: if a bump reintroduces
a literal relative path into a nested checkout, that component starts compiling twice, the
folding table in [`scripts/update-solutions.ps1`](scripts/update-solutions.ps1) starts
mattering again, and CI needs nested submodule initialisation back.

So it is worth re-measuring after a submodule bump rather than assuming. Measured on
2026-09-02 against the current pins:

| Check | Result |
|---|---|
| `ProjectReference` resolutions reaching a nested checkout | none, across all five solutions |
| Distinct assemblies from a clean `Rebuild` | Windows 58, Linux 60, Tests 55, WebAssembly 51, Android 59 — no component built twice |
| Warnings from a clean build of all five | none |
| `NU` warnings from a forced restore of all five | none |
| Build and test from a *non-recursive* checkout | verifies, builds and passes |

Two caveats on reading those numbers. The Android build logs each project twice, once per
ABI (`android-arm64` and `android-x64`); it compiles each assembly once and packages it into
two `android/assets/<abi>/` folders, so the log is not evidence of duplicate compilation.
And "no warnings" is after the suppressions documented in `Directory.Build.props` — see
[Build configuration](#build-configuration).

This section used to record three known issues: duplicate compilation, a nested `Broiler.DOM`
gitlink pinned off `main`, and `NU1504` from a duplicate `Microsoft.SourceLink.GitHub`
reference. All three have been fixed upstream. The last of them is instructive, because it
was a consequence of the nesting rather than a plain mistake — `Broiler.DOM` now writes

```xml
<PackageReference Remove="Microsoft.SourceLink.GitHub" />
<PackageReference Include="Microsoft.SourceLink.GitHub" Version="8.0.0" PrivateAssets="all" />
```

so that the import stays idempotent when one component is checked out inside another and
both vendored copies of the props file are imported.

## License

The WebAssembly edition includes [browser-local recovery](docs/browser-recovery.md)
with explicit restore, backup export/import and failure-tested IndexedDB storage.

Apache License 2.0 — see [LICENSE](LICENSE).
