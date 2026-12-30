using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Services;

public sealed record TrackPreloadResult(
    string RequestedPath,
    bool Exists,
    bool IsReadOnly,
    DateTime LastModifiedUtc,
    long FileSizeBytes,
    TrackMetadata? Metadata,
    string? ReadErrorMessage,
    HeroArtworkVisuals? HeroVisuals);

/// <summary>
/// Prefetches audio tag metadata, file attributes, and crisp disk-cached hero artwork visuals
/// off the UI thread as soon as a user taps a track, avoiding Shell navigation transition stalls.
/// </summary>
public sealed class TrackPreloadService
{
    private readonly ITagService _tagService;
    private readonly ArtworkVisualService _artworkVisuals;

    public TrackPreloadService(ITagService tagService, ArtworkVisualService artworkVisuals)
    {
        _tagService = tagService;
        _artworkVisuals = artworkVisuals;
    }

    public Task<TrackPreloadResult> StartPreload(TrackItem track, bool isDarkTheme)
        => PreloadPathAsync(track.FilePath, isDarkTheme);

    public Task<TrackPreloadResult> PreloadPathAsync(string path, bool isDarkTheme)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Task.FromResult(new TrackPreloadResult(
                path ?? string.Empty,
                Exists: false,
                IsReadOnly: false,
                LastModifiedUtc: default,
                FileSizeBytes: 0,
                Metadata: null,
                ReadErrorMessage: null,
                HeroVisuals: null));
        }

        return Task.Run(() => LoadCore(path, isDarkTheme));
    }

    public Task<string> ResolveActualDiskPathAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || (!OperatingSystem.IsWindows() && !OperatingSystem.IsAndroid()))
            return Task.FromResult(path);

        return Task.Run(() => ResolveActualDiskPathCore(path));
    }

    private TrackPreloadResult LoadCore(string path, bool isDarkTheme)
    {
        if (!File.Exists(path))
        {
            return new TrackPreloadResult(
                path,
                Exists: false,
                IsReadOnly: false,
                LastModifiedUtc: default,
                FileSizeBytes: 0,
                Metadata: null,
                ReadErrorMessage: null,
                HeroVisuals: null);
        }

        bool isReadOnly = false;
        try
        {
            isReadOnly = (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch
        {
            isReadOnly = false;
        }

        TrackMetadata meta;
        try
        {
            meta = _tagService.ReadMetadata(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new TrackPreloadResult(
                path,
                Exists: false,
                IsReadOnly: isReadOnly,
                LastModifiedUtc: default,
                FileSizeBytes: 0,
                Metadata: null,
                ReadErrorMessage: null,
                HeroVisuals: null);
        }
        catch (Exception ex)
        {
            return new TrackPreloadResult(
                path,
                Exists: true,
                IsReadOnly: isReadOnly,
                LastModifiedUtc: default,
                FileSizeBytes: 0,
                Metadata: null,
                ReadErrorMessage: ex.Message,
                HeroVisuals: null);
        }

        DateTime lastModifiedUtc = meta.TechDetails.LastModifiedUtc;
        long fileSizeBytes = meta.TechDetails.FileSizeBytes;
        try
        {
            var fileInfo = new FileInfo(path);
            if (fileInfo.Exists)
            {
                lastModifiedUtc = fileInfo.LastWriteTimeUtc;
                fileSizeBytes = fileInfo.Length;
            }
        }
        catch
        {
            // Keep TagLib-reported metadata values.
        }

        HeroArtworkVisuals? heroVisuals = null;
        if (meta.AlbumArt is { Bytes.Length: > 0 } art)
        {
            heroVisuals = _artworkVisuals.GetOrCreateHeroVisuals(
                path,
                lastModifiedUtc.Ticks,
                fileSizeBytes,
                art.Bytes,
                isDarkTheme);
        }

        return new TrackPreloadResult(
            path,
            Exists: true,
            IsReadOnly: isReadOnly,
            LastModifiedUtc: lastModifiedUtc,
            FileSizeBytes: fileSizeBytes,
            Metadata: meta,
            ReadErrorMessage: null,
            HeroVisuals: heroVisuals);
    }

    private static string ResolveActualDiskPathCore(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var dir = Path.GetDirectoryName(fullPath);
            var fileName = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(dir) ||
                string.IsNullOrEmpty(fileName) ||
                !Directory.Exists(dir))
            {
                return path;
            }

            if (OperatingSystem.IsWindows() && !fileName.Contains('*') && !fileName.Contains('?'))
            {
                foreach (var candidate in Directory.EnumerateFiles(dir, fileName))
                {
                    if (string.Equals(candidate, fullPath, StringComparison.OrdinalIgnoreCase))
                        return candidate;
                }
            }
            else
            {
                string? caseInsensitiveMatch = null;
                foreach (var candidate in Directory.EnumerateFiles(dir))
                {
                    if (string.Equals(candidate, fullPath, StringComparison.Ordinal))
                        return candidate;

                    if (caseInsensitiveMatch == null &&
                        string.Equals(candidate, fullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        caseInsensitiveMatch = candidate;
                    }
                }

                if (caseInsensitiveMatch != null)
                    return caseInsensitiveMatch;
            }
        }
        catch
        {
            // Keep original path on I/O errors.
        }

        return path;
    }
}
