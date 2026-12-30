using System.Collections.ObjectModel;
using System.Text;
using System.Text.Json;
using CommunityToolkit.Maui.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.App.Services;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.App.ViewModels;

public partial class SettingsSourceFolderItem : ObservableObject
{
    public SourceFolderConfig Config { get; }
    public string Path => Config.Path;

    public string AccessSummary => !Config.IsAccessible || !Config.CanRead
        ? "Access lost ⚠ (folder unreachable or permissions revoked)"
        : Config.CanWrite
            ? "Can read ✓ • Can write ✓"
            : "Can read ✓ • Read-only ⚠ (in-place saving disabled)";

    public Color StatusColor => !Config.IsAccessible || !Config.CanRead
        ? Color.FromArgb("#DC2626")
        : Config.CanWrite
            ? Color.FromArgb("#16A34A")
            : Color.FromArgb("#D97706");

    public SettingsSourceFolderItem(SourceFolderConfig config)
    {
        Config = config;
    }
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly ILibraryScanner _scanner;

    private AppSettings _settings = new();
    private bool _isLoading;

    public string AppVersionDisplay => AppVersionInfo.VersionWithBuild;
    public string AppBuildTimeDisplay => AppVersionInfo.BuildTimeDisplay;

    public ObservableCollection<SettingsSourceFolderItem> SourceFolders { get; } = new();
    public ObservableCollection<DestinationFolderConfig> DestinationFolders { get; } = new();
    public ObservableCollection<SmartFolderRule> SmartFolderRules { get; } = new();

    public IReadOnlyList<string> TagSeparatorOptions { get; } = new[] { "/", ",", ";" };
    public IReadOnlyList<string> InvalidCharStrategyOptions { get; } = new[]
    {
        "Replace with _",
        "Remove",
        "Replace with -"
    };

    [ObservableProperty] private string _selectedThemeOption = AppThemeHelper.DefaultPreference.ToString();
    [ObservableProperty] private string _selectedTagSeparator = "/";
    [ObservableProperty] private int _selectedInvalidCharStrategyIndex;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isScanning;

    public SettingsViewModel(
        ISettingsService settingsService,
        IPlatformFolderService platformFolderService,
        ILibraryScanner scanner)
    {
        _settingsService = settingsService;
        _platformFolderService = platformFolderService;
        _scanner = scanner;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        _isLoading = true;
        try
        {
            _settings = await _settingsService.LoadAsync();

            SourceFolders.Clear();
            var accessChanged = false;
            foreach (var f in _settings.SourceFolders)
            {
                var check = await _platformFolderService.CheckFolderAccessAsync(f.Path);
                var nextAccessible = check.Exists && check.CanRead;
                if (f.CanRead != check.CanRead || f.CanWrite != check.CanWrite || f.IsAccessible != nextAccessible)
                {
                    f.CanRead = check.CanRead;
                    f.CanWrite = check.CanWrite;
                    f.IsAccessible = nextAccessible;
                    accessChanged = true;
                }
                SourceFolders.Add(new SettingsSourceFolderItem(f));
            }

            if (accessChanged)
            {
                await _settingsService.SaveAsync(_settings);
            }

            DestinationFolders.Clear();
            foreach (var d in _settings.DestinationFolders.OrderBy(d => d.SortOrder))
                DestinationFolders.Add(d);

            SmartFolderRules.Clear();
            foreach (var r in _settings.SmartFolderRules)
                SmartFolderRules.Add(r);

            var resolvedTheme = AppThemeHelper.Resolve(_settings.ThemePreference);
            SelectedThemeOption = resolvedTheme.ToString();
            AppThemeHelper.Apply(resolvedTheme);

            SelectedTagSeparator = TagSeparatorOptions.Contains(_settings.TagSeparator)
                ? _settings.TagSeparator
                : "/";
            SelectedInvalidCharStrategyIndex = (int)_settings.InvalidCharStrategy;
        }
        finally
        {
            _isLoading = false;
        }
    }

