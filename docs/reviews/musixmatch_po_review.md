# Principal Product Owner Review: Lyrics Experience (Musixmatch Perspective)

*Reviewed against:* [music_organizer_prd.md](file:///C:/Users/sukhj_fblwocg/.gemini/antigravity/brain/52f15f3c-969e-4385-9ea7-631fda3eb998/music_organizer_prd.md) and [wireframes_and_flows.md](file:///C:/Users/sukhj_fblwocg/.gemini/antigravity/brain/52f15f3c-969e-4385-9ea7-631fda3eb998/wireframes_and_flows.md)
*Focus:* Getting lyrics right: sourcing, matching, timing, LRC format, encoding, licensing, and the sync UX.

---

## Executive Verdict
Putting synced lyrics first, letting users pick from several sources, and having a dedicated sync screen with live playback are the right calls. Most taggers treat lyrics as an afterthought, so this is a real differentiator.

The weak spot is that the PRD treats lyrics as **a block of text with timestamps**. In reality, LRC is a loosely defined format with many variants, and timing quality depends on matching, the edit/version of the track, and even the user's headphones. Below are **10 issues** that will produce wrong or corrupted lyrics in real use, followed by **8 enhancements**.

---

## Part 1: Issues & Recommended Fixes

### 🔴 1. The offset direction is undefined, and existing `[offset:]` tags will cause double-shifting
- **Issue:**
  - Many LRC files already include a header such as `[offset:+500]`. Players that honor it shift the lyrics on their own. If our app *also* bakes a shift into the timestamps and leaves the header alone, compliant players apply it twice.
  - In the LRC convention, a **positive `[offset:]` makes lyrics appear *earlier***. Our UI uses `+` = **Later**. Without a spec, engineers will implement it either way.
- **Fix:**
  1. Define it explicitly: *UI offset `+N ms` adds N ms to every timestamp, so lyrics appear later.*
  2. When loading lyrics, **fold any existing `[offset:]` value into the timestamps and remove the header** so only one source of truth gets written.
  3. Show the effective offset that was loaded (e.g., *"Applied existing file offset: −300 ms"*).

### 🔴 2. Shifting timestamps must handle every LRC variant
- **Issue:** "Shift all LRC timestamps" breaks on common real-world forms:
  - **Lines with several timestamps** (compressed choruses): `[00:12.00][01:30.00]Under pressure`
  - **Enhanced / word-level LRC** (karaoke): `[00:28.40]<00:28.40>Pressure <00:28.90>pushing <00:29.30>down`. If only the line timestamps move, the word timings stay behind and karaoke players break.
  - **Header tags** (`[ti:]`, `[ar:]`, `[al:]`, `[length:]`, `[by:]`) must not be treated as lyric lines.
  - **Precision:** sources mix `[mm:ss.xx]` (centiseconds) and `[mm:ss.xxx]` (milliseconds).
- **Fix:** Add an **LRC Parser/Serializer spec** to the PRD:
  - Parse all timestamps on a line plus any inline `<mm:ss.xx>` word timestamps, and shift all of them.
  - Keep header tags (except `[offset:]`, see #1).
  - Write out `[mm:ss.xx]` consistently and sort lines by time.
  - When clamping to `00:00.00`, merge lines that land on the same timestamp in their original order instead of dropping them.

### 🔴 3. Bluetooth latency will trick users into saving the wrong offset
- **Issue:** Bluetooth headphones add roughly **150–300 ms** of output latency. If the sync preview uses the raw playback position, lyrics look late. The user then "fixes" it with −200 ms and **saves their headphones' latency into the file**, which makes the lyrics wrong on every other device. With the new ±100 ms precision, this is the main source of error.
- **Fix:**
  1. Drive the lyric highlight from a **latency-compensated playback position** (Media3/ExoPlayer audio timestamp APIs).
  2. When a Bluetooth output is active, show a small banner: *"Bluetooth audio detected. For accurate sync, use wired or speaker output."*
  3. v2: an optional **device latency calibration** saved in app settings. It is used only for previews and never written into the file.

### 🟠 4. A single constant offset can't fix drift or structural differences
- **Issue:** The slider only handles a **constant** offset. Lyrics taken from a different edit (radio vs. album, an added intro, a missing bridge) or from a different-speed master **drift**: they're fine at the start and 4 s off by the end. Users will keep nudging the slider and never get it right.
- **Fix:**
  - **v1 (cheap):** In the sync screen, **tap any lyric line to seek** the audio to that timestamp, so users can check sync at the start, middle, and end in seconds. Show a hint when sync looks good at the start but bad at the end: *"Timing drifts. These lyrics may be from a different version."*
  - **v2:** **Two-point alignment**: the user pins the first and last lines while listening, and the app stretches the timestamps between them linearly.

### 🟠 5. The lyrics lookup query and duration tolerance aren't specified
- **Issue:**
  - The wireframe query is `Under Pressure - Queen`. Raw titles like `Under Pressure (Remastered 2011)` or `Song (feat. X)` return few or wrong matches.
  - Synced lyrics are **only valid for a duration-matched recording**. Without thresholds, a synced result for a version that is 2 minutes longer looks just as valid as a perfect match.
- **Fix:**
  1. Run lyrics lookup **after identification**, using the *final edited* Title, Artist, Album, and **duration**, and pass recording identifiers (MBID/ISRC) to providers that accept them.
  2. **Normalize the query** with fallbacks: strip `(feat. …)`, `- Remastered YYYY`, `(Live)`, and similar suffixes, then retry with just the primary artist.
  3. Set **duration tolerance bands** for synced results: **≤ 2 s ✓ green**, **2–5 s ⚠ amber**, **> 5 s 🔴 "timing likely wrong"** (still selectable, ranked lower).

### 🟠 6. "Show all results" with no ranking or de-duplication will be noisy
- **Issue:** Many lyrics sources mirror the same data, so users will see 3–4 identical cards. The PRD orders results by *type* (synced first) but says nothing about order *within* each group.
- **Fix:**
  - **Collapse identical results** into one card ("Also found on: Source B, Source C").
  - **Rank within each group** by duration difference, then title/artist match, then **completeness** (line count, whether lyrics cover the full track length), then source reliability.
  - **Pre-select the best synced match** (never auto-save it), so the common case takes one tap.

### 🟠 7. Text encoding, language code, and stale lyric frames
- **Issue:**
  - **The ID3 version is never decided.** The PRD table lists "v2.3 / v2.4", and the ID3 version setting was dropped. This matters for lyrics: a USLT frame written with Latin-1 encoding turns Hindi, Japanese, Korean, Arabic, or accented text into **garbled characters**.
  - `USLT` requires a **3-letter language code** and a description. Leaving placeholders (`XXX`/blank) confuses some players.
  - Files often already contain **several USLT frames**, or FLAC keys such as `UNSYNCEDLYRICS` / `UNSYNCED LYRICS`. If we add ours alongside them, players may keep showing the old lyrics.
- **Fix:**
  1. Decide the ID3 version. **Recommended: ID3v2.4 with UTF-8** (or v2.3 with UTF-16 if Windows Explorer compatibility matters). Never write Latin-1 for lyrics.
  2. Set the USLT language from the lyrics (auto-detected, editable, defaulting to the device language) with an empty description.
  3. On save, **remove all existing lyric frames and keys** (`USLT`, `SYLT`, `LYRICS`, `UNSYNCEDLYRICS`, `UNSYNCED LYRICS`) before writing the single new one. Show this in the change preview.

### 🟠 8. Licensing, terms of service, and truncated lyrics
- **Issue:** Lyrics are copyrighted, and "additional lyrics providers" is open-ended.
  - Scraping lyrics websites violates their terms and breaks often.
  - **Free or limited lyrics APIs (including Musixmatch's own free tier) return *partial* lyrics with a legal footer** (e.g., `******* This Lyrics is NOT for Commercial use *******`). Embedding those into a user's file is a bad outcome.
- **Fix:**
  1. Keep an **allowlist of providers with documented terms**: LRCLIB to start, others only via official APIs (BYOK where required, the same pattern as the earlier Spotify decision).
  2. **Detect truncated or footer-marked lyrics** and either reject them or label them clearly as *"Partial lyrics"*, never pre-selected.
  3. Position the app as a **personal library tool**: lyrics are only written into the user's own files and never redistributed. Revisit before any Play Store release.
  4. Optionally save provenance in `TXXX:LYRICS_SOURCE` (MP3) / `LYRICS_SOURCE` (FLAC).

### 🟡 9. No validation or clean-up when editing and saving lyrics
- **Issue:** The free-text lyrics editor makes it easy to save broken LRC: malformed timestamps (`[0:28.4]`, `[00:28:40]`), lines out of order, timestamps past the end of the track, HTML entities (`&#39;`), mixed line endings, or leftover ad lines.
- **Fix:**
  - **Inline validation:** highlight malformed timestamps in red, and warn about timestamps past the track length or out of order.
  - **Clean up on save:** normalize line endings, decode HTML entities, trim whitespace, and sort by timestamp.
  - **Detect the type badge from the content:** if the user removes all timestamps, the badge switches to *Regular* and the Sync button is disabled.
  - Add a **"Strip timestamps"** action to turn synced lyrics into regular lyrics.

### 🟡 10. Trade-off of storing synced lyrics in USLT (keep it, but document it)
- **Issue:** Your USLT decision is pragmatic and matches how Poweramp, Musicolet, and Symfonium read synced lyrics. Players without LRC support, however, will show raw `[00:28.40]` prefixes.
- **Fix:** Keep USLT. Note the trade-off in the PRD, and rely on the "Strip timestamps" action (#9) for users whose main player lacks LRC support.

> [!NOTE]
> **Previously deferred, worth reconsidering:** *Instrumental detection.* LRCLIB explicitly flags instrumental tracks. Without handling this, users who see "no lyrics found" may embed lyrics from a *vocal* version of the track. Adding one "Instrumental (per LRCLIB)" result row is a small change.

---

## Part 2: Enhancements

### Recommended for v1 (high value, low effort)
1. **Tap a line to seek** (Sync screen and lyrics preview): jump the audio to any lyric line. This is the fastest way to verify sync, and it also makes #4 practical.
2. **"Tap to align" one-tap sync:** play the track and press **"Now!"** when the first vocal line starts. The app calculates the offset and sets the slider for you. Most users find this faster and more accurate than dragging a slider.
3. **Auto-fill Lyricist/Composer** from the lyrics provider's writer credits when MusicBrainz has none (shown as a suggestion with Revert `↺`).
4. **Lyrics result cache and polite API use:** cache provider responses per track (e.g., for 7 days), send the descriptive `User-Agent` that LRCLIB and MusicBrainz require, and respect MusicBrainz's limit of 1 request per second.

### Strategic for v2
5. **Tap-to-sync creator:** turn *Regular* lyrics into *Time-Synced* lyrics by tapping along line by line while the song plays (the core Musixmatch contributor flow). This fills the biggest coverage gap, since many tracks only have regular lyrics.
6. **Word-level (karaoke) preview and editing** for enhanced LRC.
7. **Translations and romanization:** extra `USLT` frames with different language codes (useful for K-pop, J-pop, Hindi, and Punjabi libraries), with a language switcher in the preview.
8. **Contribute back:** optionally publish user-corrected synced lyrics to LRCLIB through its official publish API, improving the shared dataset.

### Suggested success metrics (local-only, no telemetry required)
- **Lyrics coverage:** % of processed tracks saved with any lyrics, and % saved with **synced** lyrics.
- **Sync quality signal:** % of synced lyrics that needed an offset, and the average absolute offset applied, broken down by provider. This shows which sources to rank higher.
- **Time to tag:** median time from opening a file to saving it.

---

## Decision Checklist
| # | Recommendation | Severity | Suggested Target |
| :--- | :--- | :--- | :--- |
| 1 | Define offset direction; fold in and remove existing `[offset:]` headers | 🔴 | v1 |
| 2 | LRC parser/serializer spec (multi-timestamp lines, word timings, headers, precision) | 🔴 | v1 |
| 3 | Latency-compensated preview + Bluetooth warning | 🔴 | v1 (calibration v2) |
| 4 | Tap-line-to-seek + drift hint (two-point alignment in v2) | 🟠 | v1 / v2 |
| 5 | Normalized lyrics query using final metadata + duration tolerance bands | 🟠 | v1 |
| 6 | De-duplicate, rank within groups, pre-select best match | 🟠 | v1 |
| 7 | Decide ID3 version (UTF-8/UTF-16), USLT language code, clean up stale lyric frames | 🟠 | v1 |
| 8 | Provider allowlist, partial-lyrics detection, personal-use stance, optional source tag | 🟠 | v1 |
| 9 | Inline LRC validation, clean-up on save, auto type badge, "Strip timestamps" | 🟡 | v1 |
| 10 | Document the USLT synced-lyrics trade-off | 🟡 | v1 (docs only) |
| E1–E4 | Tap-to-seek, Tap-to-align, credit auto-fill, caching and polite API use | Enhancement | v1 |
| E5–E8 | Tap-to-sync creator, karaoke, translations, contribute back | Enhancement | v2 |
