using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.App.ViewModels;

public partial class ProviderDetailViewModel : ObservableObject, IQueryAttributable
{
    private readonly ISettingsService _settingsService;
    private readonly ISecureKeyStore _keyStore;
    private readonly IPlatformFolderService _platformFolderService;
    private readonly IReadOnlyList<IMetadataProvider> _metadataProviders;
    private readonly IReadOnlyList<ILyricsProvider> _lyricsProviders;
    private readonly IReadOnlyList<IAlbumArtProvider> _artProviders;

    private AppSettings _settings = new();
    private ProviderConfig? _provider;
    private bool _isLoading;

    [ObservableProperty] private string _providerId = string.Empty;
    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _usedForDescription = string.Empty;
    [ObservableProperty] private string _tierDescription = string.Empty;
    [ObservableProperty] private string _notes = string.Empty;
    [ObservableProperty] private bool _hasNotes;
    [ObservableProperty] private bool _isEnabled;
    [ObservableProperty] private bool _requiresApiKey;
    [ObservableProperty] private bool _usesContactEmail;
    [ObservableProperty] private bool _hasGetKeyUrl;
    [ObservableProperty] private string _getKeyButtonText = "Get an API key ↗";

    [ObservableProperty] private string _apiKeyInput = string.Empty;
    [ObservableProperty] private bool _isApiKeyMasked = true;
    [ObservableProperty] private bool _hasSavedKey;
    [ObservableProperty] private string _contactEmailInput = string.Empty;

    [ObservableProperty] private ProviderConnectionStatus _connectionStatus = ProviderConnectionStatus.NoKeyNeeded;
    [ObservableProperty] private string _statusDetailText = string.Empty;
    [ObservableProperty] private bool _isTesting;

