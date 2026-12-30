using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.Core.Services.Tagging;

/// <summary>
/// Executes the 4-step Safe Write &amp; Move Protocol with external change detection,
/// collision handling, 3 MB album art guardrail, playback handle release, integrity verification,
/// library index update, and Android MediaStore notification.
/// </summary>
public sealed class SafeFileWriteService : IFileWriteService
{
    private readonly ITagService _tagService;
    private readonly IImageResizeService _imageResizeService;
    private readonly IFileNameService _fileNameService;
    private readonly IAudioPlaybackService _audioPlaybackService;
    private readonly ILibraryScanner _libraryScanner;
    private readonly IPlatformFolderService _platformFolderService;

    public SafeFileWriteService(
        ITagService tagService,
        IImageResizeService imageResizeService,
        IFileNameService fileNameService,
        IAudioPlaybackService audioPlaybackService,
        ILibraryScanner libraryScanner,
        IPlatformFolderService platformFolderService)
    {
        _tagService = tagService ?? throw new ArgumentNullException(nameof(tagService));
        _imageResizeService = imageResizeService ?? throw new ArgumentNullException(nameof(imageResizeService));
        _fileNameService = fileNameService ?? throw new ArgumentNullException(nameof(fileNameService));
        _audioPlaybackService = audioPlaybackService ?? throw new ArgumentNullException(nameof(audioPlaybackService));
        _libraryScanner = libraryScanner ?? throw new ArgumentNullException(nameof(libraryScanner));
        _platformFolderService = platformFolderService ?? throw new ArgumentNullException(nameof(platformFolderService));
    }

