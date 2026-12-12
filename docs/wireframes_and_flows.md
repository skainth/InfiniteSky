# Wireframes & Screen Flows: Music Library Organizer (Android + Windows, v1)

## 1. High-Level Screen Flow

```mermaid
flowchart LR
    Onboard["9. Onboarding & Permissions"] -->|Folders granted| Home["1. Home / Library"]
    Home -->|Tap file| Details["2. File Details"]
    Home -->|Tap 'Search' action| Identify["3. Track Identification Sheet"]
    Home -->|Tap Settings icon| Settings["7. Settings & Folders"]
    Settings -->|Tap 'Sources & API Keys'| ApiKeys["8. Sources & API Keys"]
    Details -->|Tap 'Search'| Identify
    Details -->|Tap 'Edit'| Edit["4. Metadata Preview & Edit"]
    Identify -->|Pick match or Skip (Android)| Edit
    Identify -->|Pick match (Windows Desktop)| Home
    Edit -->|Tap 'Search / Edit Lyrics'| LyricSelect["5. Lyrics Search / Select / Edit"]
    LyricSelect -->|Tap 'Adjust Sync' (if synced)| LyricSync["6. Lyrics Sync Adjustment"]
    LyricSync -->|Apply Offset| LyricSync
    LyricSync -->|Save to File| Home
    LyricSync -->|Cancel| LyricSelect
    LyricSelect -->|Use Lyrics| Edit
    Edit -->|Save & Confirm| SaveDialog{"Collision / External Change Check"}
    SaveDialog -->|No conflict / Resolved| Done["Saved, Renamed & Optional Move"]
    Done --> Home
```

---

## 2. Screen-by-Screen Wireframes

### Screen 1: Home / Library Screen
*Goal: Quickly browse selected folders, sort newest additions to the top, or search for an individual MP3/FLAC file.*

