# Product Requirements Document (PRD): Music Library Organizer (Android + Windows)

## 1. Overview & Vision
A cross-platform application (**Android** and **Windows**) designed to help users clean up, enrich, and organize their local **MP3** and **FLAC** music libraries from either their phone or their Windows PC. The app identifies tracks primarily via audio fingerprinting (with tag-based fallback and manual search), fetches rich metadata, lyrics, and cover art from online sources, allows full preview and editing before saving, renames files to a clean standard format, and optionally moves them to user-preconfigured folders.

### Scope
- **Version 1 (MVP):** Personal-use (sideloaded, non-store) single-file selection, lookup, preview/edit, tagging, in-place renaming, optional move to preconfigured folders, lightweight playback preview, comprehensive file details view, Sources & API Keys management, and platform-specific permission onboarding — on **Android and Windows**, accessing **local storage only**.
- **Version 2 (Future):** Batch/folder/album processing, queue management, conflict-resolution rules for bulk runs, interactive artist chips UI, and additional platforms (macOS, Linux) if needed.

---

## 2. Core User Flow

```mermaid
flowchart TD
    A["Select Source Folder(s)"] --> B["Browse or Search Individual File (MP3/FLAC)"]
    B --> C{"User Action"}
    C -->|View Details| D["File Details Screen (Metadata + Tech Specs + Player)"]
    C -->|Process / Tag| E["Step 1: Audio Fingerprint Lookup"]
    E -->|Match Found| H["Select Candidate Match (if multiple)"]
    E -->|No Match| F["Step 2: Fallback Search via Existing Tags / Filename"]
    F -->|Match Found| H
    F -->|No Match / Wrong Match| G["Step 3: Manual Search (Title, Artist, Album)"]
    G --> H
    H --> I["Fetch Metadata, Lyrics & Multiple Album Arts"]
    I --> J["Preview & Edit Screen (All Fields + Art Picker + Audio Scrubber)"]
    J --> K{"Save Destination"}
    K -->|Default| L["Write Tags & Rename In-Place: Title - Artists.ext"]
    K -->|Optional Move| M["Pick from Preconfigured Folders & Move Renamed File"]
```

---

## 3. Functional Requirements

### FR-1: Folder Management & File Discovery
- **FR-1.1 Source Folders:** Users can select one or more folders on **local storage only**: internal storage (or local SD card) on Android, and local disk drives on Windows (see FR-10 for permissions). Scanning is **recursive (includes subfolders)** and uses fast incremental delta updates (skipping unchanged files by size + modified time) on startup and manual Refresh so multi-thousand-track libraries stay snappy. At app launch on both **Windows** and **Android**, InfiniteSky runs a fast missing-file reconciliation pass (`PruneMissingTracksAsync`) **before** rendering the cached library list — removing SQLite index rows and cached thumbnails for files deleted outside the app across currently accessible source folders (while preserving rows in inaccessible folders per FR-10.5), clearing any stale editor/selection state on Desktop, and surfacing a non-blocking status toast once startup reconciliation finishes. On Desktop, clicking **`↻ Refresh`** or pressing **`F5`** immediately releases any open playback handle, force-reloads the currently selected track's tags/art from disk (`RefreshTrackFromDiskAsync` + Editor reload, prompting first if unsaved edits exist), cancels any in-progress startup scan, and runs a fast incremental folder scan.
- **FR-1.2 Supported Formats:** Filter and display only `.mp3` and `.flac` files.
- **FR-1.3 File Search, Source Folder, Format, Library Health & Audio Quality Filters:** Provide fast search (160 ms keystroke debounce with stale-query cancellation) across selected source folders to locate an individual file by filename or existing embedded tags (**Title, Artist, Album, and Genre**). Include a **Source Folder filter** (`All` or any configured source folder path), **Format** filters (`All`/`MP3`/`FLAC`), actionable **Library Health** filters (`All` / `Needs Tags` / `No Art` / `No Lyrics` / `Unsynced Lyrics`), and **Audio Quality** filters (`✕ Fail` / `⚠ Warn` / `✓ Pass`) so users can isolate flagged fake FLACs or upscaled MP3s directly. On **Android**, combine Source, Sort, Format, Health, and Quality filters into a **compact single-row horizontally scrollable pill strip** so 2–3 additional tracks appear above the fold on phone screens.
- **FR-1.7 Spectral Audio Quality Analysis (Fake FLAC & Upscaled MP3 Detection):** Automatically run local, offline FFT spectral analysis (`SpectralQualityAnalyzer`, 4096-point Hann-windowed Radix-2 FFT across representative PCM slices via native Windows Media Foundation and Android `MediaExtractor`/`MediaCodec`) during folder scans, whenever a new/modified/dropped file is detected, and on demand via an **icon-only `📊` Analyze button** (both library-wide and per-track in File Details). Cache verdicts (`PASS` / `WARN` / `FAIL`), measured cutoff frequency (`kHz`), probable source, plain-English reason, diagnostic tags, and a 23-point `0–22 kHz` spectrum curve in SQLite (`TrackRecord`) so unchanged files are skipped on subsequent scans. Flag upscaled FLACs and high-bitrate MP3s (`≥ 256 kbps`) whose frequency ceiling matches a much lower bitrate; honest lower-bitrate MP3s (`< 256 kbps`) receive `PASS`. Display a compact, vertically centered monospaced cutoff badge (`✕ 16.2k`, `⚠ 18.1k`, `✓ 21.8k`) on each track row (no left-edge vertical stripe), and show the interactive **Average Frequency Spectrum (0–22 kHz)** roll-off chart, plain-English reason, and diagnostic tags inside File Details.
- **FR-1.4 Preconfigured Destination Folders & Smart Folder Rules:** In Settings (or Folder Manager), users can add, rename/label, reorder, and remove a list of **preconfigured destination folders** used during the optional move-on-save step. Destination folders may overlap with source folders so users can browse and re-edit already organized tracks. Users can also configure **Smart Folder Rules** with per-rule enable/disable toggles using case-insensitive `contains` matching across **4 supported fields: `Genre`, `Artist`, `AlbumArtist`, and `Album`** (matching individual multi-value entries and their joined string, deduplicated by destination label — e.g., *"If Genre contains Rock → suggest `/Music/Rock Classics`"*). If **one** rule matches, the Edit screen pre-suggests that folder; if **multiple** rules match, it displays a picker badge (e.g., `✨ 2 matching folders ▾`) so the user chooses the right folder (or keeps In-place).
- **FR-1.5 Sorting (Date Added):** The file list can be sorted by **Date Added (newest first)** so newly added files appear at the top. Other sort options: Date Added (oldest first), File Name (A–Z), Title, Artist, and Date Modified. The chosen sort order is remembered.
  - **"Date Added" definition:** The time the app first discovered the file in a source folder, stored in the local library index. For files found during the very first scan of a folder, use the file's creation time where the OS provides it (Windows), otherwise its last-modified time (Android).
  - Renaming or moving a file **through the app** keeps its original Date Added (it does not jump to the top as a "new" file).
- **FR-1.6 Windows File Input:** On Windows, users can also drag and drop **any** local MP3/FLAC file onto the app window (including files outside configured source folders, which are inserted transiently at the top of the list) to open it for processing, guarded by the unsaved-changes prompt if the current track has unsaved edits.
- **FR-1.8 File Deletion with Confirmation (Windows & Android):** Users can delete unwanted MP3/FLAC files directly from the Library list, always gated by an explicit confirmation dialog displaying filename, folder path, file size, and audio quality verdict (plus an unsaved-edits warning if applicable):
  - **Windows Desktop:** Right-clicking any track row opens a native context menu (`Search Online`, `Show in File Explorer`, `Delete (Move to Recycle Bin)`), also reachable for the active track via `Ctrl+K`. Confirmed deletion releases any open playback handle, moves the file to the **Windows Recycle Bin** (`SHFileOperationW` with `FOF_ALLOWUNDO`), removes it from the SQLite index and list in place without resetting scroll, and advances selection to the next track if the deleted track was open in the Editor.
  - **Android:** Swiping a track row right-to-left reveals a red **`Delete`** action (`SwipeView` `Mode="Reveal"`). Confirmed deletion releases any open playback handle, permanently deletes the file from device storage, notifies Android `MediaScannerConnection`, removes it from the SQLite index and list in place without resetting scroll, and displays a transient status confirmation.

