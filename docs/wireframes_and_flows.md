# Wireframes & Screen Flows: Music Library Organizer (Android + Windows)

> [!IMPORTANT]
> **Adopted Design Reference (Workbench — Inline Inspector):** InfiniteSky has adopted the **Workbench — Inline Inspector** architecture (Prototype B) as its authoritative UI/UX design for both Windows Desktop (3-column workbench + `Ctrl+K` Command Palette) and Android (Library → Always-Visible Editor + 3-detent peeking bottom `Sources` sheet).
> - **Authoritative Design Specification:** [`docs/design_spec.md`](design_spec.md)
> - **Machine-Readable Design Tokens (W3C DTCG JSON):** [`docs/design_tokens.json`](design_tokens.json)
> - **Interactive Offline Prototype:** [`prototypes/B_workbench.html`](../prototypes/B_workbench.html)
>
> The screen-by-screen ASCII wireframes below remain as detailed component-level reference for individual sub-views (File Details, Manual Search, Lyrics Sync, Settings, Sources & API Keys, Onboarding). Where layout or navigation differs, **`docs/design_spec.md` takes precedence**.

## 1. High-Level Screen Flow (Adopted Workbench Architecture)

```mermaid
flowchart LR
    Onboard["Onboarding & Permissions"] -->|Folders granted| Lib["Library Pane (Desktop) / Screen (Android)"]
    Lib -->|"Select track (local tags only)"| Editor["Always-Visible Editor + Inline Details"]
    Lib -->|Settings / Ctrl+K| Settings["Settings, Folders & Sources Modal"]
    Editor -->|"Click Search"| Sources["Live Sources Inspector (Right Pane / Peeking Sheet)"]
    Sources -->|"Match tab: Apply All (Ctrl+Enter) or per-field →"| Editor
    Sources -->|"Art tab: Pick tile / Lightbox / Paste"| Editor
    Sources -->|"Lyrics tab: Results | Edit | Sync (Now!)"| Editor
    Editor -->|"Save (Ctrl+S)"| SaveCheck{"Move folder / Collision / External Change?"}
    SaveCheck -->|"Confirm Move / Resolved"| Done["4-Step Safe Write + Toast"]
    Done --> Lib
```

---

## 2. Screen-by-Screen Wireframes

### Screen 1: Home / Library Screen
*Goal: Quickly browse selected folders, sort newest additions to the top, or search for an individual MP3/FLAC file.*

```text
+------------------------------------------+
|  [∞] Infinite Sky              [◐A] [⚙]  |
+------------------------------------------+
| [ 🔍 Search path, file, title... ] [📊]      |
+------------------------------------------+
| [📁 All ▾][↕ Date Added ▾][All][MP3][FLAC]|
|   ←→ [Needs Tags][No Art][✕ Fail][⚠ Warn][✓ Pass] |
+------------------------------------------+
| ⚠ Access lost: /SDCard/Unsorted          |
|   [ Re-grant ]  [ Retry ]  [ Remove ]    |
+------------------------------------------+
| 142 files found                          |
|                                          |
|┃+------+  track_01_unknown_long_filename.flac |
|┃|  ?   |  [≋ FLAC 984 kbps] Unknown      [🔍] |
|┃+------+  [✕ 16.2k] [Needs Tags]              |
|-----------------------------------------------|
| +------+  Bohemian Rhapsody - Queen.mp3       |
| | ART  |  [≡ MP3 320 kbps] Queen         [🔍] |
| +------+  [✓ 20.1k] [Synced ♪]                |
|-----------------------------------------------|
| +------+  under_pressure_remastered.flac      |
| | ART  |  [≋ FLAC 1024 kbps] Queen       [🔍] |
| +------+  [✓ 21.8k] [Lyrics]                  |
+------------------------------------------+
```
- **Sort menu:** Defaults to **Date Added (Newest first)** so newly added files appear at the top. Other options: `Date Added (Oldest)`, `File Name (A–Z)`, `Title`, `Artist`, `Date Modified`. Renaming/moving via the app preserves original Date Added.
- **Tap a row:** On **Android**, opens the **Always-Visible Editor + Peeking Bottom `Sources` Sheet** (`EditMetadataPage`) directly (Prototype B 2-screen flow).
- **Tap `[ 🔍 ]`:** Compact `32×30` magnifying glass quick-search button tucked beneath the full-width Row 1 filename (maximizing horizontal space for long filenames on mobile) that opens unified online `Search`. No `⋮` overflow button is shown on Android track cards because Edit (tap card), Search (`[ 🔍 ]`), and Details (`EditMetadataPage` toolbar / quality banner) are already directly accessible.
- **Delete File (Platform-Specific Trigger + Mandatory Confirmation):**
  - **Android:** Swipe any track row **right-to-left** to reveal a red `Delete` swipe action (`SwipeView` `Mode="Reveal"`). Tapping `Delete` opens a permanent-delete confirmation dialog (`Delete File Permanently?` showing filename, folder path, size, and quality badge) before deleting on disk and refreshing MediaStore.
  - **Windows Desktop:** Right-click any Library track row to open a native context menu (`Search Online`, `Show in File Explorer`, `Delete (Move to Recycle Bin)`). Selecting Delete (or triggering it via `Ctrl+K`) opens a confirmation dialog (`Move File to Recycle Bin?`) before moving the file to the Windows Recycle Bin and advancing Editor selection in place.
- **Track row visuals (Polished Card + Variation 7 + Mock 3 Split Hi-Res Cap Pill):** Polished rounded card shell (`12 px` outer padding, `10 px` card padding, `12 px` corner radius, `8 px` card gap) with a **`4 px` left-edge vertical red bar** on **`Fail`** tracks only (fake FLAC / upscaled MP3), `46–48 px` rounded cached album art thumbnail (`9 px` radius; teal-blue gradient `?` fallback when art is missing), full-width Row 1 filename spanning over the Search button, Row 2 dual-zone **Split Hi-Res Cap (`FormatBitratePill`)** **`FLAC | <N> kbps`** / **`MP3 | <N> kbps`** pill (solid violet/slate cap + recessed monospace bitrate zone, live theme-reactive across Light and Dark modes) beside `Artists`, and Row 3 pairing the monospaced cutoff badge (`✓ 21.8k`, `⚠ 18.1k`, `✕ 16.2k`) with metadata completeness pills (`Synced ♪` / `Lyrics`, `Needs Tags`; no `Art ✓` pill since art is visible on the thumbnail).
- **Compact Single-Row Scrollable Filter Strip (Android):** Combines Source (`📁 All ▾`), Subfolder (`📁 Subfolders ▾` or active `<Leaf> ▾` pill, visible when subfolders exist; opens native Material 3 `BottomSheetDialog` Breadcrumb Drill-Down picker with search, track counts, and Zebra + Semantic row tinting; Windows Desktop replaces the inline `<Picker>` with a folder trigger button opening an anchored WinUI 3 `Flyout` with `BreadcrumbBar`, `AutoSuggestBox`, and the same drill-down + clear `✕` UX, plus `Jump to Subfolder…` in `Ctrl+K`), Sort (`↕ Date Added ▾`), Format (`All`, `MP3`, `FLAC`), Library Health (`Needs Tags`, `No Art`, `No Lyrics`, `Unsynced Lyrics`), and Audio Quality (`✕ Fail`, `⚠ Warn`, `✓ Pass`) pills into one horizontally scrollable row so 2–3 additional tracks appear above the fold on phone screens, paired with an icon-only **`📊`** Analyze button beside the search bar (and in the Windows top bar), plus a conditional recent-searches chip strip below the search bar when empty. Active filters use an accent/status border + bold label.
- **Access Lost banner:** Shown only when a granted folder becomes unavailable (revoked Android All Files Access permission or externally deleted/moved folder); its files appear greyed out until restored.