```text
+------------------------------------------+
|  Music Organizer            [+ Folder] ⚙ |
+------------------------------------------+
| [ 🔍 Search filename, title, artist... ] |
+------------------------------------------+
| Source: [All (2) v]  [All] [MP3] [FLAC]  |
| Sort:   [ 📅 Date Added (Newest)   v ]   |
+------------------------------------------+
| ⚠ Access lost: /SDCard/Unsorted          |
|   [ Re-grant ]  [ Retry ]  [ Remove ]    |
+------------------------------------------+
| 142 files found                          |
|                                          |
| +------+  track_01_unknown.flac          |
| |  ♪   |  FLAC • 984 kbps • Added today  |
| +------+  /Music/Downloads [Search] [ ⋮ ]|
|------------------------------------------|
| +------+  Bohemian Rhapsody - Queen.mp3  |
| | ART  |  Queen • A Night at the Opera   |
| +------+  MP3 • 320 kbps • [Search] [ ⋮ ]|
|------------------------------------------|
| +------+  under_pressure_rip.flac        |
| | ART  |  Queen, David Bowie             |
| +------+  FLAC • 1024 kbps [Search] [ ⋮ ]|
+------------------------------------------+
```
- **Sort menu:** Defaults to **Date Added (Newest first)** so newly added files appear at the top. Other options: `Date Added (Oldest)`, `File Name (A–Z)`, `Title`, `Artist`, `Date Modified`. Renaming/moving via the app preserves original Date Added.
- **Tap a row:** Opens **File Details Screen** (Screen 2).
- **Tap `[Search]`:** Launches **Track Identification Sheet** (Screen 3) directly.
- **Tap `[ ⋮ ]`:** Quick menu (`View Details`, `Edit`, `Search`).
- **Track row visuals:** `44×44` rounded cached album art thumbnail (indigo-violet gradient `♪` fallback) + metadata completeness pills (`Art ✓`, `Synced ♪` / `Lyrics`, `Needs Tags`).
- **Filter buttons (`All`, `MP3`, `FLAC` and Lyrics: `All`, `With Lyrics`, `No Lyrics`):** Calm secondary buttons with accent border + bold text on the active filter so users can browse all tracks, only tracks with embedded lyrics, or only tracks missing lyrics.
- **Source dropdown:** Switch between all configured source folders or filter to a specific folder.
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
| AUDIO TECHNICAL DETAILS                  |
|  Bit Rate:     984 kbps                  |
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
|        Querying AcoustID & MusicBrainz   |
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
|                                          |
|            [ Search Online ]             |
+------------------------------------------+
```

---

### Screen 4: Metadata Preview & Edit Screen
*Goal: Review fetched data, pick the best album art by resolution, verify with audio playback, edit any field, choose save destination, and confirm exact filename.*

```text
+------------------------------------------+
| ←  Edit Metadata             [Re-Search] |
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
| ℹ Exceeds 2 MB — will auto-resize to     |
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
|   Year:         [ 1982 ]                 |
| • Genre:        [ Rock             ] [↺] |
|                 (Auto-suggests cached)   |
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
| [STICKY BOTTOM BAR]                      |
| 📁 [✨ Rock Classics ▾]   [ Save Changes ]|
| Under Pressure - Queen, David Bowie.flac |
+==========================================+
```
- **Sticky Bottom Save & Destination Bar:** Always visible at the bottom of the screen with the live resulting filename, a tappable destination pill (`📁 In-place ▾` or `✨ Rock Classics ▾` opening a quick destination bottom sheet), and the **`Save Changes`** button (secondary style, **enabled only when `HasUnsavedChanges == true`**). On Android, **automatically hides while the soft keyboard is open** (and reappears when dismissed) so inputs, autocomplete dropdowns, and `Will save as:` stay unobstructed.
- **Unsaved Changes Guard:** Pressing Back (`←`) after making edits prompts `Discard unsaved changes?` (`[Keep Editing]` / `[Discard]`).
- **Essential Fields vs. Collapsible Credits & More:** Keeps the top of the screen focused on core tags (`Title`, `Artists`, `Album`, `Year`, `Genre`); `Credits & More` (`Album Artist`, `Track`, `Lyricist`, `Composer`, `Comments`) starts **expanded by default** and remains collapsible.
- **Album Art Full-Screen Lightbox (`⤢`):** Tapping `⤢` or long-pressing any album art tile opens a swipeable full-screen lightbox showing full visual sharpness, dimensions, file size, source, and `[Select This Cover]`.
- **Per-field Revert (`↺`):** Any field modified from the file's original tags shows a `↺` button to restore its original value with a single tap.
- **Parsed Artists Preview:** Read-only preview (`Will save as: [Queen] • [David Bowie]`) right below the Artists input so accidental separator splits are caught before saving.
- **2 MB Album Art Auto-Resize Notice:** Any selected artwork over 2 MB shows an inline notice confirming it will be automatically resized (≤ 1200 px width, proportional height) to stay under 2 MB before saving.
- **Smart Folder Rule Suggestion:** If a Smart Folder Rule matches (e.g., `Genre = Rock`), the destination pill pre-suggests that folder with a `✨` badge (tap the pill to switch back to In-place or another folder).
- **Artists, Album Artist & Genre plain text input + Auto-Suggest (v1):** Enter multiple values separated by `/`, `,`, or `;`. Typing triggers an inline autocomplete dropdown from the local library cache, matching the active segment after the last separator (e.g., `Queen/Dav` or `Queen; Dav` → completes `David Bowie`). When saving, the app writes MP3 tags using the configured separator (default `/`), writes multiple Vorbis tags in FLAC, and always joins multiple artists with `, ` for the filename. *(Interactive chips planned for v2.)*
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
- **Duration Tolerance Bands:** Each result shows its duration vs. the local file: **≤ 2 s ✓ green**, **2–5 s ⚠ amber**, **> 5 s 🔴 "timing likely wrong"** (still selectable, ranked lower).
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
- **Basic Active Line Highlight:** Active line renders bold in the theme accent color with a crisp left accent indicator bar on a subtle rounded background pill inside a centered `≤760 px` reading column; past lines are dimmed; upcoming lines are normal text; auto-scroll keeps the active line centered (pauses on manual scroll with a `Back to current line` chip). Header displays track subtitle, line count, duration, language, and a `📋 Copy` action; `-5s / ▶ / +5s` transport and `Space` / `Esc` desktop shortcuts make auditioning effortless.
- **Shared Sticky Confirmation Bar & Quick Filters (Screen 5):** A sticky bottom bar across both `Search & Select` and `Edit Text` shows the live selection summary (`Provider • Type • Lines • Lang`) with `Cancel` and `Use Selected Lyrics` for 1-click confirmation; when both synced and regular results exist, quick filter chips (`All`, `Synced`, `Regular`) narrow the list instantly.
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
- **Apply Preview (Stay on Screen):** Commits the current offset into the live preview timestamps (resetting the relative slider to `0 ms` while showing a **`Total shift: ±N ms`** badge beside `SYNC OFFSET`) **without** writing to the file and **without** leaving Screen 6, so users can iteratively test and fine-tune different offset values.
- **Save to File (Return to Home):** Only when satisfied does the user tap **Save to File**, which writes the final shifted LRC timestamps (preserving the selected/auto-detected ISO 639-2 language code) directly to the audio file via the Safe Write protocol and returns to the **Home** screen. Pressing **Back** while unsaved sync edits exist prompts `"Discard Sync Changes?"` before leaving.

---

### Screen 7: Settings & Folder Manager
*Goal: Manage source folders and preconfigured destination folders cleanly.*

```text
+------------------------------------------+
| ←  Settings & Folders                    |
+------------------------------------------+
| SOURCE FOLDERS (Scan for MP3 / FLAC)     |
|  📁 /Internal/Music/Downloads       [ ✕ ]|
|     Can read ✓ • Can write ✓             |
|  📁 /SDCard/Unsorted Audio          [ ✕ ]|
|     Can read ✓ • Read-only ⚠             |
|  [ + Add Source Folder ] [ ↻ Rescan ]    |
+------------------------------------------+
| PRECONFIGURED DESTINATION FOLDERS        |
|  (Shown as move targets on Save)         |
|  📁 Rock Classics  (/Music/Rock)    [ ✕ ]|
|  📁 Jazz           (/Music/Jazz)    [ ✕ ]|
|  📁 Soundtracks    (/Music/OST)     [ ✕ ]|
|  [ + Add Destination Folder ]            |
+------------------------------------------+
| SMART FOLDER RULES (Auto-Suggest Move)   |
|  Genre = Rock   → Rock Classics     [ ✕ ]|
|  Genre = Jazz   → Jazz              [ ✕ ]|
|  [ + Add Smart Rule ]                    |
+------------------------------------------+
| TAGGING & NAMING                         |
|  Tag Separator (Artist/Album Artist/     |
|  Genre):          [ /  (or , / ;)     v ]|
|  MP3 Tag Version:       ID3v2.4 (UTF-8)  |
|  MP3 Lyrics Frame:      USLT             |
|  Album Art Max Size:    2 MB (≤1200px w) |
|  Invalid Filename Chars: [Replace w/ _ v]|
+------------------------------------------+
| ONLINE SOURCES & MULTI-DEVICE            |
|  🔑 Sources & API Keys               [>] |
|  ⇄  Export / Import Settings         [>] |
+------------------------------------------+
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