### FR-2: Online Metadata Lookup Pipeline
- **FR-2.1 Primary — Audio Fingerprinting (120s Streaming Decode):** When a file is selected for processing, the app decodes **only the first ~120 seconds** of audio via streaming to generate an audio fingerprint (Chromaprint / AcoustID) and queries online databases to identify the track quickly and with low memory usage—even on large 24-bit FLAC files or tracks with missing/incorrect tags.
- **FR-2.2 Fallback — Existing Tags / Filename:** If audio fingerprinting yields no match, the app automatically falls back to searching online using the file's existing embedded tags (Title, Artist, Album) or filename.
- **FR-2.3 Manual Search:** At any point, the user can open a manual search form with fields for **Title**, **Artist**, and **Album** to query online sources directly.
- **FR-2.4 Candidate Selection & Duration Delta Indicator:** If multiple releases or recordings match, display a concise list of candidates in the **Sources Inspector `Match` tab** (or Track Identification view) showing Title, Artist, Album, Year, ISRC when available, match confidence, and duration so the user can choose the exact release before loading full metadata. Highlight significant duration mismatches against the local file (**`> 5 s`**) in amber (e.g., local `04:08` vs. candidate `06:12`) to prevent accidentally picking live/extended edits. Include a compact inline play/pause audition strip at the top of the `Match` view so users can listen to unknown files while comparing candidate matches.

### FR-3: Metadata Fields & Lyrics
The app must fetch, display, allow editing of, and embed the following metadata fields:

| Field | Notes |
| :--- | :--- |
| **Title** | Track title |
| **Artists** | Supports multiple artists (plain text box in v1 using `/`, `,`, or `;` separator; chips UI planned for v2) |
| **Album** | Album / release name |
| **Album Artist** | Primary album artist(s) or "Various Artists" (supports `/`, `,`, or `;` separator) |
| **Year** | Release year (YYYY) |
| **Track** | Track number (and optional total tracks, e.g., `3` or `3/12`; validated as positive integers with `1 ≤ N ≤ M`, empty clears tag) |
| **Genre** | Musical genre(s) (supports `/`, `,`, or `;` separator) |
| **Lyricist** | Songwriter / lyricist credit |
| **Composer** | Music composer credit |
| **Comments** | Free-text comment field |
| **Lyrics** | Time-synced lyrics (LRC timestamps) or regular unsynced lyrics — **embedded directly in the file** |
| **Album Art** | Embedded front cover image |

- **FR-3.1 Lyrics Search, Selection & Storage:**
  - Search for lyrics across **multiple online sources** (via a pluggable provider architecture, e.g., LRCLIB and additional lyrics providers).
  - **Lookup Query & Confidence-Gated Auto-Stream:** Selecting a track makes zero network calls. When the user clicks **`Search`**, lyrics lookup auto-streams in parallel for Match #1 **only when** Match #1 passes the high-confidence gate (**confidence ≥ 85%** and **duration delta ≤ 5 s** when both durations are known). Otherwise, lyrics lookup waits until the user applies a candidate (`Apply All`) or explicitly triggers **`Search Lyrics`**, using the **final edited** Title, Artist, Album, and local file duration (passing MusicBrainz Recording ID / ISRC to providers that support them).
  - **Query Normalization & Fallbacks:** If the first query returns nothing, automatically retry with a normalized query: strip suffixes such as `(feat. …)`, `- Remastered YYYY`, `(Live)`, `(Radio Edit)`, then retry with only the primary artist. The user can still edit the query manually.
  - Display **all** found lyric candidates to the user so they can preview and choose which version to use (with an option to re-search using custom Title/Artist/Album or keep existing embedded lyrics).
  - **Ordering:** Always list **Time-Synced (timestamped)** lyrics first, followed by **Regular (non-timestamped)** lyrics below them.
  - **Duration Tolerance Bands & Suggested Offset Preview:** Compare each result's duration with the local file: **≤ 2 s** = green ✓, **2–5 s** = amber ⚠, **> 5 s** = red with the note *"timing likely wrong"*. Red results remain selectable but are ranked lower. For any **Time-Synced** result with a meaningful duration difference (**`|localDuration − candidateDuration| ≥ 0.5 s`**), compute **`SuggestedOffsetMs = round((localDuration − candidateDuration) × 1000)`** and expose a one-click **`⚡ Preview ±Ns`** action on the candidate card (both Android `LyricsSearchPage` / `LyricsPreviewModal` and Windows Desktop inline Sources Inspector):
    - **Android / Preview Modal:** Opens `LyricsPreviewModal` with the suggested offset pre-applied for live audio-synced preview (without saving), plus an inline toggle (`⚡ Apply ±Ns Preview` / `↺ Reset (0s)`). If audio and lyrics look in sync, tapping **`Use (±Ns)`** stages the shifted LRC into the Editor draft (still unsaved until final `Save`); tapping **`⏱ Adjust Sync`** hands off to `LyricsSyncPage` with the offset pre-filled for fine-tuning.
    - **Windows Desktop (Inline Sources Inspector):** Switches to the inline **`Sync`** sub-mode with the suggested offset pre-applied and starts playback without modifying the Editor draft or saving to disk; if audio and lyrics look in sync, clicking **`Apply Offset`** stages the shifted LRC into the Editor draft ready for **`Save`** (`Ctrl+S`).
  - **One-Click Time-Synced Result Preview:** Every **Time-Synced** lyric result card also exposes a **`▶ Preview`** button (Windows Desktop `Lyrics → Results`) / **`👁 Preview`** button (Android `LyricsSearchPage`) alongside any optional **`⚡ Preview ±Ns`** button:
    - **Windows Desktop:** Clicking **`▶ Preview`** applies the time-synced lyric to the active file draft, starts audio playback, and automatically switches to the inline scrolling **`Sync`** lyrics screen (without disturbing **`⚡ Preview ±Ns`**).
    - **Android:** Tapping **`👁 Preview`** on a time-synced result applies/selects the candidate in the draft, starts playback (`AutoPlay = true`), and opens the scrolling `LyricsPreviewModal` (without disturbing **`⚡ Preview ±Ns`**).
  - **De-duplication:** Collapse identical lyrics returned by multiple providers into a single card showing *"Also found on: …"*.
  - **Ranking Within Each Group:** Sort by (1) duration difference, (2) title/artist match quality, (3) completeness (line count and whether the lyrics cover the full track length), (4) source reliability.
  - **Pre-selection:** Pre-select the top-ranked time-synced result (or the top regular result if no synced lyrics exist). Nothing is written to the file until the user saves.
  - Clearly label each result with its type badge (`Time-Synced` vs. `Regular`), source name, duration, and a preview snippet.
  - Allow full text editing of the selected lyrics (including timestamps) before saving.
  - Embed lyrics directly inside the audio file tags (`USLT` for MP3, `LYRICS` for FLAC; no separate `.lrc` sidecar files required in v1).
  - **Language Code:** Auto-detect the lyrics language across **10 non-Latin scripts** (`jpn`, `kor`, `pan`, `hin`, `ara`, `rus`, `tha`, `ell`, `heb`, `zho`) and **6 Latin languages** (`eng`, `spa`, `fra`, `deu`, `ita`, `por`) and write it as the ISO 639-2 code in the `USLT` language field, editable via a **17-language picker** (plus dynamic insertion of any custom embedded code) and defaulting to the device language if detection fails. The `USLT` content description is left empty.
  - **Credits Auto-Fill:** If a lyrics provider returns songwriter/composer credits and the **Lyricist** or **Composer** field is empty, pre-fill those fields as a suggestion (marked as changed `•`, with Revert `↺`). Existing values are never overwritten automatically.
  - **Result Caching & Parallel Lookup:** Run LRCLIB `/api/get` and `/api/search` in parallel for low-latency lookup, and cache non-empty lyrics provider responses per track for **7 days** (never caching transient offline empty results) so reopening a file doesn't re-query every provider. A **Refresh** action on the Lyrics screen bypasses the cache.
  - **Streamlined Search, Preview & Edit UX:** The Lyrics panel (`Results` | `Edit` | `Sync` inside the Sources Inspector, or the Lyrics Search/Edit view) provides a sticky `-5s / Play-Pause / +5s` audio transport scrubber, quick type filter chips (`All`, `Synced`, `Regular`), a shared sticky bottom confirmation bar (`Cancel` + `Use Selected Lyrics` with live selection summary across tabs), a constrained `≤760 px` preview modal with `Copy`, `-5s/+5s` transport, left active-line accent bar, and `Esc`/`Space` shortcuts, and an Edit Text utility toolbar (`⏱ Stamp Current Time`, `✨ Normalize LRC` / fold `[offset:]`, `Strip Timestamps`, `Clear All` to remove embedded lyrics on save, `📋 Copy`, `📥 Paste`, `↺ Revert`, and `👁 Live Preview`), plus live line-count stats, an unfolded `[offset:]` header warning, and a stale lyric replacement count notice (*"On save: replaces N existing lyric tags..."*).
