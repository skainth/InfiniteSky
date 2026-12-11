using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;

namespace InfiniteSky.App.ViewModels;

public partial class SourcesViewModel : ObservableObject
{
    private readonly ISettingsService _settingsService;
    private readonly ISecureKeyStore _keyStore;
    private AppSettings _settings = new();

    public ObservableCollection<ProviderConfig> MetadataProviders { get; } = new();
    public ObservableCollection<ProviderConfig> LyricsProviders { get; } = new();
    public ObservableCollection<ProviderConfig> AlbumArtProviders { get; } = new();

    [ObservableProperty] private bool _isBusy;

    public SourcesViewModel(ISettingsService settingsService, ISecureKeyStore keyStore)
    {
        _settingsService = settingsService;
        _keyStore = keyStore;
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        try
        {
            _settings = await _settingsService.LoadAsync();

            foreach (var p in _settings.Providers)
            {
                if (p.RequiresApiKey)
                {
                    var hasKey = await _keyStore.HasKeyAsync(p.Id);
                    if (!hasKey)
                    {
                        p.Status = ProviderConnectionStatus.KeyRequiredNotSet;
                    }
                    else if (p.Status == ProviderConnectionStatus.KeyRequiredNotSet)
                    {
                        p.Status = ProviderConnectionStatus.KeySavedUnverified;
                    }
                }
                else
                {
                    p.Status = ProviderConnectionStatus.NoKeyNeeded;
                }
            }

            MetadataProviders.Clear();
            foreach (var p in _settings.Providers
                         .Where(p => p.Category is ProviderCategory.Fingerprinting or ProviderCategory.Metadata)
                         .OrderBy(p => p.Priority))
            {
                MetadataProviders.Add(p);
            }

            LyricsProviders.Clear();
            foreach (var p in _settings.Providers
                         .Where(p => p.Category == ProviderCategory.Lyrics)
                         .OrderBy(p => p.Priority))
            {
                LyricsProviders.Add(p);
            }

            AlbumArtProviders.Clear();
            foreach (var p in _settings.Providers
                         .Where(p => p.Category == ProviderCategory.AlbumArt)
                         .OrderBy(p => p.Priority))
            {
                AlbumArtProviders.Add(p);
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task SaveToggleAsync()
    {
        await _settingsService.SaveAsync(_settings);
    }

    [RelayCommand]
    private Task OpenProviderDetailAsync(ProviderConfig? provider)
    {
        if (provider == null) return Task.CompletedTask;
        return Shell.Current.GoToAsync("ProviderDetailPage", new Dictionary<string, object>
        {
            ["ProviderId"] = provider.Id
        });
    }

    [RelayCommand]
    private async Task MoveLyricsUpAsync(ProviderConfig? provider)
    {
        await MoveProviderAsync(LyricsProviders, provider, -1);
    }

    [RelayCommand]
    private async Task MoveLyricsDownAsync(ProviderConfig? provider)
    {
        await MoveProviderAsync(LyricsProviders, provider, +1);
    }

    [RelayCommand]
    private async Task MoveArtUpAsync(ProviderConfig? provider)
    {
        await MoveProviderAsync(AlbumArtProviders, provider, -1);
    }

    [RelayCommand]
    private async Task MoveArtDownAsync(ProviderConfig? provider)
    {
        await MoveProviderAsync(AlbumArtProviders, provider, +1);
    }

    private async Task MoveProviderAsync(ObservableCollection<ProviderConfig> collection, ProviderConfig? provider, int delta)
    {
        if (provider == null) return;
        var idx = collection.IndexOf(provider);
        var targetIdx = idx + delta;
        if (idx < 0 || targetIdx < 0 || targetIdx >= collection.Count) return;

        collection.Move(idx, targetIdx);
        for (int i = 0; i < collection.Count; i++)
        {
            collection[i].Priority = i;
        }

        await _settingsService.SaveAsync(_settings);
    }
}
