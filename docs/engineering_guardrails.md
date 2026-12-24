# Engineering Guardrails & Platform Implementation Checklist (InfiniteSky v1)

This document captures mandatory platform-specific and UX engineering guardrails discovered during v1 development. Any future rebuild, refactor, or regeneration of InfiniteSky **must** preserve these rules so resolved issues never regress.

---

## 1. Audio Fingerprinting (Android & Windows)

- **Android (`AndroidFingerprintService`):**
  - **MUST** use the real **`AcoustID.NET`** NuGet package (`AcoustID.ChromaContext`, default Algorithm 2 / `TEST2`) fed by streaming `Android.Media.MediaExtractor` + `MediaCodec` PCM decoding (capped at 120 seconds).
  - **NEVER** substitute a custom hand-written Chromaprint/Haar approximation — AcoustID matches by exact bit-level Hamming distance against `libchromaprint`'s trained classifiers.
  - Lazily call `chromaContext.Start(sampleRate, outputChannels)` on the **first non-empty PCM output buffer** (after `MediaCodecInfoState.OutputFormatChanged` has settled).
  - Use `PcmConversionHelper` (`InfiniteSky.Core`) to convert `Pcm16bit`, `PcmFloat` (float32), `Pcm24bitPacked` (3-byte signed LE), `Pcm32bit` (4-byte signed LE), and `Pcm8bit` (unsigned 8-bit) to signed 16-bit PCM, and downmix `>2` channels (e.g., 5.1) to stereo matching `outputChannels` passed to `chromaContext.Start(...)`.
  - Guard the `MediaCodec` decode loop with a linked **20-second timeout** `CancellationTokenSource` plus consecutive zero-size sample and post-EOS spin guards so corrupt files never hang.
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
- **Auto-Incrementing Build Version (`build.version` + `AppVersionInfo`):**
  - `InfiniteSky.App.csproj` reads `src/InfiniteSky.App/build.version` into `ApplicationDisplayVersion` (`1.0.$(BuildNumber)`), `ApplicationVersion` (`$(BuildNumber)`), `AssemblyVersion`/`FileVersion`/`InformationalVersion`, and `AssemblyMetadata` (`BuildNumber`, `BuildTimestampUtc`), then increments `build.version` in `AfterTargets="Build"` (skipped for `DesignTimeBuild` or `-p:SkipVersionIncrement=true`).
  - **Never** rely on `AppInfo.Current.VersionString` on unpackaged Windows (`<WindowsPackageType>None</WindowsPackageType>`), which can throw or return `0.0.0.0`. Always read version & build timestamp via `AppVersionInfo` from assembly attributes.
- **No Offscreen Shadow Rasterization Over Text:**
  - Avoid `Border.Shadow` on cards containing text on WinUI 3 (it triggers offscreen bitmap rasterization that blurs ClearType text); use crisp `1 px` borders instead.
- **MAUI XAML `Border.StrokeThickness`, `Button` & Size Properties (Prevent `0xc000027b` Startup Crash):**
  - In .NET MAUI, `Border.StrokeThickness` is a single `double` (never a 4-sided `Thickness` string like `"0,0,0,1"`), `Button` does not have WPF/WinUI's `HorizontalContentAlignment`, and max-width is `MaximumWidthRequest` (never `MaxWidthRequest`). Invalid XAML attributes can compile without error when XAML isn't strictly compiled, then crash the Windows app immediately on launch with `Microsoft.UI.Xaml.dll` `0xc000027b` (`XamlParseException`, logged in `%LOCALAPPDATA%\InfiniteSky\crash.log`). Always use a scalar `StrokeThickness="1"` (or `"0"` + a `1 px` `BoxView` divider), `HorizontalOptions="Fill"` on MAUI `Button`, and `MaximumWidthRequest`.

---

## 3. Audio Playback & Scrubber Seeking

