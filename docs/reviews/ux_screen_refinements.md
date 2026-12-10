# Screen-by-Screen UX Refinement Audit (Android + Windows)

*Reviewed against:* [wireframes_and_flows.md](file:///C:/Users/sukhj_fblwocg/.gemini/antigravity/brain/52f15f3c-969e-4385-9ea7-631fda3eb998/wireframes_and_flows.md)  
*Focus:* Mobile thumb ergonomics, soft-keyboard behavior, visual clutter, playback continuity, and Windows desktop interaction patterns.

---

## Screen 1: Home / Library Screen
- **Issue:** Stacking 4 separate header rows (App Bar + Search Bar + Source/Format row + Sort row) consumes ~40% of a phone screen before the first audio file appears.
- **Refinement:**
  1. **Single Compact Filter/Sort Strip:** Combine Source, Sort, and Format into one horizontally scrollable pill row: `[All Folders ▾] [Date Added ↓ ▾] [All] [MP3] [FLAC]`. This reveals 2–3 extra tracks above the fold.
  2. **Clear Tagged vs. Untagged Visual Cue:** When a file has embedded Title/Artist tags, show `Title` bold and `Artist • Album` below; when untagged, show the raw `filename` in bold with a subtle muted `Untagged` label so raw downloads stand out immediately.

## Screen 2: File Details Screen
- **Issue:** The audio scrubber sits near the top under the album art, while `Lyrics [Expand v]` sits halfway down. Expanding a 50-line synced lyric scrolls the player off-screen, forcing the user to scroll back up to pause or scrub.
- **Refinement:**
  1. **Collapsible Sticky Mini-Player:** When scrolling past the Album Art header, pin the compact play/pause scrubber to the top (matching Screen 4's behavior) so users can scrub while reading expanded synced lyrics.
  2. **Tap-to-Copy File Path:** Add a small copy icon (`⧉`) next to the File Path / File Name so users can quickly copy paths on Windows or Android.

## Screen 3: Track Identification Sheet
- **Issue:** When a file is named `track_01_unknown.flac` and lookup returns 3 similar candidates (Studio vs. Live vs. Remaster), Screen 3 has **no audio preview**—the user has to close the sheet just to listen to the track! Also, if fingerprinting is off due to a missing AcoustID key, sending them through Settings → Sources → AcoustID takes 5 taps.
- **Refinement:**
  1. **Inline Mini Play/Pause Strip:** Add `[ ▶ ] track_01_unknown.flac • 04:08` at the top of Screen 3 so users can audition the track while comparing candidate matches.
  2. **One-Tap AcoustID Key Shortcut:** When fingerprinting is skipped because no AcoustID key is set, make the notice directly actionable (`[ Add Key → ]`) to open AcoustID key entry in a sheet and resume fingerprinting right after saving.

## Screen 4: Metadata Preview & Edit Screen
- **Issue (Mobile Soft-Keyboard Collision):** With a Top App Bar + Sticky Audio Scrubber + Sticky Bottom Save Bar all pinned simultaneously, opening the Android keyboard (~40% of screen height) leaves only ~25% of the viewport for the active text field, autocomplete dropdown, and `Will save as:` preview!
- **Refinement:**
  1. **Keyboard-Aware Sticky Bars:** Automatically hide the **Sticky Bottom Save Bar** while the soft keyboard is visible (restoring it immediately when the keyboard dismisses), giving full room to the input field and autocomplete dropdown.
  2. **Unsaved Changes Guard:** If the user taps Back (`←`) after editing fields or lyrics, show a lightweight confirmation (`Discard unsaved changes?` — `[Keep Editing]` / `[Discard]`) so work isn't lost by an accidental back gesture.

## Screen 5: Lyrics Search, Select & Edit Screen
- **Issue:** Having a top-right `[Use Lyrics]` button, radio buttons, `[Preview]`, and `[⏱ Sync]` creates mild ambiguity about whether tapping a card selects it or opens preview. Also, raw LRC text in Tab 2 (`Edit Text`) is visually dense when timestamps and lyrics share the same plain text styling.
- **Refinement:**
  1. **Consistent Bottom CTA & Clear Card Tap:** Tap anywhere on a lyric card to select it (highlighted border), keep `[Preview]` as an explicit pill, and place **`[Use Selected Lyrics]`** in a sticky bottom bar (consistent with Screen 4).
  2. **Timestamp Syntax Tinting in Edit Tab:** Render `[mm:ss.xx]` timestamps in a subtle accent color inside Tab 2 (`Edit Text`) so users can easily spot and edit lyric words without accidentally breaking brackets.

## Screen 6: Lyrics Sync Adjustment Screen
- **Issue (Thumb Gymnastics):** Placing `[-5s] [▶] [+5s]` at the **top** of the screen while `Now!` and the offset slider are at the **bottom** forces the user's thumb to jump across the entire phone screen repeatedly while syncing.
- **Refinement:**
  1. **Bottom Thumb-Zone Control Dock:** Give the **upper ~55%** of the screen purely to the Live Synced Preview (with a slim passive progress indicator), and group **all interactive controls** (`[-5s] [▶] [+5s]` + scrubber + `[⚡ Now!]` + `[-100ms] [ms] [+100ms]` + slider) together in the **lower thumb zone**. This makes one-handed mobile syncing effortless.

## Screen 7 (Settings) & Screen 8 (Sources & API Keys)
- **Issue:** On Screen 8A, drag-to-reorder handles (`☰`) next to toggle switches can cause accidental toggles when dragging on touchscreens.
- **Refinement:** Keep the drag handle (`☰`) pinned cleanly to the far left with generous touch padding, and show a subtle **"Drag to set priority"** hint only when 2+ providers in a category are enabled.

## Screen 9: Onboarding & Permissions
- **Issue:** After picking a folder in Step 2, seeing only `Can read ✓ • Can write ✓` doesn't confirm whether the user picked the *right* folder (e.g., they might accidentally pick an empty folder).
- **Refinement:** Show an immediate **quick file count** right on the granted folder card (`📁 /Internal/Music • 142 MP3/FLAC files • Can read ✓ Can write ✓`) so the user gets instant confirmation they picked the right directory.

## Screen 10: Windows Desktop Main Window
- **Issue:** Clicking between files and switching from Details to Edit shouldn't feel like mobile page navigation on a desktop monitor.
- **Refinement:**
  1. **Single-Click Details, Double-Click Edit:** Single-clicking a file row in the left pane immediately loads **File Details** in the right pane; double-clicking (or pressing `Enter`) switches the right pane directly into **Edit / Tag** mode.
  2. **Desktop Convenience Actions:** Add a **`Show in File Explorer`** icon in the right pane header, support `Esc` to exit Edit mode, and persist window size + split-pane divider position across sessions.

---

## Quick Decision Checklist

| # | Screen | Refinement |
| :--- | :--- | :--- |
| **R1** | Screen 1 (Home) | Merge Source/Sort/Format into one compact pill strip + clear Tagged vs. Untagged row styling |
| **R2** | Screen 2 (Details) | Collapsible sticky mini-player when scrolling + tap-to-copy File Path |
| **R3** | Screen 3 (Identify) | Inline mini Play/Pause strip + one-tap `[Add AcoustID Key →]` shortcut |
| **R4** | Screen 4 (Edit) | Auto-hide Sticky Bottom Bar when Android keyboard opens + `Discard unsaved changes?` guard |
| **R5** | Screen 5 (Lyrics) | Sticky bottom `[Use Selected Lyrics]` CTA + accent-tinted `[mm:ss.xx]` timestamps in Edit tab |
| **R6** | Screen 6 (Sync) | Bottom thumb-zone control dock (group `[-5s] [▶] [+5s]`, `Now!`, and slider together below lyrics) |
| **R7** | Screen 9 (Onboarding) | Live MP3/FLAC file count on each granted folder card |
| **R8** | Screen 10 (Windows) | Single-click Details / double-click Edit + `Show in File Explorer` + persist split-pane width |