---

### Screen 2: File Details Screen (Single-Screen Overview)
*Goal: Inspect every piece of metadata, file property, and technical audio spec on one scrollable screen.*

```text
+------------------------------------------+
| ←  File Details         [Edit]  [Search]   |
+------------------------------------------+
|           +------------------+           |
|           |    ALBUM ART     |           |
|           |   (1000 × 1000)  |           |
|           +------------------+           |
|       Under Pressure                     |
|       Queen, David Bowie                 |
|    ( 1000×1000 px • JPG • 310 KB )       |
|                                          |
|  [ ▶ ] 01:14 ━━━●━━━━━━━━━━ 04:08        |
+------------------------------------------+
| EMBEDDED METADATA                        |
|  Title:        Under Pressure            |
|  Artists:      Queen / David Bowie       |
|  Album:        Hot Space                 |
|  Album Artist: Queen                     |
|  Year:         1982      Track: 11/11    |
|  Genre:        Rock                      |
|  Lyricist:     Freddie Mercury, ...      |
|  Composer:     Queen, David Bowie        |
|  Comments:     Remastered Edition        |
|  Lyrics:       [Time-Synced]   [Expand v]|
+------------------------------------------+
| FILE INFORMATION                         |
|  File Name:    Under Pressure - Queen,   |
|                David Bowie.flac          |
|  Folder:       /Music/Rock Classics      |
|  File Size:    28.4 MB                   |
|  Format:       FLAC (Vorbis Comments)    |
|  Modified:     2026-12-08 16:10          |
+------------------------------------------+
| AUDIO TECHNICAL DETAILS & FORENSIC QUALITY |
|  Verdict:      [✕ FAIL] Likely ~128k MP3   |
|  Spectrum:     [ 0–22 kHz Chart | 16.2k ]  |
|  Reason:       Hard brickwall @ 16.2 kHz   |
|  Bit Rate:     984 kbps              [📊]  |
|  Sample Rate:  44.1 kHz   Bit Depth: 16  |
|  Channels:     Stereo     Duration: 4:08 |
|  Encoder:      libFLAC 1.4.3             |
|  Embedded Art: 1000×1000 px • JPG • 310KB|
+------------------------------------------+
```
- Tapping the **Album Art** opens a full-screen zoomable preview with dimensions and file size.
- Expanding **Lyrics** displays the full lyrics; if **Time-Synced**, playing the scrubber highlights the active line.

---

### Screen 3: Track Identification Flow (Bottom Sheet / Modal)
*Goal: Frictionless lookup — fingerprint first, auto-fallback to tags, and always-accessible manual search.*

#### State A: Fingerprinting / Auto-Fallback Progress
```text
+------------------------------------------+
|  Identify Track                      [✕] |
+------------------------------------------+
|  File: track_01_unknown.flac             |
|                                          |
|  ( ⟳ ) Generating audio fingerprint...   |
|        Querying AcoustID & online sources|
|                                          |
|  [ Skip to Manual Search ]               |
+------------------------------------------+
```
*(If fingerprint returns no match, status smoothly transitions to: "No fingerprint match — searching using existing tags..." and if still empty, opens State C automatically.)*

#### State B: Candidate Match Picker
```text
+------------------------------------------+
| ←  Select Match (4 found)   [Manual 🔍]  |
+------------------------------------------+
|  [ ▶ ] track_01_unknown.flac • 04:08     |
+------------------------------------------+
|  Matched via: Audio Fingerprint (98%)    |
|  Local file duration: 04:08              |
|                                          |
| +--------------------------------------+ |
| | ● Under Pressure                     | |
| |   Queen, David Bowie                 | |
| |   Album: Hot Space (1982) • 04:08 ✓  | |
| +--------------------------------------+ |
| | ○ Under Pressure (Live)              | |
| |   Queen • Live Magic (1986)          | |
| |   ⚠ 03:54 (-14s duration mismatch)   | |
| +--------------------------------------+ |
| | ○ Under Pressure (2011 Remaster)     | |
| |   Queen • Greatest Hits II • 04:08 ✓ | |
| +--------------------------------------+ |
|                                          |
|       [ Load Selected Metadata ]         |
+------------------------------------------+
```

#### State C: Manual Search Form
```text
+------------------------------------------+
| ←  Manual Search                     [✕] |
+------------------------------------------+
|  Title:  [ Under Pressure              ] |
|  Artist: [ Queen                       ] |
|  Album:  [ Hot Space (optional)        ] |
|  Sources: MusicBrainz, Deezer, iTunes    |
|                                          |
|            [ Search Online ]             |
+------------------------------------------+
```

---

### Screen 4: Metadata Preview & Edit Screen
*Goal: Review fetched data, pick the best album art by resolution, verify with audio playback, edit any field, choose save destination, and confirm exact filename.*

