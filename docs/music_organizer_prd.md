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
- **FR-1.1 Source Folders:** Users can select one or more folders on **local storage only**: internal storage (or local SD card) on Android, and local disk drives on Windows (see FR-10 for permissions). Scanning is **recursive (includes subfolders)**, runs on app launch and manual Pull-to-Refresh, and uses incremental delta updates (skipping unchanged files by size + modified time).
- **FR-1.2 Supported Formats:** Filter and display only `.mp3` and `.flac` files.
- **FR-1.3 File Search:** Provide fast search across selected source folders to locate an individual file by filename or existing embedded tags (Title, Artist, Album).
- **FR-1.5 Sorting (Date Added):** The file list can be sorted by **Date Added (newest first)** so newly added files appear at the top. Other sort options: Date Added (oldest first), File Name (A–Z), Title, Artist, and Date Modified. The chosen sort order is remembered.
  - **"Date Added" definition:** The time the app first discovered the file in a source folder, stored in the local library index. For files found during the very first scan of a folder, use the file's creation time where the OS provides it (Windows), otherwise its last-modified time (Android).
  - Renaming or moving a file **through the app** keeps its original Date Added (it does not jump to the top as a "new" file).
- **FR-1.6 Windows File Input:** On Windows, users can also drag and drop an MP3/FLAC file (from a configured source folder) onto the app window to open it for processing.
- **FR-1.4 Preconfigured Destination Folders & Smart Folder Rules:** In Settings (or Folder Manager), users can add, rename/label, reorder, and remove a list of **preconfigured destination folders** used during the optional move-on-save step. Destination folders may overlap with source folders so users can browse and re-edit already organized tracks. Users can also configure **Smart Folder Rules** using case-insensitive `contains` matching (e.g., *"If Genre contains Rock → suggest `/Music/Rock Classics`"*). If **one** rule matches, the Edit screen pre-suggests that folder; if **multiple** rules match, it displays a picker badge (e.g., `✨ 2 matching folders ▾`) so the user chooses the right folder (or keeps In-place).

### FR-2: Online Metadata Lookup Pipeline
- **FR-2.1 Primary — Audio Fingerprinting (120s Streaming Decode):** When a file is selected for processing, the app decodes **only the first ~120 seconds** of audio via streaming to generate an audio fingerprint (Chromaprint / AcoustID) and queries online databases to identify the track quickly and with low memory usage—even on large 24-bit FLAC files or tracks with missing/incorrect tags.
- **FR-2.2 Fallback — Existing Tags / Filename:** If audio fingerprinting yields no match, the app automatically falls back to searching online using the file's existing embedded tags (Title, Artist, Album) or filename.
- **FR-2.3 Manual Search:** At any point, the user can open a manual search form with fields for **Title**, **Artist**, and **Album** to query online sources directly.
- **FR-2.4 Candidate Selection & Duration Delta Indicator:** If multiple releases or recordings match, display a concise list of candidates (showing Title, Artist, Album, Year, match confidence, and duration) so the user can choose the exact release before loading full metadata. Highlight significant duration mismatches against the local file in amber (e.g., local `04:08` vs. candidate `06:12`) to prevent accidentally picking live/extended edits. Include a compact inline play/pause audition strip at the top of the Track Identification sheet so users can listen to unknown files while comparing candidate matches.

### FR-3: Metadata Fields & Lyrics
The app must fetch, display, allow editing of, and embed the following metadata fields:

| Field | Notes |
| :--- | :--- |
| **Title** | Track title |
| **Artists** | Supports multiple artists (plain text box in v1 using `/`, `,`, or `;` separator; chips UI planned for v2) |
| **Album** | Album / release name |
| **Album Artist** | Primary album artist(s) or "Various Artists" (supports `/`, `,`, or `;` separator) |
| **Year** | Release year (YYYY) |
| **Track** | Track number (and optional total tracks, e.g., `3` or `3/12`) |
| **Genre** | Musical genre(s) (supports `/`, `,`, or `;` separator) |
| **Lyricist** | Songwriter / lyricist credit |
| **Composer** | Music composer credit |
| **Comments** | Free-text comment field |
| **Lyrics** | Time-synced lyrics (LRC timestamps) or regular unsynced lyrics — **embedded directly in the file** |
| **Album Art** | Embedded front cover image |

