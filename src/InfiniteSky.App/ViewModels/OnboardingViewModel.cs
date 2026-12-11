using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels;

public partial class OnboardingFolderItem : ObservableObject
{
    public SourceFolderConfig Config { get; }
    public string Path => Config.Path;
    public string AccessSummary => Config.CanWrite
        ? "Can read ✓ • Can write ✓"
        : (Config.CanRead ? "Can read ✓ • Read-only ⚠ (Browsing enabled; saving disabled)" : "Access denied ✕");
    public bool IsReadOnlyWarning => Config.CanRead && !Config.CanWrite;

    public OnboardingFolderItem(SourceFolderConfig config)
    {
        Config = config;
    }
}

public partial class OnboardingViewModel : ObservableObject
{
    private readonly IPlatformFolderService _platformFolderService;
    private readonly ISettingsService _settingsService;
    private readonly ISecureKeyStore _keyStore;
    private readonly ILibraryScanner _scanner;

    private AppSettings _settings = new();

    public ObservableCollection<OnboardingFolderItem> Folders { get; } = new();

    [ObservableProperty] private bool _isAndroid;
    [ObservableProperty] private bool _isWindows;
    [ObservableProperty] private bool _hasAllFilesAccess;
    [ObservableProperty] private string _androidStatusText = "⚠ Not granted yet";
    [ObservableProperty] private bool _canPickFolders;

    [ObservableProperty] private bool _showControlledFolderAccessWarning;
    [ObservableProperty] private string _troubleshootingMessage = string.Empty;

    [ObservableProperty] private string _acoustIdKeyInput = string.Empty;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _scanStatusText = string.Empty;
    [ObservableProperty] private bool _canContinue;

    public OnboardingViewModel(
        IPlatformFolderService platformFolderService,
        ISettingsService settingsService,
        ISecureKeyStore keyStore,
        ILibraryScanner scanner)
    {
        _platformFolderService = platformFolderService;
        _settingsService = settingsService;
        _keyStore = keyStore;
        _scanner = scanner;

        IsAndroid = _platformFolderService.IsAndroid;
        IsWindows = _platformFolderService.IsWindows;
    }

    [RelayCommand]
    public async Task InitializeAsync()
    {
        _settings = await _settingsService.LoadAsync();
        var existingAcoustId = await _keyStore.GetKeyAsync("acoustid");
        if (!string.IsNullOrWhiteSpace(existingAcoustId))
        {
            AcoustIdKeyInput = existingAcoustId;
        }

        RefreshPermissionState();
        await RefreshFolderChecksAsync();
    }

    [RelayCommand]
    public void RefreshPermissionState()
    {
        HasAllFilesAccess = _platformFolderService.HasAllFilesAccess();
        AndroidStatusText = HasAllFilesAccess ? "✓ All files access granted" : "⚠ Not granted yet";
        CanPickFolders = !IsAndroid || HasAllFilesAccess;
        UpdateCanContinue();
    }

    [RelayCommand]
    private Task OpenAndroidSettingsAsync()
        => _platformFolderService.OpenAllFilesAccessSettingsAsync();

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (!CanPickFolders) return;

        var picked = await _platformFolderService.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(picked)) return;

        if (_settings.SourceFolders.Any(f => string.Equals(f.Path, picked, StringComparison.OrdinalIgnoreCase)))
            return;

        var check = await _platformFolderService.CheckFolderAccessAsync(picked);
        var folder = new SourceFolderConfig
        {
            Path = picked,
            CanRead = check.CanRead,
            CanWrite = check.CanWrite,
            IsAccessible = check.Exists && check.CanRead
        };

        _settings.SourceFolders.Add(folder);
        Folders.Add(new OnboardingFolderItem(folder));
        await _settingsService.SaveAsync(_settings);

        if (check.ControlledFolderAccessSuspected)
        {
            ShowControlledFolderAccessWarning = true;
            TroubleshootingMessage = check.DiagnosticMessage
                ?? "Windows Security blocked saving to this folder. Allow InfiniteSky in Windows Security → Ransomware protection (Controlled Folder Access).";
        }

        UpdateCanContinue();
    }

    [RelayCommand]
    private async Task RemoveFolderAsync(OnboardingFolderItem? item)
    {
        if (item == null) return;
        _settings.SourceFolders.RemoveAll(f => f.Id == item.Config.Id);
        Folders.Remove(item);
        await _settingsService.SaveAsync(_settings);
        UpdateCanContinue();
    }

    [RelayCommand]
    private async Task RetryFolderChecksAsync()
    {
        await RefreshFolderChecksAsync();
    }

    [RelayCommand]
    private Task OpenControlledFolderAccessGuideAsync()
        => _platformFolderService.OpenUrlAsync("https://support.microsoft.com/windows/allow-an-app-to-access-controlled-folders-b5b6627a-b008-2ca2-7931-7e51e912b034");

    [RelayCommand]
    private Task OpenAcoustIdPortalAsync()
        => _platformFolderService.OpenUrlAsync("https://acoustid.org/new-application");

    [RelayCommand]
    private async Task CompleteOnboardingAsync()
    {
        if (IsScanning) return;

        IsScanning = true;
        ScanStatusText = "Starting initial library scan…";
        try
        {
            if (!string.IsNullOrWhiteSpace(AcoustIdKeyInput))
            {
                await _keyStore.SetKeyAsync("acoustid", AcoustIdKeyInput.Trim());
                var acoustIdProvider = _settings.Providers.FirstOrDefault(p =>
                    string.Equals(p.Id, "acoustid", StringComparison.OrdinalIgnoreCase));
                if (acoustIdProvider != null)
                {
                    acoustIdProvider.Status = ProviderConnectionStatus.KeySavedUnverified;
                }
            }

            _settings.OnboardingCompleted = true;
            await _settingsService.SaveAsync(_settings);

            var progress = new Progress<ScanProgress>(p =>
            {
                ScanStatusText = $"Scanning… {p.ScannedFiles} audio files found";
            });
            await _scanner.ScanAllFoldersAsync(progress);

            ScanStatusText = "Ready!";
            await Shell.Current.GoToAsync("//MainPage");
        }
        finally
        {
            IsScanning = false;
        }
    }

    private async Task RefreshFolderChecksAsync()
    {
        Folders.Clear();
        ShowControlledFolderAccessWarning = false;

        foreach (var folder in _settings.SourceFolders)
        {
            var check = await _platformFolderService.CheckFolderAccessAsync(folder.Path);
            folder.CanRead = check.CanRead;
            folder.CanWrite = check.CanWrite;
            folder.IsAccessible = check.Exists && check.CanRead;
            Folders.Add(new OnboardingFolderItem(folder));

            if (check.ControlledFolderAccessSuspected)
            {
                ShowControlledFolderAccessWarning = true;
                TroubleshootingMessage = check.DiagnosticMessage
                    ?? "Windows Security blocked saving to this folder. Allow InfiniteSky in Windows Security → Ransomware protection.";
            }
        }

        UpdateCanContinue();
    }

    private void UpdateCanContinue()
    {
        CanContinue = CanPickFolders && Folders.Count > 0;
    }
}
