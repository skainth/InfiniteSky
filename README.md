# InfiniteSky

**A cross-platform (.NET 10 MAUI) local music library organizer, metadata editor, cover art picker, and time-synced lyrics tool for Windows and Android.**

![.NET 10 MAUI](https://img.shields.io/badge/.NET%2010-MAUI-512BD4?style=flat-square)
![Platforms](https://img.shields.io/badge/Platforms-Windows%2010%2F11%20%7C%20Android%2011%2B-0D9488?style=flat-square)
![Formats](https://img.shields.io/badge/Audio-MP3%20%7C%20FLAC-1E293B?style=flat-square)
[![Built with Google Antigravity](https://img.shields.io/badge/Built%20with-Google%20Antigravity-4285F4?style=flat-square)](https://antigravity.google)

InfiniteSky cleans up, enriches, and organizes local **MP3** and **FLAC** libraries directly on your PC or phone—no cloud uploads, no audio re-encoding, and no silent overwrites. Identify tracks via audio fingerprinting (with tag and manual search fallbacks), preview and fine-tune time-synced LRC lyrics against live playback, pick high-resolution album art, and write tags + rename/move files atomically.

---

## Screenshots

<table>
  <tr>
    <td align="center" width="74%">
      <strong>Windows Desktop (3-Column Workbench)</strong><br/><br/>
      <img src="docs/screenshots/windows-home.png" alt="InfiniteSky Windows Home Screen" width="100%" />
    </td>
    <td align="center" width="26%">
      <strong>Android Mobile</strong><br/><br/>
      <img src="docs/screenshots/android-home.png" alt="InfiniteSky Android Home Screen" width="100%" />
    </td>
  </tr>
</table>

---

## Key Features

### Track Identification & Metadata
- **Audio Fingerprinting (120s streaming decode):** Identifies tracks even with missing or broken tags via Chromaprint / AcoustID (`fpcalc` on Windows, `MediaExtractor` + `MediaCodec` + `AcoustID.NET` on Android).
- **Automatic Fallbacks & Manual Search:** Falls back to existing tags/filename when fingerprinting misses, or lets you search manually by Title, Artist, and Album.
- **Candidate Comparison:** Displays match confidence, release year, ISRC, and duration delta (highlighting `> 5 s` mismatches in amber) with inline audio auditioning and per-field pull (`→`) or `Apply All`.
- **Smart Editing:** Per-field diff highlights and one-click Revert (`↺`), multi-value segment autocomplete for Artists/Album Artist/Genre, inline Year & Track validation, and live filename preview.

### Time-Synced Lyrics & Live Sync Editor
- **Multi-Source Lyrics Aggregation:** Searches LRCLIB (and optional keyed providers like Musixmatch) with query normalization, deduplication, 7-day local caching, and duration-tolerance badges (`≤ 2 s` green, `2–5 s` amber, `> 5 s` red).
- **Suggested Offset Preview:** Automatically computes a suggested offset when local and lyric durations differ by `≥ 0.5 s`, with one-click live audio preview.
- **Interactive Sync Editor:** Adjust timing with a `-3.0 s` to `+3.0 s` slider, `±100 ms` nudges, custom millisecond input, or **`Now!`** tap-to-align (with automatic 2-second rewind). Supports Enhanced LRC word-level timestamps and multi-timestamp lines.
- **Auto Language Detection:** Automatically detects and writes the ISO 639-2 language code across 16 languages/scripts (editable via a 17-language picker).

### Multi-Source Album Art
- **Parallel Art Gallery & Lightbox:** Fetches covers from Cover Art Archive, iTunes Search API, Deezer API, and optional Discogs / Last.fm, displaying exact pixel dimensions, file size, and format (`AspectFit`, never cropped), plus a full-screen swipeable lightbox.
- **Flexible Input:** Pick from online results, browse local files, **Paste URL**, or **Paste Image** directly from the OS clipboard.
- **Automatic 3 MB Guardrail:** Automatically resizes oversized artwork (`≤ 1200 px` width, preserving aspect ratio) via SkiaSharp to stay under 3 MB before embedding.

### Safe Tagging, Renaming & Organization
- **4-Step Atomic Safe Write:** Copies to a temp file → writes tags/art/lyrics and verifies audio + tag integrity → replaces/moves to destination and verifies byte size → deletes the original only after verification. Never re-encodes audio and preserves unmanaged tags (e.g., ReplayGain).
- **External Change Detection:** Refuses to silently overwrite files modified, renamed, or deleted outside the app.
- **Standardized Renaming:** Renames saved files to `<Title> - <Artist 1, Artist 2>.<ext>` with cross-platform Windows/Android filename sanitization and collision handling.
- **Preconfigured Destination Folders & Smart Rules:** Defaults to saving in-place; suggests destination folders based on `Genre`, `Artist`, `AlbumArtist`, or `Album` rules and always asks for explicit confirmation before moving a file.
- **Library Health Filters:** Quickly filter by format (`MP3`/`FLAC`), source folder, or missing metadata (`Needs Tags`, `No Art`, `No Lyrics`, `Unsynced Lyrics`).

### Cross-Platform UX
- **Windows Desktop (3-Column Workbench):** `Library` | `Always-Visible Editor` | `Live Sources Inspector` (`Match` / `Art` / `Lyrics`), drag-and-drop for any local MP3/FLAC file, native menu bar, Light/Dark themes, and a `Ctrl+K` Command Palette.
- **Android (2-Screen Touch Flow):** Full-screen Library with compact single-row filter strip → Editor with a 3-detent peeking bottom `Sources` sheet, native `MediaPlayer` playback, and automatic MediaStore refresh.
- **Multi-Device Settings Export/Import:** Export folder labels, Smart Folder Rules, and preferences as JSON (with optional AES-256-GCM encrypted API keys).

---

## Supported Online Providers

| Provider | Purpose | Credentials | Tier |
| :--- | :--- | :--- | :--- |
| **AcoustID** | Audio fingerprint lookup | Application API key (optional; enables fingerprinting) | Free |
| **MusicBrainz** | Core metadata, MBID / ISRC | None (contact email for `User-Agent`) | Free |
| **LRCLIB** | Time-synced & regular lyrics | None | Free |
| **Cover Art Archive** | Album art | None | Free |
| **iTunes Search API** | Album art & metadata | None | Free |
| **Deezer API** | Album art & metadata | None | Free |
| **Musixmatch** | Lyrics & writer credits | API key | Free (partial) / Paid |
| **Discogs** | Album art & metadata | Personal access token | Free |
| **Last.fm** | Album art & genre tags | API key | Free |

API keys are stored securely in **Windows Credential Manager** / DPAPI on Windows and **Android Keystore** on Android.

---

## Tagging Standards

| Field | MP3 (ID3v2.4, UTF-8) | FLAC (Vorbis Comments) |
| :--- | :--- | :--- |
| **Title / Album / Year** | `TIT2`, `TALB`, `TDRC` | `TITLE`, `ALBUM`, `DATE` |
| **Artists / Album Artist / Genre** | `TPE1`, `TPE2`, `TCON` (configurable `/`, `,`, or `;`) | Multi-value `ARTIST`, `ALBUMARTIST`, `GENRE` |
| **Track / Credits / Comments** | `TRCK`, `TEXT`, `TCOM`, `COMM` | `TRACKNUMBER`/`TRACKTOTAL`, `LYRICIST`, `COMPOSER`, `COMMENT` |
| **Lyrics (Synced & Regular)** | `USLT` (UTF-8, ISO 639-2 language code) | `LYRICS` |
| **Album Art** | `APIC` (Front Cover) | `METADATA_BLOCK_PICTURE` (Type 3) |
| **Identifiers** | `TSRC`, `UFID` (MusicBrainz), `TXXX:Acoustid Id` | `ISRC`, `MUSICBRAINZ_TRACKID`, `ACOUSTID_ID` |

---

## Architecture & Tech Stack

- **Framework:** `.NET 10 MAUI` (`net10.0-windows10.0.19041.0` & `net10.0-android`, API 30+)
- **MVVM & UI:** `CommunityToolkit.Mvvm`, `CommunityToolkit.Maui`
- **Tagging:** `TagLibSharp`
- **Imaging:** `SkiaSharp` (art resizing, 80×80 thumbnail disk cache, dominant color tinting)
- **Local Storage:** `SQLite` (`sqlite-net-pcl`) for library index, auto-suggest cache, and lyrics cache
- **Audio Playback:** Native WinRT `MediaPlayer` (Windows) & `Android.Media.MediaPlayer` (Android)
- **Fingerprinting:** `fpcalc.exe` (Windows) & `AcoustID.NET` + Android `MediaCodec` (Android)
- **Testing:** `xUnit`

```text
InfiniteSky/
├── src/
│   ├── InfiniteSky.Core/     # Platform-agnostic models, interfaces, scanner, tagging, providers
│   └── InfiniteSky.App/      # .NET MAUI app (Views, ViewModels, Windows & Android platforms)
├── tests/
│   └── InfiniteSky.Tests/    # xUnit contract & unit tests (tags, scanner, LRC, rules, validation)
└── docs/
    ├── music_organizer_prd.md
    ├── design_spec.md
    ├── design_tokens.json
    ├── wireframes_and_flows.md
    └── engineering_guardrails.md
```

---

## Getting Started

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download) with the **.NET MAUI** workload installed:
  ```bash
  dotnet workload install maui
  ```
- **Windows:** Windows 10 (19041+) or Windows 11 with Windows App SDK support.
- **Android:** Android SDK (API 30+) and an Android 11+ device or emulator.

### Build & Run

**Run Unit Tests:**
```bash
dotnet test tests/InfiniteSky.Tests/InfiniteSky.Tests.csproj
```

**Build for Windows:**
```bash
dotnet build src/InfiniteSky.App/InfiniteSky.App.csproj -f net10.0-windows10.0.19041.0
```

**Build for Android:**
```bash
dotnet build src/InfiniteSky.App/InfiniteSky.App.csproj -f net10.0-android
```

---

## Windows Keyboard Shortcuts

| Shortcut | Action |
| :--- | :--- |
| `Ctrl+K` | Open Command Palette |
| `Ctrl+F` | Focus library search |
| `Ctrl+S` | Save changes |
| `Ctrl+Enter` | Apply top match |
| `Ctrl+1` / `2` / `3` | Switch Sources Inspector tab (`Match` / `Art` / `Lyrics`) |
| `Alt+↑` / `Alt+↓` | Previous / next track |
| `Space` / `Ctrl+P` | Play / Pause audio preview |
| `F5` / `Ctrl+R` | Refresh selected track & rescan folders |

---

## Documentation

- [Product Requirements Document (PRD)](docs/music_organizer_prd.md)
- [Design Specification](docs/design_spec.md) & [Design Tokens](docs/design_tokens.json)
- [Wireframes & Screen Flows](docs/wireframes_and_flows.md)
- [Engineering Guardrails](docs/engineering_guardrails.md)

---

<p>
  <a href="https://antigravity.google"><img src="https://antigravity.google/assets/brand/logos/antigravity-symbol-full-color.svg" alt="Google Antigravity" height="20" align="absmiddle" /></a>
  Built with <a href="https://antigravity.google"><strong>Google Antigravity</strong></a>
</p>