- **FR-3.1 Lyrics Search, Selection & Storage:**
  - Search for lyrics across **multiple online sources** (via a pluggable provider architecture, e.g., LRCLIB and additional lyrics providers).
  - **Lookup Query:** Run the lyrics lookup *after* track identification, using the **final edited** Title, Artist, Album, and the local file's **duration**. Pass recording identifiers (MusicBrainz Recording ID / ISRC) to providers that support them.
  - **Query Normalization & Fallbacks:** If the first query returns nothing, automatically retry with a normalized query: strip suffixes such as `(feat. …)`, `- Remastered YYYY`, `(Live)`, `(Radio Edit)`, then retry with only the primary artist. The user can still edit the query manually.
  - Display **all** found lyric candidates to the user so they can preview and choose which version to use (with an option to re-search using custom Title/Artist/Album or keep existing embedded lyrics).
  - **Ordering:** Always list **Time-Synced (timestamped)** lyrics first, followed by **Regular (non-timestamped)** lyrics below them.
  - **Duration Tolerance Bands:** Compare each result's duration with the local file: **≤ 2 s** = green ✓, **2–5 s** = amber ⚠, **> 5 s** = red with the note *"timing likely wrong"*. Red results remain selectable but are ranked lower.
  - **De-duplication:** Collapse identical lyrics returned by multiple providers into a single card showing *"Also found on: …"*.
  - **Ranking Within Each Group:** Sort by (1) duration difference, (2) title/artist match quality, (3) completeness (line count and whether the lyrics cover the full track length), (4) source reliability.
  - **Pre-selection:** Pre-select the top-ranked time-synced result (or the top regular result if no synced lyrics exist). Nothing is written to the file until the user saves.
  - Clearly label each result with its type badge (`Time-Synced` vs. `Regular`), source name, duration, and a preview snippet.
  - Allow full text editing of the selected lyrics (including timestamps) before saving.
  - Embed lyrics directly inside the audio file tags (`USLT` for MP3, `LYRICS` for FLAC; no separate `.lrc` sidecar files required in v1).
  - **Language Code:** Auto-detect the lyrics language and write it as the ISO 639-2 code in the `USLT` language field (e.g., `eng`, `hin`, `pan`, `jpn`), editable by the user and defaulting to the device language if detection fails. The `USLT` content description is left empty.
  - **Credits Auto-Fill:** If a lyrics provider returns songwriter/composer credits and the **Lyricist** or **Composer** field is empty, pre-fill those fields as a suggestion (marked as changed `•`, with Revert `↺`). Existing values are never overwritten automatically.
  - **Result Caching & Parallel Lookup:** Run LRCLIB `/api/get` and `/api/search` in parallel for low-latency lookup, and cache non-empty lyrics provider responses per track for **7 days** (never caching transient offline empty results) so reopening a file doesn't re-query every provider. A **Refresh** action on the Lyrics screen bypasses the cache.
  - **Streamlined Search, Preview & Edit UX:** Screen 5 provides a sticky `-5s / Play-Pause / +5s` audio transport scrubber, quick type filter chips (`All`, `Synced`, `Regular`), a shared sticky bottom confirmation bar (`Cancel` + `Use Selected Lyrics` with live selection summary across both tabs), a constrained `≤760 px` preview modal with `Copy`, `-5s/+5s` transport, left active-line accent bar, and `Esc`/`Space` shortcuts, and an Edit Text utility toolbar (`⏱ Stamp Current Time`, `✨ Normalize LRC` / fold `[offset:]`, `Strip Timestamps`, `📋 Copy`, `📥 Paste`, `↺ Revert`, and `👁 Live Preview`).