### Screen 10: Windows Desktop Main Window (Two-Pane Layout)
*Goal: Take advantage of wider Windows desktop screens with side-by-side browsing and editing, full Album Art + Credits + Tech Specs parity, drag-and-drop, and keyboard shortcuts.*

```text
+------------------------------------------------------------------------------+
| InfiniteSky Music Organizer  [↻ Refresh] [+ Folder] [🔑 Sources] [⚙ Settings]|
+-----------------------------------+------------------------------------------+
| [🔍 Search (Ctrl+F)            ]  | File Details / Edit  [*Search*] [Save]   |
| Source: [All v] [All][MP3][FLAC]  |------------------------------------------|
| Lyrics: [All][With Lyrics][No Lyr]| [STICKY] [ ▶ ] 00:42 ━━●━━━━━━━━━ 04:08  |
| Sort:   [Date Added ↓ v]  142     |------------------------------------------|
|-----------------------------------|  +--------+  Under Pressure        [FLAC]|
| > [ART] Under Pressure - Queen…   |  |  ART ⤢ |  Queen / David Bowie         |
|   FLAC • 984 kbps • Queen         |  | 112×112|  Hot Space (1982)            |
|   [Art ✓] [Synced ♪]              |  +--------+  FLAC • 984 kbps • 44.1 kHz  |
|-----------------------------------|  [1200×1200 • 380KB] [🔍 Find Art]       |
|   [ ♪ ] track_01_unknown.flac     |  [Inspect ⤢] [Change Art] [🔗 Paste URL] |
|   FLAC • 1024 kbps                |  [📋 Paste Image*] [Remove]              |
|   [Needs Tags]                    |  (Horizontal online art strip on demand) |
|                                   |  EMBEDDED METADATA / EDIT FORM (≤840px)  |
|                                   |  • Title:   [ Under Pressure     ] [↺]   |
|                                   |  • Artists: [ Queen / David Bowie] [↺]   |
|                                   |    Will save as: [Queen] • [David Bowie] |
|                                   |  • Album:   [ Hot Space          ] [↺]   |
|                                   |  • Year:[1982][↺] • Genre:[Rock    ][↺]  |
|                                   |  Lyrics:  ● Time-Synced [Search][⏱ Sync] |
|                                   |------------------------------------------|
|                                   |  CREDITS & MORE (Expanded) [Collapse ▲]  |
|                                   |  Album Artist / Track / Lyricist /       |
|                                   |  Composer / Comments (• + Revert ↺)      |
|                                   |------------------------------------------|
|                                   |  FILE INFO & AUDIO TECH    [Expand ▾]    |
|   [ Drop MP3 / FLAC file here ]   |  Left: File Info | Right: Audio Specs    |
+-----------------------------------+------------------------------------------+
| Shortcuts: Ctrl+F Search • Ctrl+S Save • F5 Refresh • Space Play/Pause       |
+------------------------------------------------------------------------------+
```
- **Button Prominence & State:** **`Search`** is the primary accent CTA in the right-pane header; **`↻ Refresh`**, **`+ Folder`**, **`Sources`**, **`Settings`**, **`All`/`MP3`/`FLAC`**, **`🔍 Find Art`**, **`Inspect ⤢`**, **`Change Art`**, and inactive **`Save (Ctrl+S)`** use calm secondary buttons. **`Save (Ctrl+S)`** enables and highlights in primary accent color only when `CanSaveChanges == true` (`HasUnsavedChanges && !IsReadOnlyBlocked`).
- **Inline Desktop Search Return:** Clicking **`Search`** opens Screen 3 (`TrackIdentificationPage`); selecting a match enriches metadata and applies it directly back into the right-hand inspector pane (showing `•` diff dots, `↺` reverts, lighting up `Save`, and displaying a non-blocking toast) without pushing a duplicate full-screen `EditMetadataPage`.
- **On-Demand Album Art Picker, Paste URL & Clipboard Paste:** Online album art is fetched only when clicking **`🔍 Find Art`**, showing a horizontal selectable tile strip inside the Album Art card (with dimensions, source badge, and `⤢` lightbox expand). **`🔗 Paste URL`** downloads and validates an image from an HTTP/HTTPS URL (auto-prefilled if clipboard text is a URL), and **`📋 Paste Image`** appears dynamically whenever the OS clipboard contains image data.
- **Desktop Parity, Complete Paths & Recovery:** The left pane renders the Access-Lost recovery banner (`Re-grant` / `Retry` / `Remove`) above the track list when any source folder becomes unreachable. The right pane renders inline auto-suggest dropdowns under `Artists`, `Genre`, and `Album Artist`, an amber Read-Only notice banner when a track or its owning source folder is read-only (unblocking when a writable destination folder is selected), an inline missing-file recovery card (`↻ Rescan Folders` / `Remove from Index`), and a bottom destination bar displaying both the **complete `Current:` path** and **complete `Save to:` path** (wrapping cleanly in full without truncation and highlighting in accent color whenever renamed or moved), all within a single `≤840 px` aligned column with a floating bottom confirmation toast.

