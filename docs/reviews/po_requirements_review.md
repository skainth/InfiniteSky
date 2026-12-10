# Principal Product Owner Review: Android Music Library Organizer

*Reviewed against:* `music_organizer_prd.md` and `wireframes_and_flows.md`  
*Perspective:* Music catalog operations, audio metadata standards, mobile UX, and platform/API sustainability.

---

## Executive Verdict
The core loop (**Discover → Fingerprint-First Identify → Multi-Source Art & Lyrics → Preview/Edit/Sync → Rename & Move**) is tightly scoped and genuinely solves a painful gap in existing Android taggers (most fail at either fingerprinting, multi-source synced lyrics, or resolution-aware art picking).

However, before engineering starts, there are **7 high-impact product & edge-case risks** that will cause real catalog corruption or user frustration in the wild, plus **6 high-leverage improvements** worth considering.

---

## Part 1: Critical Issues Identified & Recommended Fixes

### 1. Multi-Separator Parsing Will Corrupt Real Artist Names
- **The Issue:** Allowing `,`, `/`, and `;` simultaneously when parsing existing tags and typing in a plain text box creates silent data corruption for real catalog names:
  - `AC/DC` → splits into `AC` and `DC` → filename becomes `Back in Black - AC, DC.flac`
  - `Tyler, The Creator` or `Earth, Wind & Fire` → splits into two separate artists in the auto-suggest cache and MP3 `TPE1` tag.
- **Recommended Fix:**
  1. **Use only the user's configured separator** (e.g., `/` or `;`) when splitting the text box on save, rather than splitting on all three simultaneously.
  2. Show a tiny **read-only "Parsed Preview" line** right below the Artists text box (e.g., `Will save as: [Queen] • [David Bowie]`) so the user immediately catches accidental splits before hitting Save.
  3. Ship a small built-in **protected-names allowlist** (`AC/DC`, `Earth, Wind & Fire`, `Tyler, The Creator`, `Crosby, Stills, Nash & Young`, etc.) that never gets auto-split during library scanning/caching.

### 2. Album Art File-Size Bloat (3000×3000 PNGs Breaking Players)
- **The Issue:** Cover Art Archive frequently returns raw 3000×3000+ scans (10–25 MB PNGs). Embedding a 15 MB image into a 5 MB MP3 quadruples file size and causes many Android music players, car head units (Android Auto), and DAPs to fail rendering or crash with OOM.
- **Recommended Fix:**
  1. Make **file size + format** (`1400×1400 • 420 KB • JPG`) mandatory on every album art tile alongside pixel dimensions.
  2. Add a **Smart Optimize toggle** in Settings (e.g., *"Resize art larger than 1200×1200 or 1.5 MB to JPG 90%"*, optional/toggleable so audiophiles who want untouched art can still keep it).