```text
+------------------------------------------+
| ←  Under Pressure          [◐A] [💾 Save]|
|    Unsaved: Metadata, Art                |
+------------------------------------------+
| [STICKY] [ ▶ ] 00:42 ━━●━━━━━━ 04:08 (♪) |
+------------------------------------------+
| ALBUM ART (4 found online)               |
| [🔍 Find Art] [+ Gallery] [🔗 Paste URL] |
| [📋 Paste Image*]  (*when clipboard has) |
| +----------+ +----------+ +----------+   |
| | [✓]   ⤢  | |       ⤢  | |       ⤢  |   |
| |   ART    | |   ART    | |   ART    |   |
| | 3000×3000| | 1000×1000| | 1000×1000|   |
| | 6.2MB PNG| | 380KB JPG| | 410KB JPG|   |
| | CAA      | | Deezer   | | iTunes   |   |
| +----------+ +----------+ +----------+   |
| ℹ Exceeds 3 MB — will auto-resize to     |
|   1200×1200 (~480 KB) before saving.     |
|   ( ) Keep existing  ( ) Remove art      |
+------------------------------------------+
| ESSENTIAL FIELDS  (• = changed, ↺ = undo)|
| • Title:        [ Under Pressure   ] [↺] |
| • Artists:      [ Queen/Dav|       ] [↺] |
|                 +----------------------+ |
|                 | David Bowie (cached) | |
|                 | David Gilmour        | |
|                 +----------------------+ |
|   Will save as: [Queen] • [David Bowie]  |
|                 (Separators: / , or ;)   |
| • Album:        [ Hot Space        ] [↺] |
|   Year: [ 1982 ] • Genre: [ Rock   ] [↺] |
|                    (Auto-suggests)       |
+------------------------------------------+
| CREDITS & MORE (3 changed)      [Collapse ▲]|
| • Album Artist: [ Queen            ] [↺] |
|   Track:        [ 11               ]     |
| • Lyricist:     [ Freddie Mercury  ] [↺] |
| • Composer:     [ Queen, David...  ] [↺] |
|   Comments:     [                      ] |
+------------------------------------------+
| LYRICS  [● Time-Synced (USLT)]            |
|  [ 🔍 Search / Choose (5) ] [ ⏱ Sync ]   |
| +--------------------------------------+ |
| | [00:28.40] Pressure pushing down...  | |
| | [00:31.90] Pressing down on me...    | |
| | (Tap to edit or switch lyric source) | |
| +--------------------------------------+ |
+==========================================+
| [SLIM DESTINATION BAR]                   |
| 📁 [✨ Rock Classics ▾] Save to: .../U.. |
+==========================================+
```
- **Always-Visible Top Bar Save & Theme Toggle (Android):** The custom Editor top bar (`Shell.NavBarIsVisible="False"`) pins Back (`←`), track title + live unsaved-category subtitle (`Unsaved: Metadata, Art, Lyrics`) or artist name when clean, the cycling **Light / Dark / System** button (`ThemeCycleButton`, `L`/`D`/`A` badge), and the **`Save`** pill (`CanSaveChanges == true` switches it from dimmed secondary to primary teal; while saving, displays **`Saving…`** plus a slim save-progress strip directly below the top bar). Because the top bar sits outside `RootOverlayGrid`, both **Save** and **Theme** remain visible even when the Android soft keyboard is open or the `Sources` bottom sheet is expanded to 54% or 90%. The slim bottom bar houses a **`36 dp`** destination pill (`📁 In-place ▾` or `✨ Rock Classics ▾`) and `Save to:` path and still auto-hides while the soft keyboard is open.
- **Android Material 3 Outlined Editor Layout (Mock 2, Preserving Field Order):** Android `EditMetadataPage` eliminates nested outer form cards, section separator headers, and the collapsible `Credits & More` wrapper in favor of: (1) a full-bleed blurred-backdrop hero album art banner (`70%` screen width, proportional square height clamped `180–340 dp`, bottom-left `W×H • size • FMT` pill, bottom-right `⤢` Lightbox button — no `Find Art` button); (2) a **strictly 2-row file summary strip** (`FileName` on Row 1; clickable `FLAC 984k 28.4MB ✓21.8k` jumping to & auto-expanding **File Details & Spectrum**, clickable `Time-Synced ♪` / `Regular Lyrics` / `No Lyrics` pill jumping to **Lyrics**, and icon-only `28×28` primary `Search` button on Row 2); (3) **native Material 3 Outlined `TextInputLayout` (`OutlinedBox.Dense`) fields** (`OutlinedTextFieldView` + `GenreAutoCompleteView` with `UseOutlinedBox="True"`, permanently notched top-border labels via `ExpandedHintEnabled = false`, **zero placeholder text**, `8 dp` corner radius, `1 dp` resting stroke / `2 dp` teal focus stroke, soft teal tint + teal label/stroke + overlaid `↺` revert when modified, and rounded `Lyrics` card) in exact order: **1. Title · 2. Artists · 3. Album · 4. Genre · 5. Album Artist · 6. Lyricist & Composer · 7. Year & Track / Total · 8. Lyrics · 9. Comments · expandable File Details & Spectrum Analysis**; (4) a flat docked mini-player (`AudioScrubberView` `IsFlatDocked="True"`, no `-5s`/`+5s`, no search icon); and (5) a **`58 dp`** collapsed peeking `Sources` sheet with 3 equal **`36 dp`** `Match`/`Art`/`Lyrics` buttons (no 4th toggle button; neutral when collapsed, active tab highlights in teal with `▾` when open; tap active tab again, tap the dimmed backdrop scrim, swipe the grabber handle, or press Back to collapse).
- **Unsaved Changes Guard:** Pressing Back (`←`) after making edits prompts `Discard unsaved changes?` (`[Keep Editing]` / `[Discard]`).
- **Desktop Essential Fields vs. Collapsible Credits & More:** Keeps the top of the Desktop editor focused on core tags (`Title`, `Artists`, `Album`, and a compact side-by-side **`Year` + `Genre`** row — `130 px` Year input beside `*` flex Genre input); `Credits & More` (`Album Artist`, `Track`, `Lyricist`, `Composer`, `Comments`) starts **expanded by default** and remains collapsible.
- **Album Art Previews & Full-Screen Lightbox (`⤢`):** All album art previews (art tile grid, Editor header/summary previews, File Details hero art, and the swipeable full-screen lightbox) display the **full image in its original aspect ratio** (`AspectFit`, no cropping). Tapping `⤢` or clicking the cover preview opens the full-screen lightbox supporting pinch-to-zoom (`1×–5×`), drag-to-pan when zoomed, double-tap zoom/reset (`2.5×` ↔ `1×`), and a top-bar zoom-level reset pill (`N.N×`), along with full visual clarity, dimensions, file size, source, and `[Select This Cover]`.
- **Per-field Revert (`↺`):** Any field modified from the file's original tags shows a `↺` button to restore its original value with a single tap.
- **Parsed Artists Preview:** Read-only preview (`Will save as: [Queen] • [David Bowie]`) right below the Artists input so accidental separator splits are caught before saving.
- **3 MB Album Art Auto-Resize Notice:** Any selected artwork over 3 MB shows an inline notice confirming it will be automatically resized (≤ 1200 px width, proportional height) to stay under 3 MB before saving.
- **Smart Folder Rule Suggestion:** If a Smart Folder Rule matches (e.g., `Genre = Rock`), the destination pill pre-suggests that folder with a `✨` badge (tap the pill to switch back to In-place or another folder).
- **Artists & Album Artist Auto-Suggest + Native Genre AutoComplete:** `Artists` and `Album Artist` use plain text inputs separated by `/`, `,`, or `;` with inline segment autocomplete from the local library cache. **`Genre`** uses the 100% native `GenreAutoCompleteView` (`AutoSuggestBox` on Windows, `AppCompatMultiAutoCompleteTextView` + `ListPopupWindow` on Android): opens a floating cached-genre dropdown (library genres by frequency + built-in standard genres) on focus or chevron tap with zero `ScrollView` reflow, filters instantaneously in memory (`GenreSuggestionFilter`) on the active segment after `/`, `,`, or `;`, and lets users type free text directly without an extra `+ Add` step. When saving, the app writes MP3 tags using the configured separator (default `/`), writes multiple Vorbis tags in FLAC, and always joins multiple artists with `, ` for the filename.
- **Lyrics `[🔍 Search / Choose]` & `[⏱ Sync]` buttons:** Opens **Screen 5 (Lyrics Search / Select / Edit)** to compare multi-source results (time-synced first, regular below) or edit the text directly; `[⏱ Sync]` jumps to **Screen 6 (Lyrics Sync Adjustment)** when time-synced lyrics are active.
- **Sticky Audio Scrubber:** Pinned at the top of the Edit screen while scrolling through metadata and lyrics.

