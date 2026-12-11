# Engineering Guardrails & Platform Implementation Checklist (InfiniteSky v1)

This document captures mandatory platform-specific and UX engineering guardrails discovered during v1 development. Any future rebuild, refactor, or regeneration of InfiniteSky **must** preserve these rules so resolved issues never regress.

---

## 1. Audio Fingerprinting (Android & Windows)

- **Android (`AndroidFingerprintService`):**
  - **MUST** use the real **`AcoustID.NET`** NuGet package (`AcoustID.ChromaContext`, default Algorithm 2 / `TEST2`) fed by streaming `Android.Media.MediaExtractor` + `MediaCodec` PCM decoding (capped at 120 seconds).
  - **NEVER** substitute a custom hand-written Chromaprint/Haar approximation — AcoustID matches by exact bit-level Hamming distance against `libchromaprint`'s trained classifiers.
  - Lazily call `chromaContext.Start(sampleRate, channelCount)` on the **first non-empty PCM output buffer** (after `MediaCodecInfoState.OutputFormatChanged` has settled).
  - Handle both `Encoding.Pcm16bit` and `Encoding.PcmFloat` (converting float32 to int16) so 24-bit/Hi-Res FLACs fingerprint reliably.
- **Windows (`WindowsFingerprintService`):**
  - Bundle official `fpcalc.exe` (`acoustid/chromaprint`, `win-x86_64`) under `Platforms/Windows/Tools/fpcalc.exe` with `<Content ... Link="fpcalc.exe" CopyToOutputDirectory="PreserveNewest" />` for Windows builds so it is always copied next to `InfiniteSky.App.exe`.
  - Run `fpcalc.exe -length 120 -json <file>` with a 15-second subprocess timeout and fall back cleanly to tag/manual search if unavailable.

---

## 2. Windows Display Clarity & Unpackaged Deployment

- **DPI Awareness (`PerMonitorV2`):**
  - Unpackaged Windows apps (`<WindowsPackageType>None</WindowsPackageType>`) ignore `Package.appxmanifest` and default to DPI-unaware bitmap scaling (blurry text on 125%/150%/200% displays).
  - Always include `Platforms/Windows/app.manifest` declaring `<dpiAwareness>PerMonitorV2</dpiAwareness>` + `<dpiAware>true/pm</dpiAware>` + `<longPathAware>true</longPathAware>`, wired via `<ApplicationManifest>` in `InfiniteSky.App.csproj`.
- **Self-Contained WinAppSDK:**
  - Set `<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>` so unpackaged Windows builds launch cleanly without requiring a separate system-wide Windows App Runtime MSIX install.
- **No Offscreen Shadow Rasterization Over Text:**
  - Avoid `Border.Shadow` on cards containing text on WinUI 3 (it triggers offscreen bitmap rasterization that blurs ClearType text); use crisp `1 px` borders instead.

---

## 3. Audio Playback & Scrubber Seeking

- **Windows Native `MediaPlayer`:**
  - On Windows (`#if WINDOWS`), use native WinRT `Windows.Media.Playback.MediaPlayer` + `Windows.Media.Core.MediaSource.CreateFromUri(new Uri(Path.GetFullPath(filePath)))` inside `MediaElementPlaybackService` rather than relying on a hidden `1×1` XAML `MediaElement` host (which races async `FileMediaSource` open against `Play()` and detaches on page unload).
  - On Android, use `CommunityToolkit.Maui.Views.MediaElement` with pending-play-on-`MediaOpened` handling.
- **File Handle Release Before Save:**
  - `ReleaseFileHandleAsync()` must pause, clear `Source = null`, dispose the WinRT `MediaSource`, and yield briefly (~75 ms) before the 4-step Safe Write protocol overwrites/moves the file.