    public async Task<FileWriteResult> SaveAndMoveAsync(FileWriteRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (string.IsNullOrWhiteSpace(request.OriginalFilePath))
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.Failed,
                ErrorMessage = "Original file path is required."
            };
        }

        // 1. Check source file existence & external modification (FR-9.5, Edge Case 11).
        if (!File.Exists(request.OriginalFilePath))
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.FileDeletedExternally,
                ErrorMessage = "The file was moved, renamed, or deleted outside the app."
            };
        }

        var originalInfo = new FileInfo(request.OriginalFilePath);
        var saveAsCopy = false;

        if (IsExternallyModified(originalInfo, request))
        {
            if (request.ExternalChangeAction == ExternalChangeResolution.Abort)
            {
                return new FileWriteResult
                {
                    Status = FileWriteStatus.ExternalChangeDetected,
                    ErrorMessage = "This file was modified outside the app since it was opened. Reload the file or save as a copy."
                };
            }

            saveAsCopy = true;
        }

        // 2. Check required rename fields (Edge Case 3).
        if (request.RenameFile &&
            string.IsNullOrWhiteSpace(request.CustomTargetFileName) &&
            !_fileNameService.HasRequiredRenameFields(request.Metadata.Title, request.Metadata.Artists))
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.MissingRequiredRenameFields,
                ErrorMessage = "Title and at least one Artist are required to rename the file, or choose to save tags without renaming."
            };
        }

        var originalDir = Path.GetDirectoryName(request.OriginalFilePath) ?? string.Empty;
        var targetDir = string.IsNullOrWhiteSpace(request.DestinationFolderPath)
            ? originalDir
            : request.DestinationFolderPath.Trim();
        var originalExt = originalInfo.Extension.ToLowerInvariant();

        // 3. Build desired filename and target path with strict directory containment check.
        var desiredFileName = ResolveDesiredFileName(request, originalInfo.Name, originalExt);
        var targetPath = Path.Combine(targetDir, desiredFileName);
        if (!IsPathContainedInDirectory(targetPath, targetDir))
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.Failed,
                ErrorMessage = "Target filename must stay within the destination folder."
            };
        }

        var isSamePath = ArePathsEquivalent(request.OriginalFilePath, targetPath);

        // When saving as a copy due to external change, never overwrite the original or an existing file.
        if (saveAsCopy && (isSamePath || File.Exists(targetPath)))
        {
            desiredFileName = _fileNameService.GenerateCollisionSafeFileName(targetDir, desiredFileName);
            targetPath = Path.Combine(targetDir, desiredFileName);
            isSamePath = false;
        }

        // 4. Collision check before writing (Edge Case 2).
        if (!isSamePath && File.Exists(targetPath))
        {
            switch (request.CollisionAction)
            {
                case FileCollisionAction.Prompt:
                case FileCollisionAction.CustomFileName:
                    return new FileWriteResult
                    {
                        Status = FileWriteStatus.CollisionDetected,
                        SuggestedCollisionFileName = _fileNameService.GenerateCollisionSafeFileName(targetDir, desiredFileName),
                        ErrorMessage = $"A file named '{desiredFileName}' already exists in the destination folder."
                    };

                case FileCollisionAction.AppendNumber:
                    desiredFileName = _fileNameService.GenerateCollisionSafeFileName(targetDir, desiredFileName);
                    targetPath = Path.Combine(targetDir, desiredFileName);
                    break;

                case FileCollisionAction.Overwrite:
                    break;
            }
        }

        // 5. Release any in-app audio playback handle so Windows never hits a file-lock error (Edge Case 4).
        await _audioPlaybackService.ReleaseFileHandleAsync().ConfigureAwait(false);

        // 6. Prepare metadata copy & enforce 3 MB album art guardrail (FR-4.3).
        var metadataToWrite = request.Metadata.Clone();
        ImageResizeResult? artResizeInfo = null;

        if (!metadataToWrite.RemoveAlbumArt &&
            metadataToWrite.AlbumArt is { Bytes.Length: > 0 })
        {
            artResizeInfo = _imageResizeService.EnsureWithinLimit(
                metadataToWrite.AlbumArt.Bytes,
                metadataToWrite.AlbumArt.MimeType);

            metadataToWrite.AlbumArt = new EmbeddedArtData
            {
                Bytes = artResizeInfo.Bytes,
                MimeType = artResizeInfo.MimeType,
                Width = artResizeInfo.Width,
                Height = artResizeInfo.Height
            };
        }

        // 7. Execute 4-Step Safe Write & Move Protocol.
        string? tempPath = null;
        string? backupPath = null;

        try
        {
            ct.ThrowIfCancellationRequested();

            if (!string.IsNullOrWhiteSpace(targetDir) && !Directory.Exists(targetDir))
                Directory.CreateDirectory(targetDir);

            // Step 1: Copy source audio file to a same-volume .tmp file (keeping audio extension for TagLibSharp).
            tempPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.tmp{originalExt}");
            await CopyFileAsync(request.OriginalFilePath, tempPath, ct).ConfigureAwait(false);

            // Step 2: Write tags/art/lyrics to the temp copy and verify audio header + tag integrity.
            await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                _tagService.WriteMetadata(tempPath, metadataToWrite, request.TagSeparator);
            }, ct).ConfigureAwait(false);

            var isIntegrityValid = await Task.Run(() => _tagService.VerifyAudioFileIntegrity(tempPath), ct).ConfigureAwait(false);
            if (!isIntegrityValid)
            {
                return new FileWriteResult
                {
                    Status = FileWriteStatus.Failed,
                    AlbumArtResizeInfo = artResizeInfo,
                    ErrorMessage = "Audio integrity verification failed after writing tags. Original file was left untouched."
                };
            }

            var expectedTempSize = new FileInfo(tempPath).Length;
            if (expectedTempSize <= 0)
            {
                return new FileWriteResult
                {
                    Status = FileWriteStatus.Failed,
                    AlbumArtResizeInfo = artResizeInfo,
                    ErrorMessage = "Temporary tagged file is empty. Original file was left untouched."
                };
            }

            // Step 3: Move/replace into destination path and verify byte size matches.
            if (isSamePath)
            {
                // Move original to temporary backup first so both exact-path overwrites and
                // Windows case-only renames preserve the original until verification succeeds.
                backupPath = Path.Combine(targetDir, $".{Guid.NewGuid():N}.bak{originalExt}");
                File.Move(request.OriginalFilePath, backupPath);

                try
                {
                    File.Move(tempPath, targetPath);
                    tempPath = null;

                    var finalInfo = new FileInfo(targetPath);
                    if (!finalInfo.Exists || finalInfo.Length != expectedTempSize)
                        throw new IOException("Destination file size verification failed after replace.");
                }
                catch
                {
                    // Roll back original file if Step 3 failed.
                    TryRestoreBackup(backupPath, request.OriginalFilePath, targetPath);
                    backupPath = null;
                    throw;
                }
            }
            else
            {
                var allowOverwrite = request.CollisionAction == FileCollisionAction.Overwrite;
                File.Move(tempPath, targetPath, overwrite: allowOverwrite);
                tempPath = null;

                var finalInfo = new FileInfo(targetPath);
                if (!finalInfo.Exists || finalInfo.Length != expectedTempSize)
                    throw new IOException("Destination file size verification failed after move.");
            }

            // Step 4: Delete original file (or backup) ONLY after verification succeeds.
            if (!saveAsCopy)
            {
                if (backupPath is not null && File.Exists(backupPath))
                {
                    File.Delete(backupPath);
                    backupPath = null;
                }
                else if (!isSamePath && File.Exists(request.OriginalFilePath))
                {
                    File.Delete(request.OriginalFilePath);
                }
            }

            // Update TechDetails on metadata snapshot for index persistence.
            var writtenFileInfo = new FileInfo(targetPath);
            metadataToWrite.TechDetails.FileSizeBytes = writtenFileInfo.Length;
            metadataToWrite.TechDetails.LastModifiedUtc = writtenFileInfo.LastWriteTimeUtc;

            // Update local library index (preserving original Date Added for app-driven renames/moves).
            var indexOldPath = saveAsCopy ? targetPath : request.OriginalFilePath;
            await _libraryScanner.UpdateTrackAfterAppWriteAsync(indexOldPath, targetPath, metadataToWrite, ct).ConfigureAwait(false);
            await _libraryScanner.AddSuggestionsAsync(
                metadataToWrite.Artists.Concat(metadataToWrite.AlbumArtists),
                metadataToWrite.Genres,
                ct).ConfigureAwait(false);

            // Notify Android MediaStore (no-op on Windows).
            var mediaStoreOldPath = (!isSamePath && !saveAsCopy) ? request.OriginalFilePath : null;
            await _platformFolderService.NotifyMediaStoreAsync(targetPath, mediaStoreOldPath).ConfigureAwait(false);

            return new FileWriteResult
            {
                Status = FileWriteStatus.Success,
                FinalFilePath = targetPath,
                AlbumArtResizeInfo = artResizeInfo
            };
        }
        catch (OperationCanceledException)
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.Failed,
                AlbumArtResizeInfo = artResizeInfo,
                ErrorMessage = "Save operation was cancelled."
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            var isReadOnly = IsReadOnlyFile(request.OriginalFilePath) || IsReadOnlyFile(targetPath);
            if (!isReadOnly && (_platformFolderService.IsWindows || OperatingSystem.IsWindows()))
            {
                return new FileWriteResult
                {
                    Status = FileWriteStatus.ControlledFolderAccessBlocked,
                    AlbumArtResizeInfo = artResizeInfo,
                    ErrorMessage = $"Windows blocked write access to '{targetDir}'. If Controlled folder access is enabled in Windows Security, allow InfiniteSky and retry. ({ex.Message})"
                };
            }

            return new FileWriteResult
            {
                Status = FileWriteStatus.ReadOnlyOrAccessDenied,
                AlbumArtResizeInfo = artResizeInfo,
                ErrorMessage = $"Access denied or read-only file/folder: {ex.Message}"
            };
        }
        catch (Exception ex)
        {
            return new FileWriteResult
            {
                Status = FileWriteStatus.Failed,
                AlbumArtResizeInfo = artResizeInfo,
                ErrorMessage = $"Failed to save file: {ex.Message}"
            };
        }
        finally
        {
            TryDeleteQuietly(tempPath);
        }
    }

    private string ResolveDesiredFileName(FileWriteRequest request, string originalFileName, string originalExt)
    {
        if (!string.IsNullOrWhiteSpace(request.CustomTargetFileName))
        {
            var rawCustom = request.CustomTargetFileName.Trim();
            var customBase = Path.GetFileNameWithoutExtension(rawCustom);
            var sanitizedBase = _fileNameService.SanitizeSegment(customBase, request.InvalidCharStrategy);
            if (string.IsNullOrWhiteSpace(sanitizedBase))
                sanitizedBase = Path.GetFileNameWithoutExtension(originalFileName);

            return $"{sanitizedBase}{originalExt}";
        }

        if (request.RenameFile)
        {
            return _fileNameService.BuildStandardFileName(
                request.Metadata.Title,
                request.Metadata.Artists,
                originalExt,
                request.InvalidCharStrategy);
        }

        return originalFileName;
    }

    private static bool IsExternallyModified(FileInfo currentInfo, FileWriteRequest request)
    {
        if (request.OpenedFileSizeBytes > 0 && currentInfo.Length != request.OpenedFileSizeBytes)
            return true;

        if (request.OpenedFileLastModifiedUtc != default)
        {
            var deltaSeconds = Math.Abs((currentInfo.LastWriteTimeUtc - request.OpenedFileLastModifiedUtc).TotalSeconds);
            if (deltaSeconds > 1.0)
                return true;
        }

        return false;
    }

    private bool ArePathsEquivalent(string pathA, string pathB)
    {
        var fullA = Path.GetFullPath(pathA);
        var fullB = Path.GetFullPath(pathB);
        var isCaseInsensitive = _platformFolderService.IsWindows ||
                                _platformFolderService.IsAndroid ||
                                OperatingSystem.IsWindows() ||
                                OperatingSystem.IsAndroid();
        var comparison = isCaseInsensitive
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return string.Equals(fullA, fullB, comparison);
    }

    private bool IsPathContainedInDirectory(string candidatePath, string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath) || string.IsNullOrWhiteSpace(directoryPath))
            return false;

        try
        {
            var fullCandidate = Path.GetFullPath(candidatePath);
            var fullDir = Path.GetFullPath(directoryPath);
            var dirWithSep = fullDir.EndsWith(Path.DirectorySeparatorChar) || fullDir.EndsWith(Path.AltDirectorySeparatorChar)
                ? fullDir
                : fullDir + Path.DirectorySeparatorChar;

            var isCaseInsensitive = _platformFolderService.IsWindows ||
                                    _platformFolderService.IsAndroid ||
                                    OperatingSystem.IsWindows() ||
                                    OperatingSystem.IsAndroid();
            var comparison = isCaseInsensitive
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            return fullCandidate.StartsWith(dirWithSep, comparison);
        }
        catch
        {
            return false;
        }
    }

    private static async Task CopyFileAsync(string sourcePath, string destinationPath, CancellationToken ct)
    {
        const int bufferSize = 81920;
        await using var source = new FileStream(
            sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize, useAsync: true);
        await using var destination = new FileStream(
            destinationPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize, useAsync: true);

        await source.CopyToAsync(destination, bufferSize, ct).ConfigureAwait(false);
        await destination.FlushAsync(ct).ConfigureAwait(false);
    }

    private static bool IsReadOnlyFile(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return false;

            return (File.GetAttributes(path) & FileAttributes.ReadOnly) != 0;
        }
        catch
        {
            return false;
        }
    }

    private void TryRestoreBackup(string backupPath, string originalPath, string targetPath)
    {
        try
        {
            if (File.Exists(targetPath) && !ArePathsEquivalent(targetPath, backupPath))
                File.Delete(targetPath);

            if (File.Exists(backupPath) && !File.Exists(originalPath))
                File.Move(backupPath, originalPath);
        }
        catch
        {
            // Best-effort rollback.
        }
    }

    private static void TryDeleteQuietly(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore cleanup errors.
        }
    }
}