---

## 3. Confirmed UX & Interaction Decisions

1. **Sticky Audio Scrubber:** Pinned to the top of the Edit screen so playback and time-synced lyrics verification remain accessible while scrolling, subtly tinted by the selected track's dominant artwork color.
2. **Artists Input Style (v1 vs. v2):** Plain text input box in v1 (multiple artists separated by `/`, `,`, or `;`, with helper text and a Parsed Preview line). Interactive artist chips deferred to v2.
3. **Post-Save Navigation:** After saving (and renaming/moving) a file, navigate back to the **Home** screen with the recently edited file pre-selected and scrolled into view so the user can immediately see its updated filename, tags, and artwork in context.
4. **Source & Destination Folder Overlap:** Allowed — a preconfigured destination folder can also be configured as a source folder so users can browse and re-edit already organized tracks.
5. **Iterative Lyrics Sync Preview Before Saving:** On Screen 6, adjusting or tapping **Apply Preview** updates the live preview timestamps without writing to disk or leaving the screen; only tapping **Save to File** writes to disk and returns to Home.
6. **Consistent Button Hierarchy & Proportions:** Across Desktop and Mobile, **`Search`** is the primary CTA, **`Edit`** opens manual editing, utility/filter buttons stay calm secondary, **`Save`** enables and highlights in accent color only when attributes change, **Credits & More** starts expanded by default, and non-home screens cap content width to `680–840 px` on wide displays.
7. **On-Demand Online Album Art Lookup:** Online cover art providers are queried only when the user explicitly clicks **`🔍 Find Art`** (never automatically on track selection), preventing unnecessary network requests and cross-track race conditions.
8. **Desktop Inline Search → Edit Flow:** On Windows Desktop, selecting a match on `TrackIdentificationPage` applies the candidate directly into `DesktopMainPage`'s right-hand inspector pane (eliminating the full-screen `EditMetadataPage` detour), while Android keeps full-screen `EditMetadataPage` navigation.
9. **No Automatic Folder Moves (Confirm Before Move):** Saving always defaults to **In-place**; Smart Folder Rule matches appear only as passive suggestions on the destination pill (`📁 In-place (✨ Suggest: …) ▾`) and never auto-move files. Moving a file to a different destination folder happens only after the user explicitly selects that folder **and** confirms the **`Confirm File Move`** dialog showing full `Current` and `Move to` paths.