- **Windows Native `MediaPlayer`:**
  - On Windows (`#if WINDOWS`), use native WinRT `Windows.Media.Playback.MediaPlayer` + `Windows.Media.Core.MediaSource.CreateFromUri(new Uri(Path.GetFullPath(filePath)))` inside `MediaElementPlaybackService` rather than relying on a hidden `1×1` XAML `MediaElement` host (which races async `FileMediaSource` open against `Play()` and detaches on page unload).
- **Android Native `MediaPlayer` (No XAML `MediaElement` Coupling):**
  - On Android (`#elif ANDROID`), use native `Android.Media.MediaPlayer` directly inside `MediaElementPlaybackService` with a 200 ms `System.Timers.Timer` for `PositionChanged`, handling `Prepared`, `Completion`, and `Error` (`e.Handled = true`) safely so playback works identically across `LyricsSearchPage`, `LyricsPreviewModal`, `LyricsSyncPage`, and `EditMetadataPage` without requiring a mounted `AudioScrubberView`.
  - Keep `AttachMediaElement` / `DetachMediaElement` as no-ops on both Windows and Android.
- **File Handle Release Before Save:**
  - `ReleaseFileHandleAsync()` must stop/pause, clear `Source = null` (Windows: dispose WinRT `MediaSource`; Android: `Stop()` + `Reset()` + `Release()` + `Dispose()` `MediaPlayer`), and yield briefly (~50–75 ms) before the 4-step Safe Write protocol overwrites/moves the file.
- **Click-to-Seek on Windows Sliders:**
  - WinUI 3 `Slider` does **not** fire `DragStarted`/`DragCompleted` when clicking directly on the track. Every scrubber (`AudioScrubberView`, `LyricsSyncPage.TopScrubber`, `LyricsSearchPage.StickyScrubber`, and `LyricsPreviewModal.PreviewScrubber`) must avoid XAML `Value` binding, update `Slider.Value` from code-behind behind an `_isUpdatingScrubber` / `_isUpdatingSlider` flag, and handle `DragStarted`, `DragCompleted`, and guarded `ValueChanged` (seeking when `!_isDragging && Math.Abs(e.NewValue - currentPos) >= 0.75`) so clicks seek immediately without programmatic feedback loops.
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
- **Unified Editor-Draft Sync Save (Single Atomic Write):**
  - `Apply Preview` shifts the working preview timestamps while keeping the user on Sync without touching disk. When opened from an Editor (`_onSyncApplied != null`) or inside the inline Workbench `Lyrics → Sync` sub-mode, **`Apply to Editor`** / **`Apply Offset`** stages the shifted LRC timestamps and `LanguageCode` directly into the active `EditMetadataViewModel` draft (enabling the main `Save` button) so metadata, art, lyrics, rename, and move all commit together in one atomic 4-step Safe Write. Direct disk write (`SaveToFileAsync` with `RenameFile = false`) is reserved only for standalone invocation without a parent Editor.
- **Unsaved Back-Button Guard:**
  - `LyricsSyncPage.OnBackButtonPressed()` must intercept Back navigation when `_viewModel.HasUnsavedSyncChanges == true` and route through `_viewModel.CancelCommand` so timing adjustments are never silently discarded.
- **Responsive Two-Column Desktop Layout (No Shrink-Wrapped Bottom Dock):**
  - On WinUI 3, setting `HorizontalOptions="Center"` on a `VerticalStackLayout` inside an unconstrained full-width `<Border>` shrink-wraps the controls (including `OffsetSlider`) to their narrowest child width, paints empty white slabs on both sides, and crushes the lyrics preview vertically. Use a full-height two-column `WorkspaceGrid` (`*, 420` at `width >= 860`, stacking to `*, Auto` below `860 px` via `OnSizeAllocated`) where the left column gives 100% window height to the lyrics preview and the right `420 px` column holds track title, transport/scrubber, sync controls, and pinned action buttons. Only show `HasFoldedOffsetNotice` when `HadOffsetHeader && FoldedOffsetMs != 0`.