- **FR-3.2 Lyric Sync Offset Adjustment:**
  - Whenever time-synced lyrics are present (either freshly downloaded or already embedded in the file), provide an option to adjust lyric timing on a dedicated **Lyrics Sync Screen**. Support **Enhanced LRC** (inline word-level `<mm:ss.xx>` timestamps) and **multi-timestamp lines** (`[00:12.00][01:05.00] Chorus`), preserving/shifting inline timestamps and expanding multi-timestamp lines cleanly.
  - Include a discrete **offset slider** ranging from **-3.0 seconds to +3.0 seconds** in **500 ms ticks** (`-3.0s` to `+3.0s`), with clear directional labels (`Earlier (-)` / `Later (+)`).
  - Include fine-tune **`[-100ms]` / `[+100ms]`** nudge buttons beside the offset readout AND an option to **enter a custom offset in milliseconds** (for tracks requiring finer adjustments or offsets beyond ±3 seconds).
  - Include an integrated **play/pause audio scrubber** and live auto-scrolling lyrics view so the user can play the song and preview the adjusted sync in real time.
  - **Tap a Line to Seek:** Tapping any lyric line seeks playback to that line's (offset-adjusted) timestamp, so the user can quickly check sync at the start, middle, and end of the track.
  - **One-Handed Bottom Control Dock:** On mobile, dedicate the upper half of the Sync screen to the live auto-scrolling lyrics preview and group all interactive controls (`[-5s]` / Play-Pause / `[+5s]` scrubber, `Now!` button, `[-100ms]` / `[+100ms]` / custom ms input, and offset slider) in the bottom thumb zone so users don't have to reach across the screen while syncing.
  - **Tap to Align (`Now!`) with Auto-Rewind:** A **`Now!`** button lets the user set the offset in one tap: the user plays the track and presses `Now!` the moment the selected line's vocals begin (by default the first lyric line; the user can tap a different line to make it the target first). The app calculates `offset = playback position − line timestamp`, sets the slider/ms box to that value (rounded to the nearest 10 ms), and **automatically rewinds ~2 seconds and continues playing** so the user immediately hears and sees whether the sync landed cleanly.
  - **Offset Direction (Definition):** An offset of `+N ms` adds N ms to every timestamp, so lyrics appear **later**. An offset of `-N ms` subtracts N ms, so lyrics appear **earlier**. *(Note: this is the opposite of the LRC `[offset:]` header convention, where a positive value makes lyrics appear earlier. The app never writes `[offset:]` headers.)*
  - **Existing `[offset:]` Headers:** When lyrics are loaded (downloaded or embedded), any `[offset:]` header is folded into the timestamps and then removed, so the saved file has a single source of timing truth and players don't apply the offset twice. The sync screen shows the amount folded in (e.g., *"Applied existing file offset: −300 ms"*).
  - **Unified Editor-Draft Save Model (Single Atomic Write):** Adjusting or applying an offset via **`Apply Offset`** / **`Apply to Editor`** updates the live preview timestamps cumulatively (clamping any negative result to `00:00.00`), displays a live **`Total shift: ±N ms`** badge, and stages the final shifted LRC timestamps (preserving the selected/auto-detected ISO 639-2 language code) directly into the active **Editor draft** — enabling the main **`Save`** button **without** writing to disk separately and **without** navigating away from the Editor. All metadata, album art, synced lyrics, renaming, and optional folder moves then commit together in **one atomic 4-step Safe Write** when the user clicks **`Save`**. Pressing Back or Cancel with uncommitted offset changes (including a folded `[offset:]` header) prompts **`Discard Sync Changes?`**. *(Direct disk write from Sync is used only if Sync is ever opened standalone without an active parent Editor.)*
- **FR-3.3 Active Lyric Line Highlighting:** Wherever time-synced lyrics are previewed with playback (Lyrics preview, Lyrics Sync screen, Edit screen lyrics card, File Details lyrics section), the current line gets a basic highlight treatment:
  - **Active line:** bold text in the theme accent color on a subtle rounded background, slightly larger than other lines.
  - **Past lines:** dimmed (reduced opacity). **Upcoming lines:** normal text.
  - **Auto-scroll:** keeps the active line vertically centered. If the user scrolls manually, auto-scroll pauses and a **"Back to current line"** button appears.
  - **Regular (non-timestamped) lyrics:** no highlight; show a small note *"Line highlighting is available for time-synced lyrics only."*
  - Highlighting respects light/dark themes and keeps sufficient contrast for accessibility.

### FR-4: Multiple Album Art Selection & Size Guardrails
- **FR-4.1 Confidence-Gated & On-Demand Multi-Art Gallery & Full-Screen Lightbox:** Selecting a track never triggers online album art requests (local tags/cache only). Online album art lookup runs either **explicitly on demand** via **`🔍 Find Art`** (or when applying a candidate via `Apply All`), or **automatically in parallel after `Search`** **only when** Match #1 passes the high-confidence gate (**confidence ≥ 85%** and **duration delta ≤ 5 s**). Only enabled Album Art providers are queried in parallel in priority order with per-track cancellation. Display found artworks as selectable tiles in a horizontal carousel/strip or 2-column grid. All album art previews (art tiles, editor header/summary previews, File Details hero preview, and the full-screen lightbox) display the **full image in its original aspect ratio** (`AspectFit`, no cropping). Tapping an expand icon (`⤢`) or clicking any tile opens a **full-screen swipeable lightbox** showing the artwork at high clarity along with dimensions, file size, source badge, and a `[Select This Cover]` button so users can inspect visual sharpness before choosing.
- **FR-4.2 Dimensions & File Size Badge:** Every album art tile **must** clearly display its pixel dimensions (e.g., `1200 × 1200`) along with file size and format (e.g., `420 KB • JPG`).
- **FR-4.3 3 MB Max Size & Automatic Resize:** Limit embedded album art to a **maximum of 3 MB**. If a selected image exceeds 3 MB, automatically reduce it to under 3 MB before saving by resizing its width to **≤ 1200 px** (adjusting height proportionally to preserve aspect ratio) and compressing as needed. Display a concise notice near the selected album art tile informing the user of the adjusted dimensions and file size (e.g., *"Auto-resized to 1200×1200 (~480 KB) to stay under 3 MB"*).
- **FR-4.4 Paste URL & Paste Image (Clipboard) Album Art (Desktop & Android):** Provide a **`🔗 Paste URL`** button (pre-filling any `http://`/`https://` URL currently on the clipboard, downloading up to 25 MB, validating/normalizing via SkiaSharp to JPEG/PNG, and selecting it as a `"Pasted URL"` art candidate) and a conditional **`📋 Paste Image`** button visible whenever the OS clipboard contains image data (Windows WinRT `StandardDataFormats.Bitmap` / copied image file; Android `ClipboardManager` `image/*` clip URI), refreshing automatically on window activation/resume and Windows `Clipboard.ContentChanged`.
- **FR-4.5 Existing / Custom Art Options:** Allow users to keep the file's existing embedded art, remove art, or pick an image from local storage if online results are unsatisfactory (applying the same 3 MB auto-resize guardrail if exceeded).