    public ProviderDetailViewModel(
        ISettingsService settingsService,
        ISecureKeyStore keyStore,
        IPlatformFolderService platformFolderService,
        IEnumerable<IMetadataProvider> metadataProviders,
        IEnumerable<ILyricsProvider> lyricsProviders,
        IEnumerable<IAlbumArtProvider> artProviders)
    {
        _settingsService = settingsService;
        _keyStore = keyStore;
        _platformFolderService = platformFolderService;
        _metadataProviders = metadataProviders.ToList();
        _lyricsProviders = lyricsProviders.ToList();
        _artProviders = artProviders.ToList();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("ProviderId", out var idObj) && idObj is string id && !string.IsNullOrWhiteSpace(id))
        {
            _ = LoadProviderAsync(id);
        }
    }

    public async Task LoadProviderAsync(string id)
    {
        _isLoading = true;
        try
        {
            ProviderId = id;
            _settings = await _settingsService.LoadAsync();
            _provider = _settings.Providers.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (_provider == null) return;

            DisplayName = _provider.DisplayName;
            UsedForDescription = _provider.UsedForDescription;
            TierDescription = _provider.TierDescription;
            Notes = _provider.Notes ?? string.Empty;
            HasNotes = !string.IsNullOrWhiteSpace(Notes);
            IsEnabled = _provider.IsEnabled;
            RequiresApiKey = _provider.RequiresApiKey;
            UsesContactEmail = _provider.UsesContactEmail;
            HasGetKeyUrl = !string.IsNullOrWhiteSpace(_provider.GetKeyUrl);
            GetKeyButtonText = $"🔗 Get a {_provider.DisplayName} API key ↗";

            if (_provider.RequiresApiKey)
            {
                var saved = await _keyStore.GetKeyAsync(_provider.Id);
                ApiKeyInput = saved ?? string.Empty;
                HasSavedKey = !string.IsNullOrWhiteSpace(saved);
            }

            if (_provider.UsesContactEmail)
            {
                ContactEmailInput = _settings.MusicBrainzContactEmail;
            }

            ConnectionStatus = _provider.Status;
            UpdateStatusText();
        }
        finally
        {
            _isLoading = false;
        }
    }

    partial void OnIsEnabledChanged(bool value)
    {
        if (_isLoading || _provider == null) return;
        _provider.IsEnabled = value;
        _ = _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private void ToggleApiKeyMask()
    {
        IsApiKeyMasked = !IsApiKeyMasked;
    }

    [RelayCommand]
    private async Task PasteApiKeyAsync()
    {
        var text = await Clipboard.Default.GetTextAsync();
        if (!string.IsNullOrWhiteSpace(text))
        {
            ApiKeyInput = text.Trim();
        }
    }

    [RelayCommand]
    private async Task OpenGetKeyUrlAsync()
    {
        if (!string.IsNullOrWhiteSpace(_provider?.GetKeyUrl))
        {
            await _platformFolderService.OpenUrlAsync(_provider.GetKeyUrl);
        }
    }

    [RelayCommand]
    private async Task SaveKeyAsync()
    {
        if (_provider == null) return;

        if (_provider.RequiresApiKey)
        {
            var trimmed = ApiKeyInput.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                StatusDetailText = "Enter an API key before saving.";
                return;
            }

            await _keyStore.SetKeyAsync(_provider.Id, trimmed);
            HasSavedKey = true;
            _provider.Status = ProviderConnectionStatus.KeySavedUnverified;
            _provider.LastVerifiedUtc = null;
        }

        if (_provider.UsesContactEmail)
        {
            _settings.MusicBrainzContactEmail = ContactEmailInput.Trim();
        }

        await _settingsService.SaveAsync(_settings);
        ConnectionStatus = _provider.Status;

        if (_provider.RequiresApiKey)
        {
            StatusDetailText = "Key saved — verifying connection…";
            await TestConnectionAsync();
        }
        else
        {
            StatusDetailText = "Saved securely.";
        }
    }

    [RelayCommand]
    private async Task RemoveKeyAsync()
    {
        if (_provider == null) return;

        await _keyStore.RemoveKeyAsync(_provider.Id);
        ApiKeyInput = string.Empty;
        HasSavedKey = false;
        _provider.Status = ProviderConnectionStatus.KeyRequiredNotSet;
        _provider.LastVerifiedUtc = null;
        await _settingsService.SaveAsync(_settings);

        ConnectionStatus = _provider.Status;
        StatusDetailText = "API key removed.";
    }

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (_provider == null || IsTesting) return;

        IsTesting = true;
        StatusDetailText = "Testing connection…";
        try
        {
            if (_provider.RequiresApiKey && !string.IsNullOrWhiteSpace(ApiKeyInput))
            {
                await _keyStore.SetKeyAsync(_provider.Id, ApiKeyInput.Trim());
                HasSavedKey = true;
            }

            if (_provider.UsesContactEmail)
            {
                _settings.MusicBrainzContactEmail = ContactEmailInput.Trim();
                await _settingsService.SaveAsync(_settings);
            }

            (bool Success, string Message)? testResult = null;

            var meta = _metadataProviders.FirstOrDefault(p => string.Equals(p.ProviderId, _provider.Id, StringComparison.OrdinalIgnoreCase));
            if (meta != null)
            {
                testResult = await meta.TestConnectionAsync();
            }

            if (testResult == null)
            {
                var lyrics = _lyricsProviders.FirstOrDefault(p => string.Equals(p.ProviderId, _provider.Id, StringComparison.OrdinalIgnoreCase));
                if (lyrics != null)
                {
                    testResult = await lyrics.TestConnectionAsync();
                }
            }

            if (testResult == null)
            {
                var art = _artProviders.FirstOrDefault(p => string.Equals(p.ProviderId, _provider.Id, StringComparison.OrdinalIgnoreCase));
                if (art != null)
                {
                    testResult = await art.TestConnectionAsync();
                }
            }

            if (testResult is { } res)
            {
                var isNetworkFailure = !res.Success &&
                    (res.Message.Contains("Connection failed", StringComparison.OrdinalIgnoreCase) ||
                     res.Message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
                     res.Message.Contains("No such host", StringComparison.OrdinalIgnoreCase));

                if (res.Success)
                {
                    _provider.Status = _provider.RequiresApiKey
                        ? ProviderConnectionStatus.Connected
                        : ProviderConnectionStatus.NoKeyNeeded;
                    _provider.LastVerifiedUtc = DateTime.UtcNow;
                }
                else if (isNetworkFailure && _provider.RequiresApiKey && HasSavedKey)
                {
                    _provider.Status = ProviderConnectionStatus.KeySavedUnverified;
                    _provider.LastVerifiedUtc = null;
                }
                else
                {
                    _provider.Status = ProviderConnectionStatus.KeyInvalid;
                    _provider.LastVerifiedUtc = null;
                }

                await _settingsService.SaveAsync(_settings);

                ConnectionStatus = _provider.Status;
                StatusDetailText = res.Success
                    ? $"✓ {res.Message}"
                    : isNetworkFailure
                        ? $"⚠ Key saved locally — couldn't reach server to verify ({res.Message})"
                        : $"✕ {res.Message}";
            }
            else
            {
                StatusDetailText = "Key saved (live verification not available for this provider).";
            }
        }
        catch (Exception ex)
        {
            _provider.Status = _provider.RequiresApiKey && HasSavedKey
                ? ProviderConnectionStatus.KeySavedUnverified
                : ProviderConnectionStatus.KeyInvalid;
            await _settingsService.SaveAsync(_settings);
            ConnectionStatus = _provider.Status;
            StatusDetailText = $"⚠ Couldn't verify connection: {ErrorSanitizer.SanitizeMessage(ex.Message)}";
        }
        finally
        {
            IsTesting = false;
        }
    }

    private void UpdateStatusText()
    {
        if (_provider == null) return;
        if (_provider.LastVerifiedUtc.HasValue)
        {
            StatusDetailText = $"✓ Verified {_provider.LastVerifiedUtc.Value.ToLocalTime():g}";
        }
        else
        {
            StatusDetailText = _provider.Status switch
            {
                ProviderConnectionStatus.Connected => "✓ Key verified",
                ProviderConnectionStatus.NoKeyNeeded => "✓ No key needed",
                ProviderConnectionStatus.KeyRequiredNotSet => "⚠ Key not set",
                ProviderConnectionStatus.KeySavedUnverified => "Key saved — tap Test Connection to verify",
                ProviderConnectionStatus.KeyInvalid => "✕ Key invalid",
                _ => string.Empty
            };
        }
    }
}
