using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.App.Services;

/// <summary>
/// Coordinates audio playback through a hosted CommunityToolkit.Maui MediaElement instance.
/// Ensures OS file handles are cleanly released via ReleaseFileHandleAsync before any file write/move.
/// </summary>
public class MediaElementPlaybackService : IAudioPlaybackService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private MediaElement? _mediaElement;
    private string? _currentFilePath;
    private bool _isPlaying;
    private TimeSpan _position;
    private TimeSpan _duration;

    public string? CurrentFilePath => _currentFilePath;
    public bool IsPlaying => _isPlaying;
    public TimeSpan Position => _position;
    public TimeSpan Duration => _duration;

    public event EventHandler<TimeSpan>? PositionChanged;
    public event EventHandler<bool>? PlaybackStateChanged;

    /// <summary>
    /// Attaches the active UI-hosted MediaElement so playback commands control it.
    /// </summary>
    public void AttachMediaElement(MediaElement mediaElement)
    {
        if (ReferenceEquals(_mediaElement, mediaElement))
            return;

        if (_mediaElement != null)
        {
            Unsubscribe(_mediaElement);
        }

        _mediaElement = mediaElement;
        Subscribe(_mediaElement);

        if (!string.IsNullOrWhiteSpace(_currentFilePath) && File.Exists(_currentFilePath))
        {
            MainThread.BeginInvokeOnMainThread(() =>
            {
                if (_mediaElement != null)
                {
                    _mediaElement.Source = MediaSource.FromFile(_currentFilePath);
                }
            });
        }
    }

    public void DetachMediaElement(MediaElement mediaElement)
    {
        if (!ReferenceEquals(_mediaElement, mediaElement))
            return;

        Unsubscribe(_mediaElement);
        _mediaElement = null;
    }

    private void Subscribe(MediaElement element)
    {
        element.PositionChanged += OnMediaPositionChanged;
        element.StateChanged += OnMediaStateChanged;
        element.MediaOpened += OnMediaOpened;
        element.MediaEnded += OnMediaEnded;
    }

    private void Unsubscribe(MediaElement element)
    {
        element.PositionChanged -= OnMediaPositionChanged;
        element.StateChanged -= OnMediaStateChanged;
        element.MediaOpened -= OnMediaOpened;
        element.MediaEnded -= OnMediaEnded;
    }

    private void OnMediaOpened(object? sender, EventArgs e)
    {
        if (_mediaElement != null)
        {
            _duration = _mediaElement.Duration;
            PositionChanged?.Invoke(this, _position);
        }
    }

    private void OnMediaEnded(object? sender, EventArgs e)
    {
        _isPlaying = false;
        PlaybackStateChanged?.Invoke(this, false);
    }

    private void OnMediaPositionChanged(object? sender, MediaPositionChangedEventArgs e)
    {
        _position = e.Position;
        if (_mediaElement != null && _mediaElement.Duration > TimeSpan.Zero)
        {
            _duration = _mediaElement.Duration;
        }
        PositionChanged?.Invoke(this, _position);
    }

    private void OnMediaStateChanged(object? sender, MediaStateChangedEventArgs e)
    {
        var playing = e.NewState == MediaElementState.Playing;
        if (_isPlaying != playing)
        {
            _isPlaying = playing;
            PlaybackStateChanged?.Invoke(this, _isPlaying);
        }
    }

    public async Task LoadAsync(string filePath, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (string.Equals(_currentFilePath, filePath, StringComparison.OrdinalIgnoreCase) && _mediaElement?.Source != null)
                return;

            _currentFilePath = filePath;
            _position = TimeSpan.Zero;
            _duration = TimeSpan.Zero;
            _isPlaying = false;

            if (_mediaElement != null)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    _mediaElement.Stop();
                    _mediaElement.Source = MediaSource.FromFile(filePath);
                });
            }

            PositionChanged?.Invoke(this, _position);
            PlaybackStateChanged?.Invoke(this, false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PlayAsync()
    {
        if (_mediaElement == null)
            return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (_mediaElement.Source == null && !string.IsNullOrWhiteSpace(_currentFilePath))
            {
                _mediaElement.Source = MediaSource.FromFile(_currentFilePath);
            }
            _mediaElement.Play();
        });

        _isPlaying = true;
        PlaybackStateChanged?.Invoke(this, true);
    }

    public async Task PauseAsync()
    {
        if (_mediaElement == null)
            return;

        await MainThread.InvokeOnMainThreadAsync(() => _mediaElement.Pause());
        _isPlaying = false;
        PlaybackStateChanged?.Invoke(this, false);
    }

    public Task TogglePlayPauseAsync()
        => _isPlaying ? PauseAsync() : PlayAsync();

    public async Task SeekAsync(TimeSpan position)
    {
        if (_mediaElement == null)
            return;

        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (_duration > TimeSpan.Zero && position > _duration)
            position = _duration;

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            await _mediaElement.SeekTo(position);
        });

        _position = position;
        PositionChanged?.Invoke(this, _position);
    }

    public Task SkipRelativeAsync(TimeSpan delta)
        => SeekAsync(_position + delta);

    public async Task ReleaseFileHandleAsync()
    {
        await _gate.WaitAsync();
        try
        {
            _isPlaying = false;
            _position = TimeSpan.Zero;
            _currentFilePath = null;

            if (_mediaElement != null)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    try
                    {
                        _mediaElement.Stop();
                    }
                    catch
                    {
                        // Ignore stop errors if already stopped.
                    }
                    _mediaElement.Source = null;
                });

                // Brief yield so Windows MediaPlayer/MF releases the OS file handle cleanly.
                await Task.Delay(75);
            }

            PlaybackStateChanged?.Invoke(this, false);
            PositionChanged?.Invoke(this, TimeSpan.Zero);
        }
        finally
        {
            _gate.Release();
        }
    }
}
