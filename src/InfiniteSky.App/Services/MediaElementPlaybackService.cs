using CommunityToolkit.Maui.Core;
using CommunityToolkit.Maui.Views;
using InfiniteSky.Core.Interfaces;
#if WINDOWS
using Windows.Media.Playback;
using WinMediaSource = Windows.Media.Core.MediaSource;
#endif

namespace InfiniteSky.App.Services;

/// <summary>
/// Coordinates audio playback across Android (CommunityToolkit.Maui MediaElement / ExoPlayer)
/// and Windows (native WinRT Windows.Media.Playback.MediaPlayer for zero-XAML-race local MP3/FLAC playback).
/// Ensures OS file handles are cleanly released via ReleaseFileHandleAsync before any file write/move.
/// </summary>
public class MediaElementPlaybackService : IAudioPlaybackService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _currentFilePath;
    private bool _isPlaying;
    private TimeSpan _position;
    private TimeSpan _duration;

#if WINDOWS
    private MediaPlayer? _winPlayer;
    private WinMediaSource? _winSource;
    private System.Timers.Timer? _positionTimer;
#else
    private MediaElement? _mediaElement;
    private bool _pendingPlayAfterOpen;
#endif

    public string? CurrentFilePath => _currentFilePath;
    public bool IsPlaying => _isPlaying;
    public TimeSpan Position => _position;
    public TimeSpan Duration => _duration;

    public event EventHandler<TimeSpan>? PositionChanged;
    public event EventHandler<bool>? PlaybackStateChanged;

    /// <summary>
    /// Attaches the active UI-hosted MediaElement (used on Android; no-op on Windows which uses native MediaPlayer).
    /// </summary>
    public void AttachMediaElement(MediaElement mediaElement)
    {
#if !WINDOWS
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
#endif
    }

    public void DetachMediaElement(MediaElement mediaElement)
    {
#if !WINDOWS
        if (!ReferenceEquals(_mediaElement, mediaElement))
            return;

        Unsubscribe(_mediaElement);
        _mediaElement = null;
#endif
    }

#if WINDOWS
    private MediaPlayer EnsureWinPlayer()
    {
        if (_winPlayer != null)
            return _winPlayer;

        _winPlayer = new MediaPlayer
        {
            AutoPlay = false,
            AudioCategory = MediaPlayerAudioCategory.Media
        };
        _winPlayer.MediaOpened += OnWinMediaOpened;
        _winPlayer.MediaEnded += OnWinMediaEnded;
        _winPlayer.MediaFailed += OnWinMediaFailed;
        _winPlayer.PlaybackSession.PlaybackStateChanged += OnWinPlaybackStateChanged;

        _positionTimer = new System.Timers.Timer(200);
        _positionTimer.Elapsed += (_, _) =>
        {
            var player = _winPlayer;
            if (player == null) return;
            try
            {
                var session = player.PlaybackSession;
                if (session.NaturalDuration > TimeSpan.Zero)
                    _duration = session.NaturalDuration;
                var pos = session.Position;
                if (Math.Abs((pos - _position).TotalMilliseconds) >= 50)
                {
                    _position = pos;
                    PositionChanged?.Invoke(this, _position);
                }
            }
            catch
            {
                // Ignore transient session read errors during source swap/dispose.
            }
        };
        _positionTimer.AutoReset = true;

        return _winPlayer;
    }

    private void OnWinMediaOpened(MediaPlayer sender, object args)
    {
        try
        {
            var dur = sender.PlaybackSession.NaturalDuration;
            if (dur > TimeSpan.Zero)
                _duration = dur;
            _position = sender.PlaybackSession.Position;
            PositionChanged?.Invoke(this, _position);
        }
        catch { }
    }

    private void OnWinMediaEnded(MediaPlayer sender, object args)
    {
        _isPlaying = false;
        _positionTimer?.Stop();
        PlaybackStateChanged?.Invoke(this, false);
    }

    private void OnWinMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        _isPlaying = false;
        _positionTimer?.Stop();
        PlaybackStateChanged?.Invoke(this, false);
    }

    private void OnWinPlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        var playing = sender.PlaybackState == MediaPlaybackState.Playing;
        if (playing)
            _positionTimer?.Start();
        else
            _positionTimer?.Stop();

        if (_isPlaying != playing)
        {
            _isPlaying = playing;
            PlaybackStateChanged?.Invoke(this, _isPlaying);
        }
    }
