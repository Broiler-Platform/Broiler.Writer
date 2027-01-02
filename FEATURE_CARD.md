# Feature Card: `Broiler.Writer`

## Identity

| Field | Value |
|---|---|
| **Name** | `Broiler.Writer` (Broiler Writer) |
| **Kind** | Application |
| **Status** | First Preview (`0.1.0-preview.1` — functionally stable baseline; remains in preview pending complete human review) |
| **Location** | `Broiler.Writer/` (`https://github.com/Broiler-Platform/Broiler.Writer`) |
| **Targets / Platforms** | `net10.0-windows` (Windows Direct2D / Win32), `net10.0` (Linux X11/OpenGL & WebAssembly), `net10.0-android36.0` (Android API 24–36, `android-arm64` / `android-x64`) |
| **Entry Points / Assemblies** | `Broiler.Writer.Core`, `Broiler.Writer.FormatCodes`, `Broiler.Writer.Windows`, `Broiler.Writer.Linux`, `Broiler.Writer.Android`, `Broiler.Writer.WebAssembly` |
| **Key References** | [README.md](README.md), [documents-support-roadmap.md](docs/documents-support-roadmap.md), [browser-recovery.md](docs/browser-recovery.md), [browser-pdf-support.md](docs/browser-pdf-support.md), [LICENSE](LICENSE) |

---

## Short Brief

Broiler Writer is the cross-platform word processor of the Broiler managed-code .NET application stack. Built around a shared core (`Broiler.Writer.Core`) and four thin platform heads (Windows, Linux, Android, and WebAssembly), it provides everyday document authoring, paginated layout, reveal-codes editing, and multi-format import/export in a native or browser-hosted shell. It currently delivers a stable, usable feature set in preview status while full human code review is pending.

---

## Medium Brief

Broiler Writer combines a platform-neutral editing application (`Broiler.Writer.Core`) and an independent Formatting Codes projection scheduler (`Broiler.Writer.FormatCodes`) with Windows, Linux, Android, and WebAssembly heads. Everything below the application shell—document model and codecs, DOM/HTML, graphics rendering, media codecs, input, and retained-mode UI controls—is composed from Broiler platform components rather than reimplemented per OS.

In day-to-day use, Writer offers standard word-processing features: rich character and paragraph formatting, named styles, lists, tab stops, tables, inline and floating pictures/shapes/text boxes, paginated editing (`View → Page Layout`), section headers/footers, zoom (25%–400%), printing, and a synchronized Formatting Codes pane. It opens and saves RTF, DOC, DOCX, ODT, HTML, and Markdown across all four heads, and imports PDFs on Windows, Linux, and WebAssembly. Based on maintainer evaluation, Writer is functionally stable for normal use and renders roughly 80% of LibreOffice test data at ~80% pixel fidelity; however, because a complete human review (`HUMAN_REVIEW.md`) and security audit have not yet been completed, the application intentionally remains at preview status (`0.1.0-preview.1`).

### Highlights

- **Primary capabilities:** Multi-format open/save (`RTF`, `DOC`, `DOCX`, `ODT`, `HTML`, `Markdown`) plus `PDF` import (desktop/WASM); rich character/paragraph/list/table/shape editing; continuous and paginated page-layout views; synchronized Formatting Codes pane; desktop/Android printing; local draft recovery (WASM IndexedDB / Android checkpointing).
- **Consumers / Audience:** End users on Windows, Linux, Android, and web browsers (hosted via `broiler-platform.github.io/writer/`); `Broiler.Launcher` and `Broiler.Office` desktop/office integration.
- **Key boundaries:** No PDF export or OCR; no Android PDF import or WASM print host yet; untrusted document codecs are security-sensitive and lack a completed human review or fuzzing campaign, so preview use is not approved for production or security-critical workloads.

---

## Full Brief

### 1. Overview & Architecture

Broiler Writer splits UI-independent application logic from thin OS/browser hosting layers:

- **`Broiler.Writer.Core` (`src/Broiler.Writer`)**: Owns `WriterApp`, menus, overflow-aware toolbar (`StandardToolbar`), status/diagnostics bar, dialogs (Open/Save As, Font, Color, Paragraph, Formatting, Table, Graphics, Page Structure, Notes, Print, About), `WriterPageLayout`, `WriterFormatCodesController`, `WriterSavePolicy` (pre-save fidelity review), `WriterRecoveryCheckpoint`, `WriterViewDiagnostics`, `WriterPictureEncoding`, and `WriterZoom`.
- **`Broiler.Writer.FormatCodes` (`src/Broiler.Writer.FormatCodes`)**: UI-independent Formatting Codes projection scheduler depending only on `Broiler.Documents.FormatCodes`.
- **Platform Heads**:
  - `Broiler.Writer.Windows`: `WinExe` (`net10.0-windows`), Direct2D/DirectWrite, Win32 clipboard, spooler printing (`WindowsPrintHost`), OS-level break-out dialog windows (`WriterWindowsUiHost` / `WriterHostWindow`), NativeAOT single-file publish (`win-x64`).
  - `Broiler.Writer.Linux`: `net10.0`, X11/OpenGL + software rasterizer with `BSystemFonts.InstallFontFileResolver()`, evdev input, CUPS printing via `PdfRasterPageWriter` (`LinuxCupsPrintHost`), NativeAOT publish (`linux-x64`).
  - `Broiler.Writer.Android`: `net10.0-android36.0` (min API 24, `android-arm64` / `android-x64`), Mono build, compact toolbar, Android system print UI (`AndroidPrintHost`), atomic RTF/DOCX pause-checkpoint recovery.
  - `Broiler.Writer.WebAssembly`: `Microsoft.NET.Sdk.WebAssembly` (`net10.0`, `PublishTrimmed=true`), direct Canvas 2D backend, browser file picker/download, IndexedDB draft recovery with RTF/DOCX fallback and bundle export/import, bounded PDF import.

Solutions (`Broiler.*.Writer.slnx`, `Broiler.Writer.Tests.slnx`) are generated from `eng/solutions.json` via `scripts/update-solutions.ps1` to enforce strict per-platform transitive dependency closures.

### 2. Feature Inventory

| Area / Feature | Status | Details & Notes |
|---|---|---|
| **Legacy DOC** | Partial | Open and Save As support the unencrypted binary DOC subset. Conversion notes flag content or formatting that the codec cannot preserve. Browser exports use a `.doc` filename. |
| **RTF, DOCX, ODT, HTML, Markdown** | Implemented | Open and save on Windows, Linux, Android, and WebAssembly; pre-save conversion review flags silent format losses (e.g., Markdown formatting loss, RTF list/nested picture limits). |
| **PDF Import** | Partial | Read-only conversion to the editable Writer model on Windows, Linux (with password support), and WebAssembly (bounded 8 MiB / 250k chars / 10k paragraphs, no password retry UI). Not registered on Android. |
| **Character & Link Formatting** | Implemented | Font family/size/weight, bold/italic/underline, all caps/small caps, RGB text & highlight colors, external links, superscript/subscript/language/hidden-text support in core model/controls. |
| **Paragraphs, Tabs & Numbering** | Implemented | Spacing, proportional/fixed line height, indents, shading, uniform solid borders, left/center/right/decimal tab stops with leaders, outline levels, named paragraph styles, numbered/bulleted lists with restarts and levels. |
| **Paginated Viewing & Page Setup** | Implemented | `View → Page Layout` shares `Broiler.Documents.Pagination` with print; supports direct horizontal body editing, sections, columns, paper/margins/orientation, keeps/widow-orphan rules, and first/default/even headers & footers with `{page}`, `{pages}`, `{style:...}` fields. |
| **Tables** | Implemented | Insert/delete tables, rows, and columns; cell/row/table/border properties; merge/split cells; column width and min/exact row height; `Tab`/`Shift+Tab` navigation; nested/merged sizing & presentation edits. Structural row/col edits remain scoped to top-level rectangular grids. |
| **Pictures, Shapes & Text Boxes** | Implemented | Inline & floating pictures (width/height, alt text, crop, aspect lock, intrinsic 96-dpi restore, PNG conversion on save), rectangle/ellipse/text-box insertion, text wrapping, and 8-handle move/resize in Page Layout. |
| **Formatting Codes (Reveal Codes)** | Implemented | Synchronized token pane (`StandardFormatCodeView` + `WriterFormatCodesController`) for navigating, inspecting, inserting, and removing supported codes and breaks. |
| **Printing** | Implemented | Live-preview print dialog and printing on Windows (spooler), Linux (CUPS + raster PDF), and Android (system print UI). WebAssembly print host is not yet implemented. |
| **Crash/Draft Recovery & Diagnostics** | Implemented | WebAssembly IndexedDB drafts (RTF with DOCX fallback, up to 30 drafts, bundle export/import); Android atomic checkpointing of the document and which file it belongs to; `Editing view notes` / `Document information` and codec save-review prompts. |
| **PDF Export, OCR, Revisions & Forms** | Planned / Out of Scope | PDF export is gated on upstream write-preview readiness; OCR, exact PDF round-tripping, change-tracking review UI, and interactive form-control authoring are not yet implemented. |