- **FR-3.2 Lyric Sync Offset Adjustment:**
  - Whenever time-synced lyrics are present (either freshly downloaded or already embedded in the file), provide an option to adjust lyric timing on a dedicated **Lyrics Sync Screen**.
  - Include a discrete **offset slider** ranging from **-3.0 seconds to +3.0 seconds** in **500 ms ticks** (`-3.0s` to `+3.0s`), with clear directional labels (`Earlier (-)` / `Later (+)`).
  - Include fine-tune **`[-100ms]` / `[+100ms]`** nudge buttons beside the offset readout AND an option to **enter a custom offset in milliseconds** (for tracks requiring finer adjustments or offsets beyond ±3 seconds).
  - Include an integrated **play/pause audio scrubber** and live auto-scrolling lyrics view so the user can play the song and preview the adjusted sync in real time.
  - **Tap a Line to Seek:** Tapping any lyric line seeks playback to that line's (offset-adjusted) timestamp, so the user can quickly check sync at the start, middle, and end of the track.
  - **One-Handed Bottom Control Dock:** On mobile, dedicate the upper half of the Sync screen to the live auto-scrolling lyrics preview and group all interactive controls (`[-5s]` / Play-Pause / `[+5s]` scrubber, `Now!` button, `[-100ms]` / `[+100ms]` / custom ms input, and offset slider) in the bottom thumb zone so users don't have to reach across the screen while syncing.
  - **Tap to Align (`Now!`) with Auto-Rewind:** A **`Now!`** button lets the user set the offset in one tap: the user plays the track and presses `Now!` the moment the selected line's vocals begin (by default the first lyric line; the user can tap a different line to make it the target first). The app calculates `offset = playback position − line timestamp`, sets the slider/ms box to that value (rounded to the nearest 10 ms), and **automatically rewinds ~2 seconds and continues playing** so the user immediately hears and sees whether the sync landed cleanly.
  - **Offset Direction (Definition):** An offset of `+N ms` adds N ms to every timestamp, so lyrics appear **later**. An offset of `-N ms` subtracts N ms, so lyrics appear **earlier**. *(Note: this is the opposite of the LRC `[offset:]` header convention, where a positive value makes lyrics appear earlier. The app never writes `[offset:]` headers.)*
  - **Existing `[offset:]` Headers:** When lyrics are loaded (downloaded or embedded), any `[offset:]` header is folded into the timestamps and then removed, so the saved file has a single source of timing truth and players don't apply the offset twice. The sync screen shows the amount folded in (e.g., *"Applied existing file offset: −300 ms"*).
  - **Iterative Preview Before Saving (Stay on Sync Screen):** Changing or applying an offset updates the live preview timestamps (clamping any negative result to `00:00.00`) **without** writing to disk and **without** leaving the Lyrics Sync screen. Users can iteratively adjust, apply, play, seek, and reset different offset values until satisfied.
  - **Explicit Save to File & Return Home:** Only when the user explicitly clicks **Save to File** are the final shifted LRC timestamps written to the audio file (via the 4-step Safe Write protocol, preserving all other tags and without unintended renaming), after which the app navigates back to the **Home** screen.
- **FR-3.3 Active Lyric Line Highlighting:** Wherever time-synced lyrics are previewed with playback (Lyrics preview, Lyrics Sync screen, Edit screen lyrics card, File Details lyrics section), the current line gets a basic highlight treatment:
  - **Active line:** bold text in the theme accent color on a subtle rounded background, slightly larger than other lines.
  - **Past lines:** dimmed (reduced opacity). **Upcoming lines:** normal text.
  - **Auto-scroll:** keeps the active line vertically centered. If the user scrolls manually, auto-scroll pauses and a **"Back to current line"** button appears.
  - **Regular (non-timestamped) lyrics:** no highlight; show a small note *"Line highlighting is available for time-synced lyrics only."*
  - Highlighting respects light/dark themes and keeps sufficient contrast for accessibility.

### FR-4: Multiple Album Art Selection & Size Guardrails
- **FR-4.1 On-Demand Multi-Art Gallery & Full-Screen Lightbox:** Online album art lookup is triggered **explicitly on demand** via the **`🔍 Find Art`** button (never automatically on every track click), querying only enabled Album Art providers in parallel in priority order with per-track cancellation. Display found artworks as selectable tiles in a horizontal carousel/strip. Tapping an expand icon (`⤢`) or clicking any tile opens a **full-screen swipeable lightbox** showing the artwork at high clarity along with dimensions, file size, source badge, and a `[Select This Cover]` button so users can inspect visual sharpness before choosing.
- **FR-4.2 Dimensions & File Size Badge:** Every album art tile **must** clearly display its pixel dimensions (e.g., `1200 × 1200`) along with file size and format (e.g., `420 KB • JPG`).
- **FR-4.3 2 MB Max Size & Automatic Resize:** Limit embedded album art to a **maximum of 2 MB**. If a selected image exceeds 2 MB, automatically reduce it to under 2 MB before saving by resizing its width to **≤ 1200 px** (adjusting height proportionally to preserve aspect ratio) and compressing as needed. Display a concise notice near the selected album art tile informing the user of the adjusted dimensions and file size (e.g., *"Auto-resized to 1200×1200 (~480 KB) to stay under 2 MB"*).
- **FR-4.4 Paste URL & Paste Image (Clipboard) Album Art (Desktop & Android):** Provide a **`🔗 Paste URL`** button (pre-filling any `http://`/`https://` URL currently on the clipboard, downloading up to 25 MB, validating/normalizing via SkiaSharp to JPEG/PNG, and selecting it as a `"Pasted URL"` art candidate) and a conditional **`📋 Paste Image`** button visible whenever the OS clipboard contains image data (Windows WinRT `StandardDataFormats.Bitmap` / copied image file; Android `ClipboardManager` `image/*` clip URI), refreshing automatically on window activation/resume and Windows `Clipboard.ContentChanged`.
- **FR-4.4 Existing / Custom Art Options:** Allow users to keep the file's existing embedded art, remove art, or pick an image from local storage if online results are unsatisfactory (applying the same 2 MB auto-resize guardrail if exceeded).

