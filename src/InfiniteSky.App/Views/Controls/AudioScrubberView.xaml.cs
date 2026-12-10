using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.App.Views.Controls;

public partial class AudioScrubberView : ContentView
{
    private bool _isDragging;

    public static readonly BindableProperty PlaybackServiceProperty =
        BindableProperty.Create(
            nameof(PlaybackService),
            typeof(IAudioPlaybackService),
            typeof(AudioScrubberView),
            defaultValue: null,
            propertyChanged: OnPlaybackServiceChanged);

    public static readonly BindableProperty FilePathProperty =
        BindableProperty.Create(
            nameof(FilePath),
            typeof(string),
            typeof(AudioScrubberView),
            defaultValue: null,
            propertyChanged: OnFilePathChanged);

    public IAudioPlaybackService? PlaybackService
    {
        get => (IAudioPlaybackService?)GetValue(PlaybackServiceProperty);
        set => SetValue(PlaybackServiceProperty, value);
    }

    public string? FilePath
    {
        get => (string?)GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    public AudioScrubberView()
    {
        InitializeComponent();
        Unloaded += OnUnloaded;
    }

    private static void OnPlaybackServiceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not AudioScrubberView view)
            return;

        if (oldValue is IAudioPlaybackService oldService)
        {
            oldService.PositionChanged -= view.OnServicePositionChanged;
            oldService.PlaybackStateChanged -= view.OnServicePlaybackStateChanged;
        }

        if (newValue is IAudioPlaybackService newService)
        {
            if (newService is MediaElementPlaybackService mediaService)
            {
                mediaService.AttachMediaElement(view.HiddenMediaElement);
            }

            newService.PositionChanged += view.OnServicePositionChanged;
            newService.PlaybackStateChanged += view.OnServicePlaybackStateChanged;
            view.SyncUiFromService(newService);

            if (!string.IsNullOrWhiteSpace(view.FilePath))
            {
                _ = newService.LoadAsync(view.FilePath);
            }
        }
    }

    private static void OnFilePathChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AudioScrubberView view &&
            newValue is string path &&
            !string.IsNullOrWhiteSpace(path) &&
            view.PlaybackService != null)
        {
            _ = view.PlaybackService.LoadAsync(path);
        }
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (PlaybackService != null)
        {
            PlaybackService.PositionChanged -= OnServicePositionChanged;
            PlaybackService.PlaybackStateChanged -= OnServicePlaybackStateChanged;
            if (PlaybackService is MediaElementPlaybackService mediaService)
            {
                mediaService.DetachMediaElement(HiddenMediaElement);
            }
        }
    }

    private void SyncUiFromService(IAudioPlaybackService service)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PlayPauseButton.Text = service.IsPlaying ? "⏸" : "▶";
            var totalSec = Math.Max(1.0, service.Duration.TotalSeconds);
            SeekSlider.Maximum = totalSec;
            if (!_isDragging)
            {
                SeekSlider.Value = Math.Clamp(service.Position.TotalSeconds, 0, totalSec);
            }
            ElapsedLabel.Text = FormatTime(service.Position);
            TotalLabel.Text = FormatTime(service.Duration);
        });
    }

    private void OnServicePositionChanged(object? sender, TimeSpan position)
    {
        if (PlaybackService == null)
            return;

        MainThread.BeginInvokeOnMainThread(() =>
        {
            var duration = PlaybackService.Duration;
            var totalSec = Math.Max(1.0, duration.TotalSeconds);
            if (Math.Abs(SeekSlider.Maximum - totalSec) > 0.5)
            {
                SeekSlider.Maximum = totalSec;
            }

            if (!_isDragging)
            {
                SeekSlider.Value = Math.Clamp(position.TotalSeconds, 0, totalSec);
            }

            ElapsedLabel.Text = FormatTime(position);
            TotalLabel.Text = FormatTime(duration);
        });
    }

    private void OnServicePlaybackStateChanged(object? sender, bool isPlaying)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PlayPauseButton.Text = isPlaying ? "⏸" : "▶";
        });
    }

    private async void OnPlayPauseClicked(object? sender, EventArgs e)
    {
        if (PlaybackService == null)
            return;

        if (!string.IsNullOrWhiteSpace(FilePath) &&
            !string.Equals(PlaybackService.CurrentFilePath, FilePath, StringComparison.OrdinalIgnoreCase))
        {
            await PlaybackService.LoadAsync(FilePath);
        }

        await PlaybackService.TogglePlayPauseAsync();
    }

    private void OnSeekDragStarted(object? sender, EventArgs e)
    {
        _isDragging = true;
    }

    private async void OnSeekDragCompleted(object? sender, EventArgs e)
    {
        _isDragging = false;
        if (PlaybackService != null)
        {
            await PlaybackService.SeekAsync(TimeSpan.FromSeconds(SeekSlider.Value));
        }
    }

    private static string FormatTime(TimeSpan ts)
        => ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
}