- **Click-to-Seek on Windows Sliders:**
  - WinUI 3 `Slider` does **not** fire `DragStarted`/`DragCompleted` when clicking directly on the track. Every scrubber (`AudioScrubberView`, `LyricsSyncPage.TopScrubber`) must also handle `ValueChanged` guarded by an `_isUpdatingSlider` flag so clicks seek immediately without programmatic feedback loops.
  - Re-subscribe `AudioScrubberView` events on `Loaded` after `Unloaded` so playback UI stays live when navigating back.

---

## 4. WinUI 3 Mouse-Wheel Scrolling & Drag-and-Drop

- **Global Mouse-Wheel Scrolling (`WindowsScrollWheelFix`):**
  - Append a Windows handler mapping to both `ScrollViewHandler` and `CollectionViewHandler` (locating the inner `ScrollViewer` via `VisualTreeHelper`):
    - Ensure `ScrollViewer.Background` is non-null (`Transparent` brush) so WinUI hit-testing routes wheel events over empty gaps.
    - Enable `VerticalScrollMode = Enabled`, `VerticalScrollBarVisibility = Auto`, and `IsVerticalRailEnabled = true`.
    - Attach `PointerWheelChanged` calling `ScrollViewer.ChangeView(null, clampedOffset, null, disableAnimation: false)`.
- **Windows File Drag-and-Drop (`DesktopMainPage`):**
  - Wire both MAUI `DropGestureRecognizer` (`DragOver`, `DragLeave`, `Drop`) **and** native WinUI `UIElement` (`AllowDrop = true`, `DragOver` setting `e.AcceptedOperation = DataPackageOperation.Copy`, and `Drop` using `e.GetDeferral()` + `GetStorageItemsAsync()`). Without `DragOver` setting `Copy`, WinUI shows the 🚫 cursor and never fires `Drop`.

---

## 5. Lyrics Sync Adjustment Guardrails (Screen 6)

- **No Slider Snap-Back Feedback Loop:**
  - Do **not** bind `OffsetSlider.Value` directly in XAML alongside a snapping `ValueChanged` handler—doing so causes `-100ms`/`+100ms`, custom ms, and `⚡ Now!` offsets to snap back to the nearest 500 ms tick. Synchronize `OffsetSlider.Value` from `ViewModel.PropertyChanged` behind an `_isUpdatingOffsetSlider` guard so 500 ms snapping occurs only on user slider interaction.
- **Negative Custom Millisecond Input:**
  - Use `Keyboard="Default"` (not `Keyboard="Numeric"`) on `CustomOffsetEntry` so users can type negative signs (`-350`) on both Android and Windows.
- **Modal-to-Sync Navigation:**
  - When opening `LyricsSyncPage` from `LyricsPreviewModal`, pop all open modals (`PopModalAsync`) **before** pushing `LyricsSyncPage`.
- **Iterative Preview vs. Explicit Save:**
  - `Apply Preview` shifts the working preview timestamps while keeping the user on Screen 6 without touching disk. Only `Save to File` writes to disk via `IFileWriteService` (with `RenameFile = false`) and navigates back to `//MainPage` with the edited file pre-selected.

---

## 6. SQLite Schema & Indexing (`sqlite-net-pcl`)

- Never combine `[Unique]` and `[Indexed]` on the same property in `sqlite-net-pcl` (`[Unique]` already creates a unique index; combining both throws `"All the columns in an index must have the same value for their Unique property"` at runtime). Use `[Unique]` alone.

---

## 7. UI Consistency & Proportions Checklist

- **Labels:** Online lookup = `Search`; manual edit = `Edit`.
- **Prominence:** `Search` = primary accent button; `+ Folder`, `Sources`, `Settings`, `Save`, `All`/`MP3`/`FLAC` = calm secondary buttons.
- **Save Gating:** `Save` and `Ctrl+S` enabled only when `HasUnsavedChanges == true` (disabled state `Opacity = 0.42`).
- **Credits & More:** Expanded by default on both Desktop and Mobile.
- **Desktop Proportions:** Non-home content max-width `680–840 px` centered; primary text inputs `≤ 520 px`; `Year` `96 px`, `Genre` `260 px`, `Track #/Total` `72–84 px`; action buttons content-sized.