---

### Screen 5: Lyrics Search, Select & Edit Screen
*Goal: Search lyrics across multiple sources, browse all results (Time-Synced first, Regular below), preview & pick a version, and edit text or jump to sync adjustment.*

#### Tab 1: Search & Select Results
```text
+------------------------------------------+
| ←  Lyrics                   [Use Lyrics] |
+------------------------------------------+
| [STICKY] [ ▶ ] 00:42 ━━●━━━━━━ 04:08 (♪) |
+------------------------------------------+
|  [ Search & Select (5) ] | [ Edit Text ] |
+------------------------------------------+
|  Query: [ Under Pressure - Queen   ] [🔍]|
|  Using final metadata • Local: 04:08     |
|  Cached (2d ago)          [ ↻ Refresh ]  |
|  Sources: LRCLIB • Musixmatch            |
+------------------------------------------+
| TIME-SYNCED LYRICS (2)                   |
| +--------------------------------------+ |
| | ● [Time-Synced]  LRCLIB    04:08 ✓   | |
| |   ★ Best match (pre-selected)        | |
| |   Under Pressure — Queen, David Bowie| |
| |   Also found on: Source C            | |
| |   [00:28.40] Pressure pushing down...| |
| |   [00:31.90] Pressing down on me...  | |
| |              [ Preview ] [ ⏱ Sync ]  | |
| +--------------------------------------+ |
| | ○ [Time-Synced]  Source B  🔴 06:12  | |
| |   Under Pressure (Extended) — Queen  | |
| |   +2m 04s vs local: timing likely    | |
| |   wrong                              | |
| |   [00:27.90] Pressure pushing down...| |
| |                          [ Preview ] | |
| +--------------------------------------+ |
|                                          |
| REGULAR LYRICS (2)                       |
| +--------------------------------------+ |
| | ○ [Regular]      LRCLIB    04:08 ✓   | |
| |   Under Pressure — Queen, David Bowie| |
| |   Pressure pushing down on me...     | |
| |                          [ Preview ] | |
| +--------------------------------------+ |
| | ○ [Regular] [Partial] Musixmatch     | |
| |   Under Pressure — Queen (Free tier) | |
| |   Pressure pushing down on me...     | |
| |                          [ Preview ] | |
| +--------------------------------------+ |
| | ○ [Keep Existing Embedded Lyrics]    | |
| +--------------------------------------+ |
+------------------------------------------+
```