### 3. Surfaces, Formats & Integrations

- **User-facing surfaces:** Desktop/mobile/browser rich-text editor with menu bar, overflowing toolbar (`»` menu), continuous and paginated (`Page Layout`) views, optional split Formatting Codes pane, zoom ladder (`25%`–`400%`, `Ctrl+`/`-`/`0`/wheel), and platform-native or modal dialogs.
- **Supported formats:**
  - Read & Write: `.rtf`, `.doc`, `.docx`, `.odt`, `.html`/`.htm`, `.md`
  - Read-only Import: `.pdf` (Windows, Linux, WebAssembly)
  - Pictures: Managed image decoding (including PNG/JPEG/BMP via `Broiler.Media`) with lossless PNG normalization when saving decoded PDF pictures.
- **Platform integration:** Win32 clipboard/windowing and DirectWrite font enumeration on Windows; X11 clipboard, evdev input, CUPS, and `BSystemFonts` file resolver on Linux; Android document providers, IME/touch input, and print manager; WebAssembly File System Access / download fallback and IndexedDB storage.

### 4. Dependencies & Ecosystem

- **Depends on (Broiler submodules):** `Broiler.Documents` (model, pagination, formatting codes, RTF/DOC/DOCX/ODT/HTML/Markdown/PDF codecs), `Broiler.DOM`, `Broiler.Graphics`, `Broiler.Media`, `Broiler.Input`, `Broiler.UI` (`StandardRichEdit`, `StandardWindow`, `StandardFormatCodeView`, dialogs/controls).
- **Depends on (NuGet platform hosting):** `Broiler.Hosting.Windows`, `Broiler.Hosting.Linux`, `Broiler.Hosting.Android`, `Broiler.Hosting.WebAssembly`, `Broiler.Native.Windows`.
- **Consumed by:** `Broiler.Launcher.Windows`, `Broiler.Launcher.Linux`, `Broiler.Office` (`InternalsVisibleTo` targets), and published WebAssembly releases hosted on `broiler-platform.github.io/writer/`.

### 5. Security, Quality & Review Posture

- **Trust & safety boundary:** Document codecs (`RTF`, `DOC`, `DOCX`, `ODT`, `HTML`, `PDF`) parse complex untrusted inputs. No fuzzing campaign, dependency vulnerability scan, or independent security audit is recorded; WebAssembly and Android recovery paths enforce explicit byte/character/paragraph/image budgets.
- **Verification & test suites:**
  - `src/Broiler.Writer.FormatCodes.Tests` (xUnit v3) covering format codes, document loading, fidelity round trips, picture encoding, tables, pagination, zoom, PDF policy, recovery checkpoints, and desktop host smoke tests (400+ tests reported in the roadmap baseline).
  - CI (`.github/workflows/ci.yml`) verifies solution manifests (`scripts/update-solutions.ps1 -Verify`), Windows & Linux builds and tests, Android build, and trimmed WebAssembly publish + Chromium recovery smoke test (`eng/web/writer-recovery-smoke.mjs`).
  - Maintainer visual baseline: renders roughly 80% of LibreOffice test data at ~80% pixel fidelity with usable default features.
- **Human review & licensing:** No `HUMAN_REVIEW.md` is present yet; therefore, despite functional stability, the repository remains at **Preview** (`0.1.0-preview.1`) and must not be described as human-approved or production-ready. Licensed under **Apache License 2.0** ([LICENSE](LICENSE)).

### 6. Build, Run & Test

```bash
# Verify solution manifests match project references
pwsh scripts/update-solutions.ps1 -Verify

# Build and run Windows head
dotnet build Broiler.Windows.Writer.slnx -c Release
dotnet run --project src/Broiler.Writer.Windows/Broiler.Writer.Windows.csproj -c Release

# Build Linux head
dotnet build Broiler.Linux.Writer.slnx -c Release

# Build Android head (requires android workload)
dotnet build Broiler.Android.Writer.slnx -c Release

# Publish trimmed WebAssembly head (requires wasm-tools workload)
dotnet publish src/Broiler.Writer.WebAssembly/Broiler.Writer.WebAssembly.csproj -c Release

# Run unit and integration test suite
dotnet test Broiler.Writer.Tests.slnx -c Release
```