### FR-5: Preview, Edit & Lightweight Audio Player
- **FR-5.1 Full Preview, Structured Grouping, Sticky Save Bar & Per-Field Revert:** Before writing anything to disk, present all fetched/current metadata fields, lyrics, and selected album art in an editable screen.
  - **Field Grouping:** Display **Essential Fields** (`Title`, `Artists`, `Album`, `Year`, `Genre`) immediately at the top, and group **Credits & More** (`Album Artist`, `Track`, `Lyricist`, `Composer`, `Comments`) into a collapsible section that is **expanded by default** on both Desktop and Mobile so users can inspect and edit credits without an extra click.
  - **Sticky Bottom Save & Destination Bar:** Pin a compact bar at the bottom of the Edit screen displaying the live resulting filename, a tappable destination pill (`📁 In-place ▾` or `✨ Rock Classics ▾` opening a quick destination picker sheet), and the **`Save`** button (styled as a secondary button and **enabled only when at least one attribute has changed**, visually dimmed at ~42% opacity when unchanged). On Android, **automatically hide this bottom bar while the soft keyboard is open** (restoring it on dismiss) so text inputs, auto-suggest dropdowns, and the `Will save as:` preview have ample vertical room.
  - **Unsaved Changes Guard:** Prompt with a `Discard unsaved changes?` confirmation if the user presses Back after modifying metadata, album art, or lyrics.
  - Highlight fields that changed compared to the file's original tags and provide a **per-field Revert (`↺`) button** next to each changed field to restore its original embedded value with one tap.
  - Directly below the **Artists** text box, display a compact read-only **Parsed Preview** line (e.g., `Will save as: [Queen] • [David Bowie]`) so the user immediately spots accidental separator splits before saving.
- **FR-5.2 Lightweight Play/Pause Scrubber:** Include a compact audio player bar (play/pause, seek scrubber, elapsed/total time) **pinned (sticky) at the top** of the **Edit** screen and available on the **File Details** screen.
  - Allows verifying unknown tracks before tagging.
  - When viewing time-synced lyrics, optionally highlight the active lyric line in sync with playback so the user can verify timing accuracy.
- **FR-5.3 Auto-Suggest for Artists & Genres:**
  - While typing in the **Artists**, **Album Artist**, or **Genre** fields on the Edit screen, display an inline autocomplete dropdown of matching suggestions.
  - **Local Library Cache:** Populate and cache unique artist names and genres by scanning the existing MP3/FLAC files across configured source folders, splitting multi-value tags on any supported separator (`,`, `/`, `;`) as well as individual FLAC Vorbis tags so each value is indexed separately.
  - **Multi-Value Segment Matching:** Autocomplete matches the active token after the last `,`, `/`, or `;` (e.g., typing `Queen/Dav` or `Queen; Dav` suggests `David Bowie` and completes the token in place).
  - **Incremental Updates:** Refresh the cache automatically when source folders are scanned and immediately add newly saved artists/genres to the cache.