- **Suggested Duration Offset Sign & Cached Re-Annotation (`LyricsAggregatorService`):**
  - `DurationDeltaSeconds` remains non-negative (`Math.Abs`) for ranking and tolerance checks; `SignedDurationDeltaSeconds = candidateDuration − localDuration` drives signed delta display, and `SuggestedOffsetMs = round((localDuration − candidateDuration) × 1000)` (for time-synced candidates with `|delta| ≥ 0.5 s`) matches the app's sync convention (`+` = later, `-` = earlier). Always re-run `ApplyDurationTolerance(...)` on SQLite cache hits so cached candidates inherit accurate duration deltas and suggested offsets for the active file.
  - Previewing a suggested offset (`⚡ Preview ±Ns`) must **never** write to disk or dirty the Editor draft until the user explicitly confirms (`Apply Offset` on Desktop / `Use (±Ns)` on Android). Keep card-level `TapGestureRecognizer` scoped to the info block (not wrapping the `⚡ Preview ±Ns` `<Button>`) to prevent WinUI 3 click-bubbling conflicts.
- **Lyrics Provider Performance & Caching:**
  - Run `LrcLibLyricsProvider` `/api/get` and `/api/search` concurrently via `Task.WhenAll` (omitting `album_name` from `/api/search` so deluxe/remaster album suffixes don't miss matches on the first round-trip).
  - Never persist empty (`0` candidates) `LyricsAggregationResult` responses into `LyricsCacheStore` so transient offline failures are never cached for 7 days.

---

## 6. SQLite Schema & Indexing (`sqlite-net-pcl`)

- Never combine `[Unique]` and `[Indexed]` on the same property in `sqlite-net-pcl` (`[Unique]` already creates a unique index; combining both throws `"All the columns in an index must have the same value for their Unique property"` at runtime). Use `[Unique]` alone.

---

## 7. UI Consistency & Proportions Checklist

- **Labels:** Online lookup = `Search`; manual edit = `Edit`.
- **Prominence:** `Search` = primary accent button; `+ Folder`, `Sources`, `Settings`, `Save`, `All`/`MP3`/`FLAC` = calm secondary buttons.
- **Save Gating & Read-Only Pre-Check:** `Save` and `Ctrl+S` enabled only when `CanSaveChanges == true` (`HasUnsavedChanges && !IsReadOnlyBlocked`) (disabled state `Opacity = 0.42`; enabled dirty state highlights in primary accent color). Show an amber read-only banner when the owning source folder (`!owningFolder.CanWrite`) or file (`FileAttributes.ReadOnly`) blocks in-place writes, clearing automatically when a writable destination folder is selected.
- **Gesture Scoping on Control Rows:** In `SourcesPage.xaml`, attach `TapGestureRecognizer` (`OpenProviderDetailCommand`) to the provider info column and `›` chevron—never to an outer `<Border>` wrapping `Switch` or `↑`/`↓` reorder buttons, which causes accidental detail navigation on Windows.
- **Credits & More:** Expanded by default on both Desktop and Mobile, with dynamic `Collapse ▲` / `Expand ▾` button text.
- **Desktop Proportions (Prototype B 3-Column Workbench & Two-Column Settings):** `DesktopMainPage` renders a 3-column `WorkbenchGrid` (`290 px` Library | `flex-1` Always-Visible Editor with `MaximumWidthRequest="780"` form | `390 px` Live Sources Inspector hosting `SourcesInspectorViewModel` with `Match`, `Art`, and `Lyrics` [`Results` | `Edit` | `Sync`] tabs). Below `1024 px` width (`OnSizeAllocated`), Column 2 collapses to `0` and toggles as an on-demand drawer via the top-bar `Sources` button or `Search` / `Ctrl+1/2/3`. `SettingsPage` uses a responsive two-column `SettingsColumnsGrid` (`1.15*, 0.85*` at `width >= 860`, stacking to single column below `860 px` via `OnSizeAllocated`, inside a `HorizontalOptions="Fill"` / `MaximumWidthRequest="1400"` root container so WinUI 3 never shrink-wraps): Left column = Source Folders, Destination Folders, and Smart Folder Rules; Right column = Tagging & Naming, Online Sources & Multi-Device, and About. Default Windows theme is **Light-first** (`App.xaml.cs`, `UserAppTheme = AppTheme.Light`) with a live Light/Dark toggle in the top bar. Never set `HorizontalOptions="Start"` on `AudioScrubberView` on WinUI 3 (which shrink-wraps its width).
- **Inline Desktop Sources Inspector & False-Dirty Guardrails:** When `EditMetadataViewModel.IsInlineDesktopMode == true`, `ReSearchCommand`, `OpenLyricsSearchCommand`, and `OpenLyricsSyncCommand` raise inline events routed to `SourcesInspectorViewModel` rather than pushing modal pages. Always cancel prior track `CancellationTokenSource` instances in `SourcesInspectorViewModel.ResetForTrack()` on track switch, guard `SyncOffsetSlider.Value` synchronization behind `_isUpdatingSyncSlider` in `DesktopMainPage.xaml.cs`, normalize line endings (`\r\n`/`\r` → `\n`) when diffing lyrics (WinUI `Editor` normalizes `\r\n` to `\r` on TwoWay binding echoes), and compare trimmed values against trimmed `_originalMetadata` strings so selecting a track without editing never triggers a false `"Discard unsaved changes?"` prompt.
- **No Shared `ImageSource` Across Multiple MAUI `<Image>` Controls (WinUI 3):** `ImageSource` is a `BindableObject`; binding the same `StreamImageSource` instance to multiple `<Image>` hosts (e.g., track header thumbnail, art summary strip, and Sources Art tile) reparents the source and stalls WinUI 3 `ImageHandler` refreshes on track change. Always clear to `null` first and create a fresh `ImageSource` instance per `<Image>` host (`HeaderArtImage`, `SelectedArtImage`, `ArtCandidateDisplayItem.ThumbnailImage`).

---

## 8. Data-Flow, Concurrency & Desktop Lifecycle Guardrails

- **Confidence-Gated & On-Demand Album Art / Lyrics Fetching (No Click Spam / No Cross-Track Races):**
  - Never call `FetchOnlineAlbumArtAsync()` or `SearchLyricsAsync()` automatically on plain track selection (`EditMetadataViewModel.LoadFileAsync(path, candidate: null)` or `SourcesInspectorViewModel.ResetForTrack()`).
  - During `SourcesInspectorViewModel.RunUnifiedSearchAsync()`, auto-stream Art & Lyrics in parallel **only when** `MatchAutoStreamPolicy.ShouldAutoStreamMedia(topCandidate, localDurationSeconds)` returns `true` (`ConfidenceScore >= 0.85` and `|Δduration| <= 5.0 s`). Otherwise, fetch Art & Lyrics only when the user explicitly clicks `Apply All` (`ApplyCandidateAsync`), `🔍 Find Art`, or `Search Lyrics`. Always cancel any prior `CancellationTokenSource` when switching tracks, filter by `ProviderConfig.IsEnabled` + `Priority`, run enabled providers in parallel via `Task.WhenAll`, and verify `FilePath == targetPath` before mutating `ArtCandidates`.
- **Prevent Duplicate Queries, Loads & Scroll Resets:**
  - Guard `HomeViewModel.InitializeAsync()` with `_isInitializing` so setting `SelectedSortIndex` and rebuilding `SourceFolderOptions` never fires redundant `QueryTracksAsync()` or `SaveAsync()` calls.
  - Debounce `OnSearchQueryChanged` (`160 ms`) and cancel superseded SQLite queries via `_queryCts`.
  - Update `HomeViewModel.Tracks` in place (preserving `ThumbnailPath` and `CollectionView` scroll position) whenever the ordered track list is unchanged (matching by `FilePath` **or** stable SQLite `TrackItem.Id` so in-app renames never trigger `Tracks.Clear()`), **or** when rows were only removed in-place (`TryFindRemovedIndices` → `Tracks.RemoveAt` in reverse order, e.g. when a saved track no longer matches an active `No Art`/`No Lyrics`/`Needs Tags` filter — never calling `Tracks.Clear()` so both WinUI 3 `CollectionView` and Android `RecyclerView` keep their exact scroll position). On Desktop (`DesktopMainPage`), when the saved track still matches filters, re-sync `DesktopTracksCollection.SelectedItem` and call `ScrollTo(..., ScrollToPosition.MakeVisible, animate: false)` after a short layout yield (`~60 ms`); when filtered out, clear `SelectedTrack` and `DesktopTracksCollection.SelectedItem` (`null`) while keeping the saved file loaded in `EditMetadataViewModel`.
  - **External Tagger Refresh (Instant Active-Track Reload + Fast Incremental Scan):** Never run `forceRescan: true` across multi-thousand-track libraries on manual Refresh (which stalls for minutes on cloud-backed drives like Google Drive). Instead, on Desktop `↻ Refresh` / `F5` (`DesktopMainPage.RefreshLibraryAndCurrentTrackAsync`): (1) release any open WinRT `MediaPlayer` handle (`ReleaseFileHandleAsync`), immediately force-reload the currently open track from disk via `ILibraryScanner.RefreshTrackFromDiskAsync(currentPath)` + thumbnail invalidation + `EditMetadataViewModel.LoadFileAsync(currentPath)` (prompting if `HasUnsavedChanges == true`), and (2) cancel any in-progress startup scan (`_startupScanCts`) so `HomeViewModel.RefreshAsync()` never silently no-ops, then run a fast incremental `ScanAllFoldersAsync(progress, forceRescan: false)` to reconcile the rest of the library.
  - Suppress re-entrant `SelectionChanged` (`_suppressSelectionChanged`) during programmatic selection in `DesktopMainPage`, and restore visual selection if the user declines discarding unsaved edits.
  - ViewModels own calling `IAudioPlaybackService.LoadAsync(path, knownDuration)` (passing `meta.TechDetails.Duration` so `MediaElementPlaybackService` skips redundant `TagLib.File.Create` reads); `AudioScrubberView.OnFilePathChanged` must only sync UI state rather than invoking `LoadAsync` concurrently.
- **Stale File Crash Prevention & Window Close Guard:**
  - Always check `File.Exists(path)` and catch `FileNotFoundException` / `IOException` inside `EditMetadataViewModel.LoadFileAsync()` and `FileDetailsViewModel.LoadFileAsync()`, surfacing an inline recovery card (`↻ Rescan Folders` / `Remove from Index`) instead of throwing unobserved task exceptions.
  - Run a non-blocking incremental startup scan once per session in `HomeViewModel.InitializeAsync()` so externally moved/deleted tracks reconcile automatically.
  - On Windows (`#if WINDOWS`), hook `AppWindow.Closing` on `DesktopMainPage` to cancel close and confirm `"Discard unsaved changes?"` when `HasUnsavedChanges == true`.
- **Verified-Only API Key Status:**
  - Never set `ProviderConnectionStatus.Connected` on raw key save or key load without verification. `ProviderDetailViewModel`, `OnboardingViewModel.CompleteOnboardingAsync()`, and `SourcesViewModel.LoadAsync()` (when promoting `KeyRequiredNotSet` for a stored key) must use `ProviderConnectionStatus.KeySavedUnverified` until `TestConnectionAsync()` verifies it (leaving `KeySavedUnverified` if offline rather than falsely reporting `Connected` or `KeyInvalid`).
- **Single Index/Suggestion Write & Collision Retry Loop:**
  - `SafeFileWriteService.SaveAndMoveAsync()` already updates SQLite (`UpdateTrackAfterAppWriteAsync`) and suggestions (`AddSuggestionsAsync`); callers such as `EditMetadataViewModel.SaveChangesAsync()` must **not** call them a second time.
  - Handle `FileWriteStatus.CollisionDetected` in a `while` loop (capped at 5 attempts) rather than a single `if` so repeated custom-filename collisions re-prompt cleanly.
- **Source Folder Removal, Destination Moves & Nested Filtering:**
  - Removing a source folder in `SettingsViewModel` or `HomeViewModel` **must** reload the latest `AppSettings` before mutating, save, and immediately call `ILibraryScanner.RemoveTracksForFolderAsync(folderPath)` (re-homing tracks if they still fall under another remaining configured folder, otherwise deleting them from SQLite).
  - `LibraryScannerService.ScanAllFoldersAsync()` **must** sweep and purge any orphan `TrackRecord` rows whose `SourceFolderPath` is no longer in `settings.SourceFolders`, and `QueryTracksAsync()` must filter out orphan rows whenever `settings.SourceFolders` is non-empty so removed-folder tracks never appear stale in the library list.
  - In `LibraryScannerService.UpdateTrackAfterAppWriteAsync()`, when a track is moved outside all configured `SourceFolders`, **never** fall back to `existing.SourceFolderPath`—set `SourceFolderPath` via `FindBestOwningSourceFolder(...) ?? NormalizePath(Path.GetDirectoryName(normalizedNew))` so moved tracks never linger as phantom rows under the old source folder.
  - In `LibraryScannerService.QueryTracksAsync()`, when `sourceFolderFilter` is set, match tracks where `SourceFolderPath == normalizedFilter` **OR** `NormalizePath(r.FilePath)` starts with `normalizedFilter + Path.DirectorySeparatorChar` (using platform path comparison) so parent folder filters include nested/overlapping subfolder tracks.
- **Singleton Event Subscription Lifecycle:**
  - Transient ViewModels observing singleton `IAudioPlaybackService` (`FileDetailsViewModel`, `LyricsSearchViewModel`, `LyricsPreviewViewModel`, `LyricsSyncViewModel`) must subscribe/unsubscribe in `OnAppearing()` / `OnDisappearing()` (guarded by `_isSubscribed`), never in their constructors, to prevent memory leaks.

---

## 9. Android Lifecycle, Input & 360 dp Responsive Layout Guardrails

- **All Files Access Return (`Window.Resumed`):**
  - Returning from Android's external `ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION` Settings screen triggers `Window.Resumed`, not `ContentPage.OnAppearing()`. Both `OnboardingPage` and `HomePage` must subscribe to `this.Window.Resumed` in `OnAppearing()` (and unsubscribe in `OnDisappearing()`) to immediately refresh `HasAllFilesAccess` and re-check Access-Lost folders.
- **Soft Keyboard Resize (`SoftInput.AdjustResize`):**
  - Declare `WindowSoftInputMode = SoftInput.AdjustResize` on `[Activity(...)]` in `Platforms/Android/MainActivity.cs` so the soft keyboard never obscures bottom controls on `LyricsSyncPage`, `LyricsSearchPage`, or `ProviderDetailPage`.
- **Main-Thread Picker Dispatch:**
  - Wrap `FolderPicker.Default.PickAsync` and `FilePicker.Default.PickAsync` in `AndroidPlatformFolderService` with `MainThread.InvokeOnMainThreadAsync(...)`.
- **360 dp–412 dp Phone Width Compliance:**
  - Never hardcode `WidthRequest="360"` on `Entry` inputs or place 2–3 wide action buttons in non-wrapping `HorizontalStackLayout` rows. Use `HorizontalOptions="Fill"` inside `MaximumWidthRequest` containers (`HorizontalOptions="{OnPlatform Default=Center, Android=Fill}"` on page roots), `FlexLayout Wrap="Wrap"` for multi-button action rows (`SettingsPage`, `ProviderDetailPage`, `TrackIdentificationPage`), and compact responsive `Grid` widths (`MinimumWidthRequest="0"`, `Padding="8,7"`, `FontSize="12"`) on `LyricsSyncPage`.
