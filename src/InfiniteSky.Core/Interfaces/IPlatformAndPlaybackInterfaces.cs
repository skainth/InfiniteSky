namespace InfiniteSky.Core.Interfaces;

public interface IAudioPlaybackService
{
    string? CurrentFilePath { get; }
    bool IsPlaying { get; }
    TimeSpan Position { get; }
    TimeSpan Duration { get; }

    event EventHandler<TimeSpan>? PositionChanged;
    event EventHandler<bool>? PlaybackStateChanged;

    Task LoadAsync(string filePath, CancellationToken ct = default);
    Task LoadAsync(string filePath, TimeSpan? knownDuration, CancellationToken ct = default)
        => LoadAsync(filePath, ct);
    Task PlayAsync();
    Task PauseAsync();
    Task TogglePlayPauseAsync();
    Task SeekAsync(TimeSpan position);
    Task SkipRelativeAsync(TimeSpan delta);
    /// <summary>
    /// Releases any open OS file handle immediately (required before saving/replacing/moving files on Windows).
    /// </summary>
    Task ReleaseFileHandleAsync();
}

public class FolderAccessCheckResult
{
    public bool Exists { get; set; }
    public bool CanRead { get; set; }
    public bool CanWrite { get; set; }
    public bool ControlledFolderAccessSuspected { get; set; }
    public string? DiagnosticMessage { get; set; }
}

public interface IPlatformFolderService
{
    bool IsAndroid { get; }
    bool IsWindows { get; }
    bool HasAllFilesAccess();
    Task OpenAllFilesAccessSettingsAsync();
    Task<string?> PickFolderAsync(CancellationToken ct = default);
    Task<string?> PickImageFileAsync(CancellationToken ct = default);
    Task<FolderAccessCheckResult> CheckFolderAccessAsync(string folderPath, CancellationToken ct = default);
    Task NotifyMediaStoreAsync(string filePath, string? oldFilePath = null);
    Task OpenUrlAsync(string url);
    Task<bool> HasClipboardImageAsync(CancellationToken ct = default) => Task.FromResult(false);
    Task<byte[]?> GetClipboardImageBytesAsync(CancellationToken ct = default) => Task.FromResult<byte[]?>(null);
}