    [RelayCommand]
    private async Task SelectThemeOptionAsync(string? option)
    {
        if (string.IsNullOrWhiteSpace(option) ||
            !Enum.TryParse<AppThemePreference>(option, ignoreCase: true, out var parsed))
        {
            return;
        }

        SelectedThemeOption = parsed.ToString();
        AppThemeHelper.Apply(parsed);

        if (_isLoading) return;
        _settings.ThemePreference = parsed;
        await _settingsService.SaveAsync(_settings);
    }

    partial void OnSelectedTagSeparatorChanged(string value)
    {
        if (_isLoading) return;
        _settings.TagSeparator = value;
        _ = _settingsService.SaveAsync(_settings);
    }

    partial void OnSelectedInvalidCharStrategyIndexChanged(int value)
    {
        if (_isLoading) return;
        _settings.InvalidCharStrategy = (InvalidCharStrategy)Math.Clamp(value, 0, 2);
        _ = _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task AddSourceFolderAsync()
    {
        var picked = await _platformFolderService.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(picked)) return;

        _settings = await _settingsService.LoadAsync();
        if (_settings.SourceFolders.Any(f => string.Equals(f.Path, picked, StringComparison.OrdinalIgnoreCase)))
        {
            StatusMessage = $"Folder is already configured: {picked}";
            return;
        }

        var check = await _platformFolderService.CheckFolderAccessAsync(picked);
        var folder = new SourceFolderConfig
        {
            Path = picked,
            CanRead = check.CanRead,
            CanWrite = check.CanWrite,
            IsAccessible = check.Exists && check.CanRead
        };

        _settings.SourceFolders.Add(folder);
        SourceFolders.Add(new SettingsSourceFolderItem(folder));
        await _settingsService.SaveAsync(_settings);
        StatusMessage = $"Added folder: {picked}. Scanning…";
        await RescanAllFoldersAsync();
    }