#### Tab 2: Edit Selected Lyrics
```text
+------------------------------------------+
| ←  Lyrics                   [Use Lyrics] |
+------------------------------------------+
| [STICKY] [ ▶ ] 00:42 ━━●━━━━━━ 04:08 (♪) |
+------------------------------------------+
|  [ Search & Select (5) ] | [●Edit Text ] |
+------------------------------------------+
|  Type: [● Time-Synced]    [ ⏱ Adjust Sync]|
|  Source: LRCLIB           [ Clear All ]  |
|  Language: [ eng ▼ ] (auto-detected)     |
| +--------------------------------------+ |
| | [00:28.40] Pressure pushing down on  | |
| |            me                        | |
| | [00:31.90] Pressing down on you      | |
| | [00:35.10] No man ask for            | |
| | [00:39.00] Under pressure            | |
| | ...                                  | |
| |                                      | |
| +--------------------------------------+ |
|  ℹ On save: replaces 2 existing lyric    |
|    tags (USLT ×2) with this version.     |
|            [ Use These Lyrics ]          |
+------------------------------------------+
```
- **Query from Final Metadata:** The search box is pre-filled from the *final edited* Title and primary Artist (not the raw filename). The app automatically retries with normalized fallbacks (strips `(feat. …)`, `- Remastered YYYY`, `(Live)`, etc.) and passes MBID/ISRC to providers that support it.
- **Duration Tolerance Bands & Suggested Offset Preview:** Each result shows its signed duration difference vs. the local file: **≤ 2 s ✓ green**, **2–5 s ⚠ amber**, **> 5 s 🔴 "timing likely wrong"** (still selectable, ranked lower). Any time-synced candidate with `|localDuration − candidateDuration| ≥ 0.5 s` displays a **`⚡ Preview ±Ns`** button (`SuggestedOffsetMs = localDuration − candidateDuration`) that opens live audio-synced preview with the suggested offset pre-applied **without saving** (Android: `LyricsPreviewModal` with `Use (±Ns)` / `↺ Reset (0s)` / `⏱ Adjust Sync`; Windows Desktop: inline Sources Inspector `Sync` sub-mode with `Apply Offset` to stage for `Save`).
- **De-duplication:** Identical lyrics from multiple providers collapse into one card with an **"Also found on: …"** line.
- **Ranking & Pre-selection:** Within each group, results are ranked by duration difference → title/artist match → completeness (line count, coverage of track length) → source reliability. The best synced match is pre-selected (marked ★) but never saved until the user confirms.
- **Language Code:** The lyrics language (ISO 639-2, e.g., `eng`, `hin`, `pan`, `jpn`) is auto-detected and editable; it is written to the `USLT` language field.
- **Stale Lyrics Cleanup Notice:** If the file already contains lyric tags, the Edit tab tells the user how many will be replaced on save.
- **Strict Ordering:** Results are always grouped with **Time-Synced Lyrics** at the top and **Regular Lyrics** below, across all queried providers.
#### Modal: Lyrics Preview (Active Line Highlight Treatment)
```text
+------------------------------------------+
|  Preview: LRCLIB (Time-Synced)       [✕] |
+------------------------------------------+
|  [ ▶ ] 00:32.4 ━━━●━━━━━━━━━━ 04:08      |
+------------------------------------------+
|  (dimmed)  00:28.4  Pressure pushing     |
|                     down on me           |
|                                          |
|  ╔════════════════════════════════════╗  |
|  ║ 00:31.9  PRESSING DOWN ON YOU      ║  |
|  ║ (Bold • Accent color • Soft pill)  ║  |
|  ╚════════════════════════════════════╝  |
|                                          |
|  (normal)  00:35.1  No man ask for       |
|  (normal)  00:39.0  Under pressure       |
|                                          |
|  (Tap any line to seek audio there)      |
|             [ ↓ Back to current line ]   |
+------------------------------------------+
|      [ ⏱ Adjust Sync ]  [ Select This ]  |
+------------------------------------------+
```
- **Basic Active Line Highlight & Live Suggested-Offset Preview:** Active line renders bold in the theme accent color with a crisp left accent indicator bar on a subtle rounded background pill inside a centered `≤760 px` reading column; past lines are dimmed; upcoming lines are normal text; auto-scroll keeps the active line centered (pauses on manual scroll with a `Back to current line` chip). When the candidate has a duration difference (`≥ 0.5 s`), an inline Suggested Offset Preview bar lets the user toggle `⚡ Apply ±Ns Preview` / `↺ Reset (0s)` live without saving, commit the shifted lyrics into the draft via `Use (±Ns)`, or pass the previewed offset into `⏱ Adjust Sync`. Header displays track subtitle, line count, duration, language, and a `📋 Copy` action; `-5s / ▶ / +5s` transport and `Space` / `Esc` desktop shortcuts make auditioning effortless.
- **Shared Sticky Confirmation Bar, Candidate Actions & Touch Targets (Screen 5):** Every candidate card exposes a dedicated bottom action row with touch-friendly `40 dp` buttons: **`Select` / `✓ Selected`** (highlights in accent color when active), **`👁 Preview`** (opens `LyricsPreviewModal`; for time-synced candidates, also applies/selects the candidate in the draft and starts playback automatically), optional **`⚡ Preview ±Ns`** (unchanged unstaged suggested-offset preview), and **`⏱ Sync`** (for time-synced results). On Windows Desktop (`Lyrics → Results`), every time-synced candidate card shows **`▶ Preview`** (applies the lyric to the file draft, starts playback, and switches to the scrolling inline `Sync` view) alongside any optional **`⚡ Preview ±Ns`** button (unchanged unstaged suggested-offset preview). Search (`🔍 Search`, `↻ Refresh`), filter chips (`All`, `Synced`, `Regular`), transport (`-5s / ▶ / +5s`), Edit utilities, and sticky bottom bar buttons use `36–42 dp` minimum heights for comfortable mobile tapping. A sticky bottom bar across both `Search & Select` and `Edit Text` shows the live selection summary (`Provider • Type • Lines • Lang`) with `Cancel` and `Use Selected Lyrics` for 1-click confirmation.
- **Edit Text Power Utilities:** Includes live line/timestamp metrics, `👁 Live Preview` for edited text, `⏱ Stamp Current Time` (inserts `[mm:ss.xx]` at cursor), `✨ Normalize LRC` (with an inline warning chip when an unfolded `[offset:]` header is detected), `Strip Timestamps`, `📋 Copy`, `📥 Paste`, and `↺ Revert`.
- **7-Day Cache & Refresh:** Non-empty results are cached locally per track for 7 days; tapping `[↻ Refresh]` bypasses the cache.
- **Credits Auto-Fill:** If the selected lyrics provider returns writer credits and `Lyricist`/`Composer` are empty on Screen 4, they are suggested automatically (marked `•` with Revert `↺`).
- **Inline Preview:** Tapping `[👁 Preview]` opens the full lyric preview modal above.
- **Seamless Edit & Sync Handoff:** Picking a result loads it into the **Edit Text** tab for manual tweaks, and if it is time-synced, `[⏱ Adjust Sync]` opens **Screen 6** directly.

---

### Screen 6: Lyrics Sync Adjustment Screen
*Goal: Fine-tune time-synced lyrics offset (-3.0s to +3.0s slider in 500 ms steps, ±100 ms nudge buttons, custom ms input, or one-tap `Now!` alignment) and preview sync live with audio playback.*

```text
+----------------------------------------------------------------------+
| ←  Adjust Lyric Sync                                  [Save to File] |
+----------------------------------------------------------------------+
| +------------------------------------+ +---------------------------+ |
| | LIVE SYNCED PREVIEW    Tap line... | | Under Pressure — Queen    | |
| | (dimmed) 00:28.9 Pressure pushing  | | [-5s][▶][+5s] 00:31/04:08 | |
| | ╔════════════════════════════════╗ | | ━━━━━●─────────────────── | |
| | ║ 00:32.4 PRESSING DOWN ON YOU 🎯║ | | ───────────────────────── | |
| | ╚════════════════════════════════╝ | | ONE-TAP ALIGN  Line 1 @.. | |
| | (normal) 00:35.6 No man ask for    | | [⚡ Now! Tap when vocal..] | |
| | (normal) 00:39.1 Under pressure    | | ───────────────────────── | |
| | (normal) 00:43.2 That burns a...   | | SYNC OFFSET       [Reset] | |
| | (normal) 00:47.0 Splits a family.. | | +500 ms (Later)           | |
| | (normal) 00:51.4 Puts people on... | | [-100ms][ +500 ]ms[+100ms]| |
| | (normal) 00:55.0 Chipping around.. | | Earlier (-)     Later (+) | |
| | (normal) 00:59.2 Kick my brains..  | | ──|──|──|═●═|──|──|───── | |
| |                                    | | -3.0 -2 -1 0 +1 +2 +3.0s  | |
| |                                    | | ───────────────────────── | |
| |                                    | | [Cancel][Apply][Save File]| |
| +------------------------------------+ +---------------------------+ |
+----------------------------------------------------------------------+
```
- **Full-Height Two-Column Layout:** On desktop/wide windows (`≥ 860 px`), a full-width two-column workspace (`*, 420 px`) gives the **Live Synced Lyrics Preview** (left column) 100% of the window height from top to bottom, while the right column (`420 px`) houses the track header, audio transport (`[-5s] [▶] [+5s]`, timestamp, scrubber), One-Tap Align (`⚡ Now!`), Sync Offset (`-100ms`, custom `ms`, `+100ms`, `Reset`, `-3.0s..+3.0s` slider), and `Cancel` / `Apply Preview` / `Save to File` pinned edge-to-edge at the bottom (zero empty side slabs). Below `860 px` (phones/narrow windows), the workspace automatically stacks vertically into lyrics preview (`*`) above the controls card (`Auto`). Non-zero `[offset:]` headers show an info banner; `[offset:0]` headers are folded silently without clutter.
- **Tap a Line to Seek & `[-5s]` / `[+5s]` Skip:** Tapping any lyric line jumps playback to that line's (offset-adjusted) timestamp, and `[-5s]` / `[+5s]` buttons let you quickly reposition around vocal entrances.
- **Tap to Align (`Now!`) + 2s Auto-Rewind:** Play the track and press **`Now!`** the moment the target vocal line begins (defaults to line 1; tap another line to change target). The app calculates `offset = playback position − line timestamp`, sets the slider/ms box automatically, and **rewinds 2 seconds while continuing playback** so you immediately hear whether the sync landed cleanly.
- **Offset Direction:** A `+N ms` offset adds N ms to every timestamp, so lyrics appear **later**; a `-N ms` offset makes them appear **earlier**.
- **Existing `[offset:]` Header:** When lyrics are loaded, any `[offset:]` header is folded into the timestamps and removed, and the screen shows the amount applied (e.g., *"Applied existing file offset: -300 ms"*). This prevents players from applying the offset twice.
- **Discrete Slider Ticks:** Snapped positions from `-3.0s` to `+3.0s` in `500 ms` increments (`-3.0s, -2.5s, ..., 0.0s, ..., +2.5s, +3.0s`).
- **Fine-Tune & Custom Input:** `[-100ms]` / `[+100ms]` nudge buttons beside the editable millisecond box allow precise fine-tuning or entering any custom offset in milliseconds (even beyond ±3000 ms).
- **Live Feedback:** Adjusting the slider, nudge buttons, or custom `ms` input immediately updates the displayed timestamps and shifts the highlighted lyric line during active playback—no need to restart the song.
- **Clamping:** If a negative offset pushes an early lyric line below `00:00.00`, it is clamped to `00:00.00`.
- **Apply Preview (Stay on Sync) & Apply to Editor (Single Atomic Save):** Tapping **Apply Preview** commits the current offset cumulatively into the live preview timestamps (resetting the relative slider to `0 ms` while showing a **`Total shift: ±N ms`** badge) without writing to disk. Tapping **`Apply to Editor`** (or **`Apply Offset`** in the inline Workbench Sync sub-mode) stages the shifted LRC timestamps and ISO 639-2 language code into the active Editor draft so metadata, art, lyrics, rename, and move all commit together in **one atomic 4-step Safe Write** when the user clicks **`Save`**. Pressing **Back** while uncommitted sync edits exist prompts `"Discard Sync Changes?"` before leaving.

