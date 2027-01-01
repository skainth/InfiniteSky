# InfiniteSky — UI/UX Design Specification ("Workbench — Inline Inspector")

| Attribute | Value |
| :--- | :--- |
| **Document Status** | Adopted Authoritative Design Reference |
| **Architecture Name** | **Workbench — Inline Inspector** (derived from Prototype B) |
| **Target Platforms** | Windows 10/11 Desktop + Android 11+ (API 30+) |
| **Functional Requirements** | [`docs/music_organizer_prd.md`](music_organizer_prd.md) (`FR-1` – `FR-10`) |
| **Machine-Readable Tokens** | [`docs/design_tokens.json`](design_tokens.json) (W3C DTCG JSON) |
| **Interactive Reference** | [`prototypes/B_workbench.html`](../prototypes/B_workbench.html) (offline clickable reference) |

> **Purpose of this document:** If InfiniteSky is rebuilt from scratch by human engineers, designers, or AI coding agents, this specification + [`design_tokens.json`](design_tokens.json) + [`B_workbench.html`](../prototypes/B_workbench.html) define the exact layout, visual hierarchy, component states, interaction flows, and keyboard/touch ergonomics so no UI behavior has to be guessed from functional requirements.

---

## 1. Design Philosophy & Core Principles

1. **Zero Modal Hops (Always-Visible Editor):** Users never leave the metadata editor to inspect search matches, browse album art, preview lyrics, or sync timestamps. Online results stream into a live **Sources Inspector** (right column on Desktop; persistent peeking bottom sheet on Android) beside/below the live form.
2. **Pull Whole or Cherry-Pick:** One click (`Apply All` / `Ctrl+Enter`) populates all metadata from a match, while per-field **`→`** buttons on every match card allow pulling a single attribute without overwriting manual edits.
3. **Confidence-Gated & On-Demand Network Lookup:** Selecting a track loads only local embedded tags and cached thumbnails (0 network calls). Clicking **`Search`** runs Identification (`Match`) and **auto-streams `Album Art` + `Lyrics` in parallel for Match #1 only when Match #1 passes the high-confidence gate (`confidence ≥ 85%` and `|Δduration| ≤ 5 s`)**. Otherwise, Art and Lyrics wait until the user clicks `Apply All` on a chosen candidate or explicitly triggers `Find Art` / `Search Lyrics`.
4. **Focus-Safe Surgical Updates:** Typing in any field must never unmount inputs or reset caret/scroll position. Live filename previews, diff bars, and Save-button states update incrementally.
5. **Platform-Native Ergonomics:**
   - **Windows Desktop:** Dense, high-efficiency 3-column pro workbench with a **`Ctrl+K` Command Palette** and full keyboard navigation.
   - **Android:** Touch-first 2-screen flow (Library → Full-Screen Editor) with a **3-detent peeking bottom `Sources` sheet**, docked mini-player above the sticky Save bar, and automatic Save-bar hiding while the soft keyboard is open.
6. **Light-First, Crisp Dark Mode:** Clean, readable light theme by default with a live Light/Dark toggle, high-contrast teal/cyan accent (`#0d9488` light / `#14b8a6` dark), crisp `1 px` borders (no blurry offscreen shadows over text), and monospace typography for timestamps, paths, and technical specs.

---

## 2. Design Tokens & Visual System

Canonical machine-readable tokens live in [`docs/design_tokens.json`](design_tokens.json) (W3C DTCG format). Key semantic tokens:

| Role | Token Path | Dark Mode | Light Mode (Default) | Usage |
| :--- | :--- | :--- | :--- | :--- |
| App Canvas | `color.*.bg.app` | `#11161f` | `#f6f8fb` | Main editor canvas |
| Panel Surface | `color.*.bg.panel` | `#161c27` | `#ffffff` | Library column, Sources column, headers, bottom bars |
| Card / Control | `color.*.bg.surface` | `#1c2432` | `#f1f5f9` | Secondary buttons, filter chips, cards |
| Input Field | `color.*.bg.input` | `#0e131b` | `#ffffff` | Text boxes, selects, LRC textarea |
| Default Border | `color.*.border.default` | `#263143` | `#d8e1ec` | `1 px` crisp dividers and card frames |
| Primary Text | `color.*.text.primary` | `#e6edf7` | `#0f172a` | Headings, values, active text |
| Muted Text | `color.*.text.muted` | `#93a3b8` | `#475569` | Labels, secondary info, inactive tabs |
| Primary Accent | `color.*.accent.primary` | `#14b8a6` | `#0d9488` | `Search`, active `Save`, active tab, changed-field left bar, active lyric line |
| Accent Soft Fill | `color.*.accent.soft` | `rgba(20,184,166,0.14)` | `rgba(13,148,136,0.11)` | Active chip, active lyric row, focus glow |
| Success | `color.*.status.ok` | `#22c55e` | `#16a34a` | `✓ Pass` quality badge, `≤ 2 s` lyric band, `Connected ✓` |
| Warning | `color.*.status.warn` | `#f59e0b` | `#d97706` | `Needs Tags`, `2–5 s` lyric band, `> 5 s` match duration mismatch, read-only banner |
| Error / Danger | `color.*.status.err` | `#ef4444` | `#dc2626` | `> 5 s` lyric band (*"timing likely wrong"*), invalid key, Remove |
| Info | `color.*.status.info` | `#38bdf8` | `#0284c7` | Regular `Lyrics` pill, informational notices |