### FR-6: Saving, File Renaming & Optional Moving
- **FR-6.1 Lossless & Non-Destructive Tag Writing:** Write updated metadata, embedded lyrics, and embedded album art directly into the MP3/FLAC container without re-encoding the audio stream. Preserve all unmanaged tags untouched (e.g., ReplayGain, custom `TXXX` frames), and write **MusicBrainz Recording ID + AcoustID** into standard tags (`UFID`/`MUSICBRAINZ_TRACKID`, `ACOUSTID_ID`) so future re-edits or lyrics refreshes skip fingerprinting.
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
- **FR-6.5 Preview Complete Paths & Post-Save View:** Display both the **complete current file path** (`Current: <full path>`) and the **complete target save/move path** (`Save to: <full destination folder + resulting filename>`, highlighted in the accent color whenever the filename or destination folder changes) in the sticky bottom bar before the user confirms Save. Explicitly choosing a different destination folder enables Save even when tags are unchanged. Upon successful save, navigate back to the **Home** screen with the recently edited file pre-selected (and scrolled into view) so the user can immediately see the updated file name, tags, and artwork in context.

### FR-7: Single-Screen File Details View
A dedicated, scrollable single screen displaying all information about a selected audio file, organized into clear sections:
1. **Header & Audio Scrubber:** Album art (tappable for full-screen preview + dimensions/size), Title, Artists, and lightweight play/pause scrubber.
2. **Embedded Metadata:** Title, Artists, Album, Album Artist, Year, Track, Genre, Lyricist, Composer, Comments, and expandable Lyrics section (with Synced/Regular badge).
3. **File Information:** File name, full folder path, file size (e.g., `34.2 MB`), format/container (`MP3` / `FLAC`), last modified timestamp.
4. **Audio Technical Details:** Bit rate (e.g., `320 kbps CBR` / `984 kbps`), sample rate (e.g., `44.1 kHz` / `96 kHz`), bit depth (e.g., `16-bit` / `24-bit` for FLAC), channels (`Stereo` / `Mono`), duration (`mm:ss`), codec/encoder info, and tag standard/version (e.g., `ID3v2.4`, `Vorbis Comments`).
5. **Quick Actions:** Consistent toolbar actions labeled **`Search`** (primary online lookup / fingerprinting) and **`Edit`** (manual tag editing).

### FR-8: Sources & API Keys Management
- **FR-8.1 Sources Screen:** A dedicated **Sources & API Keys** screen (under Settings) lists every metadata, lyrics, and album art provider with:
  - Category (Fingerprinting / Metadata / Lyrics / Album Art), tier (`Free, no key`, `Free key`, `Free + paid tiers`), and status (`No key needed`, `Key required – not set`, `Key saved – unverified`, `Connected ✓`, `Key invalid ✗`).
  - An **enable/disable** toggle per provider.
  - **Priority ordering** (drag to reorder) for Lyrics and Album Art providers, used as the "source reliability" factor in ranking.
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
| **Discogs** | Metadata, album art | Personal access token | Free |
| **Last.fm** | Genre tags, album art | API key | Free |

- **FR-8.4 Behavior Without Keys:** If a required key is missing, that provider is skipped and the app explains why. Specifically, if no **AcoustID** key is set, the identification flow skips fingerprinting, goes straight to tag-based search, and shows *"Fingerprinting is off — add an AcoustID key in Sources & API Keys."*
- **FR-8.5 Partial Lyrics Handling:** Lyrics from free tiers that return partial lyrics (e.g., Musixmatch free) are labeled **"Partial lyrics"**, ranked last, and never pre-selected.
- **FR-8.6 Secure Key Storage:** Keys are stored in the platform's secure store — **Android Keystore** (encrypted preferences) on Android and **Windows Credential Manager** on Windows — and are never written to logs.