### 3. Android SAF Does Not Support Atomic Rename/Move Across Folders
- **The Issue:** The PRD specifies atomic temp-file writes (Edge Case #4) and moving files to preconfigured folders (FR-6.4). Under Android 10+ **Storage Access Framework (SAF)**, `DocumentFile` has no atomic temp-swap or cross-tree `rename()`. A crash or low-storage event mid-write can corrupt an irreplaceable FLAC file.
- **Recommended Fix:** Explicitly define the **Safe SAF Write Protocol** in the PRD:
  1. Copy source audio stream to app private cache (`cacheDir`).
  2. Write tags/art/lyrics to the cached copy and verify audio header + tag integrity.
  3. Stream the verified file to the destination SAF URI (same folder with new name, or preconfigured destination folder), verify byte size matches, then delete the old file only after verification succeeds.

### 4. Spotify Scraping & API Terms of Service Risk
- **The Issue:** Scraping Spotify is brittle (breaks frequently with DOM/auth changes) and violates Spotify's ToS. Even the official Spotify Web API restricts permanently embedding/redistributing Spotify-hosted images outside a Spotify-connected playback experience, and requires managing OAuth client credentials.
- **Recommended Fix:**
  - Use **Cover Art Archive**, **iTunes Search API**, and **Deezer API** as the primary built-in, zero-auth, high-resolution (1000×1000+) album art providers.
  - Keep **Spotify** as an optional **"Bring Your Own API Key" (BYOK)** provider in Settings for personal use, rather than hard-coding credentials or maintaining a fragile scraper.

### 5. Filename Length & Character-Limit Edge Cases
- **The Issue:** `<Title> - <Artists>.<ext>` can easily exceed Android/FAT32/exFAT's **255-byte filename limit** on classical tracks, remix titles, or multi-feature hip-hop tracks—especially with non-Latin scripts (Hindi, Japanese, Korean, Cyrillic) where each character takes 3 bytes in UTF-8.
- **Recommended Fix:** Enforce a **UTF-8 byte-length validator** (e.g., max 240 bytes) in the Filename Preview. If exceeded, highlight the preview in amber and offer smart truncation (e.g., truncating the artist list with `et al.` or letting the user shorten the filename manually without altering the embedded tags).

### 6. Lyric Sync Slider Range (`±2.0s`) & Precision (`500 ms`) Limits
- **The Issue:**
  - **Range:** Album vs. radio edits or remasters with longer silence/intros are commonly off by **3–8 seconds**, exceeding `±2.0s`.
  - **Precision:** `500 ms` is half a beat at 120 BPM—users can easily hear a 200–250 ms timing lag against vocals.
- **Recommended Fix:** Keep the clean `-2.0s` to `+2.0s` (`500 ms` tick) slider as the primary control, and add two tiny polish touches:
  - Fine-tune **`[-100ms]` / `[+100ms]`** nudge buttons beside the offset readout.
  - Allow **cumulative apply** (or an expandable `±10s` toggle) for tracks whose intros differ by more than 2 seconds.

### 7. Missing "Instrumental" State & "Disc Number" Metadata
- **The Issue:**
  - When a track is instrumental (which LRCLIB explicitly flags via `instrumental: true`), showing `"No lyrics found"` feels like a lookup failure.
  - Multi-disc albums (e.g., 2-CD Deluxe Editions, Soundtracks) rely on **Disc Number** (`TPOS` / `DISCNUMBER`) so players don't interleave Track 1 of Disc 1 and Track 1 of Disc 2.
- **Recommended Fix:**
  - Show a clean **`Instrumental Track`** badge on Screen 5 when providers flag it.
  - Add **Disc Number** right next to Track Number on the Edit and File Details screens.

---

## Part 2: High-Leverage Product Improvements (Suggested)

### Quick Wins for v1 (High Value, Low Effort)
1. **Library Health Filters on Home Screen:** Add quick filter chips alongside `[All] [MP3] [FLAC]`:
   - **`Missing Art`**, **`Missing Lyrics`**, **`Untagged`**, **`Needs Rename`** (filename doesn't match `<Title> - <Artists>.<ext>`).
   - *Why:* Turns the Home screen from a passive file list into an actionable **organization dashboard** so you instantly see which tracks still need attention.
2. **Per-Field "Revert" Button on Edit Screen:** Alongside the `•` changed-field indicator on Screen 4, tapping a small undo icon (`↺`) reverts just that field back to the file's original embedded value—huge time saver when online lookup gets 9 fields right and overwrites 1 field you wanted to keep (like your custom Genre or Comments).
3. **120-Second Streaming Fingerprint Decode:** Ensure Chromaprint decodes only the first ~120 seconds of audio via streaming so fingerprinting a 150 MB 24-bit FLAC takes ~1–2 seconds instead of stalling on mobile storage.
4. **Match Confidence & Duration Delta Indicator:** On the Track Identification picker (Screen 3) and Lyrics picker (Screen 5), highlight duration mismatches in amber (e.g., local file is `04:08`, candidate is `06:12` → likely Extended/Live version, meaning synced lyrics won't match!).

### Strategic Additions for v2
5. **Session Undo / Metadata Backup Log:** Before overwriting a file, store a lightweight JSON snapshot of the previous tags + original path/filename in a local Room DB table so the user can view recent edits or roll back a mistake.
6. **Smart Folder Rules (Auto-Suggest Destination):** Learn or configure rules like *"Genre = Jazz → pre-select `/Music/Jazz` as destination folder"* to cut down repetitive taps when organizing dozens of tracks.

---

## Summary Checklist — What Would You Like to Adopt?
| # | Recommendation | Target |
| :--- | :--- | :--- |
| 1 | Parsed-artists preview line + single active write separator + protected-names allowlist | v1 |
| 2 | Mandatory file size on art tiles + optional auto-resize guardrail | v1 |
| 3 | Explicit SAF-safe cache-and-verify write/move protocol | v1 |
| 4 | Deezer + iTunes + CAA as primary art sources; Spotify as optional BYOK | v1 |
| 5 | 255-byte UTF-8 filename length guard | v1 |
| 6 | Optional `±100ms` nudge buttons alongside the `±2s / 500ms` sync slider | v1 |
| 7 | Disc Number field + `Instrumental` lyrics badge | v1 |
| 8 | Library Health filter chips (`Missing Art`, `Missing Lyrics`, `Needs Rename`) | v1 |
| 9 | Per-field Revert (`↺`) + duration mismatch warning on lyrics/track matches | v1 |