### FR-5: Preview, Edit & Lightweight Audio Player
- **FR-5.1 Full Preview, Structured Grouping, Sticky Save Bar & Per-Field Revert:** Before writing anything to disk, present all fetched/current metadata fields, lyrics, and selected album art in an editable screen.
  - **Field Grouping:** Display **Essential Fields** (`Title`, `Artists`, `Album`, and a single 2-column **`Year` + `Genre`** row — compact `76 dp` 4-digit `YYYY` Year input on Android / `130 px` on Desktop alongside a flexible `*` Genre input, with full-width Year validation and Genre auto-suggest below the row to conserve vertical space) immediately at the top, and group **Credits & More** (`Album Artist`, `Track`, `Lyricist`, `Composer`, `Comments`) into a collapsible section that is **expanded by default** on both Desktop and Mobile so users can inspect and edit credits without an extra click.
  - **Sticky Bottom Save & Destination Bar:** Pin a compact bar at the bottom of the Edit screen displaying the live resulting filename, a tappable destination pill (`📁 In-place ▾` or `✨ Rock Classics ▾` opening a quick destination picker sheet), and the **`Save`** button (styled as a secondary button and **enabled only when at least one attribute has changed and no save is in progress**, visually dimmed at ~42% opacity when unchanged). While a save operation is running on **Windows or Android**, display an inline **Save loading indicator** (`ActivityIndicator` + live stage text such as *"Safe write: writing tags & verifying file integrity…"*), switch the button label to **`Saving…`**, and disable the Save and Destination controls until the write completes. On Android, **automatically hide this bottom bar while the soft keyboard is open** (restoring it on dismiss) so text inputs, auto-suggest dropdowns, and the `Will save as:` preview have ample vertical room.
  - **Unsaved Changes Guard & Inline Validation:** Prompt with a `Discard unsaved changes?` confirmation if the user presses Back, switches tracks, drops a new file, or closes the window after modifying metadata, album art, or lyrics. Validate **`Year`** inline (`1000–2100`) and **`Track`** inline (`N` or `N/M` where `1 ≤ N ≤ M`; empty clears the tag cleanly), display an inline rename hint (*"Fill both Title and Artists to auto-rename file on save."*) when either is blank, show an inline error card if a corrupt file cannot be read, and surface granular read-only warnings (distinguishing read-only source folder, OS file `ReadOnly` attribute, and read-only destination folder — automatically unblocking Save when a writable Destination Folder is selected).
  - **Dynamic Album Art Color Tinting:** Extract the dominant vibrant accent hue from embedded/selected album art (`SkiaSharp` 16×16 downsample, normalized for light/dark contrast) to softly tint the track header card and audio scrubber.
  - Highlight fields that changed compared to the file's original tags and provide a **per-field Revert (`↺`) button** next to each changed field to restore its original embedded value with one tap.
  - Directly below the **Artists** text box, display a compact read-only **Parsed Preview** line (e.g., `Will save as: [Queen] • [David Bowie]`) so the user immediately spots accidental separator splits before saving.
- **FR-5.2 Lightweight Play/Pause Scrubber:** Include a compact audio player bar (play/pause, seek scrubber, elapsed/total time) **pinned (sticky) at the top** of the **Edit** screen and available on the **File Details** screen.
  - Allows verifying unknown tracks before tagging.
  - When viewing time-synced lyrics, optionally highlight the active lyric line in sync with playback so the user can verify timing accuracy.
  - **Android Notification Shade Media Player:** On Android, whenever a song is playing, display a standard system media player card in the notification shade / Quick Settings (`MediaSession` + `Notification.MediaStyle` backed by a `mediaPlayback` foreground service) showing the track title, artist, album art, live interactive seekbar, Play/Pause, `-10s` / `+10s` controls, and tap-to-return to InfiniteSky. Pausing detaches the foreground state so the card remains resumable or swipe-dismissible; releasing the file handle (e.g., before save) or closing the app removes the notification, and unplugging headphones (`ACTION_AUDIO_BECOMING_NOISY`) auto-pauses playback.
- **FR-5.3 Auto-Suggest for Artists & Genres:**
  - While typing in the **Artists**, **Album Artist**, or **Genre** fields on the Edit screen, display an inline autocomplete dropdown of matching suggestions.
  - **Local Library Cache:** Populate and cache unique artist names and genres by scanning the existing MP3/FLAC files across configured source folders, splitting multi-value tags on any supported separator (`,`, `/`, `;`) as well as individual FLAC Vorbis tags so each value is indexed separately.
  - **Multi-Value Segment Matching:** Autocomplete matches the active token after the last `,`, `/`, or `;` (e.g., typing `Queen/Dav` or `Queen; Dav` suggests `David Bowie` and completes the token in place).
  - **Incremental Updates:** Refresh the cache automatically when source folders are scanned and immediately add newly saved artists/genres to the cache.

### FR-6: Saving, File Renaming & Optional Moving
- **FR-6.1 Lossless & Non-Destructive Tag Writing:** Write updated metadata, embedded lyrics, and embedded album art directly into the MP3/FLAC container without re-encoding the audio stream. Preserve all unmanaged tags untouched (e.g., ReplayGain, custom `TXXX` frames), and write **MusicBrainz Recording ID, AcoustID, and ISRC** into standard tags (`UFID`/`MUSICBRAINZ_TRACKID`, `ACOUSTID_ID`, `TSRC`/`ISRC`) so future re-edits or lyrics refreshes skip fingerprinting.
- **FR-6.2 Naming Pattern:** Automatically rename the saved file using the exact pattern:
  ```text
  <Title> - <Artists>.<File Extension>
  ```
  - **Multiple Artists Rule:** Include all artists separated by a comma and space (`, `).
    - *Example (single artist):* `Bohemian Rhapsody - Queen.flac`
    - *Example (multiple artists):* `Under Pressure - Queen, David Bowie.mp3`
  - **Extension Preservation:** Preserve the original lowercase extension (`.mp3` or `.flac`).
- **FR-6.3 Default Save Location (No Auto-Move):** Always default to saving/renaming **in-place** within the file's current folder. Matching Smart Folder Rules are shown strictly as passive suggestions on the destination selector pill (e.g., `📁 In-place (✨ Suggest: Rock Classics) ▾`) and **never** automatically move files.
- **FR-6.4 Optional Move to Preconfigured Folder (Explicit Confirmation Required):** Allow the user to explicitly choose a destination folder from their **preconfigured list of folders**. Whenever saving will move a file to a different folder, display an explicit **`Confirm File Move`** dialog showing the complete `Current` and `Move to` paths (`Move & Save` / `Cancel`) before moving anything on disk.
- **FR-6.5 Preview Complete Paths & Platform-Specific Post-Save View:** Display both the **complete current file path** (`Current: <full path>`) and the **complete target save/move path** (`Save to: <full destination folder + resulting filename>`, highlighted in the accent color whenever the filename or destination folder changes) in the sticky bottom bar before the user confirms Save. Explicitly choosing a different destination folder enables Save even when tags are unchanged. If a file is moved to a Destination Folder that is not also a configured Source Folder, include a toast notice (*"Saved & moved to `<Label>` (folder not in Source Folders)"*). Upon successful save:
  - **Windows Desktop (3-Column Workbench):** Stay in place in the Workbench without resetting the library list scroll position to the top — update the library row in place (including across auto-renames) and keep the saved track selected and visible in the list as long as it still fulfills the active search/filter criteria. If the saved file no longer fulfills active filter criteria, remove it from the list in place (keeping the list scrolled where it is), de-select it in the list, and keep showing the saved file's updated details in the center Editor panel, plus show a non-blocking status toast.
  - **Android (2-Screen Flow):** Navigate back to the **Library** screen with the recently edited file pre-selected and scrolled into view when it still fulfills active search/filter criteria; if it no longer matches active filters, remove it in place without scrolling the list back to the top.