### FR-9: Cross-Platform & Multi-Device Use (Android + Windows)
- **FR-9.1 Supported Platforms:** **Android** and **Windows** (v1), with the same features and workflow on each. Windows uses a wider two-pane layout (file list + details/editor side by side) with a top **`↻ Refresh`** button, non-blocking startup incremental scan, inline **Search** return (picking a match applies directly into the right-hand inspector pane without a full-screen `EditMetadataPage` detour), inline missing-file recovery (`Rescan Folders` / `Remove from Index`), floating status toasts, unsaved-edits window-close confirmation, and keyboard shortcuts (`Ctrl+F` search, `Ctrl+S` save, `F5` / `Ctrl+R` refresh, `Space` play/pause).
- **FR-9.2 Working on the Same Library Across Devices:** Each device works directly on its **local storage** (local internal storage on Android; local disk on Windows). There is no app-run cloud server, network-share, or USB-storage requirement in v1; tags and filenames live inside the files themselves so copying files between PC and phone stays consistent.
- **FR-9.3 Per-Device Folders, Shared Labels:** Source and destination folder **paths are per device** (paths differ between phone and Windows PC). Destination folders have a **label** (e.g., "Rock Classics"); Smart Folder Rules reference labels, so the same rules work on both devices once each label is mapped to a local path.
- **FR-9.4 Settings Export / Import:** Users can export settings (destination folder labels, Smart Folder Rules, tag separator, provider enable/priority settings) to a file and import it on another device, then map each label to a local path. **API keys are excluded by default**; the user may opt to include them, protected by a passphrase.
- **FR-9.5 External Change Detection:** Before saving, the app checks whether the file was modified, renamed, or deleted since it was opened (e.g., edited in another app). If so, it stops and offers **Reload file** (discarding in-app edits) or **Save as copy** — it never silently overwrites external changes.
- **FR-9.6 Local Library Index:** The library index (Date Added, auto-suggest cache, lyrics cache) is stored locally per device.

### FR-10: Platform Permissions & Onboarding (Android + Windows)
- **FR-10.1 First-Run Onboarding:** A short onboarding flow: (1) welcome, (2) grant local folder access (platform-specific, below), (3) optional AcoustID key entry (skippable), (4) first scan.
- **FR-10.2 Folder Access Check:** After a folder is added, the app runs a **read/write check** and shows `Can read ✓ / Can write ✓`. A folder that is read-only is marked so; the user can browse but saving is disabled for its files, with an explanation.
- **FR-10.3 Android (`MANAGE_EXTERNAL_STORAGE` — No SAF):**
  - Because this is a personal-use (sideloaded) app, request **All Files Access** (`MANAGE_EXTERNAL_STORAGE`, Android 11 / API 30+) via a single guided onboarding screen with a button that opens the system *"All files access"* toggle for the app.
  - Once granted, Android uses standard `System.IO.File` paths identically to Windows—eliminating SAF URI/stream wrappers and allowing direct in-place rename and folder moves on local storage.
- **FR-10.4 Windows:**
  - Standard Windows folder picker for local disk folders; no extra permission prompt is normally needed.
  - If writes fail because of **Windows Security → Controlled folder access** (ransomware protection), show a guided screen explaining how to allow the app, with a **Retry** button.
- **FR-10.5 Access Lost Recovery:** If a previously granted folder becomes inaccessible (Android All Files Access revoked, folder deleted/renamed externally), the Home screen shows a banner for that folder with **Re-grant access / Relocate**, **Retry**, or **Remove folder** actions. Files from that folder are shown greyed out rather than disappearing.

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

---

## 5. Edge Cases & Validation Rules