### Typography, Spacing & Radii
- **UI Sans:** `Segoe UI Variable`, `Segoe UI`, `Roboto`, `system-ui` (`13 px` base, `12 px` buttons/labels, `11 px` pills/kbd hints, `16 px` track header).
- **Monospace:** `Cascadia Mono`, `JetBrains Mono`, `Consolas`, `ui-monospace` — used for file paths, timestamps (`01:14 / 04:08`, `[00:15.70]`), audio specs (`320 kbps`, `24-bit`), and badge counts.
- **Border Radii:** `6 px` (`sm`: inputs, buttons, thumbnails), `10 px` (`md`: cards, strips, popovers), `14 px` (`lg`: modals, bottom sheet top corners), `99 px` (`pill`: counts, drag handles, progress bars).
- **Motion:** `140 ms cubic-bezier(0.2, 0.8, 0.2, 1)` for hover, tab switches, and bottom-sheet snapping.
- **Dynamic Album Art Accent Tinting:** Extract the dominant vibrant HSL hue from embedded/selected album art (16×16 downsample, contrast-normalized for dark/light themes) to softly tint the track header card backdrop/border and the active audio scrubber's play button & progress track.

---

## 3. Information Architecture & Responsive Layout

### 3.1 Windows Desktop — 3-Column Workbench (`1280 × 800` Reference)

```text
+---------------------------------------------------------------------------------------------------+
| [∞] InfiniteSky      [ ⌘ Command Palette...  Ctrl+K ]                  [↻][📊][+Folder][Theme][⚙]   |
+----------------------+-----------------------------------------+----------------------------------+
| LIBRARY (390 px)     | ALWAYS-VISIBLE EDITOR (flex-1)          | SOURCES INSPECTOR (390 px)       |
| [Search... (Ctrl+F)] | [▶][-5s][+5s] 01:14 ━━●━━━━━ 04:08      | [Match (3)] [Art (5)] [Lyrics(5)]|
| [All][MP3][FLAC]     |-----------------------------------------|----------------------------------|
| [All][Needs Tags]    | [ART] Track Title     [🔍 Search] [ℹ]   | (Streams live per active tab)    |
| [No Art][No Lyrics]  |       file_name.mp3                     |                                  |
| [✕ Fail][⚠ Warn][✓ P]|                                         | • Match tab:                     |
|----------------------| ESSENTIAL FIELDS                        |   Staged progress -> Candidates  |
| [40px] track_07.mp3  |  Title         [________________]  [↺]  |   with [Apply All] + per-field → |
|  [✕ 16.2k][Needs Tag]|  Artists       [________________]  [↺]  |   + inline Manual Search         |
| [40px] Golden Hour   |   Will save as: [A] • [B]               |                                  |
|  [✓ 21.8k]           |  Album / Year / Genre (auto-suggest)    | • Art tab:                       |
| [40px] Paper Sat...  |                                         |   Streaming tile grid (W×H, KB)  |
|  [✓ 20.4k] [Lyrics]  | CREDITS & MORE (expanded by default)    |   + Lightbox + Paste URL/Image   |
|                      |  Album Artist, Track, Lyricist,         |                                  |
|                      |  Composer, Comments                     | • Lyrics tab:                    |
|                      |                                         |   Sub-modes: [Results|Edit|Sync] |
|                      | [Art Summary Strip] [Lyrics Strip]      |   Synced-first, bands, LRC tools,|
|                      | [Collapsible File Details & Specs]      |   Now! tap-to-align + offset     |
|                      |-----------------------------------------|                                  |
|                      | STICKY SAVE BAR                         |                                  |
|                      | Current: D:\Music\Inbox\track_07.mp3    |                                  |
|                      | Save to: D:\Music\Inbox\Title - Art.mp3 |                                  |
|                      | [📁 In-place (✨ Suggest) v]    [Save]  |                                  |
+----------------------+-----------------------------------------+----------------------------------+
```