### FR-7: File Details & Audio Technical Specs View
A scrollable single-view inspection section — rendered **inline (collapsible)** inside the Workbench Editor and also accessible as a standalone File Details view — displaying all information about a selected audio file, organized into clear sections:
1. **Header & Audio Scrubber:** Album art (tappable for full-screen preview + dimensions/size), Title, Artists, and lightweight play/pause scrubber.
2. **Embedded Metadata:** Title, Artists, Album, Album Artist, Year, Track, Genre, Lyricist, Composer, Comments, and expandable Lyrics section (with Synced/Regular badge; tapping any synced lyric line seeks playback to that line's timestamp).
3. **File Information:** File name, full folder path, file size (e.g., `34.2 MB`), format/container (`MP3` / `FLAC`), last modified timestamp.
4. **Audio Technical Details & Forensic Audio Quality:** Bit rate (e.g., `320 kbps CBR` / `984 kbps`), sample rate (e.g., `44.1 kHz` / `96 kHz`), bit depth (e.g., `16-bit` / `24-bit` for FLAC), channels (`Stereo` / `Mono`), duration (`mm:ss`), codec/encoder info, tag standard/version (e.g., `ID3v2.4`, `Vorbis Comments`), plus the **Forensic Audio Quality** verdict (`PASS` / `WARN` / `FAIL`), interactive `0–22 kHz` **Average Frequency Spectrum** chart (`SpectrumChartView`), probable source estimate, plain-English flag reason, diagnostic tags, and an icon-only **`📊`** re-analyze button.
5. **Quick Actions:** Consistent toolbar actions labeled **`Search`** (primary online lookup / fingerprinting) and **`Edit`** (manual tag editing).

### FR-8: Sources & API Keys Management
- **FR-8.1 Sources Screen:** A dedicated **Sources & API Keys** screen (under Settings) lists every metadata, lyrics, and album art provider with:
  - Category (Fingerprinting / Metadata / Lyrics / Album Art), tier (`Free, no key`, `Free key`, `Free + paid tiers`), and status (`No key needed`, `Key required – not set`, `Key saved – unverified`, `Connected ✓`, `Key invalid ✗`).
  - An **enable/disable** toggle per provider.
  - **Priority ordering** (`↑` / `↓` controls or drag to reorder) for Lyrics and Album Art providers, used as the "source reliability" factor in ranking.
- **FR-8.2 Provider Detail / Key Entry Screen:** For providers that need credentials:
  - Masked key input with show/hide and paste, a **"Get a key"** link to the provider's sign-up page, and a short note on what the free vs. paid tier provides.
  - **Test Connection** button that validates the key with a lightweight request and shows the result. Saving a key automatically triggers verification and never marks an unverified or offline key as `Connected ✓`.
  - **Remove key** action.
  - For MusicBrainz (no key), a **contact email** field used in the required `User-Agent` string.
- **FR-8.3 Initial Provider List (v1):**

| Provider | Used For | Credentials | Tier |
| :--- | :--- | :--- | :--- |
| **AcoustID** | Audio fingerprint lookup | Application API key (required for fingerprinting) | Free |
| **MusicBrainz** | Core metadata, MBID/ISRC | No key; contact email for `User-Agent` | Free |
| **LRCLIB** | Synced & regular lyrics | No key | Free |
| **Musixmatch** | Lyrics & writer credits | API key | Free (partial lyrics) + paid |
| **Cover Art Archive** | Album art | No key | Free |
| **iTunes Search API** | Album art, metadata | No key | Free |
| **Deezer API** | Album art, metadata | No key | Free |
| **Discogs** | Album art (optional metadata) | Personal access token | Free |
| **Last.fm** | Album art (optional genre tags) | API key | Free |

- **FR-8.4 Behavior Without Keys:** If a required key is missing, that provider is skipped and the app explains why. Specifically, if no **AcoustID** key is set, the identification flow skips fingerprinting, goes straight to tag-based search, and shows *"Fingerprinting is off — add an AcoustID key in Sources & API Keys."*
- **FR-8.5 Partial Lyrics Handling:** Lyrics from free tiers that return partial lyrics (e.g., Musixmatch free) are labeled **"Partial lyrics"**, ranked last, and never pre-selected.
- **FR-8.6 Secure Key Storage:** Keys are stored in the platform's secure store — **Android Keystore** (encrypted preferences) on Android and **Windows Credential Manager** on Windows — and are never written to logs.

### FR-9: Cross-Platform & Multi-Device Use (Android + Windows)
- **FR-9.1 Supported Platforms:** **Android** and **Windows** (v1), with the same features and workflow on each. Windows enforces a **single running instance** per user session (re-launching the app restores and focuses the existing window instead of opening a second copy) and uses the **three-column Workbench layout** (`390 px` Library | `flex-1` Always-Visible Editor | `390 px` Live Sources Inspector with `Match` / `Art` / `Lyrics` tabs — see [`docs/design_spec.md`](design_spec.md)) with a native Windows menu bar (`File` / `Edit`), a top **`↻ Refresh`** button, non-blocking startup incremental scan, zero-modal inline **Search** streaming into the Sources panel (with `Apply All` and per-field `→` pull buttons), inline missing-file recovery (`Rescan Folders` / `Remove from Index`), floating status toasts, unsaved-edits window-close confirmation, a **`Ctrl+K` Command Palette**, and keyboard shortcuts (`Ctrl+F` search, `Ctrl+S` save, `Ctrl+Enter` apply top match, `Ctrl+1/2/3` switch Sources tabs, `Alt+↑/↓` prev/next track, `F5` / `Ctrl+R` refresh, `Space` / `Ctrl+P` play/pause). Android uses a two-screen touch layout (Library → Always-Visible Editor) with a persistent **3-detent peeking bottom `Sources` sheet** (`collapsed` / `half` / `full`).
- **FR-9.2 Working on the Same Library Across Devices:** Each device works directly on its **local storage** (local internal storage on Android; local disk on Windows). There is no app-run cloud server, network-share, or USB-storage requirement in v1; tags and filenames live inside the files themselves so copying files between PC and phone stays consistent.
- **FR-9.3 Per-Device Folders, Shared Labels:** Source and destination folder **paths are per device** (paths differ between phone and Windows PC). Destination folders have a **label** (e.g., "Rock Classics"); Smart Folder Rules reference labels, so the same rules work on both devices once each label is mapped to a local path.
- **FR-9.4 Settings Export / Import:** Users can export settings (destination folder labels, Smart Folder Rules, tag separator, filename sanitization strategy, last sort order, MusicBrainz contact email, provider enable/priority settings) as JSON (via clipboard copy/paste or file) and import it on another device, then map each label to a local path. **API keys are excluded by default**; the user may opt to include them, encrypted with **AES-256-GCM** using a passphrase-derived key (**PBKDF2-SHA256**, 100,000 iterations).
- **FR-9.5 External Change Detection:** Before saving, the app checks whether the file was modified, renamed, or deleted since it was opened (e.g., edited in another app). If so, it stops and offers **Reload file** (discarding in-app edits) or **Save as copy** — it never silently overwrites external changes.
- **FR-9.6 Local Library Index:** The library index (Date Added, auto-suggest cache, lyrics cache) is stored locally per device.

### FR-10: Platform Permissions & Onboarding (Android + Windows)
- **FR-10.1 First-Run Onboarding:** A short onboarding flow: (1) welcome, (2) grant local folder access (platform-specific, below), (3) optional AcoustID key entry (skippable), (4) first scan.
- **FR-10.2 Folder Access Check:** After a folder is added, the app runs a **read/write check** and shows `Can read ✓ / Can write ✓`. A folder that is read-only is marked so; the user can browse but saving is disabled for its files, with an explanation.
- **FR-10.3 Android (`MANAGE_EXTERNAL_STORAGE` — No SAF):**
  - Because this is a personal-use (sideloaded) app, request **All Files Access** (`MANAGE_EXTERNAL_STORAGE`, Android 11 / API 30+) via a single guided onboarding screen with a button that opens the system *"All files access"* toggle for the app.
  - Once granted, Android uses standard `System.IO.File` paths identically to Windows—eliminating SAF URI/stream wrappers and allowing direct in-place rename and folder moves on local storage.
  - Because Android 11+ SAF (`ACTION_OPEN_DOCUMENT_TREE`) disables **"Use this folder"** on the root `Download` directory even when `MANAGE_EXTERNAL_STORAGE` is granted, tapping any Add Folder action on Android opens a **`Select Folder`** sheet offering **`Browse Folders (System Picker)`**, **`Downloads (Quick Add)`** (when the public `Download` directory exists), and **`Enter Folder Path Manually…`** (normalizing whitespace/quotes/trailing slashes and validating `Directory.Exists` before returning).
  - Declare `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MEDIA_PLAYBACK`, and `POST_NOTIFICATIONS` (requested at runtime on Android 13+ / API 33+ when playback starts) to power the notification shade media player.
- **FR-10.4 Windows:**
  - Standard Windows folder picker for local disk folders; no extra permission prompt is normally needed.
  - If writes fail because of **Windows Security → Controlled folder access** (ransomware protection), show a guided screen explaining how to allow the app, with a **Retry** button.
- **FR-10.5 Access Lost Recovery:** If a previously granted folder becomes inaccessible (Android All Files Access revoked, folder deleted/renamed externally), the Home screen shows a banner for that folder with **Re-grant access / Relocate**, **Retry**, or **Remove folder** actions. Files from that folder are shown greyed out rather than disappearing. On Android, returning to the app from system settings (`Window.Resumed`) automatically re-checks access-lost folders and rescans newly accessible ones.

---

## 4. Tagging & Format Standards (Technical Requirements)

To ensure maximum compatibility across Android music players (Poweramp, Musicolet, Symfonium, Plexamp, etc.):

| Field | MP3 (ID3v2.4, UTF-8) | FLAC (Vorbis Comments) |
| :--- | :--- | :--- |
| **Title** | `TIT2` | `TITLE` |
| **Artists** | `TPE1` separated by configured separator (`/`, `,`, or `;` — default `/`); filename always uses `, ` | Multiple `ARTIST` tags (standard Vorbis); parsing also splits on `/`, `,`, `;` |
| **Album** | `TALB` | `ALBUM` |
| **Album Artist** | `TPE2` separated by configured separator (`/`, `,`, or `;` — default `/`) | Multiple `ALBUMARTIST` tags (standard Vorbis); parsing also splits on `/`, `,`, `;` |
| **Year** | `TDRC` | `DATE` |
| **Track** | `TRCK` | `TRACKNUMBER` (and optional `TRACKTOTAL`) |
| **Genre** | `TCON` separated by configured separator (`/`, `,`, or `;` — default `/`) | Multiple `GENRE` tags (standard Vorbis); parsing also splits on `/`, `,`, `;` |
| **Lyricist** | `TEXT` | `LYRICIST` |
| **Composer** | `TCOM` | `COMPOSER` |
| **Comments** | `COMM` | `COMMENT` |
| **Regular Lyrics** | `USLT` (UTF-8, ISO 639-2 language code, empty description) | `LYRICS` |
| **Time-Synced Lyrics** | `USLT` (LRC-formatted `[mm:ss.xx]` timestamps, UTF-8, ISO 639-2 language code, no `[offset:]` header) | `LYRICS` (LRC-formatted text, no `[offset:]` header) |
| **Album Art** | `APIC` (Front Cover) | `METADATA_BLOCK_PICTURE` (Type 3: Front Cover) |
| **ISRC / Recording IDs** | `TSRC`, `UFID` (MusicBrainz), `TXXX:Acoustid Id` | `ISRC`, `MUSICBRAINZ_TRACKID`, `ACOUSTID_ID` |

---

## 5. Edge Cases & Validation Rules

1. **Invalid Filename Characters:** Characters disallowed on Android/FAT32/exFAT/Windows (`\`, `/`, `:`, `*`, `?`, `"`, `<`, `>`, `|`) in `<Title>` or `<Artists>` are replaced with `_` by default (configurable in Settings to remove or `-`) when generating the filename, while keeping the original characters intact inside the embedded tags. Because files may be moved between devices, the strictest (Windows) rules apply on every platform: also avoid reserved names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`) and trailing dots or spaces.
2. **Filename Collisions:** If `<Title> - <Artists>.<ext>` already exists in the target folder (in-place or preconfigured destination), prompt the user with **`Append (1)` pre-selected** (e.g., `Title - Artist (1).flac`), alongside options to **Edit filename manually** or **Overwrite** (with explicit confirmation).
3. **Missing Required Fields for Renaming:** If `Title` or `Artists` is blank when saving, warn the user and either require them or offer to save tags without renaming.
4. **Safe Write & Move Protocol:** All writes and moves follow a safe 4-step protocol on both platforms using standard `System.IO.File` operations: (1) copy the source audio file to a temp file in app cache (or same-volume `.tmp` file), (2) write tags/art/lyrics to the temp copy and verify audio header + tag integrity, (3) move/replace into the destination path (in-place renamed file or preconfigured destination folder) and verify byte size matches, and (4) delete the original file only after verification succeeds. Release any in-app audio playback handle before replacing/deleting so Windows never hits a file-lock error.
5. **Storage Permissions:** Handle permissions per platform as described in FR-10 (Android `MANAGE_EXTERNAL_STORAGE` All Files Access for personal sideloaded use; Windows local folder picker + Controlled folder access guidance).
6. **Offline / Partial Results:** If fingerprinting or a specific metadata source (e.g., lyrics or cover art) fails or times out, still display whatever fields were found and allow manual editing.
7. **MediaStore Refresh (Android):** Trigger Android `MediaScannerConnection` after renaming/moving/tagging so other music players immediately reflect the updated metadata and file location.
8. **Artist & Genre Names Containing `/` (MP3):** Because `/` is used as the `TPE1`/`TCON` separator in MP3 tags, protect known slash-containing names via placeholder substitution before splitting (`AC/DC`, `Au/Ra`, `De/Vision`, `Love/Hate`, `Pop/Rock`, `Hip-Hop/Rap`, `R&B/Soul`, `C/O`, `I/O`, `S/N`, `A/B`, `B/W`, `N/A`) so they remain editable as-is and format cleanly in comma-separated filenames.
9. **Stale Lyric Frames & Keys:** Before writing new lyrics, remove **all** existing lyric tags so players can't show outdated lyrics: MP3 `USLT` (all languages/descriptions) and `SYLT` frames; FLAC `LYRICS`, `UNSYNCEDLYRICS`, and `UNSYNCED LYRICS` keys. Then write exactly one lyrics tag. The Edit screen tells the user how many existing lyric tags will be replaced.
10. **Text Encoding:** All MP3 text frames (including `USLT`) are written as **ID3v2.4 with UTF-8** encoding; Latin-1 (ISO-8859-1) is never used, so non-Latin scripts (Hindi, Punjabi, Japanese, Korean, Arabic, accented characters) are preserved. Existing ID3v2.3 or older tags are upgraded to ID3v2.4 on save.
11. **File Changed Elsewhere:** If the file was modified, renamed, or deleted outside the app after it was opened (see FR-9.5), block the save and offer Reload or Save as copy.
12. **Missing / Invalid API Keys:** Providers with missing or invalid keys are skipped with a visible explanation and a shortcut to the Sources & API Keys screen (see FR-8.4).

---

## 6. Screen Inventory & Adopted UI Architecture (Workbench — Inline Inspector)

> **Authoritative Design Reference:** The adopted UI architecture is **Workbench — Inline Inspector** (Prototype B). See [`docs/design_spec.md`](design_spec.md) for full component specs, [`docs/design_tokens.json`](design_tokens.json) for W3C DTCG design tokens, and [`prototypes/B_workbench.html`](../prototypes/B_workbench.html) for the interactive offline reference.

1. **Windows Desktop Main Window (3-Column Workbench):**
   - **Left Column (`390 px` — Library, matching Android file list width):** Search (`Ctrl+F`), format (`All`/`MP3`/`FLAC`), actionable **Library Health** (`All`/`Needs Tags`/`No Art`/`No Lyrics`/`Unsynced Lyrics`), and **Audio Quality** (`✕ Fail`/`⚠ Warn`/`✓ Pass`) filter chips, **sort menu (default: Date Added, newest first)**, access-lost banners, polished rounded track cards (`12 px` radius, `10 px` padding, `8 px` gap) with a **`4 px` left-edge vertical red bar on `Fail` tracks only**, `46 px` cached thumbnails (gradient `?` fallback), full-width Row 1 filenames, Row 2 combined waveform **`FLAC <N> kbps`** (violet light / soft sky-cyan dark) / **`MP3 <N> kbps`** (slate light / crisp frost dark) micro-pills beside `Artists`, and Row 3 combining monospaced cutoff badges (`✓ 21.8k`/`⚠ 18.1k`/`✕ 16.2k`) with completeness pills (`Synced ♪`/`Lyrics`, `Needs Tags`; no `Art ✓` pill).
   - **Center Column (`flex-1` — Always-Visible Editor):** Sticky top mini-player (`-5s / Play-Pause / +5s`, scrubber), track header with **`🔍 Search`** CTA, inline collapsible **File Details & Audio Tech Specs** (`FR-7`), Essential + expanded **Credits & More** form with left accent diff bars, per-field Revert (`↺`), Artists parsed preview (`Will save as: [A] • [B]`), multi-value segment autocomplete, compact Art & Lyrics summary strips, and the **sticky bottom Save & Destination bar**.
   - **Right Column (`390 px` — Live Sources Inspector):** Tabbed **`Match`** (`Ctrl+1`), **`Art`** (`Ctrl+2`), and **`Lyrics`** (`Ctrl+3`) with live badge counts. Clicking `Search` streams Match candidates (`Apply All` + per-field `→` pull buttons + inline Manual Search) and auto-streams Art (tile grid + full-screen swipeable Lightbox + Paste URL/Image/Local) and Lyrics (unified **`Results` | `Edit` | `Sync`** sub-modes, including `Now!` tap-to-align with 2 s auto-rewind).
   - **Command Palette (`Ctrl+K`):** Keyboard-first quick launcher for all actions.
2. **Android Mobile Screens (Library + Editor with Peeking Bottom `Sources` Sheet):**
   - **Library Screen:** Full-screen track list with search + icon-only Analyze button, a **compact single-row horizontally scrollable filter strip** combining Source, Sort, Format (`All`/`MP3`/`FLAC`), Library Health (`Needs Tags`/`No Art`/`No Lyrics`/`Unsynced Lyrics`), and Audio Quality (`✕ Fail`/`⚠ Warn`/`✓ Pass`) pills so 2–3 additional tracks appear above the fold, polished rounded track cards (`12 px` outer pad, `10 px` card pad, `12 px` radius, `8 px` gap) with a **`4 px` left-edge vertical red bar on `Fail` tracks only**, `48 px` thumbnails (gradient `?` fallback), full-width Row 1 filenames spanning over the compact Search (`32×30`) button (no redundant `⋮` overflow button), Row 2 combined waveform **`FLAC <N> kbps`** / **`MP3 <N> kbps`** micro-pills beside `Artists`, Row 3 cutoff badges alongside completeness pills (`Synced ♪`/`Lyrics`, `Needs Tags`), inline scan/analysis status indicator, and pull-to-refresh.
   - **Editor + Peeking Sources Sheet:** Full-screen Editor with docked mini-player above the sticky Save bar (auto-hides while soft keyboard is open), Back-button unsaved-changes guard, and a persistent **3-detent peeking bottom `Sources` sheet** (`46 px` collapsed / `54%` half / `90%` full) housing the same `Match`, `Art`, and `Lyrics` (`Results`/`Edit`/`Sync`) tabs.
3. **Full-Screen Album Art Lightbox:** Swipeable / keyboard-navigable (`←`/`→`) high-clarity artwork viewer with dimensions, file size, source badge, and **`Select This Cover`**.
4. **Settings, Folders & Sources Modal/Sheet:** Manage source folders, preconfigured destination folders (labels + per-device paths), **Smart Folder Rules**, tag separator / filename sanitization, export/import, and **Sources & API Keys** (provider category, tier, status, enable toggle, priority order, key entry, and connection testing).
5. **Onboarding & Permissions Screens:** First-run onboarding plus platform-specific local folder access screens (**Android All Files Access** and **Windows**) and the access-lost recovery flow.

---

## 7. Non-Functional Requirements
- **Data Integrity:** Zero audio quality degradation (no re-encoding); safe write-and-verify to protect large FLAC libraries.
- **Performance:** Fast folder indexing and responsive search across libraries with 5,000+ tracks; asynchronous loading for online album art thumbnails.
- **Privacy:** Only audio fingerprints (non-reversible hashes) and metadata search queries are sent to online lookup services; no audio files are uploaded.
- **Security:** API keys are kept in each platform's secure credential store and excluded from logs and (by default) from settings exports.
- **API Etiquette:** Send a descriptive `User-Agent` (app name, version, contact email) to MusicBrainz and LRCLIB, respect MusicBrainz's limit of **1 request per second**, back off on HTTP 429/503 responses, and cache responses (lyrics: 7 days) to avoid repeat requests.
- **Usability:** Clear Material Design 3 UI with light/dark theme support and clear progress/error states for network and file operations, adapted to each platform (touch on Android; mouse, keyboard shortcuts, and drag-and-drop on desktop).

---

## 8. Platform & Online Data Provider Decisions

- **Target Platforms & Tech Stack (v1):**
  - **Distribution:** Personal use only (sideloaded APK on Android; local executable/installer on Windows — no Play Store / Microsoft Store submission).
  - **Android:** Minimum **Android 11 (API 30)**, targeting the latest stable Android SDK (local storage via `MANAGE_EXTERNAL_STORAGE` — no SAF).
  - **Windows:** Windows 10 and 11 (64-bit) (local disk storage only).
  - **Tech Stack:** **`.NET 10 MAUI (C#)`** (`net10.0-android` + `net10.0-windows10.0.19041.0`) for maximum stability, single-language maintainability, and minimal native wrappers:
    - **MP3 & FLAC Tagging:** `TagLibSharp` (100% managed C#, native ID3v2.4 UTF-8 + FLAC Vorbis + `METADATA_BLOCK_PICTURE`).
    - **Audio Playback:** Native WinRT `Windows.Media.Playback.MediaPlayer` on Windows + native **`Android.Media.MediaPlayer`** on Android (with `CommunityToolkit.Maui.MediaElement` as fallback; both decode MP3 & FLAC natively, with guaranteed handle release before disk writes).
    - **Secure Key Storage:** Built-in `Microsoft.Maui.Storage.SecureStorage` (with DPAPI fallback on unpackaged Windows).
    - **Image Resizing & Color Tinting:** `SkiaSharp` (3 MB / ≤1200 px art resize, `80×80` disk-cached track thumbnails, dominant accent color extraction).
    - **Local Index & Cache:** `SQLite` (`sqlite-net-pcl`).
    - **Fingerprinting:** Bundled `fpcalc.exe` (`libchromaprint`, 15 s timeout) on Windows; streaming `MediaExtractor` + `MediaCodec` PCM decode into **`AcoustID.NET` (`ChromaContext` Algorithm 2 / `TEST2`)** on Android.
    - **Implementation Guardrails:** See [`docs/engineering_guardrails.md`](engineering_guardrails.md) for mandatory platform fixes (DPI awareness, WinUI scrolling, drag-and-drop, slider sync, etc.).
  - **Out of scope for v1:** USB storage, macOS, Linux, iOS, network shares/NAS, and cloud-synced folders.
- **Pluggable Metadata & Media Providers:**
  - **Audio Fingerprinting & Core Metadata:** AcoustID (Chromaprint) + MusicBrainz.
  - **Lyrics (Multi-Source, Time-Synced & Regular):** Pluggable multi-provider lyrics aggregator (starting with LRCLIB plus additional online lyrics providers) returning all matches ordered with time-synced results first and non-timestamped results below.
  - **Album Art (Multi-Source):** Cover Art Archive, iTunes Search API, and **Deezer API** (zero-auth, high-resolution sources; Spotify excluded for now and may be revisited later). Discogs and Last.fm are available as optional keyed sources (see FR-8.3).
  - **Optional keyed providers:** Musixmatch (lyrics and writer credits), Discogs, and Last.fm are configured on the Sources & API Keys screen (FR-8).
- **MP3 Tagging Decisions:**
  - **Tag Version & Encoding:** ID3v2.4 with UTF-8 text encoding for all frames.
  - **Lyrics Frame:** `USLT` for both regular and time-synced (LRC-formatted) lyrics, with an ISO 639-2 language code and an empty description.
  - **Multi-Value Separators (Artists, Album Artist, Genre)**: Support **comma (`,`)**, **forward slash (`/`)**, and **semicolon (`;`)** for parsing existing tags, auto-suggest segment matching, and as a configurable write separator in Settings (defaulting to `/`). Filenames always format multiple artists as comma-separated: `<Title> - <Artist 1, Artist 2>.<ext>`.

---

## 9. UI Design System, Visual Hierarchy & Responsive Proportions

> **Authoritative Specs:** Full design specification in [`docs/design_spec.md`](design_spec.md), machine-readable W3C DTCG tokens in [`docs/design_tokens.json`](design_tokens.json), and interactive reference in [`prototypes/B_workbench.html`](../prototypes/B_workbench.html).

To ensure consistent, professional UX across Desktop, Android, and any future wide-screen/web targets:

1. **Theme & Design Tokens (Light-First + Crisp Dark Mode):**
   - Use the semantic palette in [`docs/design_tokens.json`](design_tokens.json): Light default on Windows and System default on Android, with a persisted **Appearance (`System` / `Light` / `Dark`)** selector in **`Settings & Folders`** on both platforms plus a live Light/Dark toggle in the Desktop top bar, teal/cyan primary accent (`#0d9488` light / `#14b8a6` dark), crisp light canvas (`#f6f8fb` / `#ffffff` panels) and neutral dark canvas (`#11161f` / `#161c27` panels), semantic status tokens (`ok`, `warn`, `err`, `info`), and monospace typography (`Cascadia Mono` / `JetBrains Mono` / `Consolas`) for paths, timestamps, badge counts, and technical specs.
2. **Consistent Action Labels:**
   - Online track lookup / fingerprint action is always labeled **`Search`** (not *"Edit / Tag"* or *"Search Tags"*).
   - Manual tag editing is always inline in the Always-Visible Editor (or labeled **`Edit`** where a sub-mode/action button is shown).
3. **Button Visual Hierarchy:**
   - **`Search`** is highlighted with the primary accent style as the key CTA on the Editor header (enabled when a track is selected).
   - Utility and filter controls (**`+ Folder`**, **`Sources`**, **`Settings`**, **`Save`** when clean, **`All`**, **`MP3`**, **`FLAC`**, and Library Health filters **`All`**, **`Needs Tags`**, **`No Art`**, **`No Lyrics`**, **`Unsynced Lyrics`**) use calm secondary button styling (neutral surface + crisp `1 px` border). Active format and health filters are distinguished with an accent border, soft accent tint, and bold accent label rather than a loud filled primary background.
   - **`Save`** (and `Ctrl+S`) is **enabled only when `CanSaveChanges == true`** (`HasUnsavedChanges && !IsReadOnlyBlocked`); when disabled, it uses calm secondary styling at `0.42` opacity, and when enabled with unsaved changes it highlights with the primary accent style. Tracks in read-only source folders or read-only files display an amber read-only notice banner until a writable Destination Folder is selected.
4. **Proportional Workbench Sizing (Desktop & Android):**
   - **Desktop (`1280 × 800` reference):** 3-column Workbench — `390 px` Library (matching Android file list width) | `flex-1` Editor (`min-width: 420 px`, readable form content up to `780 px`) | `390 px` Sources Inspector. Below `1200 px` width, the Sources Inspector collapses into a slide-over drawer. On **`Settings & Folders`**, desktop windows (`≥ 860 px`, up to `1400 px` max width) render a **two-column layout** (`1.15*` left column for Source Folders, Preconfigured Destination Folders, and Smart Folder Rules; `0.85*` right column for Appearance [`System` | `Light` | `Dark`], Tagging & Naming, Online Sources & Multi-Device, and About; with a full-width Status Feedback Banner above), stacking to a single column below `860 px`.
   - **Android (`390 × 844` reference):** 2-screen flow (Library → Full-Screen Editor) with a persistent 3-detent peeking bottom `Sources` sheet (`46 px` collapsed / `54%` half / `90%` full) and automatic hiding of the sticky Save bar while the soft keyboard is open.
   - Action buttons are content-sized rather than stretching across wide columns.
5. **Visual Polish & Scannability:**
   - **Soft Duotone Vector Iconography (`DuotoneIcon` / `DuotoneButton`):** Replace system color emojis (`🔍`, `📁`, `🔑`, `🌙`, `🎯`, `💾`, `📊`, `⚙`) across Windows and Android with hardware-accelerated Soft Duotone (Phosphor Duotone style) `GraphicsView` vector icons (`24×24` virtual coordinates, `1.7 px` rounded-cap strokes over a `20%` translucent tint layer) that adapt automatically to Light/Dark theme and accent states.
   - **Track List Thumbnails:** Every track row displays a rounded `46–48 px` (`9 px` radius) album art thumbnail loaded asynchronously from an `80×80` disk cache (`SkiaSharp`), with a gradient Soft Duotone question-mark (`?`) fallback when art is absent. Flagged `Fail` tracks (fake FLAC / upscaled MP3) also show a `4 px` left-edge vertical red bar clipped to the card's rounded left edge.
   - **Metadata Completeness & Quality Badges:** Every track row displays a full-width Row 1 filename, Row 2 combined waveform **`FLAC <N> kbps`** (violet light / soft sky-cyan dark) / **`MP3 <N> kbps`** (slate light / crisp frost dark) micro-pill beside `Artists`, and Row 3 pairing the monospaced cutoff badge (`✓ 21.8k` / `⚠ 18.1k` / `✕ 16.2k`) alongside compact status pills for **`Synced ♪`** (accent), **`Lyrics`** (info), and **`Needs Tags`** (amber when Title or Artists is blank). Embedded album art is communicated directly by the visible thumbnail rather than an `Art ✓` pill.
   - **Changed-Field Diff Bar:** Modified form fields show a `3 px` left accent bar + inline **`↺`** revert button; surgical updates ensure inputs never lose focus while typing.
   - **Crisp Cards & Text:** Use clean `1 px` borders without offscreen rasterized shadows over text so ClearType / font rendering stays razor-sharp on desktop displays.

