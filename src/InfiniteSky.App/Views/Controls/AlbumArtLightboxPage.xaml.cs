using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Security;

namespace InfiniteSky.App.Views.Controls;

public partial class AlbumArtLightboxPage : ContentPage
{
    private readonly List<LightboxArtItem> _items;
    private readonly Action<AlbumArtCandidate>? _onSelected;
    private int _currentIndex;
    private ZoomableImageView? _activeZoomView;
    private bool _isClosing;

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

        if (_items.Count == 1)
        {
            SingleArtView.Source = _items[0].DisplayImageSource;
            SingleArtView.IsVisible = true;
            ArtCarousel.IsVisible = false;
            _activeZoomView = SingleArtView;
            UpdateOverlay(0);
        }
        else if (_items.Count > 1)
        {
            SingleArtView.IsVisible = false;
            ArtCarousel.IsVisible = true;
            ArtCarousel.ItemsSource = _items;
            ArtCarousel.Position = _currentIndex;
            UpdateOverlay(_currentIndex);
        }
    }

    private void OnSingleArtZoomChanged(object? sender, ZoomChangedEventArgs e)
    {
        _activeZoomView = SingleArtView;
        UpdateZoomBadge(e.Scale);
    }

    private void OnCarouselItemZoomChanged(object? sender, ZoomChangedEventArgs e)
    {
        _activeZoomView = sender as ZoomableImageView;
        ArtCarousel.IsSwipeEnabled = !e.IsZoomedOrPinching;
        UpdateZoomBadge(e.Scale);
    }

    private void UpdateZoomBadge(double scale)
    {
        ZoomBadgeButton.IsVisible = scale > 1.05;
        if (ZoomBadgeButton.IsVisible)
        {
            ZoomBadgeButton.Text = $"{scale:0.0}×";
        }
    }

    private void OnResetZoomClicked(object? sender, EventArgs e)
    {
        _activeZoomView?.ResetZoom(animated: true);
    }

    private void OnCarouselPositionChanged(object? sender, PositionChangedEventArgs e)
    {
        _activeZoomView?.ResetZoom(animated: false);
        _activeZoomView = null;
        ArtCarousel.IsSwipeEnabled = true;
        ZoomBadgeButton.IsVisible = false;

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
        if (_isClosing) return;
        _isClosing = true;

        if (_currentIndex >= 0 && _currentIndex < _items.Count)
        {
            _onSelected?.Invoke(_items[_currentIndex].Candidate);
        }

        await Navigation.PopModalAsync();
    }

    private async void OnCloseClicked(object? sender, EventArgs e)
    {
        if (_isClosing) return;
        _isClosing = true;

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
            else if (UrlSecurityHelper.IsSafeHttpsUrl(candidate.ImageUrl, out var safeImgUri) && safeImgUri != null)
            {
                DisplayImageSource = ImageSource.FromUri(safeImgUri);
            }
            else if (UrlSecurityHelper.IsSafeHttpsUrl(candidate.ThumbnailUrl, out var safeThumbUri) && safeThumbUri != null)
            {
                DisplayImageSource = ImageSource.FromUri(safeThumbUri);
            }
        }
    }
}
