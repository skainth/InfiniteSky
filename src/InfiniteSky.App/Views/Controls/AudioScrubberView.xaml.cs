using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
#if !WINDOWS && !ANDROID
using CommunityToolkit.Maui.Views;
#endif

namespace InfiniteSky.App.Views.Controls;

public partial class AudioScrubberView : ContentView
{
    private bool _isDragging;
    private bool _isUpdatingSlider;
    private bool _isSubscribed;
#if !WINDOWS && !ANDROID
    private MediaElement? _hiddenMediaElement;
#endif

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

    public static readonly BindableProperty AccentColorProperty =
        BindableProperty.Create(
            nameof(AccentColor),
            typeof(Color),
            typeof(AudioScrubberView),
            defaultValue: null,
            propertyChanged: OnAccentColorChanged);

    public static readonly BindableProperty IsFlatDockedProperty =
        BindableProperty.Create(
            nameof(IsFlatDocked),
            typeof(bool),
            typeof(AudioScrubberView),
            defaultValue: false,
            propertyChanged: OnIsFlatDockedChanged);

    public bool IsFlatDocked
    {
        get => (bool)GetValue(IsFlatDockedProperty);
        set => SetValue(IsFlatDockedProperty, value);
    }

    public Color? AccentColor
    {
        get => (Color?)GetValue(AccentColorProperty);
        set => SetValue(AccentColorProperty, value);
    }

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
#if !WINDOWS && !ANDROID
        _hiddenMediaElement = new MediaElement
        {
            HeightRequest = 1,
            WidthRequest = 1,
            Opacity = 0,
            InputTransparent = true,
            ShouldShowPlaybackControls = false,
            ShouldAutoPlay = false
        };
        ScrubberRootGrid.Children.Insert(0, _hiddenMediaElement);
#endif
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (PlaybackService != null)
        {
            AttachAndSubscribe(PlaybackService);
            SyncUiFromService(PlaybackService);
        }
    }

    private static void OnPlaybackServiceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is not AudioScrubberView view)
            return;

        if (oldValue is IAudioPlaybackService oldService)
        {
            view.UnsubscribeFromService(oldService);
        }

        if (newValue is IAudioPlaybackService newService)
        {
            view.AttachAndSubscribe(newService);
            view.SyncUiFromService(newService);
        }
    }

    private static void OnFilePathChanged(BindableObject bindable, object oldValue, object newValue)
    {
        // ViewModels own calling PlaybackService.LoadAsync(path, knownDuration) to avoid
        // concurrent duplicate loads and redundant TagLib reads. Just sync UI state here.
        if (bindable is AudioScrubberView view && view.PlaybackService != null)
        {
            view.SyncUiFromService(view.PlaybackService);
        }
    }

    private static void OnIsFlatDockedChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AudioScrubberView view && newValue is bool flat && flat)
        {
            view.OuterBorder.StrokeThickness = 0;
            view.OuterBorder.StrokeShape = new Microsoft.Maui.Controls.Shapes.Rectangle();
            view.OuterBorder.Padding = new Thickness(10, 4);
            view.PlayPauseButton.WidthRequest = 32;
            view.PlayPauseButton.HeightRequest = 32;
            view.PlayPauseButton.StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 16 };
            view.PlayPauseIcon.Size = 14;
            view.ElapsedLabel.FontSize = 11;
            view.ElapsedLabel.FontFamily = "Monospace";
            view.TotalLabel.FontSize = 11;
            view.TotalLabel.FontFamily = "Monospace";
        }
    }

    private static void OnAccentColorChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is AudioScrubberView view && newValue is Color accent)
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                view.PlayPauseButton.BackgroundColor = accent;
                view.SeekSlider.MinimumTrackColor = accent;
                view.SeekSlider.ThumbColor = accent;
            });
        }
    }

    private void AttachAndSubscribe(IAudioPlaybackService service)
    {
#if !WINDOWS && !ANDROID
        if (service is MediaElementPlaybackService mediaService && _hiddenMediaElement != null)
        {
            mediaService.AttachMediaElement(_hiddenMediaElement);
        }
#endif

        if (!_isSubscribed)
        {
            service.PositionChanged += OnServicePositionChanged;
            service.PlaybackStateChanged += OnServicePlaybackStateChanged;
            _isSubscribed = true;
        }
    }

    private void UnsubscribeFromService(IAudioPlaybackService service)
    {
        if (_isSubscribed)
        {
            service.PositionChanged -= OnServicePositionChanged;
            service.PlaybackStateChanged -= OnServicePlaybackStateChanged;
            _isSubscribed = false;
        }

#if !WINDOWS && !ANDROID
        if (service is MediaElementPlaybackService mediaService && _hiddenMediaElement != null)
        {
            mediaService.DetachMediaElement(_hiddenMediaElement);
        }
#endif
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (PlaybackService != null)
        {
            UnsubscribeFromService(PlaybackService);
        }
    }

    private void SyncUiFromService(IAudioPlaybackService service)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PlayPauseIcon.Icon = service.IsPlaying ? DuotoneIconKind.Pause : DuotoneIconKind.Play;
            var totalSec = Math.Max(1.0, service.Duration.TotalSeconds);
            _isUpdatingSlider = true;
            try
            {
                SeekSlider.Maximum = totalSec;
                if (!_isDragging)
                {
                    SeekSlider.Value = Math.Clamp(service.Position.TotalSeconds, 0, totalSec);
                }
            }
            finally
            {
                _isUpdatingSlider = false;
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
            _isUpdatingSlider = true;
            try
            {
                if (Math.Abs(SeekSlider.Maximum - totalSec) > 0.5)
                {
                    SeekSlider.Maximum = totalSec;
                }

                if (!_isDragging)
                {
                    SeekSlider.Value = Math.Clamp(position.TotalSeconds, 0, totalSec);
                }
            }
            finally
            {
                _isUpdatingSlider = false;
            }

            ElapsedLabel.Text = FormatTime(position);
            TotalLabel.Text = FormatTime(duration);
        });
    }

    private void OnServicePlaybackStateChanged(object? sender, bool isPlaying)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            PlayPauseIcon.Icon = isPlaying ? DuotoneIconKind.Pause : DuotoneIconKind.Play;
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

    private async void OnSeekValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingSlider)
            return;

        var target = TimeSpan.FromSeconds(e.NewValue);
        ElapsedLabel.Text = FormatTime(target);

        // On Windows (WinUI 3), clicking directly on the slider track fires ValueChanged
        // without DragStarted/DragCompleted; seek immediately when not mid-drag.
        if (!_isDragging && PlaybackService != null &&
            Math.Abs(e.NewValue - PlaybackService.Position.TotalSeconds) >= 0.75)
        {
            await PlaybackService.SeekAsync(target);
        }
    }

    private static string FormatTime(TimeSpan ts)
        => ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes:D2}:{ts.Seconds:D2}";
}