1. **Invalid Filename Characters:** Characters disallowed on Android/FAT32/exFAT/Windows (`\`, `/`, `:`, `*`, `?`, `"`, `<`, `>`, `|`) in `<Title>` or `<Artists>` are replaced with `_` by default (configurable in Settings to remove or `-`) when generating the filename, while keeping the original characters intact inside the embedded tags. Because files may be moved between devices, the strictest (Windows) rules apply on every platform: also avoid reserved names (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`) and trailing dots or spaces.
2. **Filename Collisions:** If `<Title> - <Artists>.<ext>` already exists in the target folder (in-place or preconfigured destination), prompt the user with **`Append (1)` pre-selected** (e.g., `Title - Artist (1).flac`), alongside options to **Edit filename manually** or **Overwrite** (with explicit confirmation).
3. **Missing Required Fields for Renaming:** If `Title` or `Artists` is blank when saving, warn the user and either require them or offer to save tags without renaming.
4. **Safe Write & Move Protocol:** All writes and moves follow a safe 4-step protocol on both platforms using standard `System.IO.File` operations: (1) copy the source audio file to a temp file in app cache (or same-volume `.tmp` file), (2) write tags/art/lyrics to the temp copy and verify audio header + tag integrity, (3) move/replace into the destination path (in-place renamed file or preconfigured destination folder) and verify byte size matches, and (4) delete the original file only after verification succeeds. Release any in-app audio playback handle before replacing/deleting so Windows never hits a file-lock error.
5. **Storage Permissions:** Handle permissions per platform as described in FR-10 (Android `MANAGE_EXTERNAL_STORAGE` All Files Access for personal sideloaded use; Windows local folder picker + Controlled folder access guidance).
6. **Offline / Partial Results:** If fingerprinting or a specific metadata source (e.g., lyrics or cover art) fails or times out, still display whatever fields were found and allow manual editing.
7. **MediaStore Refresh (Android):** Trigger Android `MediaScannerConnection` after renaming/moving/tagging so other music players immediately reflect the updated metadata and file location.
8. **Artist Names Containing `/` (MP3):** Because `/` is used as the `TPE1` artist separator in MP3 tags, artist names naturally containing a slash (e.g., `AC/DC`) should be editable as-is in the tag editor and handled carefully when splitting artists for the comma-separated filename.
9. **Stale Lyric Frames & Keys:** Before writing new lyrics, remove **all** existing lyric tags so players can't show outdated lyrics: MP3 `USLT` (all languages/descriptions) and `SYLT` frames; FLAC `LYRICS`, `UNSYNCEDLYRICS`, and `UNSYNCED LYRICS` keys. Then write exactly one lyrics tag. The Edit screen tells the user how many existing lyric tags will be replaced.
10. **Text Encoding:** All MP3 text frames (including `USLT`) are written as **ID3v2.4 with UTF-8** encoding; Latin-1 (ISO-8859-1) is never used, so non-Latin scripts (Hindi, Punjabi, Japanese, Korean, Arabic, accented characters) are preserved. Existing ID3v2.3 or older tags are upgraded to ID3v2.4 on save.
11. **File Changed Elsewhere:** If the file was modified, renamed, or deleted outside the app after it was opened (see FR-9.5), block the save and offer Reload or Save as copy.
12. **Missing / Invalid API Keys:** Providers with missing or invalid keys are skipped with a visible explanation and a shortcut to the Sources & API Keys screen (see FR-8.4).

---

## 6. Screen Inventory (v1)

1. **Home / Library Screen:** Selected source folders, search bar, filter by MP3/FLAC (calm secondary buttons), **sort menu (default: Date Added, newest first)**, access-lost banners, list of tracks with cached `42–44 px` album art thumbnails (gradient `♪` fallback), metadata completeness pills (`Art ✓`, `Synced ♪` / `Lyrics`, `Needs Tags`), and quick actions (`View Details`, `Edit`, `Search`). On desktop, shown as the left pane of a two-pane layout.
2. **File Details Screen:** Single-screen comprehensive view of album art (with dimensions/size/format pill and subtle dominant-color backdrop tinting), metadata, file properties, technical audio specs, and audio scrubber, with **`Search`** and **`Edit`** actions.
3. **Track Identification Modal/Sheet:** Fingerprint progress → fallback tag search → manual search form (Title, Artist, Album) → candidate match picker, with **`Edit`** fallback action.
4. **Metadata Preview & Edit Screen:** Essential fields + **Credits & More** (expanded by default), diff indicators + per-field Revert (`↺`), album art picker (with dimensions, file size, and full-screen swipeable lightbox), lyrics summary card with buttons to **Search / Select / Edit Lyrics** or **Adjust Sync**, sticky top lightweight audio scrubber, and a **sticky bottom Save & Destination bar** (Save enabled only when modified) with live filename preview.
5. **Lyrics Search, Select & Edit Screen:** Multi-source lyrics search and picker (strictly ordered: **Time-Synced** results first, **Regular** results below), live preview & full text editor for the chosen lyrics, and quick handoff to the Lyrics Sync Adjustment Screen.
6. **Lyrics Sync Adjustment Screen:** Dedicated screen for time-synced lyrics featuring a live auto-scrolling, highlighted lyric preview with tap-to-seek, play/pause audio scrubber with **`[-5s]` / `[+5s]`** skip controls, **`Now!` tap-to-align** (with automatic 2-second rewind to verify), a `-3.0s` to `+3.0s` offset slider (500 ms ticks), fine-tune `[-100ms]` / `[+100ms]` buttons, custom millisecond offset input, Reset, **Apply Preview** (stays on screen without saving), and **Save to File** (writes safely and returns Home).
7. **Settings & Folder Manager Screen:** Manage source folders, manage preconfigured destination folders (labels + per-device paths), configure **Smart Folder Rules** (auto-suggest destination by Genre/Artist), tag separator preference (`/`, `,`, `;`), filename sanitization preferences, settings export/import, and an entry point to Sources & API Keys.
8. **Sources & API Keys Screen:** Provider list (category, tier, status, enable toggle, priority order) and a provider detail screen for key entry and connection testing.
9. **Onboarding & Permissions Screens:** First-run onboarding plus platform-specific local folder access screens (**Android All Files Access** and **Windows**) and the access-lost recovery flow.
10. **Windows Desktop Main Window:** Two-pane layout combining the file list (left) with the Album Art & Track Header Card, inline Essential + expanded **Credits & More** edit form, and collapsible two-column **File Info & Audio Technical Details** card (right), plus native drag-and-drop and keyboard shortcuts (`Ctrl+F`, `Ctrl+S`, `Space`).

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
    - **Audio Playback:** Native WinRT `Windows.Media.Playback.MediaPlayer` on Windows + `CommunityToolkit.Maui.MediaElement` (ExoPlayer) on Android (both decode MP3 & FLAC natively, with guaranteed handle release before disk writes).
    - **Secure Key Storage:** Built-in `Microsoft.Maui.Storage.SecureStorage` (with DPAPI fallback on unpackaged Windows).
    - **Image Resizing & Color Tinting:** `SkiaSharp` (2 MB / ≤1200 px art resize, `80×80` disk-cached track thumbnails, dominant accent color extraction).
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

To ensure consistent, professional UX across Desktop, Android, and any future wide-screen/web targets:

1. **Consistent Action Labels:**
   - Online track lookup / fingerprint action is always labeled **`Search`** (not *"Edit / Tag"* or *"Search Tags"*).
   - Manual tag editing is always labeled **`Edit`** (not *"Manual Edit"* or *"Edit Tags Manually"*).
2. **Button Visual Hierarchy:**
   - **`Search`** is highlighted with the primary accent style as the key CTA on track details/edit headers (enabled when a track is selected).
   - Utility and filter controls (**`+ Folder`**, **`Sources`**, **`Settings`**, **`Save`**, **`All`**, **`MP3`**, **`FLAC`**, and Lyrics filters **`All`**, **`With Lyrics`**, **`No Lyrics`**) use calm secondary button styling (neutral surface + crisp `1 px` border). Active format and lyrics filters are distinguished with an accent border and bold label rather than a loud filled primary background.
   - **`Save`** (and `Ctrl+S`) is **enabled only when `CanSaveChanges == true`** (`HasUnsavedChanges && !IsReadOnlyBlocked`); when disabled, it uses calm secondary styling at `0.42` opacity, and when enabled with unsaved changes it highlights with the primary accent style (`Primary` / `PrimaryDark` fill, bold white text). Tracks in read-only source folders or read-only files display an amber read-only notice banner until a writable Destination Folder is selected.
3. **Proportional Wide-Screen Sizing (No Stretched Controls):**
   - All non-home screens (and the Desktop right-hand inspector column, including header, audio scrubber, cards, and bottom destination bar) constrain content containers to **`680–840 px` max-width** with aligned left and right edges.
   - Form fields use bounded, content-appropriate widths on desktop: text inputs (`Title`, `Artists`, `Album`, `Credits`) ≤ `520 px`, `Year` ~`96 px`, `Genre` ~`260 px`, `Track # / Total` ~`72–84 px`.
   - Action buttons are content-sized (`Start`/`End` aligned) rather than stretching 50%–100% across wide windows.
4. **Visual Polish & Scannability:**
   - **Track List Thumbnails:** Every track row displays a rounded `42–44 px` album art thumbnail loaded asynchronously from an `80×80` disk cache (`SkiaSharp`), with an indigo-violet gradient `♪` fallback when art is absent.
   - **Metadata Completeness Pills:** Every track row displays compact status pills: **`Art ✓`** (green), **`Synced ♪`** (accent) or **`Lyrics`** (neutral), and **`Needs Tags`** (amber when Title or Artists is blank).
   - **Subtle Artwork Color Tinting:** Extract the dominant vibrant accent color from the selected track's album art (via `SkiaSharp`) to softly tint the Album Art Header Card backdrop/border and the active audio scrubber's play button & progress track (adapting to light/dark themes).
   - **Crisp Cards & Text:** Use clean `1 px` borders without offscreen rasterized shadows over text so ClearType / font rendering stays razor-sharp on desktop displays.

