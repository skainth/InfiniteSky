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

public class FileDeleteResult
{
    public bool Success { get; set; }
    public bool MovedToRecycleBin { get; set; }
    public string? ErrorMessage { get; set; }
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
    Task<FileDeleteResult> DeleteFileAsync(string filePath, CancellationToken ct = default)
    {
        try
        {
            if (File.Exists(filePath))
                File.Delete(filePath);
            return Task.FromResult(new FileDeleteResult { Success = true });
        }
        catch (Exception ex)
        {
            return Task.FromResult(new FileDeleteResult { Success = false, ErrorMessage = ex.Message });
        }
    }
    Task RevealInFileExplorerAsync(string filePath) => Task.CompletedTask;
    Task<DestinationPickerResult?> PickDestinationFolderAsync(DestinationPickerRequest request, CancellationToken ct = default)
        => Task.FromResult<DestinationPickerResult?>(null);
    Task<SubfolderPickerResult?> PickSubfolderAsync(SubfolderPickerRequest request, CancellationToken ct = default)
        => Task.FromResult<SubfolderPickerResult?>(null);
}

public sealed class SubfolderTreeNode
{
    public string Name { get; set; } = string.Empty;
    public string? FullPath { get; set; }
    public string RelativePath { get; set; } = string.Empty;
    public int DirectTrackCount { get; set; }
    public int TotalTrackCount { get; set; }
    public int RootGroupIndex { get; set; }
    public List<SubfolderTreeNode> Children { get; } = new();
    public bool HasChildren => Children.Count > 0;
}

public sealed class SubfolderFlatSearchItem
{
    public string LeafName { get; init; } = string.Empty;
    public string ParentRelativePath { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public int TrackCount { get; init; }
    public int RootGroupIndex { get; init; }
    public bool IsParentFolder { get; init; }
}

public sealed class SubfolderPickerRequest
{
    public string Title { get; init; } = "Subfolders";
    public SubfolderTreeNode RootNode { get; init; } = new() { Name = "All" };
    public string? SelectedFolderPath { get; init; }
    public string? InitialCrumbPath { get; init; }
    public int TotalLeafFolderCount { get; init; }
}

public sealed class SubfolderPickerResult
{
    public bool Cancelled { get; init; }
    public bool IsAllSubfolders { get; init; }
    public string? SelectedFolderPath { get; init; }
    public string? SelectedDisplayName { get; init; }
}

public sealed class DestinationPickerItem
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public string ParentPath { get; init; } = string.Empty;
    public string DisplayParentPath { get; init; } = string.Empty;
    public string LeafName { get; init; } = string.Empty;
    public string? Subtitle { get; init; }
    public bool IsSuggested { get; init; }
    public bool CanWrite { get; init; } = true;
    public bool IsSelected { get; init; }
    public bool IsInPlace { get; init; }
    public int IndexInGroup { get; init; }
}

public sealed class DestinationPickerGroup
{
    public string ParentPath { get; init; } = string.Empty;
    public string DisplayHeader { get; init; } = string.Empty;
    public IReadOnlyList<DestinationPickerItem> Items { get; init; } = Array.Empty<DestinationPickerItem>();
}

public sealed class DestinationPickerRequest
{
    public const string InPlaceId = "__in_place__";

    public string Title { get; init; } = "Save Destination";
    public DestinationPickerItem InPlaceItem { get; init; } = new();
    public IReadOnlyList<DestinationPickerGroup> Groups { get; init; } = Array.Empty<DestinationPickerGroup>();
    public string SelectedId { get; init; } = InPlaceId;
    public int TotalFolderCount { get; init; }
}

public sealed class DestinationPickerResult
{
    public bool Cancelled { get; init; }
    public bool IsInPlace { get; init; }
    public string? SelectedDestinationId { get; init; }
}