#else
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
            if (_pendingPlayAfterOpen)
            {
                _pendingPlayAfterOpen = false;
                MainThread.BeginInvokeOnMainThread(() => _mediaElement?.Play());
            }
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
#endif

    public Task LoadAsync(string filePath, CancellationToken ct = default)
        => LoadAsync(filePath, knownDuration: null, ct);

    public async Task LoadAsync(string filePath, TimeSpan? knownDuration, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
            return;

        await _gate.WaitAsync(ct);
        try
        {
#if WINDOWS
            if (string.Equals(_currentFilePath, filePath, StringComparison.OrdinalIgnoreCase) && _winPlayer?.Source != null)
                return;

            _currentFilePath = filePath;
            _position = TimeSpan.Zero;
            _duration = knownDuration.HasValue && knownDuration.Value > TimeSpan.Zero
                ? knownDuration.Value
                : ReadTagDurationFallback(filePath);
            _isPlaying = false;

            var player = EnsureWinPlayer();
            _positionTimer?.Stop();
            player.Pause();
            player.Source = null;
            _winSource?.Dispose();

            _winSource = WinMediaSource.CreateFromUri(new Uri(Path.GetFullPath(filePath)));
            player.AutoPlay = false;
            player.Source = _winSource;

            PositionChanged?.Invoke(this, _position);
            PlaybackStateChanged?.Invoke(this, false);
#else
            if (string.Equals(_currentFilePath, filePath, StringComparison.OrdinalIgnoreCase) && _mediaElement?.Source != null)
                return;

            _currentFilePath = filePath;
            _position = TimeSpan.Zero;
            _duration = knownDuration.HasValue && knownDuration.Value > TimeSpan.Zero
                ? knownDuration.Value
                : ReadTagDurationFallback(filePath);
            _isPlaying = false;
            _pendingPlayAfterOpen = false;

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
#endif
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task PlayAsync()
    {
        if (string.IsNullOrWhiteSpace(_currentFilePath) || !File.Exists(_currentFilePath))
            return;

#if WINDOWS
        await _gate.WaitAsync();
        try
        {
            var player = EnsureWinPlayer();
            if (player.Source == null)
            {
                _winSource?.Dispose();
                _winSource = WinMediaSource.CreateFromUri(new Uri(Path.GetFullPath(_currentFilePath)));
                player.AutoPlay = true;
                player.Source = _winSource;
            }

            player.Play();
            _isPlaying = true;
            _positionTimer?.Start();
            PlaybackStateChanged?.Invoke(this, true);
        }
        finally
        {
            _gate.Release();
        }
#else
        if (_mediaElement == null)
            return;

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            if (_mediaElement.Source == null && !string.IsNullOrWhiteSpace(_currentFilePath))
            {
                _pendingPlayAfterOpen = true;
                _mediaElement.Source = MediaSource.FromFile(_currentFilePath);
            }
            _mediaElement.Play();
        });

        _isPlaying = true;
        PlaybackStateChanged?.Invoke(this, true);
#endif
    }

    public async Task PauseAsync()
    {
#if WINDOWS
        await _gate.WaitAsync();
        try
        {
            _winPlayer?.Pause();
            _positionTimer?.Stop();
            _isPlaying = false;
            PlaybackStateChanged?.Invoke(this, false);
        }
        finally
        {
            _gate.Release();
        }
#else
        if (_mediaElement == null)
            return;

        await MainThread.InvokeOnMainThreadAsync(() => _mediaElement.Pause());
        _isPlaying = false;
        PlaybackStateChanged?.Invoke(this, false);
#endif
    }

    public Task TogglePlayPauseAsync()
        => _isPlaying ? PauseAsync() : PlayAsync();

    public async Task SeekAsync(TimeSpan position)
    {
        if (position < TimeSpan.Zero)
            position = TimeSpan.Zero;
        if (_duration > TimeSpan.Zero && position > _duration)
            position = _duration;

#if WINDOWS
        await _gate.WaitAsync();
        try
        {
            if (_winPlayer?.Source == null)
                return;

            _winPlayer.PlaybackSession.Position = position;
            _position = position;
            PositionChanged?.Invoke(this, _position);
        }
        finally
        {
            _gate.Release();
        }
#else
        if (_mediaElement == null)
            return;

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            await _mediaElement.SeekTo(position);
        });

        _position = position;
        PositionChanged?.Invoke(this, _position);
#endif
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

#if WINDOWS
            _positionTimer?.Stop();
            if (_winPlayer != null)
            {
                try
                {
                    _winPlayer.Pause();
                    _winPlayer.Source = null;
                }
                catch { }
            }
            _winSource?.Dispose();
            _winSource = null;

            // Brief yield so Windows Media Foundation releases the OS file handle cleanly before overwrite/move.
            await Task.Delay(75);
#else
            _pendingPlayAfterOpen = false;
            if (_mediaElement != null)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    try
                    {
                        _mediaElement.Stop();
                    }
                    catch { }
                    _mediaElement.Source = null;
                });

                await Task.Delay(75);
            }
#endif

            PlaybackStateChanged?.Invoke(this, false);
            PositionChanged?.Invoke(this, TimeSpan.Zero);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static TimeSpan ReadTagDurationFallback(string filePath)
    {
        try
        {
            using var file = TagLib.File.Create(filePath);
            return file.Properties.Duration;
        }
        catch
        {
            return TimeSpan.Zero;
        }
    }
}
