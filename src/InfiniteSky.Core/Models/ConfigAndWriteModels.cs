namespace InfiniteSky.Core.Models;

public enum InvalidCharStrategy
{
    ReplaceWithUnderscore = 0,
    Remove = 1,
    ReplaceWithHyphen = 2
}

public enum AppThemePreference
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum SmartRuleField
{
    Genre = 0,
    Artist = 1,
    AlbumArtist = 2,
    Album = 3
}

public enum ProviderCategory
{
    Fingerprinting = 0,
    Metadata = 1,
    Lyrics = 2,
    AlbumArt = 3
}

public enum ProviderConnectionStatus
{
    NoKeyNeeded = 0,
    KeyRequiredNotSet = 1,
    Connected = 2,
    KeyInvalid = 3,
    KeySavedUnverified = 4
}

public class SourceFolderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = string.Empty;
    public bool CanRead { get; set; } = true;
    public bool CanWrite { get; set; } = true;
    public bool IsAccessible { get; set; } = true;
}

public class DestinationFolderConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = string.Empty;
    public string LocalPath { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool CanWrite { get; set; } = true;
}

public class SmartFolderRule
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public SmartRuleField Field { get; set; } = SmartRuleField.Genre;
    public string ContainsValue { get; set; } = string.Empty;
    public string DestinationLabel { get; set; } = string.Empty;
    public bool IsEnabled { get; set; } = true;
}

public class ProviderConfig
{
    public string Id { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public ProviderCategory Category { get; set; }
    public string TierDescription { get; set; } = string.Empty;
    public string UsedForDescription { get; set; } = string.Empty;
    public string? GetKeyUrl { get; set; }
    public string? Notes { get; set; }
    public bool RequiresApiKey { get; set; }
    public bool UsesContactEmail { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int Priority { get; set; }
    public ProviderConnectionStatus Status { get; set; } = ProviderConnectionStatus.NoKeyNeeded;
    public DateTime? LastVerifiedUtc { get; set; }
}

public class AppSettings
{
    public bool OnboardingCompleted { get; set; }
    public AppThemePreference? ThemePreference { get; set; }
    public string TagSeparator { get; set; } = "/"; // "/", ",", or ";"
    public InvalidCharStrategy InvalidCharStrategy { get; set; } = InvalidCharStrategy.ReplaceWithUnderscore;
    public TrackSortOrder LastSortOrder { get; set; } = TrackSortOrder.DateAddedNewest;
    public string MusicBrainzContactEmail { get; set; } = string.Empty;
    public List<SourceFolderConfig> SourceFolders { get; set; } = new();
    public List<DestinationFolderConfig> DestinationFolders { get; set; } = new();
    public List<SmartFolderRule> SmartFolderRules { get; set; } = new();
    public List<ProviderConfig> Providers { get; set; } = new();
    public List<string> RecentSearches { get; set; } = new();
}

public enum FileCollisionAction
{
    Prompt = 0,
    AppendNumber = 1,
    CustomFileName = 2,
    Overwrite = 3
}

public enum ExternalChangeResolution
{
    Abort = 0,
    SaveAsCopy = 1
}

public class FileWriteRequest
{
    public string OriginalFilePath { get; set; } = string.Empty;
    public DateTime OpenedFileLastModifiedUtc { get; set; }
    public long OpenedFileSizeBytes { get; set; }
    public TrackMetadata Metadata { get; set; } = new();
    public string? DestinationFolderPath { get; set; } // null = in-place
    public bool RenameFile { get; set; } = true;
    public string? CustomTargetFileName { get; set; }
    public FileCollisionAction CollisionAction { get; set; } = FileCollisionAction.Prompt;
    public ExternalChangeResolution ExternalChangeAction { get; set; } = ExternalChangeResolution.Abort;
    public string TagSeparator { get; set; } = "/";
    public InvalidCharStrategy InvalidCharStrategy { get; set; } = InvalidCharStrategy.ReplaceWithUnderscore;
}

public enum FileWriteStatus
{
    Success = 0,
    CollisionDetected = 1,
    ExternalChangeDetected = 2,
    FileDeletedExternally = 3,
    ReadOnlyOrAccessDenied = 4,
    ControlledFolderAccessBlocked = 5,
    MissingRequiredRenameFields = 6,
    Failed = 7
}

public class FileWriteResult
{
    public FileWriteStatus Status { get; set; }
    public string? FinalFilePath { get; set; }
    public string? SuggestedCollisionFileName { get; set; }
    public string? ErrorMessage { get; set; }
    public ImageResizeResult? AlbumArtResizeInfo { get; set; }
}