    [RelayCommand]
    private async Task RescanAllFoldersAsync()
    {
        if (IsScanning) return;
        IsScanning = true;
        StatusMessage = "Scanning configured folders…";
        try
        {
            var progress = new Progress<ScanProgress>(p =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    StatusMessage = $"Scanning… {p.ScannedFiles} files";
                });
            });
            var result = await _scanner.ScanAllFoldersAsync(progress);
            _settings = await _settingsService.LoadAsync();
            SourceFolders.Clear();
            foreach (var f in _settings.SourceFolders)
            {
                SourceFolders.Add(new SettingsSourceFolderItem(f));
            }
            StatusMessage = $"✓ Scan complete: {result.ScannedFiles} scanned (+{result.AddedFiles} added, ~{result.UpdatedFiles} updated, -{result.RemovedFiles} removed).";
        }
        catch (Exception ex)
        {
            StatusMessage = $"✕ Scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private async Task RemoveSourceFolderAsync(SettingsSourceFolderItem? item)
    {
        if (item == null) return;
        var folder = item.Config;
        _settings = await _settingsService.LoadAsync();
        _settings.SourceFolders.RemoveAll(f =>
            f.Id == folder.Id ||
            string.Equals(f.Path, folder.Path, StringComparison.OrdinalIgnoreCase));
        SourceFolders.Remove(item);
        await _settingsService.SaveAsync(_settings);

        var removedCount = await _scanner.RemoveTracksForFolderAsync(folder.Path);
        StatusMessage = removedCount > 0
            ? $"✓ Removed folder and cleared {removedCount} track{(removedCount == 1 ? "" : "s")} from library."
            : "✓ Removed source folder.";
    }

    [RelayCommand]
    private async Task AddDestinationFolderAsync()
    {
        var picked = await _platformFolderService.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(picked)) return;

        var defaultLabel = Path.GetFileName(picked.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(defaultLabel)) defaultLabel = "Music";

        var page = Shell.Current?.CurrentPage;
        var label = page != null
            ? await page.DisplayPromptAsync("Destination Folder Label", "Enter a short display label (e.g., Rock Classics):", initialValue: defaultLabel)
            : defaultLabel;

        if (string.IsNullOrWhiteSpace(label)) return;

        var check = await _platformFolderService.CheckFolderAccessAsync(picked);
        var dest = new DestinationFolderConfig
        {
            Label = label.Trim(),
            LocalPath = picked,
            SortOrder = DestinationFolders.Count,
            CanWrite = check.CanWrite
        };

        _settings.DestinationFolders.Add(dest);
        DestinationFolders.Add(dest);
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task RemoveDestinationFolderAsync(DestinationFolderConfig? dest)
    {
        if (dest == null) return;
        _settings.DestinationFolders.RemoveAll(d => d.Id == dest.Id);
        DestinationFolders.Remove(dest);
        NormalizeDestinationOrder();
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task MoveDestinationUpAsync(DestinationFolderConfig? dest)
    {
        if (dest == null) return;
        var idx = DestinationFolders.IndexOf(dest);
        if (idx <= 0) return;

        DestinationFolders.Move(idx, idx - 1);
        NormalizeDestinationOrder();
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task MoveDestinationDownAsync(DestinationFolderConfig? dest)
    {
        if (dest == null) return;
        var idx = DestinationFolders.IndexOf(dest);
        if (idx < 0 || idx >= DestinationFolders.Count - 1) return;

        DestinationFolders.Move(idx, idx + 1);
        NormalizeDestinationOrder();
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task AddSmartRuleAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        if (DestinationFolders.Count == 0)
        {
            await page.DisplayAlertAsync("Add a Destination First", "Configure at least one destination folder before adding a Smart Folder Rule.", "OK");
            return;
        }

        var fieldChoice = await page.DisplayActionSheetAsync("Match Metadata Field", "Cancel", null, "Genre", "Artist", "Album Artist", "Album");
        if (string.IsNullOrWhiteSpace(fieldChoice) || fieldChoice == "Cancel") return;

        var field = fieldChoice switch
        {
            "Artist" => SmartRuleField.Artist,
            "Album Artist" => SmartRuleField.AlbumArtist,
            "Album" => SmartRuleField.Album,
            _ => SmartRuleField.Genre
        };

        var contains = await page.DisplayPromptAsync("Contains Value", $"When {fieldChoice} contains (case-insensitive):");
        if (string.IsNullOrWhiteSpace(contains)) return;

        var destLabels = DestinationFolders.Select(d => d.Label).ToArray();
        var targetLabel = await page.DisplayActionSheetAsync("Suggest Destination Folder", "Cancel", null, destLabels);
        if (string.IsNullOrWhiteSpace(targetLabel) || targetLabel == "Cancel") return;

        var rule = new SmartFolderRule
        {
            Field = field,
            ContainsValue = contains.Trim(),
            DestinationLabel = targetLabel,
            IsEnabled = true
        };

        _settings.SmartFolderRules.Add(rule);
        SmartFolderRules.Add(rule);
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private async Task RemoveSmartRuleAsync(SmartFolderRule? rule)
    {
        if (rule == null) return;
        _settings.SmartFolderRules.RemoveAll(r => r.Id == rule.Id);
        SmartFolderRules.Remove(rule);
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private Task OpenSourcesAsync()
        => Shell.Current.GoToAsync("SourcesPage");

    private const long MaxSettingsImportBytes = 1_048_576;

    [RelayCommand]
    private async Task ExportSettingsAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        var includeKeys = await page.DisplayAlertAsync(
            "Export Settings",
            "Include saved API keys in the exported JSON file? (Default: excluded for security)",
            "Include Keys (Encrypted)",
            "Exclude Keys (Recommended)");

        string? passphrase = null;
        if (includeKeys)
        {
            passphrase = await PassphrasePromptModal.ShowAsync(
                page,
                "Encryption Passphrase",
                "Enter a strong passphrase (at least 12 characters) to encrypt your API keys with AES-256-GCM:",
                confirmText: "Export",
                requireConfirmation: true,
                minLength: 12);
            if (string.IsNullOrWhiteSpace(passphrase)) return;
        }

        try
        {
            var json = await _settingsService.ExportSettingsJsonAsync(includeKeys, passphrase);
            var bytes = Encoding.UTF8.GetBytes(json);
            using var stream = new MemoryStream(bytes);
            var result = await FileSaver.Default.SaveAsync("infinitesky-settings.json", stream);

            if (result.IsSuccessful)
            {
                StatusMessage = $"Settings exported to {Path.GetFileName(result.FilePath ?? "infinitesky-settings.json")}.";
                await page.DisplayAlertAsync("Export Complete", "Settings JSON file saved successfully.", "OK");
            }
            else if (result.Exception != null && !includeKeys)
            {
                await Clipboard.Default.SetTextAsync(json);
                StatusMessage = "Settings JSON copied to clipboard.";
                await page.DisplayAlertAsync("Export Complete", "Settings JSON (without API keys) has been copied to your clipboard.", "OK");
            }
            else if (result.Exception != null)
            {
                var safeErr = ErrorSanitizer.SanitizeMessage(result.Exception.Message);
                await page.DisplayAlertAsync("Export Failed", safeErr, "OK");
            }
        }
        catch (Exception ex)
        {
            var safeErr = ErrorSanitizer.SanitizeMessage(ex.Message);
            await page.DisplayAlertAsync("Export Failed", safeErr, "OK");
        }
    }

    [RelayCommand]
    private async Task ImportSettingsAsync()
    {
        var page = Shell.Current?.CurrentPage;
        if (page == null) return;

        try
        {
            var jsonFileTypes = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                [DevicePlatform.WinUI] = new[] { ".json" },
                [DevicePlatform.Android] = new[] { "application/json", "text/plain" }
            });

            var picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Select Settings JSON File",
                FileTypes = jsonFileTypes
            });

            if (picked == null)
                return;

            string json;
            await using (var stream = await picked.OpenReadAsync())
            {
                using var ms = new MemoryStream();
                var buffer = new byte[16384];
                long totalRead = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer)) > 0)
                {
                    totalRead += read;
                    if (totalRead > MaxSettingsImportBytes)
                    {
                        await page.DisplayAlertAsync("Import Failed", "Settings file exceeds the 1 MB size limit.", "OK");
                        return;
                    }
                    ms.Write(buffer, 0, read);
                }
                json = Encoding.UTF8.GetString(ms.ToArray());
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                await page.DisplayAlertAsync("Import Failed", "Selected file is empty.", "OK");
                return;
            }

            bool hasEncryptedKeys = HasEncryptedApiKeysProperty(json);
            string? passphrase = null;
            if (hasEncryptedKeys)
            {
                passphrase = await PassphrasePromptModal.ShowAsync(
                    page,
                    "Decryption Passphrase",
                    "This settings file contains encrypted API keys. Enter the passphrase to decrypt them:",
                    confirmText: "Import",
                    requireConfirmation: false,
                    minLength: 1);
                if (string.IsNullOrWhiteSpace(passphrase))
                    return;
            }

            await _settingsService.ImportSettingsJsonAsync(json, passphrase);
            await LoadAsync();
            StatusMessage = "Settings imported successfully.";
            await page.DisplayAlertAsync("Import Complete", "Settings have been imported.", "OK");
        }
        catch (Exception ex)
        {
            await page.DisplayAlertAsync("Import Failed", ErrorSanitizer.SanitizeMessage(ex.Message), "OK");
        }
    }

    private static bool HasEncryptedApiKeysProperty(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (string.Equals(prop.Name, "EncryptedApiKeys", StringComparison.OrdinalIgnoreCase) &&
                    prop.Value.ValueKind == JsonValueKind.Object)
                {
                    return true;
                }
            }
        }
        catch (JsonException)
        {
            // Let ImportSettingsJsonAsync raise the formatted parse error.
        }

        return false;
    }

    private void NormalizeDestinationOrder()
    {
        _settings.DestinationFolders.Clear();
        for (int i = 0; i < DestinationFolders.Count; i++)
        {
            DestinationFolders[i].SortOrder = i;
            _settings.DestinationFolders.Add(DestinationFolders[i]);
        }
    }
}