---

### Screen 7: Settings & Folder Manager
*Goal: Manage source folders, destination folders, smart rules, tagging defaults, online sources, and app info with full-width space utilization on desktop.*

- **Responsive Two-Column Desktop Layout (`≥ 860 px`, max width `1400 px`):** Full-width Status Feedback Banner at top (when active), followed by a two-column grid (`1.15*` | `0.85*`, `18 px` column gap):
  - **Left Column (Folders & Smart Rules):** `SOURCE FOLDERS (SCAN FOR MP3 / FLAC)`, `PRECONFIGURED DESTINATION FOLDERS`, and `SMART FOLDER RULES (AUTO-SUGGEST MOVE)`.
  - **Right Column (Appearance, General, Sources & About):** `APPEARANCE` (`System` | `Light` | `Dark` theme selector), `TAGGING & NAMING`, `ONLINE SOURCES & MULTI-DEVICE`, and `ABOUT`.
- **Compact / Mobile Layout (`< 860 px`):** Automatically stacks the Left Column above the Right Column in a single full-width scrollable column (`14 px` horizontal padding).

```text
+---------------------------------------------------------------------------------+
| ←  Settings & Folders                                                           |
+---------------------------------------------------------------------------------+
| [ Status Feedback Banner (full width when scanning / reporting status) ]        |
+-----------------------------------------+---------------------------------------+
| SOURCE FOLDERS (Scan for MP3 / FLAC)    | APPEARANCE                            |
|  📁 C:\Music\Downloads            [ ✕ ] |  Theme:  [ System ] [ Light ] [ Dark ]|
|     Can read ✓ • Can write ✓            |                                       |
|  📁 D:\Unsorted Audio             [ ✕ ] | TAGGING & NAMING                      |
|     Can read ✓ • Read-only ⚠            |  Tag Separator:          [ /      v ] |
|  [ + Add Source Folder ] [ ↻ Rescan ]   |  MP3 Tag Version:     ID3v2.4 (UTF-8) |
|                                         |  MP3 Lyrics Frame:               USLT |
| PRECONFIGURED DESTINATION FOLDERS       |  Album Art Max Size: 3 MB (≤1200px w) |
|  📁 Rock Classics (/Music/Rock) [↑][↓][✕]|  Invalid Filename Chars: [Rep w/_ v ] |
|  📁 Jazz          (/Music/Jazz) [↑][↓][✕]|                                       |
|  [ + Add Destination Folder ]           | ONLINE SOURCES & MULTI-DEVICE         |
|                                         |  [ 🔑 Sources & API Keys ]            |
| SMART FOLDER RULES (Auto-Suggest Move)  |  [ Export Settings JSON ]             |
|  Genre contains Rock → Rock...    [ ✕ ] |  [ Import Settings JSON ]             |
|  [ + Add Smart Rule ]                   |                                       |
|                                         | ABOUT                                 |
|                                         |  App Version:        v1.0.N (Build N) |
|                                         |  Built:            MMM dd, yyyy HH:mm |
+-----------------------------------------+---------------------------------------+
```

---

### Screen 8: Sources & API Keys Management
*Goal: Manage free and paid metadata, fingerprinting, lyrics, and album art providers, configure API keys securely, test connections, and set provider priority.*

#### Screen 8A: Providers List
```text
+------------------------------------------+
| ←  Sources & API Keys                    |
+------------------------------------------+
| FINGERPRINTING & METADATA                |
|  AcoustID            [Free key]   [ON ]  |
|  ✓ Connected                         [>] |
|------------------------------------------|
|  MusicBrainz         [Free]       [ON ]  |
|  User-Agent email: set ✓             [>] |
|------------------------------------------|
|  Discogs             [Free key]   [OFF]  |
|  Key not set                         [>] |
|------------------------------------------|
|  Last.fm             [Free key]   [OFF]  |
|  Key not set                         [>] |
+------------------------------------------+
| LYRICS (Drag ☰ to set priority)          |
|  ☰ LRCLIB            [Free]       [ON ]  |
|    No key needed                     [>] |
|------------------------------------------|
|  ☰ Musixmatch        [Free/Paid]  [ON ]  |
|    ⚠ Key required — tap to add       [>] |
+------------------------------------------+
| ALBUM ART (Drag ☰ to set priority)       |
|  ☰ Cover Art Archive [Free]       [ON ]  |
|  ☰ Deezer API        [Free]       [ON ]  |
|  ☰ iTunes Search API [Free]       [ON ]  |
+------------------------------------------+
```

