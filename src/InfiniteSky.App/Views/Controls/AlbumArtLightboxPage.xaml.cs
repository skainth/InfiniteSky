using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views.Controls;

public partial class AlbumArtLightboxPage : ContentPage
{
    private readonly List<LightboxArtItem> _items;
    private readonly Action<AlbumArtCandidate>? _onSelected;
    private int _currentIndex;

    public AlbumArtLightboxPage(
        IEnumerable<AlbumArtCandidate> candidates,
        int initialIndex = 0,
        Action<AlbumArtCandidate>? onSelected = null)
    {
        InitializeComponent();

        _items = candidates.Select(c => new LightboxArtItem(c)).ToList();
        _onSelected = onSelected;
        _currentIndex = Math.Clamp(initialIndex, 0, Math.Max(0, _items.Count - 1));

        SelectCoverButton.IsVisible = _onSelected != null && _items.Count > 0;
        ArtCarousel.ItemsSource = _items;

        if (_items.Count > 0)
        {
            ArtCarousel.Position = _currentIndex;
            UpdateOverlay(_currentIndex);
        }
    }

    private void OnCarouselPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        _currentIndex = e.CurrentPosition;
        UpdateOverlay(_currentIndex);
    }

    private void UpdateOverlay(int index)
    {
        if (index < 0 || index >= _items.Count)
            return;

        var candidate = _items[index].Candidate;
        CounterLabel.Text = $"{index + 1} / {_items.Count}";
        SourceBadgeLabel.Text = string.IsNullOrWhiteSpace(candidate.ProviderName)
            ? (candidate.IsExistingEmbedded ? "Embedded Cover" : "Local Image")
            : $"Source: {candidate.ProviderName}";
        DimensionsLabel.Text = candidate.DimensionsBadge;

        var sizeBytes = candidate.FileSizeBytes ?? candidate.LoadedBytes?.LongLength ?? 0;
        var sizeStr = sizeBytes > 0 ? FormatFileSize(sizeBytes) : "Size unknown";
        FormatSizeLabel.Text = $"{candidate.Format} • {sizeStr}";
        ResizeNoticeLabel.IsVisible = candidate.NeedsAutoResize;
    }

    private async void OnSelectCoverClicked(object? sender, EventArgs e)
    {
        if (_currentIndex >= 0 && _currentIndex < _items.Count)
        {
            _onSelected?.Invoke(_items[_currentIndex].Candidate);
        }

        await Navigation.PopModalAsync();
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        await Navigation.PopModalAsync();
    }

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F0} KB";
        return $"{bytes / (1024.0 * 1024.0):F1} MB";
    }

    public class LightboxArtItem
    {
        public AlbumArtCandidate Candidate { get; }
        public ImageSource? DisplayImageSource { get; }

        public LightboxArtItem(AlbumArtCandidate candidate)
        {
            Candidate = candidate;
            if (candidate.LoadedBytes is { Length: > 0 } bytes)
            {
                DisplayImageSource = ImageSource.FromStream(() => new MemoryStream(bytes));
            }
            else if (!string.IsNullOrWhiteSpace(candidate.ImageUrl))
            {
                DisplayImageSource = ImageSource.FromUri(new Uri(candidate.ImageUrl));
            }
            else if (!string.IsNullOrWhiteSpace(candidate.ThumbnailUrl))
            {
                DisplayImageSource = ImageSource.FromUri(new Uri(candidate.ThumbnailUrl));
            }
        }
    }
}