- **Column Proportions:**
  - **Left (`col-lib`):** Fixed `390 px` width (`flex-shrink: 0`, matching Android's `390 px` file list width for consistent tile density across platforms).
  - **Center (`col-editor`):** Fluid `flex: 1` (minimum `420 px`; internal form content stays readable up to ~`780 px`).
  - **Right (`col-src`):** Fixed `390 px` width (`flex-shrink: 0`).
- **Narrow Desktop Fallback (`< 1200 px`):** Collapse the Sources Inspector into an overlay drawer toggled by `Search` or `Ctrl+1/2/3` (Library pane adjusts to `360 px` when closed and `320 px` when open alongside `360 px` Sources so the Editor always stays roomy).
- **Windows Native Menu Bar & Drag-and-Drop:** Desktop hides the redundant MAUI Shell navigation bar (`Shell.NavBarIsVisible="False"`, `Title=""`, window title `"InfiniteSky"`) so the custom Workbench header bar sits cleanly beneath the native `File` / `Edit` menu bar (`Add Source Folder`, `Rescan Folders Ctrl+R`, `Save Changes Ctrl+S`, `Sources & API Keys`, `Settings & Folders`, `Find in Library Ctrl+F`, `Play/Pause Audio Ctrl+P`). Supports dragging any local `.mp3`/`.flac` file onto the window (including files outside configured source folders, inserted transiently at the top of the list, guarded by the unsaved-changes prompt).
- **App Icon & Brand Mark:** Uses the **Infinity Soundwave** emblem (teal-to-sky-cyan `∞` ribbon fused with centered vertical equalizer bars on a deep midnight-slate `#0F172A` gradient canvas) across Windows/Android `MauiIcon` (`appicon.svg` + `appiconfg.svg`), `MauiSplashScreen` (`splash.svg`), and the Workbench top-left `Brand` duotone badge.

### 3.2 Android Mobile — 2-Screen + Material 3 Outlined Editor (Mock 2) + Peeking Sheet

```text
SCREEN 1: LIBRARY                         SCREEN 2: M3 OUTLINED EDITOR + PEEKING SHEET
+----------------------------------+      +----------------------------------+
| [∞] Infinite Sky      [◐A]  [⚙]  |      | ←  Under Pressure   [◐A] [Save]  |
| [ 🔍 Search title, artist... ][📊] |      |    Queen / David Bowie           |
| [📁 All ▾][↕ Newest ▾][MP3][FLAC]|      +----------------------------------+
|  ←→ [Needs Tags][No Art][✕ Fail] |      |  ░░░░[  70%-WIDTH ART  ]░░░░     |
|----------------------------------|      |  [1000×1000·310KB]         [⤢]   |
| [48px] track_07.mp3    [✕ 16.2k] |      +----------------------------------+
|        MP3 • 320 kbps            |      | under_pressure_remastered.flac   |
|        [Needs Tags]              |      | [FLAC 984k 28.4MB ✓21.8k][Sync][🔍]|
|----------------------------------|      +----------------------------------+
| [48px] Golden Hour...  [✓ 21.8k] |      | ┌─ Title ──────────────────────┐ |
|        FLAC • 984 kbps           |      | │ Under Pressure               │ |
|        [Synced ♪]                |      | └─ Artists ────────────────────┘ |
|                                  |      | │ Queen / David Bowie      [↺] │ |
|                                  |      | └─ Album ──────────────────────┘ |
|                                  |      | └─ Genre ────────────────────▾─┘ |
|                                  |      | └─ Album Artist ───────────────┘ |
|                                  |      | ┌─ Lyricist ─┐ ┌─ Composer ────┐ |
|                                  |      | ┌Year┐ ┌Track┐ / ┌Total┐         |
|                                  |      | [ Lyrics card: Search/Edit/Sync] |
|                                  |      | └─ Comments ───────────────────┘ |
|                                  |      | FILE DETAILS & SPECTRUM   [📊][▾]|
|                                  |      +----------------------------------+
|                                  |      | [▶] 01:14 ━━━●━━━━━━━━ 04:08     | (Flat Docked Player)
|                                  |      +----------------------------------+
|                                  |      | [📁 In-place ▾] Save to: .../U.. | (36dp pill; IME hides)
|                                  |      +==================================+
|                                  |      |           ━━━━━                  | (Peeking Sheet:
|                                  |      | [Match (3)] [Art (5)] [Lyrics(5)]|  58dp / 54% / 90%; 36dp tabs)
+----------------------------------+      +----------------------------------+
```

- **Peeking Bottom Sheet Detents:**
  1. `collapsed` (`58 dp`): Grabber handle (`38 × 4 px`, tap to cycle or swipe vertically between detents) + 3 equal live-badged `36 dp` pills (`Match`, `Art`, `Lyrics`) with no 4th toggle button. All 3 pills remain neutral while collapsed; when open, only the active tab highlights in teal with `▾` (tap the active tab again, tap the dimmed backdrop scrim above the sheet, swipe down, or press Back to collapse).
  2. `half` (`54%` viewport height): Automatically snaps here when the user taps **`Search`**, **`Find Art`**, or **`Lyrics`**, keeping the top of the Editor visible for context.
  3. `full` (`90%` viewport height): Ideal for browsing art grids, editing LRC text, or using the Lyrics Sync thumb dock.
- **Soft Keyboard Rule:** When any text `<input>` or `<textarea>` in the Editor is focused on Android, automatically hide the sticky bottom Save bar (and restore it on blur) so inputs, autocomplete dropdowns, and `Will save as:` have unobstructed vertical room.
- **Back Navigation Guard:** Pressing the top-left `←` or system Back gesture when `HasUnsavedChanges == true` opens the **`Discard unsaved changes?`** confirmation modal.

### 3.3 Core Interaction State Flow

```mermaid
flowchart LR
    Lib["Library Pane / Screen"] -->|"Select track (local tags only)"| Ed["Always-Visible Editor"]
    Ed -->|"Click Search"| Pipe["Identify Pipeline (120s FP -> Tags fallback)"]
    Pipe -->|"Streams candidates"| Match["Sources: Match Tab"]
    Pipe -->|"High-confidence top match (≥85%, ≤5s)"| Art["Sources: Art Tab"]
    Pipe -->|"High-confidence top match (≥85%, ≤5s)"| Lyr["Sources: Lyrics Tab"]
    Match -->|"Apply All (Ctrl+Enter) or per-field →"| Ed
    Art -->|"Click tile / Lightbox Select / Paste"| Ed
    Lyr -->|"Select / Edit Text / Sync Now!"| Ed
    Ed -->|"Save (Ctrl+S) when dirty"| Check{"Move folder or Missing Title/Artists?"}
    Check -->|"Move"| MoveDlg["Confirm File Move Dialog"] --> Write["4-Step Safe Write + Toast"]
    Check -->|"In-place"| Write
    Write --> Lib
```

---

## 4. Detailed Component & Panel Specifications

### 4.1 Library Pane
- **Search Input:** Matches filename, Title, Artist, Album, and **Genre** with **160 ms keystroke debounce** and cancellation of superseded queries (`Ctrl+F` focuses on Desktop).
- **Source Folder Filter Dropdown:** Filters tracks by `"All"` or a specific configured source folder path.
- **Filter Chips (Calm Secondary Styling):**
  - Format: `All` | `MP3` | `FLAC`
  - Library Health: `All` | `Needs Tags` | `No Art` | `No Lyrics` | `Unsynced Lyrics`
  - Active filter uses `--accent-border` + `--accent-soft` + bold `--accent` label (never a loud solid fill).
- **Compact Single-Row Scrollable Filter Strip (Android):** On Android phones, combine Source (`📁 All ▾`), Sort (`↕ Date Added ▾`), Format (`All`/`MP3`/`FLAC`), and Library Health (`Needs Tags`/`No Art`/`No Lyrics`/`Unsynced Lyrics`) pills into a single horizontally scrollable row so 2–3 additional tracks appear above the fold.
- **Sort Menu:** Default `Date Added (newest)`. Full options: `Date Added (newest)`, `Date Added (oldest)`, `File Name (A–Z)`, `Title`, `Artist`, `Date Modified`.
- **Access-Lost Banner:** When a granted folder becomes unavailable, display an inline banner with `Re-grant / Relocate`, `Retry`, and `Remove` actions while keeping its tracks visible (greyed out). On Android, returning from system settings (`Window.Resumed`) automatically re-checks and rescans recovered folders.
- **Track Row Anatomy (Polished Card Shell + Variation 7 + Style 3 Format+Bitrate Pill):**
  - Card Shell: `12 px` outer padding (Android) / `10 px` (Desktop), `10 px` internal card padding, `12 px` corner radius, and `8 px` vertical gap between cards (`Margin="0,4"`). Flagged **`Fail`** tracks (fake FLAC / upscaled MP3, `IsQualityFail == true`) display a **`4 px` left-edge vertical red bar** clipped cleanly to the card's rounded left corners (no stripe on `Pass`, `Warn`, or `Unknown`).
  - Left: `46 × 46 px` (Desktop) / `48 × 48 px` (Android) rounded cached artwork thumbnail (`9 px` radius), or gradient `?` fallback when album art is missing.
  - Right:
    - **Row 1 (Full Width):** Bold filename (1-line truncate) spanning 100% of the tile width (on Android, spanning over the Search button below it).
    - **Row 2:** Dual-zone **Split Hi-Res Cap (`FormatBitratePill`, Mock 3)** micro-pill (`5 px` outer radius, `1 px` border, `9.5 px` text, live theme-reactive) pairing a solid format cap (5-bar lossless waveform + **`FLAC`** or 3-bar compressed waveform + **`MP3`**) with a recessed monospace **`<N> kbps`** zone — Dark: `#A78BFA`/`#0F1020` cap + `#1D1B32`/`#EDE9FE` kbps (`FLAC`), `#334155`/`#F8FAFC` cap + `#1B2335`/`#CBD5E1` kbps (`MP3`); Light: `#6D28D9`/`#FFFFFF` cap + `#F5F3FF`/`#4C1D95` kbps (`FLAC`), `#475569`/`#FFFFFF` cap + `#F1F5F9`/`#334155` kbps (`MP3`) — inline beside `Artists` (`11.5 px`).
    - **Row 3:** Compact monospaced cutoff frequency badge (`✓ 21.8k` / `⚠ 18.1k` / `✕ 16.2k`) placed alongside `10 px` completeness pills: **`Synced ♪`** (`accent`) or **`Lyrics`** (`info`), and **`Needs Tags`** (`warn`). No `Art ✓` pill is shown since embedded art is already visible on the thumbnail.
    - **Android Action:** Compact `32 × 30 px` quick-search (`🔍`) button tucked to the right of Rows 2–3 beneath Row 1 (no `⋮` button; swipe-left reveals Delete).
- **Refresh (`F5` / `↻`):** Immediately releases any open playback handle and force-reloads the currently selected track from disk into SQLite, the library row, and the Editor (prompting first if unsaved edits exist), cancels any in-progress startup scan, runs a fast incremental delta scan across configured source folders, and surfaces a non-blocking status toast.

### 4.2 Always-Visible Editor
- **Sticky Audio Mini-Player:** Pinned at the top of the Editor on Desktop (and docked above the Save bar on Android). Controls: **`-5s`**, **`Play / Pause`** (`Space` when not typing), **`+5s`**, interactive seek scrubber, and monospace `elapsed / total` readout.
- **Track Header Bar:** Current artwork thumbnail (clickable to open Lightbox), track title (with optional `Unsaved` pill), a second row containing the tappable spectrum cutoff pill (`✓`/`⚠`/`✕` + `<cutoff> kHz`, no `PASS`/`FAIL` label or dot, opens inline FR-7 details) before the middle-truncated (`MiddleTruncation`) filename, primary **`🔍 Search`** CTA (accent fill), and an icon-less fixed-width (`74 px`) **`Details`** toggle (expands inline FR-7 File Info & Audio Tech Specs without shifting the `Search` button), plus the **`⚙`** Settings/Sources trigger.
- **Form Fields (All 10 `FR-3` Fields):**
  - **Essential Group (always visible):** `Title`, `Artists`, `Album`, and a single 2-column **`Year` + `Genre`** row on both Desktop (`130 px` Year | `*` Genre) and Android (`Auto` with compact `76 dp` 4-digit `YYYY` Year input + optional `↺` revert | `*` Genre, with full-width Year validation error and Genre autocomplete dropdown rendered beneath the row to save vertical space on phone screens).
  - **Credits & More (expanded by default, collapsible):** `Album Artist`, `Track`, `Lyricist`, `Composer`, `Comments`.
  - **Changed-Field Treatment:** Modified fields show a **`3 px` left accent bar** (`--accent`), a subtle accent dot, and an inline **`↺`** per-field revert button.
  - **Artists Parsed Preview:** Immediately below `Artists`, show read-only `Will save as: [Artist 1] • [Artist 2]` (preserving protected slash-containing tokens like `AC/DC`, `Pop/Rock`, `Hip-Hop/Rap`, `R&B/Soul`).
  - **Inline Validation & Error States:** Validate `Year` inline (`1000–2100`) and `Track` inline (`N` or `N/M` where `1 ≤ N ≤ M`; empty clears the tag cleanly); show an inline missing-file recovery card (`Rescan Folders` / `Remove from Index`) if an indexed file is missing on disk; show an inline tag-read error banner if a corrupt file cannot be parsed.
  - **Inline Autocomplete (`Artists`, `Album Artist`, `Genre`):** Matches the active token after the last `,`, `/`, or `;` against the local library index and completes the segment in place without disturbing earlier tokens.
- **Compact Media Summary Strips:**
  - **Album Art Strip:** Current/staged artwork preview (`AspectFit`, full image in original aspect ratio), `W × H • size • FMT • source`, auto-resize notice if `> 3 MB`, and 1-click **`Find Art`** (`Ctrl+2`) + **`Lightbox`** buttons.
  - **Lyrics Strip:** Status badge (`Time-Synced` / `Regular` / `None`), source + language code (`eng`, `pan`, etc.), snippet preview, and 1-click **`Search`**, **`Edit`**, and **`Sync`** buttons opening the corresponding Sources sub-mode.
- **Inline Collapsible File Details (`FR-7`):** Two-column monospace grid displaying File Name, Full Platform Path, File Size, Format/Container, Last Modified, Bit Rate, Sample Rate, Bit Depth, Channels, Duration, Codec/Encoder, Tag Standard, and an expandable Lyrics preview where **tapping any synced lyric line seeks playback** to that timestamp.

### 4.3 Live Sources Inspector (`Match` | `Art` | `Lyrics`)
Each tab displays a live monospace count badge (e.g., `Match 3`, `Art 5`, `Lyrics 5`). Switching tabs uses `Ctrl+1`, `Ctrl+2`, `Ctrl+3`.

1. **`Match` Tab (`FR-2`):**
   - **Staged Progress Card:** Progress bar + live stage text (`Decoding first 120 s…` → `Generating Chromaprint…` → `Querying AcoustID…` → automatic tag/filename fallback if fingerprint misses or AcoustID key is unset).
   - **Inline Audition Strip:** Compact Play/Pause control inside the Match panel for verifying unknown files while comparing releases.
   - **Candidate Match Cards:** Title, Artist, Album, Year, ISRC (when available), Confidence %, Source, Release Type, and Duration. If `|candidate.duration − local.duration| > 5 s`, highlight duration in **amber (`--warn`)** with delta warning.
   - **Dual Apply Controls:** Card-level **`Apply All`** (or `Ctrl+Enter` for top match) AND per-field **`→`** pull buttons next to Title, Artists, Album, Year, Track, Genre, Lyricist, Composer.
   - **Inline Manual Search:** Collapsible Title / Artist / Album form directly at the top of the Match tab — reachable in 1 click at any time.

2. **`Art` Tab (`FR-4`):**
   - **Quick Source Actions:** **`🔍 Find Art`** (re-query), **`🔗 Paste URL`**, **`📋 Paste Image`** (when clipboard has image data), **`📁 Local`**, **`Keep`**, **`Remove`**.
   - **Streaming Tile Grid:** 2-column tiles rendered incrementally as providers respond (Cover Art Archive, iTunes, Deezer, Discogs, Last.fm). Every tile displays the full artwork in its original aspect ratio (`AspectFit`, no cropping) along with `W × H`, `size • FMT`, and source name. Selected tile gets a `2 px` `--accent` border.
   - **3 MB Auto-Resize Guardrail:** Images `≤ 3 MB` pass through unchanged; any candidate `> 3 MB` displays a concise notice: *"Auto-resized to 1200×1200 (~486 KB) to stay under 3 MB"*.
   - **Full-Screen Swipeable Lightbox:** Triggered via tile `⤢` button or clicking any cover preview. Displays the full image in its original aspect ratio (`AspectFit`, filling available viewport without cropping), supports `←`/`→` keys (Desktop) and swipe (Android), displays full dimensions/size/source, and provides **`Select This Cover`**.

3. **`Lyrics` Tab (`FR-3.1` – `FR-3.3`) — Unified Sub-Modes:**
   Segmented sub-mode bar inside the Lyrics tab: **`Results`** | **`Edit`** | **`Sync`**.
   - **`Results` Sub-Mode:**
     - Filter chips (`All` | `Synced` | `Regular`), **`↻ Refresh`** (bypass 7-day cache), custom **Query** re-search bar, **Keep Existing** button, and a **17-language ISO 639-2 picker** (auto-detecting 10 non-Latin scripts + 6 Latin languages, plus custom embedded code preservation).
     - **Strict Ordering:** **Time-Synced** group first, **Regular** group below.
     - **Duration Tolerance Badges & Suggested Offset Preview:** `≤ 2 s` green (`✓`), `2–5 s` amber (`⚠`), `> 5 s` red (*"timing likely wrong"*), displaying signed duration delta. Time-synced candidates with `|local − candidate| ≥ 0.5 s` expose **`⚡ Preview ±Ns`** (`SuggestedOffsetMs = local − candidate`) to preview the shifted timestamps live with audio without saving (Desktop: inline `Sync` sub-mode → `Apply Offset` → `Save`; Android: `LyricsPreviewModal` with live `Apply/Reset` toggle → `Use (±Ns)` or `⏱ Adjust Sync`).
     - **De-duplication & Partial Handling:** Collapsed duplicates show *"Also found on: …"*; free-tier partial results carry a **`Partial lyrics`** badge, rank last, and are never pre-selected.
     - **Credits Auto-Fill Banner:** When a selected candidate includes Lyricist/Composer credits and those editor fields are empty, show a 1-click suggestion banner (never silently overwriting existing values).
     - **Stale Lyric Replacement Notice:** Display how many existing lyric tags will be replaced on save (*"On save: replaces N existing lyric tags..."*).
     - **Inline Live Preview:** Plays in sync with the audio scrubber — active line bold in `--accent` on `--accent-soft` pill, past lines dimmed (`--text-dim`), auto-centered; manual scroll pauses auto-scroll and shows **`Back to current line`**.
   - **`Edit` Sub-Mode:**
     - Toolbar: **`⏱ Stamp Time`** (inserts current playback `[mm:ss.xx]` on cursor line), **`✨ Normalize LRC`** (folds `[offset:]` and standardizes format), **`Strip Timestamps`**, **`Clear All`** (removes embedded lyrics on save), **`Copy`**, **`Paste`**, **`↺ Revert`**, and **`Live Preview`** toggle.
     - Live line-count stats bar + unfolded `[offset:]` header indicator above a monospace LRC `<textarea>` that preserves caret focus on edit.
     - Supports **Enhanced LRC** (inline word-level `<mm:ss.xx>` timestamps) and **multi-timestamp lines** (`[00:12.00][01:05.00] Chorus`).
   - **`Sync` Sub-Mode:**
     - **Folded Offset Banner:** If source lyrics contained an `[offset:]` header, display *"Applied existing file offset: −300 ms"* (folded into timestamps; `[offset:]` is never written on save).
     - **Upper Area:** Auto-scrolling highlighted lyric list where **tapping any line seeks playback** to its offset-adjusted timestamp and marks it as the alignment target.
     - **Control Dock (Thumb Zone on Android):**
       - **`Now!` Tap-to-Align:** Computes `offset = playback − targetLineTime` (rounded to 10 ms), updates the offset immediately, and **auto-rewinds 2 seconds** while continuing playback.
       - **Offset Slider:** `−3.0 s` to `+3.0 s` in `500 ms` ticks with clear **`Earlier (−)`** / **`Later (+)`** labels (`+ms` = lyrics appear later).
       - **Fine-Tune Row:** **`−100ms`**, custom `ms` numeric input, **`+100ms`**, **`Reset`**, and cumulative **`Apply Offset`** (stages shifted timestamps directly into the active Editor draft and displays a live **`Total shift: ±N ms`** badge without writing to disk, so all edits commit together in one atomic `Save`).
       - Navigating away/cancelling with uncommitted sync changes (or a folded `[offset:]` header) prompts **`Discard Sync Changes?`**.

### 4.4 Sticky Save & Destination Bar (`FR-5` / `FR-6`)
- Displays two monospace path lines:
  - `Current: <full platform path>`
  - `Save to: <full destination folder + resulting filename>` (highlighted in `--accent` whenever filename or folder changes).
- **Destination Pill:** Defaults to **`📁 In-place ▾`**. When Smart Folder Rules match, displays a passive suggestion (e.g., `📁 In-place (✨ Suggest: Rock Classics) ▾`, or `✨ 2 matching folders ▾` when multiple rules match). Clicking opens the preconfigured destination picker.
- **`Save` Button Gating, Active Save Indicator & Granular Read-Only Handling:** Disabled (`opacity: 0.42`, secondary style) when unchanged, read-only blocked, or saving (`CanSaveChanges = HasUnsavedChanges && !IsReadOnlyBlocked && !IsSaving`); switches to primary `--accent` style when at least one metadata field, art, lyrics, or destination changes. While `IsSaving == true` on both **Windows** and **Android**, render an inline accent-tinted loading bar inside the sticky Save bar (`ActivityIndicator` + live stage text, e.g., *"Safe write: writing tags & verifying file integrity…"*), change the button label to **`Saving…`**, and lock the destination pill until the 4-step write completes. Distinguish three read-only states with tailored amber warning banners: (1) read-only source folder, (2) OS `ReadOnly` attribute on the file itself, and (3) read-only destination folder — automatically unblocking `Save` once a writable Destination Folder is chosen.
- **Safety Dialogs & Post-Save Feedback:**
  - Moving to a different folder opens **`Confirm File Move`** showing full `Current` and `Move to` paths (`Move & Save` / `Cancel`).
  - Blank `Title` or `Artists` displays an inline `RenameSkippedHint` (*"Fill both Title and Artists to auto-rename file on save."*) and warns/saves tags without renaming.
  - Safe-write progress toast (*"Safe write: copy → write & verify → replace → cleanup"*) updates the library row in place (matching by `FilePath` or stable SQLite `Id` across renames so the list never jumps to the top) and keeps the saved track selected and visible as long as it still fulfills active search/filter criteria. If the saved track no longer matches active filters, it is removed in place via `Tracks.RemoveAt` (preserving scroll position) and de-selected in the list while its updated details remain visible in the center Editor panel; moving to a destination folder that is not in configured Source Folders appends `(folder not in Source Folders)` to the confirmation toast.

### 4.5 Command Palette (`Ctrl+K`) & Keyboard Shortcuts Matrix

| Shortcut | Action | Scope |
| :--- | :--- | :--- |
| `Ctrl+K` | Open / close Command Palette | Global |
| `Ctrl+F` | Focus Library search input | Global |
| `Ctrl+S` | Save changes (when dirty) | Global |
| `Ctrl+Enter` | Apply top Match candidate to Editor | Global |
| `Ctrl+1` / `Ctrl+2` / `Ctrl+3` | Switch Sources Inspector tab (`Match` / `Art` / `Lyrics`) | Global |
| `Alt+↓` / `Alt+↑` | Select next / previous track in Library | Global |
| `Space` / `Ctrl+P` | Play / Pause audio scrubber | Global (`Space` when not typing) |
| `F5` | Refresh (instant active-track reload + incremental folder rescan) | Global |
| `←` / `→` | Previous / Next cover in Album Art Lightbox | Lightbox open |
| `Esc` | Close active modal, palette, or lightbox | Overlay open |

### 4.6 Overlays & Secondary Screens
- **Settings & Sources (`FR-7` / `FR-8` / `FR-9.4`):** On desktop (`≥ 860 px`, up to `1400 px` max width), `SettingsPage` renders a responsive **two-column layout** (`1.15*` left column for all folder management & smart rules | `0.85*` right column for tagging, online sources/export-import, and About, stacking to a single column below `860 px`) with a full-width status banner above. Contains:
  1. **Sources & API Keys:** Provider list (`AcoustID`, `MusicBrainz`, `LRCLIB`, `Musixmatch`, `Cover Art Archive`, `iTunes Search API`, `Deezer API`, `Discogs`, `Last.fm`) with category, tier, connection status badge, enable/disable toggle, and priority order (`↑`/`↓` or drag).
  2. **Folders & Smart Rules:** Source folders (read/write status + **`↻ Rescan All Folders`**), preconfigured destination folders (shared labels + per-device local paths), and case-insensitive `contains` Smart Folder Rules across **`Genre`, `Artist`, `AlbumArtist`, and `Album`** with per-rule enable/disable toggles.
  3. **Tagging, Naming & Portability:** Configurable Tag Separator (`/`, `,`, `;`), Invalid Filename Chars strategy (`Replace with _`, `Remove`, `Replace with -`), read-only tagging standard specs (`ID3v2.4 UTF-8`, `USLT`, `3 MB ≤1200 px`), and **Export / Import Settings** JSON (with optional AES-256-GCM / PBKDF2-SHA256 passphrase-protected API keys).
- **Unsaved Changes Guard:** Triggered when switching tracks (Desktop), closing the Windows app window (`AppWindow.Closing`), replacing a track via drag-and-drop, or navigating Back (Android) with unsaved edits (`Discard` / `Keep Editing`).

---

## 5. Happy-Path Interaction Budgets & Rebuild Acceptance Checklist

### Target Interaction Budgets (Untagged File → Tagged + Art + Synced Lyrics → Saved)
- **Windows Desktop:** **4 interactions** — `1. Select track` → `2. Click 🔍 Search` (streams Match, Art, Lyrics) → `3. Click Apply All (or Ctrl+Enter) + click Art tile` → `4. Click Save (or Ctrl+S)`.
- **Android:** **5 interactions** — `1. Tap track` → `2. Tap 🔍 Search` (sheet snaps to `half`) → `3. Tap Apply All` → `4. Switch to Art tab & tap cover` → `5. Collapse sheet & tap Save`.

### Rebuild Acceptance Checklist
Any future implementation (`.NET MAUI`, Electron, Flutter, Web, etc.) conforms to this design spec when:
- [ ] Desktop renders the 3-column Workbench (`390 px` Library | `flex-1` Editor | `390 px` Sources) with `Ctrl+K` Command Palette and all shortcuts in Section 4.5.
- [ ] Android renders Library → Full-Screen Editor with the 3-detent peeking bottom `Sources` sheet (`58 dp` / `54%` / `90%`) and hides the sticky Save bar while the soft keyboard is open.
- [ ] Dark and light themes consume the exact semantic tokens from [`docs/design_tokens.json`](design_tokens.json).
- [ ] Selecting a track never triggers online art/metadata network calls; clicking `Search` runs the staged lookup and auto-streams Art + Lyrics only when Match #1 meets the high-confidence gate (`≥ 85%` and `≤ 5 s`), or when the user clicks `Apply All` / `Find Art` / `Search Lyrics`.
- [ ] Match cards support both `Apply All` and per-field `→` cherry-picking; Editor inputs never lose focus during typing or autocomplete.
- [ ] Lyrics `Results`, `Edit`, and `Sync` (including `Now!` + 2 s auto-rewind and folded `[offset:]`) all operate inline inside the Sources Inspector without modal detours.
- [ ] Save bar previews full `Current:` and `Save to:` paths, defaults to `In-place` with passive Smart Folder Rule hints, gates `Save` on dirty state, and requires `Confirm File Move` before moving files.