#### Screen 8B: Provider Detail / API Key Entry
```text
+------------------------------------------+
| ←  Musixmatch                            |
+------------------------------------------+
|  Used for: Lyrics & writer credits       |
|  Tier:     Free (partial lyrics) / Paid  |
|                                          |
|  Enable provider                  [ ON ] |
+------------------------------------------+
|  API KEY                                 |
|  [ •••••••••••••••••••••••• ] [👁] [📋]  |
|  Stored securely in system keystore.     |
|                                          |
|  [ 🔗 Get a Musixmatch API key ↗ ]       |
+------------------------------------------+
|  Note: Free tier returns partial lyrics  |
|  (labeled "Partial" and ranked last).    |
|  Paid tier returns full & synced lyrics. |
+------------------------------------------+
|  Status: ✓ Connected (Verified just now) |
|                                          |
|  [ Test Connection ]    [ Save Key ]     |
|            [ Remove Key ]                |
+------------------------------------------+
```

---

### Screen 9: Onboarding & Platform-Specific Permissions (Android + Windows)
*Goal: Guide users cleanly through granting local storage read/write access on Android (All Files Access, personal sideloaded build) and Windows, and recover gracefully if access is lost.*

#### Screen 9A: Android Permission Setup (All Files Access — Local Storage)
```text
+------------------------------------------+
|  Step 2 of 3 • Storage Access (Android)  |
+------------------------------------------+
|          📁 Grant All Files Access       |
|                                          |
|  To read, edit tags, rename, and move    |
|  MP3 and FLAC files directly on local    |
|  storage, enable "All files access" for  |
|  Music Organizer in Android Settings.    |
|                                          |
|  Status: [ ⚠ Not granted yet ]           |
|      [ Open Android Settings → ]         |
+------------------------------------------+
|  SELECT LOCAL MUSIC FOLDERS              |
|  (Enabled once All Files Access is ON)   |
|  📁 /storage/emulated/0/Music            |
|     Can read ✓ • Can write ✓        [✕]  |
|  [ + Add Local Folder ]                  |
|                                          |
|             [ Continue → ]               |
+------------------------------------------+
```
- **Android Folder Selection Sheet (`Select Folder`):** Tapping **`+ Add Local Music Folder`** (Onboarding), **`Add Source Folder`** (Home/Settings), or **`+ Add Destination Folder`** (Settings) on Android opens a **`Select Folder`** action sheet with **`Browse Folders (System Picker)`**, **`Downloads (Quick Add)`** (selects `/storage/emulated/0/Download` directly, bypassing Android 11+ SAF's disabled *"Use this folder"* button on root `Download`), and **`Enter Folder Path Manually…`** (validates that the path exists on disk with retry on typo).

#### Screen 9B: Windows Folder Access & Permission Recovery (Local Disk)
```text
+------------------------------------------+
|  Step 2 of 3 • Folder Access (Windows)   |
+------------------------------------------+
|  [ + Add Local Music Folder ]            |
|                                          |
|  📁 C:\Users\You\Music                   |
|     Can read ✓ • Can write ✓        [✕]  |
|                                          |
|  📁 D:\Music\FLAC_Archive                |
|     Can read ✓ • Read-only ⚠        [✕]  |
|     (Browsing enabled; saving disabled)  |
+------------------------------------------+
|  WINDOWS ACCESS TROUBLESHOOTING          |
|  (Shown only if a write/read fails)      |
|                                          |
|  ⚠ Controlled Folder Access Blocked      |
|  Windows Security blocked saving to      |
|  this folder. Allow "Music Organizer"    |
|  in Windows Security → Ransomware        |
|  protection.        [ Open Guide ] [Retry]|
+------------------------------------------+
```

---

### Screen 10: Windows Desktop Main Window (3-Column Workbench — Prototype B)
*Goal: High-efficiency, zero-modal 3-column pro workbench (`390 px` Library | `flex-1` Always-Visible Editor | `390 px` Live Sources Inspector) with `Ctrl+K` Command Palette, Dark/Light toggle, drag-and-drop, and full keyboard navigation.*

```text
+---------------------------------------------------------------------------------------------------+
| [∞] InfiniteSky    [ ⌘ Command Palette...  Ctrl+K ]  [↻ Refresh][📊][+ Folder][☀ Light][🔑][⚙]    |
+----------------------+-----------------------------------------+----------------------------------+
| LIBRARY (390 px)     | ALWAYS-VISIBLE EDITOR (flex-1)          | SOURCES INSPECTOR (390 px)       |
| [Search... (Ctrl+F)] | [▶][-5s][+5s] 01:14 ━━●━━━━━ 04:08      | [Match (3)] [Art (5)] [Lyrics(5)]|
| [All v][All][MP3][FL]|-----------------------------------------|----------------------------------|
| [All][Needs Tags]    | [ART] Track Title     [🔍 Search] [ℹ]   | • Match tab (Ctrl+1):            |
| [No Art][No Lyrics]  |       file_name.mp3      [Unsaved]      |   Staged progress -> Candidates  |
| [✕ Fail][⚠ Warn][✓ P]|-----------------------------------------|   [Apply All] + per-field [→]    |
| [Date Added v] 142   | [Collapsible File Details & Tech Specs] |   + inline Manual Search         |
|----------------------| ESSENTIAL METADATA (≤780 px)            |   + Audition play/pause          |
| [40px] track_07.mp3  | | Title         [________________]  [↺] |                                  |
|  [✕ 16.2k] MP3•320k  | | Artists       [________________]  [↺] | • Art tab (Ctrl+2):              |
|  [Needs Tags]        |   Will save as: [A] • [B]               |   [🔍 Find][🔗 URL][📋][📂 Local] |
| [40px] Golden Hour   | | Album         [________________]  [↺] |   [Keep Existing] [Remove Art]   |
|  [✓ 21.8k] FLAC•984k | | Year [____]   | Genre [________]  [↺] |   2-col tile grid (W×H, KB, src) |
| [40px] Paper Sat...  |                                         |   + [⤢] Full-screen Lightbox     |
|  [✓ 20.4k] [Synced ♪]| CREDITS & MORE (Expanded) [Collapse ▲]  |                                  |
|                      |   Album Artist, Track #/Total,          | • Lyrics tab (Ctrl+3):           |
|                      |   Lyricist, Composer, Comments          |   Sub-modes: [Results|Edit|Sync] |
|                      |                                         |   - Results: Filter, Lang, Live  |
|                      | [Album Art Strip] [Pick Art][🔍 Find]   |     highlighted preview          |
|                      | [Lyrics Strip] [Results][Edit][Sync]    |   - Edit: Stamp, Normalize, LRC  |
|                      |-----------------------------------------|   - Sync: Tap-to-seek, ⚡ Now!   |
|                      | STICKY SAVE BAR                         |     (-2s rewind), ±3s slider,    |
|                      | Current: D:\Music\Inbox\track_07.mp3    |     ±100ms, Apply Offset         |
| [Drop MP3/FLAC here] | Save to: D:\Music\Inbox\Title - Art.mp3 |                                  |
|                      | [📁 In-place (✨ Suggest) v]  [💾 Save] |                                  |
+----------------------+-----------------------------------------+----------------------------------+
```
- **Responsive Narrow Fallback (`< 1200 px`):** Automatically collapses Column 2 (`Sources Inspector`) and exposes a **`Sources`** toggle button in the top bar (also auto-opened by `🔍 Search`, `Pick Art`, `Lyrics`, or `Ctrl+1`/`2`/`3`, and dismissed with `Esc`).
- **Zero-Modal Inline Search Pipeline:** Clicking **`🔍 Search`** runs staged acoustic fingerprinting (`120 s` Chromaprint via `fpcalc.exe` → AcoustID/MusicBrainz, auto-falling back to tag search) directly in the `Match` tab and auto-streams `Art` and `Lyrics` in parallel for the top match — never pushing modal pages on Desktop.
- **Pull Whole or Cherry-Pick:** Match cards support **`Apply All`** (`Ctrl+Enter` for top match) AND per-field **`→`** buttons (Title, Artists, Album, Album Artist, Year, Track, Genre, Lyricist, Composer). Changed fields show a `3 px` left accent bar + inline **`↺ Revert`** button.
- **Command Palette (`Ctrl+K`) & Shortcuts:** `Ctrl+K` Command Palette, `Ctrl+F` Library search, `Ctrl+S` Save, `Ctrl+Enter` Apply Top Match, `Ctrl+1/2/3` Switch Sources tabs, `Alt+↓`/`Alt+↑` Next/Prev track, `F5` Refresh (instant active-track reload from disk + incremental folder rescan), `Space`/`Ctrl+P` Play/Pause, `Esc` Close overlay.
- **Desktop Parity, Complete Paths & Recovery:** Left pane renders Access-Lost recovery banners (`Re-grant` / `Retry` / `Remove`) and drag-and-drop; center pane renders inline auto-suggest dropdowns (`Artists`, `Album Artist`), the **native Genre AutoComplete** (`GenreAutoCompleteView`), read-only amber warning banners, missing-file recovery cards, and the sticky bottom bar showing full `Current:` and `Save to:` paths with a floating bottom-right toast.

---

## 3. Confirmed UX & Interaction Decisions

1. **Sticky Audio Scrubber:** Pinned to the top of the Editor on Desktop (and docked above the Save bar on Android) so playback and time-synced lyrics verification remain accessible while scrolling, subtly tinted by the selected track's dominant artwork color.
2. **Artists Input Style (v1 vs. v2):** Plain text input box in v1 (multiple artists separated by `/`, `,`, or `;`, with helper text and a Parsed Preview line). Interactive artist chips deferred to v2.
3. **Post-Save Navigation & List Selection:** On Desktop, saving updates the Library row in place (including across auto-renames) without scrolling the list back to the top, keeping the saved track selected and visible as long as it still fulfills active search/filter criteria. If the saved file no longer matches active filters, it is removed from the list in place (preserving the current scroll position) and de-selected in the list while continuing to display its updated details in the center Editor panel, with a non-blocking toast. On Android, after saving, navigate back to the **Home** screen with the recently edited file pre-selected and scrolled into view when it still matches active filters, or removed in place without jumping to the top when filtered out.
4. **Source & Destination Folder Overlap:** Allowed — a preconfigured destination folder can also be configured as a source folder so users can browse and re-edit already organized tracks.
5. **Unified Lyrics Sync Save Model:** Adjusting or clicking **`Apply Offset`** (inline Workbench `Sync` sub-mode on Desktop & Android) or **`Apply to Editor`** (standalone Sync) stages shifted LRC timestamps directly into the active Editor draft (marking the Editor dirty) without writing to disk separately, so metadata, art, lyrics, rename, and move all commit together in one atomic 4-step Safe Write when the user clicks **`Save`**.
6. **Consistent Button Hierarchy & Proportions:** Across Desktop and Mobile, **`🔍 Search`** is the primary accent CTA, utility/filter buttons stay calm secondary, **`Save`** enables and highlights in accent color only when `CanSaveChanges == true`, **Credits & More** starts expanded by default, and Desktop uses the 3-column Workbench (`390 px` | `flex-1` ≤`780 px` form | `390 px`).
7. **Confidence-Gated & On-Demand Online Album Art & Lyrics Lookup:** Online providers are never queried automatically on plain track selection. Clicking **`🔍 Search`** auto-streams Album Art and Lyrics in parallel for Match #1 **only when** Match #1 passes the high-confidence gate (**confidence ≥ 85%** and **duration delta ≤ 5 s**); otherwise, Art and Lyrics fetch when the user clicks **`Apply All`** on a chosen match or explicitly taps **`🔍 Find Art`** / Lyrics **`🔍 Search`**.
8. **Zero-Modal Inline Sources Inspector (Desktop + Android):** On Windows Desktop, `DesktopMainPage` hosts `SourcesInspectorViewModel` inline in Column 2 (`Match` | `Art` | `Lyrics` [`Results` | `Edit` | `Sync`]) with per-field `→` pull buttons and `Ctrl+K` Command Palette. On Android, `EditMetadataPage` hosts the same `SourcesInspectorViewModel` inside a persistent **3-detent peeking bottom `Sources` sheet** (`46 px` collapsed / `54%` half / `90%` full) with docked mini-player above the sticky Save bar.
9. **No Automatic Folder Moves (Confirm Before Move) & Native Grouped Destination Picker:** Saving always defaults to **In-place**; Smart Folder Rule matches appear only as passive suggestions on the destination pill (`📁 In-place (✨ Suggest: …) ▾`) and never auto-move files. Tapping the destination pill opens a pure-native grouped **Save Destination** picker (WinUI 3 `ContentDialog` on Windows / Material 3 `BottomSheetDialog` on Android, no search bar) with pinned `In-place`, sticky parent-folder group headers, per-group alternating row shading, `Suggested` badges, and disabled read-only rows (`CanWrite == false`). Moving a file to a different destination folder happens only after the user explicitly selects that folder **and** confirms the **`Confirm File Move`** dialog showing full `Current` and `Move to` paths.
10. **Actionable Library Health Filters & Compact Android Filter Strip:** Both Desktop and Android expose Library Health filters (`All`, `Needs Tags`, `No Art`, `No Lyrics`, `Unsynced Lyrics`). On Android, Source, Sort, Format, and Health controls are unified into a single horizontally scrollable pill strip to maximize vertical space for the track list.
