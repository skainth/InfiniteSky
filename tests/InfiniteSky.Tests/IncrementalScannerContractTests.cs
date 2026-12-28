using InfiniteSky.Core.Models;

namespace InfiniteSky.Tests;

/// <summary>
/// Contract tests for ILibraryScanner & ISettingsService (PRD FR-1, FR-5.3, FR-9.4, FR-9.6):
/// - Recursive MP3/FLAC scan ignoring non-audio files
/// - Incremental skip of unchanged files by size + mtime
/// - Preserving DateAddedUtc across app rename/move (UpdateTrackAfterAppWriteAsync)
/// - Artist & genre auto-suggest cache splitting on /, ,, ;
/// - Settings export/import excluding API keys by default & optional passphrase-encrypted key export
/// </summary>
public class IncrementalScannerContractTests
{
    [Fact]
    public async Task ScanFolderAsync_RecursivelyScansMp3AndFlac_AndSkipsUnchangedOnRescan()
    {
        using var temp = new TempTestDirectory("ScannerIncremental");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");
        string subDir = temp.Combine("music", "SubAlbum");

        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "track1.mp3"));
        string flacPath = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(subDir, "track2.flac"));
        File.WriteAllText(Path.Combine(musicDir, "readme.txt"), "not audio");
        File.WriteAllText(Path.Combine(subDir, "cover.jpg"), "not audio");

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        var folder = new SourceFolderConfig { Path = musicDir, IsAccessible = true };

        // First scan: adds both MP3 and FLAC, ignores .txt and .jpg
        var firstScan = await scanner.ScanFolderAsync(folder);
        Assert.Equal(2, firstScan.AddedFiles);
        Assert.Equal(0, firstScan.SkippedUnchangedFiles);

        var allTracks = await scanner.QueryTracksAsync();
        Assert.Equal(2, allTracks.Count);

        var mp3Only = await scanner.QueryTracksAsync(formatFilter: AudioFormat.Mp3);
        Assert.Single(mp3Only);
        Assert.Equal(AudioFormat.Mp3, mp3Only[0].Format);

        var flacOnly = await scanner.QueryTracksAsync(formatFilter: AudioFormat.Flac);
        Assert.Single(flacOnly);
        Assert.Equal(AudioFormat.Flac, flacOnly[0].Format);

        // Second scan without changes: both files skipped by size + mtime
        var secondScan = await scanner.ScanFolderAsync(folder);
        Assert.Equal(0, secondScan.AddedFiles);
        Assert.Equal(0, secondScan.UpdatedFiles);
        Assert.Equal(2, secondScan.SkippedUnchangedFiles);

        // Modify one file's mtime & size -> third scan detects update for 1, skips 1
        using (var tagFile = TagLib.File.Create(mp3Path))
        {
            tagFile.Tag.Title = "Modified Title After Scan";
            tagFile.Save();
        }
        File.SetLastWriteTimeUtc(mp3Path, DateTime.UtcNow.AddSeconds(5));

        var thirdScan = await scanner.ScanFolderAsync(folder);
        Assert.Equal(1, thirdScan.UpdatedFiles);
        Assert.Equal(1, thirdScan.SkippedUnchangedFiles);
    }

    [Fact]
    public async Task UpdateTrackAfterAppWriteAsync_PreservesOriginalDateAddedUtcAcrossRenameAndMove()
    {
        using var temp = new TempTestDirectory("DateAddedPreserve");
        string dataDir = temp.Combine("appdata");
        string sourceDir = temp.Combine("source");
        string destDir = temp.Combine("dest");
        Directory.CreateDirectory(destDir);

        string oldPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(sourceDir, "01_unknown.mp3"));

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        await scanner.ScanFolderAsync(new SourceFolderConfig { Path = sourceDir });
        var before = await scanner.GetTrackByPathAsync(oldPath);
        Assert.NotNull(before);
        DateTime originalDateAdded = before!.DateAddedUtc;

        // Simulate app rename + move to destination folder
        string newPath = Path.Combine(destDir, "Bohemian Rhapsody - Queen.mp3");
        File.Move(oldPath, newPath);

        var writtenMetadata = new TrackMetadata
        {
            Title = "Bohemian Rhapsody",
            Artists = new List<string> { "Queen" },
            Album = "A Night at the Opera",
            Genres = new List<string> { "Classic Rock" }
        };

        await scanner.UpdateTrackAfterAppWriteAsync(oldPath, newPath, writtenMetadata);

        var oldLookup = await scanner.GetTrackByPathAsync(oldPath);
        Assert.Null(oldLookup);

        var after = await scanner.GetTrackByPathAsync(newPath);
        Assert.NotNull(after);
        Assert.Equal(originalDateAdded, after!.DateAddedUtc);
        Assert.Equal("Bohemian Rhapsody", after.Title);
    }

    [Fact]
    public async Task AutoSuggestCache_SplitsMultiValueTagsOnSlashCommaSemicolon()
    {
        using var temp = new TempTestDirectory("AutoSuggest");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "collab.mp3"));
        using (var tagFile = TagLib.File.Create(mp3Path))
        {
            tagFile.Tag.Title = "Under Pressure";
            tagFile.Tag.Performers = new[] { "Queen / David Bowie; Freddie Mercury, Brian May" };
            tagFile.Tag.Genres = new[] { "Classic Rock / Glam Rock, Art Pop; Arena Rock" };
            tagFile.Save();
        }

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        await scanner.ScanFolderAsync(new SourceFolderConfig { Path = musicDir });

        var bowieSuggestions = await scanner.SuggestArtistsAsync("Dav");
        Assert.Contains("David Bowie", bowieSuggestions);

        var freddieSuggestions = await scanner.SuggestArtistsAsync("Fred");
        Assert.Contains("Freddie Mercury", freddieSuggestions);

        var brianSuggestions = await scanner.SuggestArtistsAsync("Bri");
        Assert.Contains("Brian May", brianSuggestions);

        var glamSuggestions = await scanner.SuggestGenresAsync("Glam");
        Assert.Contains("Glam Rock", glamSuggestions);

        var arenaSuggestions = await scanner.SuggestGenresAsync("Arena");
        Assert.Contains("Arena Rock", arenaSuggestions);

        // Direct incremental additions also appear immediately
        await scanner.AddSuggestionsAsync(new[] { "Arijit Singh" }, new[] { "Bollywood" });
        Assert.Contains("Arijit Singh", await scanner.SuggestArtistsAsync("Arij"));
        Assert.Contains("Bollywood", await scanner.SuggestGenresAsync("Boll"));
    }

    [Fact]
    public async Task SettingsExportImport_ExcludesApiKeysByDefault_AndSupportsPassphraseEncryptedExport()
    {
        using var temp = new TempTestDirectory("SettingsExport");
        string dataDir = temp.Combine("appdata");
        var keyStore = new InMemorySecureKeyStore();
        await keyStore.SetKeyAsync("acoustid", "SECRET-ACOUSTID-KEY-999");
        await keyStore.SetKeyAsync("musixmatch", "SECRET-MUSIXMATCH-KEY-777");

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir, keyStore);
        if (settingsService == null) return;

        var settings = await settingsService.LoadAsync();
        settings.TagSeparator = ";";
        settings.InvalidCharStrategy = InvalidCharStrategy.ReplaceWithHyphen;
        settings.DestinationFolders.Add(new DestinationFolderConfig
        {
            Label = "Rock Classics",
            LocalPath = @"D:\Music\Rock"
        });
        settings.SmartFolderRules.Add(new SmartFolderRule
        {
            Field = SmartRuleField.Genre,
            ContainsValue = "Rock",
            DestinationLabel = "Rock Classics",
            IsEnabled = true
        });
        await settingsService.SaveAsync(settings);

        // 1. Default export excludes API keys completely
        string defaultExport = await settingsService.ExportSettingsJsonAsync(includeApiKeys: false);
        Assert.DoesNotContain("SECRET-ACOUSTID-KEY-999", defaultExport);
        Assert.DoesNotContain("SECRET-MUSIXMATCH-KEY-777", defaultExport);
        Assert.Contains("Rock Classics", defaultExport);

        // 2. Passphrase-protected export includes encrypted keys (never plaintext) and restores on import
        string encryptedExport = await settingsService.ExportSettingsJsonAsync(includeApiKeys: true, passphrase: "my-strong-passphrase");
        Assert.DoesNotContain("SECRET-ACOUSTID-KEY-999", encryptedExport);
        Assert.DoesNotContain("SECRET-MUSIXMATCH-KEY-777", encryptedExport);

        // Import into a fresh settings service + empty key store
        string freshDir = temp.Combine("appdata_device2");
        var freshKeyStore = new InMemorySecureKeyStore();
        var freshSettingsService = TestServiceFactory.TryCreateSettingsService(freshDir, freshKeyStore)!;

        var imported = await freshSettingsService.ImportSettingsJsonAsync(encryptedExport, passphrase: "my-strong-passphrase");
        Assert.Equal(";", imported.TagSeparator);
        Assert.Equal(InvalidCharStrategy.ReplaceWithHyphen, imported.InvalidCharStrategy);
        Assert.Contains(imported.DestinationFolders, d => d.Label == "Rock Classics");
        Assert.Contains(imported.SmartFolderRules, r => r.DestinationLabel == "Rock Classics");

        Assert.Equal("SECRET-ACOUSTID-KEY-999", await freshKeyStore.GetKeyAsync("acoustid"));
        Assert.Equal("SECRET-MUSIXMATCH-KEY-777", await freshKeyStore.GetKeyAsync("musixmatch"));
    }

    [Fact]
    public async Task FolderAddAndRemove_PurgesRemovedFolderTracksOnRemoveAndScanAll()
    {
        using var temp = new TempTestDirectory("FolderSwap");
        string dataDir = temp.Combine("appdata");
        string folderA = temp.Combine("folderA");
        string folderB = temp.Combine("folderB");

        string trackA = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(folderA, "songA.mp3"));
        string trackB = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(folderB, "songB.flac"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        // Configure Folder A and scan
        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = folderA, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        var scan1 = await scanner.ScanAllFoldersAsync();
        Assert.Equal(1, scan1.AddedFiles);
        var tracks1 = await scanner.QueryTracksAsync();
        Assert.Single(tracks1);
        Assert.Equal(Path.GetFullPath(trackA), Path.GetFullPath(tracks1[0].FilePath), ignoreCase: true);

        // Swap Folder A -> Folder B in settings and verify ScanAllFoldersAsync purges Folder A orphans
        settings = await settingsService.LoadAsync();
        settings.SourceFolders.Clear();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = folderB, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        var scan2 = await scanner.ScanAllFoldersAsync();
        Assert.Equal(1, scan2.AddedFiles);
        Assert.Equal(1, scan2.RemovedFiles);

        var tracks2 = await scanner.QueryTracksAsync();
        Assert.Single(tracks2);
        Assert.Equal(Path.GetFullPath(trackB), Path.GetFullPath(tracks2[0].FilePath), ignoreCase: true);

        // Remove Folder B explicitly via RemoveTracksForFolderAsync -> 0 tracks left
        settings = await settingsService.LoadAsync();
        settings.SourceFolders.Clear();
        await settingsService.SaveAsync(settings);

        var removed = await scanner.RemoveTracksForFolderAsync(folderB);
        Assert.Equal(1, removed);
        Assert.Empty(await scanner.QueryTracksAsync());
    }

    [Fact]
    public async Task UpdateTrackAfterAppWriteAsync_MovedOutsideSourceFolders_DoesNotRetainOldSourceFolder()
    {
        using var temp = new TempTestDirectory("MoveOutsideSources");
        string dataDir = temp.Combine("appdata");
        string sourceB = temp.Combine("SourceB");
        string destRock = temp.Combine("DestRock");
        Directory.CreateDirectory(destRock);

        string oldPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(sourceB, "Special_Chars_Track.mp3"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = sourceB, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();
        Assert.Single(await scanner.QueryTracksAsync(sourceFolderFilter: sourceB));

        // Move file to DestRock, which is NOT in configured SourceFolders
        string newPath = Path.Combine(destRock, "Moved Song - Artist One.mp3");
        File.Move(oldPath, newPath);

        var writtenMetadata = new TrackMetadata
        {
            Title = "Moved Song",
            Artists = new List<string> { "Artist One" }
        };

        await scanner.UpdateTrackAfterAppWriteAsync(oldPath, newPath, writtenMetadata);

        // Must NOT appear as a phantom track under old SourceB or All configured sources
        Assert.Empty(await scanner.QueryTracksAsync(sourceFolderFilter: sourceB));
        Assert.Empty(await scanner.QueryTracksAsync());

        // Direct lookup still finds the updated record with its new directory as SourceFolderPath
        var updated = await scanner.GetTrackByPathAsync(newPath);
        Assert.NotNull(updated);
        Assert.Equal(Path.GetFullPath(destRock), Path.GetFullPath(updated!.SourceFolderPath), ignoreCase: true);
    }

    [Fact]
    public async Task QueryTracksAsync_NestedOverlappingSourceFolders_ParentFilterIncludesSubfolderTracks()
    {
        using var temp = new TempTestDirectory("NestedSourceFilter");
        string dataDir = temp.Combine("appdata");
        string sourceA = temp.Combine("SourceA");
        string subAlbum = temp.Combine("SourceA", "SubAlbum");
        string siblingA2 = temp.Combine("SourceA2");

        string rootTrack1 = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(sourceA, "track1.mp3"));
        string rootTrack2 = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(sourceA, "track2.mp3"));
        string nestedTrack = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(subAlbum, "under_pressure.flac"));
        string siblingTrack = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(siblingA2, "sibling.mp3"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = sourceA, IsAccessible = true });
        settings.SourceFolders.Add(new SourceFolderConfig { Path = subAlbum, IsAccessible = true });
        settings.SourceFolders.Add(new SourceFolderConfig { Path = siblingA2, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();

        // Filtering by parent SourceA must include both root tracks AND nested SubAlbum track,
        // while excluding sibling SourceA2.
        var parentFiltered = await scanner.QueryTracksAsync(sourceFolderFilter: sourceA);
        Assert.Equal(3, parentFiltered.Count);
        Assert.Contains(parentFiltered, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(rootTrack1), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parentFiltered, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(rootTrack2), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(parentFiltered, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(nestedTrack), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(parentFiltered, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(siblingTrack), StringComparison.OrdinalIgnoreCase));

        // Filtering by child SubAlbum returns only the nested track.
        var childFiltered = await scanner.QueryTracksAsync(sourceFolderFilter: subAlbum);
        Assert.Single(childFiltered);
        Assert.Equal(Path.GetFullPath(nestedTrack), Path.GetFullPath(childFiltered[0].FilePath), ignoreCase: true);
    }

    [Fact]
    public async Task QueryTracksAsync_FiltersByLyricsPresence()
    {
        using var temp = new TempTestDirectory("LyricsFilter");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string withLyricsPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "has_lyrics.mp3"));
        using (var tf = TagLib.File.Create(withLyricsPath))
        {
            tf.Tag.Title = "Has Lyrics";
            tf.Tag.Performers = new[] { "Artist A" };
            tf.Tag.Lyrics = "[00:01.00]Hello world";
            tf.Save();
        }

        string withoutLyricsPath = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(musicDir, "no_lyrics.flac"));
        using (var tf = TagLib.File.Create(withoutLyricsPath))
        {
            tf.Tag.Title = "No Lyrics";
            tf.Tag.Performers = new[] { "Artist B" };
            tf.Save();
        }

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);
        await scanner.ScanAllFoldersAsync();

        var all = await scanner.QueryTracksAsync(lyricsFilter: LyricsFilter.All);
        Assert.Equal(2, all.Count);

        var withLyrics = await scanner.QueryTracksAsync(lyricsFilter: LyricsFilter.WithLyrics);
        Assert.Single(withLyrics);
        Assert.Equal(Path.GetFullPath(withLyricsPath), Path.GetFullPath(withLyrics[0].FilePath), ignoreCase: true);

        var withoutLyrics = await scanner.QueryTracksAsync(lyricsFilter: LyricsFilter.WithoutLyrics);
        Assert.Single(withoutLyrics);
        Assert.Equal(Path.GetFullPath(withoutLyricsPath), Path.GetFullPath(withoutLyrics[0].FilePath), ignoreCase: true);
    }

    [Fact]
    public async Task QueryTracksAsync_FiltersByLibraryHealth()
    {
        using var temp = new TempTestDirectory("HealthFilter");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        // Track 1: Complete (tags + art + lyrics)
        string completePath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "complete.mp3"));
        using (var tf = TagLib.File.Create(completePath))
        {
            tf.Tag.Title = "Complete Track";
            tf.Tag.Performers = new[] { "Artist Complete" };
            tf.Tag.Lyrics = "[00:01.00]Lyrics line";
            tf.Tag.Pictures = new TagLib.IPicture[]
            {
                new TagLib.Picture(new TagLib.ByteVector(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }))
                {
                    Type = TagLib.PictureType.FrontCover,
                    MimeType = "image/jpeg"
                }
            };
            tf.Save();
        }

        // Track 2: Missing tags, art, and lyrics
        string untaggedPath = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(musicDir, "untagged.flac"));

        // Track 3: Has tags, missing art & lyrics
        string taggedOnlyPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "tagged_only.mp3"));
        using (var tf = TagLib.File.Create(taggedOnlyPath))
        {
            tf.Tag.Title = "Tagged Only";
            tf.Tag.Performers = new[] { "Artist Tagged" };
            tf.Save();
        }

        // Track 4: Has tags + plain (unsynced) lyrics, missing art
        string unsyncedLyricsPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "unsynced_lyrics.mp3"));
        using (var tf = TagLib.File.Create(unsyncedLyricsPath))
        {
            tf.Tag.Title = "Unsynced Lyrics Track";
            tf.Tag.Performers = new[] { "Artist Plain" };
            tf.Tag.Lyrics = "Just plain lyrics without timestamps";
            tf.Save();
        }

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);
        await scanner.ScanAllFoldersAsync();

        var needsTags = await scanner.QueryTracksAsync(healthFilter: LibraryHealthFilter.NeedsTags);
        Assert.Single(needsTags);
        Assert.Equal(Path.GetFullPath(untaggedPath), Path.GetFullPath(needsTags[0].FilePath), ignoreCase: true);

        var noArt = await scanner.QueryTracksAsync(healthFilter: LibraryHealthFilter.NoArt);
        Assert.Equal(3, noArt.Count);
        Assert.DoesNotContain(noArt, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(completePath), StringComparison.OrdinalIgnoreCase));

        var noLyrics = await scanner.QueryTracksAsync(healthFilter: LibraryHealthFilter.NoLyrics);
        Assert.Equal(2, noLyrics.Count);
        Assert.DoesNotContain(noLyrics, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(completePath), StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(noLyrics, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(unsyncedLyricsPath), StringComparison.OrdinalIgnoreCase));

        var unsyncedLyrics = await scanner.QueryTracksAsync(healthFilter: LibraryHealthFilter.UnsyncedLyrics);
        Assert.Single(unsyncedLyrics);
        Assert.Equal(Path.GetFullPath(unsyncedLyricsPath), Path.GetFullPath(unsyncedLyrics[0].FilePath), ignoreCase: true);
    }

    [Fact]
    public async Task ScanAllFoldersAsync_ForceRescan_DetectsExternalTagEditsEvenWhenTimestampIsPreserved()
    {
        using var temp = new TempTestDirectory("ForceRescan");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "external_edit.mp3"));
        using (var tf = TagLib.File.Create(mp3Path))
        {
            tf.Tag.Title = "Old Title";
            tf.Tag.Performers = new[] { "Old Artist" };
            tf.Save();
        }

        var originalMtime = File.GetLastWriteTimeUtc(mp3Path);

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();
        var before = await scanner.GetTrackByPathAsync(mp3Path);
        Assert.NotNull(before);
        Assert.Equal("Old Title", before!.Title);
        var originalDateAdded = before.DateAddedUtc;

        // Simulate external tagger (e.g., MediaMonkey) modifying tags while preserving file timestamp
        using (var tf = TagLib.File.Create(mp3Path))
        {
            tf.Tag.Title = "New Title";
            tf.Tag.Performers = new[] { "New Artist" };
            tf.Tag.Album = "New Album";
            tf.Save();
        }
        File.SetLastWriteTimeUtc(mp3Path, originalMtime);

        // Explicit manual Refresh (forceRescan: true) must detect the updated tags and preserve DateAddedUtc
        var rescan = await scanner.ScanAllFoldersAsync(forceRescan: true);
        Assert.Equal(1, rescan.UpdatedFiles);

        var after = await scanner.GetTrackByPathAsync(mp3Path);
        Assert.NotNull(after);
        Assert.Equal("New Title", after!.Title);
        Assert.Equal("New Artist", after.Artists);
        Assert.Equal("New Album", after.Album);
        Assert.Equal(originalDateAdded, after.DateAddedUtc);

        // A second forceRescan with no further tag changes should report 0 updates
        var rescan2 = await scanner.ScanAllFoldersAsync(forceRescan: true);
        Assert.Equal(0, rescan2.UpdatedFiles);
        Assert.Equal(1, rescan2.SkippedUnchangedFiles);

        // Single-track RefreshTrackFromDiskAsync must also immediately reload external edits even with preserved mtime
        using (var tf = TagLib.File.Create(mp3Path))
        {
            tf.Tag.Title = "Instant Reload Title";
            tf.Tag.Genres = new[] { "English Pop" };
            tf.Save();
        }
        File.SetLastWriteTimeUtc(mp3Path, originalMtime);

        var refreshed = await scanner.RefreshTrackFromDiskAsync(mp3Path);
        Assert.NotNull(refreshed);
        Assert.Equal("Instant Reload Title", refreshed!.Title);
        Assert.Equal("English Pop", refreshed.Genre);
        Assert.Equal(originalDateAdded, refreshed.DateAddedUtc);
    }

    [Fact]
    public async Task PruneMissingTracksAsync_RemovesExternallyDeletedFilesInAccessibleFolders_AndPreservesExisting()
    {
        using var temp = new TempTestDirectory("PruneMissingAccessible");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "deleted_outside.mp3"));
        string flacPath = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(musicDir, "kept_track.flac"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();
        Assert.Equal(2, (await scanner.QueryTracksAsync()).Count);

        // Simulate external deletion before next app launch
        File.Delete(mp3Path);

        var pruned = await scanner.PruneMissingTracksAsync();
        Assert.Single(pruned);
        Assert.Equal(Path.GetFullPath(mp3Path), Path.GetFullPath(pruned[0].FilePath), ignoreCase: true);

        Assert.Null(await scanner.GetTrackByPathAsync(mp3Path));
        var remaining = await scanner.QueryTracksAsync();
        Assert.Single(remaining);
        Assert.Equal(Path.GetFullPath(flacPath), Path.GetFullPath(remaining[0].FilePath), ignoreCase: true);
    }

    [Fact]
    public async Task PruneMissingTracksAsync_PreservesTracksInInaccessibleFolder_PerAccessLostRecovery()
    {
        using var temp = new TempTestDirectory("PruneMissingInaccessible");
        string dataDir = temp.Combine("appdata");
        string folderA = temp.Combine("folderA");
        string folderB = temp.Combine("folderB");

        string trackA1 = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(folderA, "a1_deleted.mp3"));
        string trackA2 = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(folderA, "a2_kept.flac"));
        string trackB1 = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(folderB, "b1_offline.mp3"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = folderA, IsAccessible = true });
        settings.SourceFolders.Add(new SourceFolderConfig { Path = folderB, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();
        Assert.Equal(3, (await scanner.QueryTracksAsync()).Count);

        // Delete one file in accessible Folder A, and remove entire Folder B (simulating disconnected drive / unmounted storage)
        File.Delete(trackA1);
        Directory.Delete(folderB, recursive: true);

        var pruned = await scanner.PruneMissingTracksAsync();
        Assert.Single(pruned);
        Assert.Equal(Path.GetFullPath(trackA1), Path.GetFullPath(pruned[0].FilePath), ignoreCase: true);

        // Folder A's kept track AND Folder B's access-lost track must both remain indexed
        var remaining = await scanner.QueryTracksAsync();
        Assert.Equal(2, remaining.Count);
        Assert.Contains(remaining, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(trackA2), StringComparison.OrdinalIgnoreCase));
        Assert.Contains(remaining, t => string.Equals(Path.GetFullPath(t.FilePath), Path.GetFullPath(trackB1), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task PruneMissingTracksAsync_AndroidWithoutAllFilesAccess_DoesNotPruneUntilPermissionGranted()
    {
        using var temp = new TempTestDirectory("PruneMissingAndroidPerm");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string mp3Path = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "android_deleted.mp3"));
        string flacPath = TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(musicDir, "android_kept.flac"));

        var androidPlatform = new FakePlatformFolderService
        {
            IsAndroid = true,
            IsWindows = false,
            AllFilesAccessGranted = true
        };

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService, platformFolder: androidPlatform);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();
        Assert.Equal(2, (await scanner.QueryTracksAsync()).Count);

        // Delete file externally, while Android All Files Access is temporarily revoked
        File.Delete(mp3Path);
        androidPlatform.AllFilesAccessGranted = false;

        var prunedWhileRevoked = await scanner.PruneMissingTracksAsync();
        Assert.Empty(prunedWhileRevoked);
        Assert.Equal(2, (await scanner.QueryTracksAsync()).Count);

        // Once All Files Access is granted again, launch prune removes the deleted file
        androidPlatform.AllFilesAccessGranted = true;
        var prunedAfterGrant = await scanner.PruneMissingTracksAsync();
        Assert.Single(prunedAfterGrant);
        Assert.Equal(Path.GetFullPath(mp3Path), Path.GetFullPath(prunedAfterGrant[0].FilePath), ignoreCase: true);

        var remaining = await scanner.QueryTracksAsync();
        Assert.Single(remaining);
        Assert.Equal(Path.GetFullPath(flacPath), Path.GetFullPath(remaining[0].FilePath), ignoreCase: true);
    }

    [Fact]
    public async Task ScanFolderAsync_WindowsCaseOnlyRename_UpdatesFileNameAndFilePathWithoutModifyingFile()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var temp = new TempTestDirectory("WindowsCaseOnlyRename");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string lowerPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "my song - artist.mp3"));
        DateTime originalWriteUtc = File.GetLastWriteTimeUtc(lowerPath);

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        var folder = new SourceFolderConfig { Path = musicDir, IsAccessible = true };
        var scan1 = await scanner.ScanFolderAsync(folder);
        Assert.Equal(1, scan1.AddedFiles);

        var before = Assert.Single(await scanner.QueryTracksAsync());
        Assert.Equal("my song - artist.mp3", before.FileName);

        // Perform a Windows case-only rename via a temporary name while preserving exact LastWriteTimeUtc
        string tempPath = Path.Combine(musicDir, "my song - artist.tmp.mp3");
        string titleCasePath = Path.Combine(musicDir, "My Song - Artist.mp3");
        File.Move(lowerPath, tempPath);
        File.Move(tempPath, titleCasePath);
        File.SetLastWriteTimeUtc(titleCasePath, originalWriteUtc);

        // Incremental scan (forceRescan: false) must detect the exact filename casing change and update SQLite
        var scan2 = await scanner.ScanFolderAsync(folder, forceRescan: false);
        Assert.Equal(0, scan2.AddedFiles);
        Assert.Equal(1, scan2.UpdatedFiles);
        Assert.Equal(0, scan2.SkippedUnchangedFiles);

        var after = Assert.Single(await scanner.QueryTracksAsync());
        Assert.Equal("My Song - Artist.mp3", after.FileName);
        Assert.Equal(Path.GetFullPath(titleCasePath), after.FilePath);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.DateAddedUtc, after.DateAddedUtc);

        // Subsequent scan with no changes must skip cleanly
        var scan3 = await scanner.ScanFolderAsync(folder, forceRescan: false);
        Assert.Equal(0, scan3.UpdatedFiles);
        Assert.Equal(1, scan3.SkippedUnchangedFiles);
    }

    [Fact]
    public async Task RefreshTrackFromDiskAsync_WindowsStaleCasingPath_ResolvesActualDiskFileName()
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var temp = new TempTestDirectory("WindowsRefreshCasing");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string lowerPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "back in black.mp3"));

        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir);
        if (scanner == null) return;

        var folder = new SourceFolderConfig { Path = musicDir, IsAccessible = true };
        await scanner.ScanFolderAsync(folder);

        // Case-only rename on disk
        string tempPath = Path.Combine(musicDir, "back in black.tmp.mp3");
        string actualPath = Path.Combine(musicDir, "Back In Black.mp3");
        File.Move(lowerPath, tempPath);
        File.Move(tempPath, actualPath);

        // Caller passes the stale lowercase path from SQLite / ViewModel
        var refreshed = await scanner.RefreshTrackFromDiskAsync(lowerPath);
        Assert.NotNull(refreshed);
        Assert.Equal("Back In Black.mp3", refreshed!.FileName);
        Assert.Equal(Path.GetFullPath(actualPath), refreshed.FilePath);

        var queried = Assert.Single(await scanner.QueryTracksAsync());
        Assert.Equal("Back In Black.mp3", queried.FileName);
        Assert.Equal(Path.GetFullPath(actualPath), queried.FilePath);
    }

    [Fact]
    public async Task AndroidStorage_CaseOnlyRename_UpdatesFileNamePreservingDateAddedAndResolvesOnRefresh()
    {
        using var temp = new TempTestDirectory("AndroidCaseOnlyRename");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string lowerPath = TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "hotel california.mp3"));
        DateTime originalWriteUtc = File.GetLastWriteTimeUtc(lowerPath);

        var androidPlatform = new FakePlatformFolderService
        {
            IsAndroid = true,
            IsWindows = false,
            AllFilesAccessGranted = true
        };

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService, platformFolder: androidPlatform);
        if (settingsService == null || scanner == null) return;

        var folder = new SourceFolderConfig { Path = musicDir, IsAccessible = true };
        var scan1 = await scanner.ScanFolderAsync(folder);
        Assert.Equal(1, scan1.AddedFiles);

        var before = Assert.Single(await scanner.QueryTracksAsync());
        Assert.Equal("hotel california.mp3", before.FileName);

        // Case-only rename on Android shared storage (/storage/emulated/0 is case-insensitive)
        string tempPath = Path.Combine(musicDir, "hotel california.tmp.mp3");
        string titleCasePath = Path.Combine(musicDir, "Hotel California.mp3");
        File.Move(lowerPath, tempPath);
        File.Move(tempPath, titleCasePath);
        File.SetLastWriteTimeUtc(titleCasePath, originalWriteUtc);

        var scan2 = await scanner.ScanFolderAsync(folder, forceRescan: false);
        Assert.Equal(0, scan2.AddedFiles);
        Assert.Equal(1, scan2.UpdatedFiles);
        Assert.Equal(0, scan2.RemovedFiles);

        var afterScan = Assert.Single(await scanner.QueryTracksAsync());
        Assert.Equal("Hotel California.mp3", afterScan.FileName);
        Assert.Equal(Path.GetFullPath(titleCasePath), afterScan.FilePath);
        Assert.Equal(before.Id, afterScan.Id);
        Assert.Equal(before.DateAddedUtc, afterScan.DateAddedUtc);

        // RefreshTrackFromDiskAsync with stale casing also resolves actual on-disk filename on Android
        var refreshed = await scanner.RefreshTrackFromDiskAsync(lowerPath);
        Assert.NotNull(refreshed);
        Assert.Equal("Hotel California.mp3", refreshed!.FileName);
        Assert.Equal(Path.GetFullPath(titleCasePath), refreshed.FilePath);
    }

    [Fact]
    public async Task QueryTracksAsync_SearchMatchesFilePathFolderAndFileNameCaseInsensitively()
    {
        using var temp = new TempTestDirectory("SearchPathAndFileName");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string newFolderTrack = TestAudioFileGenerator.CreateMinimalMp3(
            Path.Combine(musicDir, "new Folder", "Nightcall_Master.mp3"));
        string nestedTrack = TestAudioFileGenerator.CreateMinimalFlac(
            Path.Combine(musicDir, "Archive", "New Folder", "02 - Midnight City.flac"));
        string otherTrack = TestAudioFileGenerator.CreateMinimalMp3(
            Path.Combine(musicDir, "Rock Classics", "Bohemian Rhapsody.mp3"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        var scan = await scanner.ScanAllFoldersAsync();
        Assert.Equal(3, scan.AddedFiles);

        // Case-insensitive folder path substring matches both "new Folder" and "New Folder"
        var folderMatches = await scanner.QueryTracksAsync(searchQuery: "New folder");
        Assert.Equal(2, folderMatches.Count);
        var directMatch = Assert.Single(folderMatches, t => string.Equals(t.FilePath, Path.GetFullPath(newFolderTrack), StringComparison.OrdinalIgnoreCase));
        Assert.True(directMatch.HasSearchMatchedFolderLabel);
        Assert.Equal("new Folder", directMatch.SearchMatchedFolderLabel, ignoreCase: true);

        var nestedMatch = Assert.Single(folderMatches, t => string.Equals(t.FilePath, Path.GetFullPath(nestedTrack), StringComparison.OrdinalIgnoreCase));
        Assert.True(nestedMatch.HasSearchMatchedFolderLabel);
        Assert.Equal("Archive / New Folder", nestedMatch.SearchMatchedFolderLabel, ignoreCase: true);

        // Cross-separator path search works regardless of '/' vs '\'
        var slashPathMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "new folder/nightcall"));
        Assert.Equal("Nightcall_Master.mp3", slashPathMatch.FileName);
        Assert.True(slashPathMatch.HasSearchMatchedFolderLabel);

        var backslashPathMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: @"archive\new folder"));
        Assert.Equal("02 - Midnight City.flac", backslashPathMatch.FileName);

        // Case-insensitive filename search still works and does NOT show folder hint
        var fileNameMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "BOHEMIAN RHAPSODY"));
        Assert.Equal(Path.GetFullPath(otherTrack), fileNameMatch.FilePath);
        Assert.False(fileNameMatch.HasSearchMatchedFolderLabel);
        Assert.Equal(string.Empty, fileNameMatch.SearchMatchedFolderLabel);
    }

    [Fact]
    public async Task QueryTracksAsync_SearchIsAccentAndPunctuationTolerant()
    {
        using var temp = new TempTestDirectory("SearchAccentPunctuation");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        string beyoncePath = TestAudioFileGenerator.CreateMinimalMp3(
            Path.Combine(musicDir, "Beyoncé - Halo.mp3"));
        string acdcPath = TestAudioFileGenerator.CreateMinimalMp3(
            Path.Combine(musicDir, "AC-DC - Back in Black.mp3"));
        string underscoreFolderPath = TestAudioFileGenerator.CreateMinimalFlac(
            Path.Combine(musicDir, "New_Folder", "Sigur Rós - Hoppípolla.flac"));

        var tagService = TestServiceFactory.TryCreateTagService();
        if (tagService != null)
        {
            tagService.WriteMetadata(beyoncePath, new TrackMetadata
            {
                Title = "Halo",
                Artists = new List<string> { "Beyoncé" }
            });
            tagService.WriteMetadata(acdcPath, new TrackMetadata
            {
                Title = "Back in Black",
                Artists = new List<string> { "AC/DC" }
            });
            tagService.WriteMetadata(underscoreFolderPath, new TrackMetadata
            {
                Title = "Hoppípolla",
                Artists = new List<string> { "Sigur Rós" }
            });
        }

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        await settingsService.SaveAsync(settings);

        await scanner.ScanAllFoldersAsync();

        var beyonceMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "beyonce"));
        Assert.Equal(Path.GetFullPath(beyoncePath), beyonceMatch.FilePath);

        var acdcMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "acdc"));
        Assert.Equal(Path.GetFullPath(acdcPath), acdcMatch.FilePath);

        var sigurMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "sigur ros"));
        Assert.Equal(Path.GetFullPath(underscoreFolderPath), sigurMatch.FilePath);

        var folderPunctMatch = Assert.Single(await scanner.QueryTracksAsync(searchQuery: "new folder"));
        Assert.Equal(Path.GetFullPath(underscoreFolderPath), folderPunctMatch.FilePath);
    }

    [Fact]
    public async Task GetSubfoldersAsync_DiscoversNestedSubfoldersExcludingRootAndPersistsRecentSearches()
    {
        using var temp = new TempTestDirectory("SubfoldersAndRecent");
        string dataDir = temp.Combine("appdata");
        string musicDir = temp.Combine("music");

        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(musicDir, "root_track.mp3"));
        string subA = Path.Combine(musicDir, "New Folder");
        string subB = Path.Combine(musicDir, "Archive", "2025");
        TestAudioFileGenerator.CreateMinimalMp3(Path.Combine(subA, "a.mp3"));
        TestAudioFileGenerator.CreateMinimalFlac(Path.Combine(subB, "b.flac"));

        var settingsService = TestServiceFactory.TryCreateSettingsService(dataDir);
        var scanner = TestServiceFactory.TryCreateLibraryScanner(dataDir, settingsService);
        if (settingsService == null || scanner == null) return;

        var settings = await settingsService.LoadAsync();
        settings.SourceFolders.Add(new SourceFolderConfig { Path = musicDir, IsAccessible = true });
        settings.RecentSearches = new List<string> { "New folder", "acdc", "new folder", "  " };
        await settingsService.SaveAsync(settings);

        var reloaded = await settingsService.LoadAsync();
        Assert.Equal(new[] { "New folder", "acdc" }, reloaded.RecentSearches);

        await scanner.ScanAllFoldersAsync();

        var subfolders = await scanner.GetSubfoldersAsync(musicDir);
        Assert.Equal(2, subfolders.Count);
        Assert.Contains(Path.GetFullPath(subA), subfolders);
        Assert.Contains(Path.GetFullPath(subB), subfolders);
        Assert.DoesNotContain(Path.GetFullPath(musicDir), subfolders);

        var onlySubA = Assert.Single(await scanner.QueryTracksAsync(sourceFolderFilter: subA));
        Assert.Equal("a.mp3", onlySubA.FileName);
    }
}
