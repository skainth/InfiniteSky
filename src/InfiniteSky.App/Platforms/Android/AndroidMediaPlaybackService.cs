using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Media;
using Android.Media.Session;
using Android.OS;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using InfiniteSky.Core.Interfaces;
using AndroidApp = Android.App.Application;

namespace InfiniteSky.App.Platforms.Android;

internal sealed record AndroidTrackNotificationInfo(
    string FilePath,
    string Title,
    string Artist,
    string Album,
    TimeSpan Duration,
    Bitmap? AlbumArt);

/// <summary>
/// Coordinates Android MediaSession and notification-shade player updates from <see cref="Services.MediaElementPlaybackService"/>.
/// </summary>
internal static class AndroidMediaNotificationController
{
    public const int NotificationPermissionRequestCode = 1042;

    private static readonly object SyncLock = new();
    private static IAudioPlaybackService? _playbackService;
    private static AndroidTrackNotificationInfo? _trackInfo;
    private static bool _isPlaying;
    private static bool _hasActiveNotification;
    private static TimeSpan _position;
    private static TimeSpan _duration;
    private static int _metadataLoadVersion;
    private static bool _metadataLoadedForCurrentTrack;
    private static bool _notificationPermissionRequested;

    public static IAudioPlaybackService? PlaybackService
    {
        get { lock (SyncLock) return _playbackService; }
    }

    public static void AttachPlaybackService(IAudioPlaybackService service)
    {
        lock (SyncLock)
        {
            _playbackService = service;
        }
    }

    public static (AndroidTrackNotificationInfo? Track, bool IsPlaying, TimeSpan Position, TimeSpan Duration) GetSnapshot()
    {
        lock (SyncLock)
        {
            return (_trackInfo, _isPlaying, _position, _duration);
        }
    }

    public static void NotifyTrackLoaded(string filePath, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            return;

        var fallbackTitle = System.IO.Path.GetFileNameWithoutExtension(filePath);
        if (string.IsNullOrWhiteSpace(fallbackTitle))
            fallbackTitle = "InfiniteSky";

        int version = Interlocked.Increment(ref _metadataLoadVersion);
        bool shouldRefreshService;

        lock (SyncLock)
        {
            bool sameFile = _trackInfo != null &&
                            string.Equals(_trackInfo.FilePath, filePath, StringComparison.OrdinalIgnoreCase);

            if (!sameFile)
            {
                _metadataLoadedForCurrentTrack = false;
                _trackInfo = new AndroidTrackNotificationInfo(
                    filePath,
                    fallbackTitle,
                    string.Empty,
                    string.Empty,
                    duration,
                    null);
            }
            else if (duration > TimeSpan.Zero && _trackInfo != null)
            {
                _trackInfo = _trackInfo with { Duration = duration };
            }

            _duration = duration;
            _position = TimeSpan.Zero;
            shouldRefreshService = _hasActiveNotification;
        }

        if (shouldRefreshService)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionUpdateMetadata, startForeground: false);
            _ = Task.Run(() => LoadMetadataInBackground(filePath, duration, version));
        }
    }

    public static void NotifyPlaybackStarted(string filePath, TimeSpan position, TimeSpan duration)
    {
        bool needsMetadataLoad = false;
        int version = 0;

        lock (SyncLock)
        {
            _isPlaying = true;
            _hasActiveNotification = true;
            _position = position;
            if (duration > TimeSpan.Zero)
                _duration = duration;

            if (_trackInfo == null || !string.Equals(_trackInfo.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                _metadataLoadedForCurrentTrack = false;
                var fallbackTitle = System.IO.Path.GetFileNameWithoutExtension(filePath);
                _trackInfo = new AndroidTrackNotificationInfo(
                    filePath,
                    string.IsNullOrWhiteSpace(fallbackTitle) ? "InfiniteSky" : fallbackTitle,
                    string.Empty,
                    string.Empty,
                    _duration,
                    null);
                version = Interlocked.Increment(ref _metadataLoadVersion);
                needsMetadataLoad = true;
            }
            else
            {
                if (_duration > TimeSpan.Zero && _trackInfo.Duration != _duration)
                {
                    _trackInfo = _trackInfo with { Duration = _duration };
                }

                if (!_metadataLoadedForCurrentTrack)
                {
                    version = Interlocked.Increment(ref _metadataLoadVersion);
                    needsMetadataLoad = true;
                }
            }
        }

        RequestNotificationPermissionIfNeeded();
        SendServiceAction(AndroidMediaPlaybackService.ActionStartOrUpdate, startForeground: true);

        if (needsMetadataLoad)
        {
            _ = Task.Run(() => LoadMetadataInBackground(filePath, _duration, version));
        }
    }

    public static void NotifyPlaybackPaused(TimeSpan position, TimeSpan duration)
    {
        bool active;
        lock (SyncLock)
        {
            _isPlaying = false;
            _position = position;
            if (duration > TimeSpan.Zero)
            {
                _duration = duration;
                if (_trackInfo != null)
                    _trackInfo = _trackInfo with { Duration = duration };
            }
            active = _hasActiveNotification;
        }

        if (active)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionPauseUpdate, startForeground: false);
        }
    }

    public static void NotifyPositionSeeked(TimeSpan position, TimeSpan duration, bool isPlaying)
    {
        bool active;
        lock (SyncLock)
        {
            _position = position;
            _isPlaying = isPlaying;
            if (duration > TimeSpan.Zero)
            {
                _duration = duration;
                if (_trackInfo != null)
                    _trackInfo = _trackInfo with { Duration = duration };
            }
            active = _hasActiveNotification;
        }

        if (active)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionSeekUpdate, startForeground: false);
        }
    }

    public static void NotifyPlaybackCompleted(TimeSpan duration)
    {
        bool active;
        lock (SyncLock)
        {
            _isPlaying = false;
            if (duration > TimeSpan.Zero)
            {
                _duration = duration;
                _position = duration;
                if (_trackInfo != null)
                    _trackInfo = _trackInfo with { Duration = duration };
            }
            active = _hasActiveNotification;
        }

        if (active)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionPauseUpdate, startForeground: false);
        }
    }

    public static void NotifyPlaybackStoppedOrReleased()
    {
        bool wasActive;
        lock (SyncLock)
        {
            _isPlaying = false;
            _position = TimeSpan.Zero;
            wasActive = _hasActiveNotification;
            _hasActiveNotification = false;
            _metadataLoadedForCurrentTrack = false;
            _trackInfo = null;
        }

        Interlocked.Increment(ref _metadataLoadVersion);

        if (wasActive)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionStopAndRemove, startForeground: false);
        }
    }

    public static void MarkNotificationDismissed()
    {
        lock (SyncLock)
        {
            _hasActiveNotification = false;
            _isPlaying = false;
        }
    }

    public static void OnNotificationPermissionGranted()
    {
        bool playing;
        bool active;
        lock (SyncLock)
        {
            playing = _isPlaying;
            active = _hasActiveNotification;
        }

        if (active)
        {
            SendServiceAction(
                playing ? AndroidMediaPlaybackService.ActionStartOrUpdate : AndroidMediaPlaybackService.ActionPauseUpdate,
                startForeground: playing);
        }
    }

    private static void RequestNotificationPermissionIfNeeded()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33))
            return;

        lock (SyncLock)
        {
            if (_notificationPermissionRequested)
                return;
        }

        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(33))
                return;

            try
            {
                var activity = Platform.CurrentActivity;
                if (activity == null)
                    return;

                if (ContextCompat.CheckSelfPermission(activity, global::Android.Manifest.Permission.PostNotifications)
                    == Permission.Granted)
                {
                    lock (SyncLock) _notificationPermissionRequested = true;
                    return;
                }

                lock (SyncLock)
                {
                    if (_notificationPermissionRequested)
                        return;
                    _notificationPermissionRequested = true;
                }

                ActivityCompat.RequestPermissions(
                    activity,
                    new[] { global::Android.Manifest.Permission.PostNotifications },
                    NotificationPermissionRequestCode);
            }
            catch
            {
                // Best-effort runtime permission request; playback continues even if unavailable.
            }
        });
    }

    private static void LoadMetadataInBackground(string filePath, TimeSpan knownDuration, int version)
    {
        if (!File.Exists(filePath))
            return;

        string title = System.IO.Path.GetFileNameWithoutExtension(filePath);
        string artist = string.Empty;
        string album = string.Empty;
        TimeSpan duration = knownDuration;
        Bitmap? albumArt = null;

        try
        {
            using var tagFile = TagLib.File.Create(filePath, TagLib.ReadStyle.None);
            var tag = tagFile.Tag;

            if (!string.IsNullOrWhiteSpace(tag.Title))
                title = tag.Title.Trim();

            if (tag.Performers is { Length: > 0 })
            {
                var joined = string.Join(", ", tag.Performers.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
                if (!string.IsNullOrWhiteSpace(joined))
                    artist = joined;
            }
            else if (tag.AlbumArtists is { Length: > 0 })
            {
                var joined = string.Join(", ", tag.AlbumArtists.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()));
                if (!string.IsNullOrWhiteSpace(joined))
                    artist = joined;
            }

            if (!string.IsNullOrWhiteSpace(tag.Album))
                album = tag.Album.Trim();

            var picture = tag.Pictures?.FirstOrDefault(p => p?.Data?.Data is { Length: > 0 });
            if (picture?.Data?.Data is { Length: > 0 } imageBytes)
            {
                albumArt = DecodeDownsampledBitmap(imageBytes, maxDimensionPx: 512);
            }
        }
        catch
        {
            // Fall back to filename if tag parsing fails.
        }

        if (Volatile.Read(ref _metadataLoadVersion) != version)
            return;

        bool shouldRefresh;
        lock (SyncLock)
        {
            if (Volatile.Read(ref _metadataLoadVersion) != version)
                return;

            var effectiveDuration = _duration > TimeSpan.Zero ? _duration : duration;
            _trackInfo = new AndroidTrackNotificationInfo(
                filePath,
                string.IsNullOrWhiteSpace(title) ? "InfiniteSky" : title,
                artist,
                album,
                effectiveDuration,
                albumArt);
            _metadataLoadedForCurrentTrack = true;
            shouldRefresh = _hasActiveNotification;
        }

        if (shouldRefresh)
        {
            SendServiceAction(AndroidMediaPlaybackService.ActionUpdateMetadata, startForeground: false);
        }
    }

    private static Bitmap? DecodeDownsampledBitmap(byte[] data, int maxDimensionPx)
    {
        try
        {
            var boundsOptions = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(data, 0, data.Length, boundsOptions);

            int width = boundsOptions.OutWidth;
            int height = boundsOptions.OutHeight;
            if (width <= 0 || height <= 0)
                return null;

            int inSampleSize = 1;
            while ((width / inSampleSize) > maxDimensionPx || (height / inSampleSize) > maxDimensionPx)
            {
                inSampleSize *= 2;
            }

            var decodeOptions = new BitmapFactory.Options
            {
                InSampleSize = inSampleSize,
                InPreferredConfig = Bitmap.Config.Rgb565
            };

            return BitmapFactory.DecodeByteArray(data, 0, data.Length, decodeOptions);
        }
        catch
        {
            return null;
        }
    }

    private static void SendServiceAction(string action, bool startForeground)
    {
        try
        {
            var context = AndroidApp.Context;
            var intent = new Intent(context, typeof(AndroidMediaPlaybackService));
            intent.SetAction(action);

            if (startForeground)
            {
                context.StartForegroundService(intent);
            }
            else
            {
                context.StartService(intent);
            }
        }
        catch
        {
            // Guard against ForegroundServiceStartNotAllowedException or background start restrictions.
        }
    }
}

/// <summary>
/// Foreground media playback service that publishes an Android MediaSession and MediaStyle notification
/// in the notification shade / Quick Settings media player, supporting Play/Pause, -10s/+10s, and live seeking.
/// </summary>
[Service(
    Name = "com.infinitesky.musicorganizer.AndroidMediaPlaybackService",
    Exported = false,
    ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public class AndroidMediaPlaybackService : Service
{
    public const string ChannelId = "infinitesky_media_playback";
    public const int NotificationId = 4102;

    public const string ActionStartOrUpdate = "com.infinitesky.musicorganizer.action.START_OR_UPDATE";
    public const string ActionPauseUpdate = "com.infinitesky.musicorganizer.action.PAUSE_UPDATE";
    public const string ActionSeekUpdate = "com.infinitesky.musicorganizer.action.SEEK_UPDATE";
    public const string ActionUpdateMetadata = "com.infinitesky.musicorganizer.action.UPDATE_METADATA";
    public const string ActionStopAndRemove = "com.infinitesky.musicorganizer.action.STOP_AND_REMOVE";

    private const string ActionCmdPlay = "com.infinitesky.musicorganizer.action.CMD_PLAY";
    private const string ActionCmdPause = "com.infinitesky.musicorganizer.action.CMD_PAUSE";
    private const string ActionCmdRewind = "com.infinitesky.musicorganizer.action.CMD_REWIND";
    private const string ActionCmdForward = "com.infinitesky.musicorganizer.action.CMD_FORWARD";
    private const string ActionCmdDismiss = "com.infinitesky.musicorganizer.action.CMD_DISMISS";

    private const string CustomActionRewind10 = "com.infinitesky.musicorganizer.custom.REWIND_10";
    private const string CustomActionForward10 = "com.infinitesky.musicorganizer.custom.FORWARD_10";

    private const long SupportedPlaybackActions =
        PlaybackState.ActionPlay |
        PlaybackState.ActionPause |
        PlaybackState.ActionPlayPause |
        PlaybackState.ActionStop |
        PlaybackState.ActionSeekTo |
        PlaybackState.ActionRewind |
        PlaybackState.ActionFastForward;

    private MediaSession? _mediaSession;
    private MediaSessionCallback? _sessionCallback;
    private NotificationManager? _notificationManager;
    private BecomingNoisyReceiver? _noisyReceiver;
    private bool _noisyReceiverRegistered;
    private bool _isForeground;

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();

        _notificationManager = GetSystemService(NotificationService) as NotificationManager;
        EnsureNotificationChannel();

        _mediaSession = new MediaSession(this, "InfiniteSkyMediaSession");
        _sessionCallback = new MediaSessionCallback(this);
        _mediaSession.SetCallback(_sessionCallback);
        _mediaSession.Active = true;

        _noisyReceiver = new BecomingNoisyReceiver();
    }

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var action = intent?.Action;

        switch (action)
        {
            case ActionStartOrUpdate:
                HandleStartOrUpdate();
                break;

            case ActionPauseUpdate:
                HandlePauseUpdate();
                break;

            case ActionSeekUpdate:
                UpdateMediaSessionPlaybackState();
                break;

            case ActionUpdateMetadata:
                HandleMetadataUpdate();
                break;

            case ActionStopAndRemove:
                StopAndRemoveNotification();
                break;

            case ActionCmdPlay:
                _ = AndroidMediaNotificationController.PlaybackService?.PlayAsync();
                break;

            case ActionCmdPause:
                _ = AndroidMediaNotificationController.PlaybackService?.PauseAsync();
                break;

            case ActionCmdRewind:
                _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(-10));
                break;

            case ActionCmdForward:
                _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(10));
                break;

            case ActionCmdDismiss:
                AndroidMediaNotificationController.MarkNotificationDismissed();
                _ = AndroidMediaNotificationController.PlaybackService?.PauseAsync();
                StopAndRemoveNotification();
                break;

            default:
                // Safety fallback: if launched unexpectedly via StartForegroundService, satisfy foreground contract.
                var snapshot = AndroidMediaNotificationController.GetSnapshot();
                if (snapshot.IsPlaying)
                {
                    HandleStartOrUpdate();
                }
                else
                {
                    StopAndRemoveNotification();
                }
                break;
        }

        return StartCommandResult.NotSticky;
    }

    public override void OnTaskRemoved(Intent? rootIntent)
    {
        base.OnTaskRemoved(rootIntent);
        try
        {
            _ = AndroidMediaNotificationController.PlaybackService?.ReleaseFileHandleAsync();
        }
        catch { }

        StopAndRemoveNotification();
    }

    public override void OnDestroy()
    {
        UnregisterBecomingNoisyReceiver();

        try
        {
            if (_mediaSession != null)
            {
                _mediaSession.Active = false;
                _mediaSession.SetCallback(null);
                _mediaSession.Release();
                _mediaSession.Dispose();
                _mediaSession = null;
            }
        }
        catch { }

        _sessionCallback?.Dispose();
        _sessionCallback = null;

        _noisyReceiver?.Dispose();
        _noisyReceiver = null;

        base.OnDestroy();
    }

    private void HandleStartOrUpdate()
    {
        var (track, isPlaying, _, _) = AndroidMediaNotificationController.GetSnapshot();

        UpdateMediaSessionMetadata(track);
        UpdateMediaSessionPlaybackState();

        var notification = BuildNotification(track, isPlaying);

        try
        {
            if (_mediaSession != null)
                _mediaSession.Active = true;

            StartForeground(NotificationId, notification, ForegroundService.TypeMediaPlayback);
            _isForeground = true;
            RegisterBecomingNoisyReceiver();

            if (!isPlaying)
            {
                // Playback paused between StartForegroundService and OnStartCommand: detach cleanly after satisfying foreground start.
                StopForeground(StopForegroundFlags.Detach);
                _isForeground = false;
                UnregisterBecomingNoisyReceiver();
                _notificationManager?.Notify(NotificationId, notification);
            }
        }
        catch
        {
            // Fallback to posting notification directly if foreground promotion fails.
            try
            {
                _notificationManager?.Notify(NotificationId, notification);
            }
            catch { }
        }
    }

    private void HandlePauseUpdate()
    {
        var (track, _, _, _) = AndroidMediaNotificationController.GetSnapshot();

        UpdateMediaSessionMetadata(track);
        UpdateMediaSessionPlaybackState();
        UnregisterBecomingNoisyReceiver();

        var notification = BuildNotification(track, isPlaying: false);

        if (_isForeground)
        {
            try
            {
                StopForeground(StopForegroundFlags.Detach);
            }
            catch { }
            _isForeground = false;
        }

        try
        {
            _notificationManager?.Notify(NotificationId, notification);
        }
        catch { }
    }

    private void HandleMetadataUpdate()
    {
        var (track, isPlaying, _, _) = AndroidMediaNotificationController.GetSnapshot();

        UpdateMediaSessionMetadata(track);
        UpdateMediaSessionPlaybackState();

        var notification = BuildNotification(track, isPlaying);
        try
        {
            _notificationManager?.Notify(NotificationId, notification);
        }
        catch { }
    }

    internal void StopAndRemoveNotification()
    {
        UnregisterBecomingNoisyReceiver();

        try
        {
            if (_mediaSession != null)
            {
                var stoppedState = new PlaybackState.Builder()
                    .SetActions(SupportedPlaybackActions)!
                    .SetState(PlaybackStateCode.Stopped, 0, 0f)!
                    .Build();
                _mediaSession.SetPlaybackState(stoppedState);
                _mediaSession.Active = false;
            }
        }
        catch { }

        if (_isForeground)
        {
            try
            {
                StopForeground(StopForegroundFlags.Remove);
            }
            catch { }
            _isForeground = false;
        }

        try
        {
            _notificationManager?.Cancel(NotificationId);
        }
        catch { }

        try
        {
            StopSelf();
        }
        catch { }
    }

    private void EnsureNotificationChannel()
    {
        if (_notificationManager == null)
            return;

        if (_notificationManager.GetNotificationChannel(ChannelId) != null)
            return;

        var channel = new NotificationChannel(
            ChannelId,
            "Audio Playback",
            NotificationImportance.Low)
        {
            Description = "Shows media playback controls while playing a song in InfiniteSky",
            LockscreenVisibility = NotificationVisibility.Public
        };
        channel.SetShowBadge(false);

        _notificationManager.CreateNotificationChannel(channel);
    }

    private void UpdateMediaSessionMetadata(AndroidTrackNotificationInfo? track)
    {
        if (_mediaSession == null)
            return;

        try
        {
            var builder = new MediaMetadata.Builder()
                .PutString(MediaMetadata.MetadataKeyTitle, track?.Title ?? "InfiniteSky")!
                .PutString(MediaMetadata.MetadataKeyArtist, track?.Artist ?? string.Empty)!;

            if (!string.IsNullOrWhiteSpace(track?.Album))
            {
                builder.PutString(MediaMetadata.MetadataKeyAlbum, track.Album);
            }

            long durationMs = (long)Math.Max(0, (track?.Duration ?? TimeSpan.Zero).TotalMilliseconds);
            if (durationMs > 0)
            {
                builder.PutLong(MediaMetadata.MetadataKeyDuration, durationMs);
            }

            if (track?.AlbumArt != null && !track.AlbumArt.IsRecycled)
            {
                builder.PutBitmap(MediaMetadata.MetadataKeyAlbumArt, track.AlbumArt);
            }

            _mediaSession.SetMetadata(builder.Build());
        }
        catch { }
    }

    private void UpdateMediaSessionPlaybackState()
    {
        if (_mediaSession == null)
            return;

        try
        {
            var (_, isPlaying, position, _) = AndroidMediaNotificationController.GetSnapshot();
            long positionMs = (long)Math.Max(0, position.TotalMilliseconds);

            var stateBuilder = new PlaybackState.Builder()
                .SetActions(SupportedPlaybackActions)!
                .SetState(
                    isPlaying ? PlaybackStateCode.Playing : PlaybackStateCode.Paused,
                    positionMs,
                    isPlaying ? 1.0f : 0.0f)!
                .AddCustomAction(
                    new PlaybackState.CustomAction.Builder(
                        CustomActionRewind10,
                        "Rewind 10s",
                        global::Android.Resource.Drawable.IcMediaRew).Build())!
                .AddCustomAction(
                    new PlaybackState.CustomAction.Builder(
                        CustomActionForward10,
                        "Forward 10s",
                        global::Android.Resource.Drawable.IcMediaFf).Build())!;

            _mediaSession.SetPlaybackState(stateBuilder.Build());
        }
        catch { }
    }

    private Notification BuildNotification(AndroidTrackNotificationInfo? track, bool isPlaying)
    {
        var openAppIntent = new Intent(this, typeof(MainActivity));
        openAppIntent.SetFlags(ActivityFlags.SingleTop | ActivityFlags.ClearTop);
        var contentPendingIntent = PendingIntent.GetActivity(
            this,
            0,
            openAppIntent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);

        var dismissPendingIntent = CreateServicePendingIntent(ActionCmdDismiss, requestCode: 10);
        var rewindPendingIntent = CreateServicePendingIntent(ActionCmdRewind, requestCode: 11);
        var playPausePendingIntent = CreateServicePendingIntent(
            isPlaying ? ActionCmdPause : ActionCmdPlay,
            requestCode: 12);
        var forwardPendingIntent = CreateServicePendingIntent(ActionCmdForward, requestCode: 13);

        var rewindAction = new Notification.Action.Builder(
            global::Android.Graphics.Drawables.Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcMediaRew),
            "Rewind 10s",
            rewindPendingIntent).Build();

        var playPauseAction = new Notification.Action.Builder(
            global::Android.Graphics.Drawables.Icon.CreateWithResource(
                this,
                isPlaying ? global::Android.Resource.Drawable.IcMediaPause : global::Android.Resource.Drawable.IcMediaPlay),
            isPlaying ? "Pause" : "Play",
            playPausePendingIntent).Build();

        var forwardAction = new Notification.Action.Builder(
            global::Android.Graphics.Drawables.Icon.CreateWithResource(this, global::Android.Resource.Drawable.IcMediaFf),
            "Forward 10s",
            forwardPendingIntent).Build();

        var mediaStyle = new Notification.MediaStyle()
            .SetShowActionsInCompactView(0, 1, 2)!;

        if (_mediaSession != null)
        {
            mediaStyle.SetMediaSession(_mediaSession.SessionToken);
        }

        var builder = new Notification.Builder(this, ChannelId)
            .SetSmallIcon(Resource.Drawable.ic_stat_music_note)!
            .SetContentTitle(track?.Title ?? "InfiniteSky")!
            .SetContentText(string.IsNullOrWhiteSpace(track?.Artist) ? "InfiniteSky" : track.Artist)!
            .SetContentIntent(contentPendingIntent)!
            .SetDeleteIntent(dismissPendingIntent)!
            .SetVisibility(NotificationVisibility.Public)!
            .SetOngoing(isPlaying)!
            .SetOnlyAlertOnce(true)!
            .SetShowWhen(false)!
            .SetCategory(Notification.CategoryTransport)!
            .AddAction(rewindAction)!
            .AddAction(playPauseAction)!
            .AddAction(forwardAction)!
            .SetStyle(mediaStyle)!;

        if (!string.IsNullOrWhiteSpace(track?.Album))
        {
            builder.SetSubText(track.Album);
        }

        if (track?.AlbumArt != null && !track.AlbumArt.IsRecycled)
        {
            builder.SetLargeIcon(track.AlbumArt);
        }

        return builder.Build();
    }

    private PendingIntent? CreateServicePendingIntent(string action, int requestCode)
    {
        var intent = new Intent(this, typeof(AndroidMediaPlaybackService));
        intent.SetAction(action);
        return PendingIntent.GetService(
            this,
            requestCode,
            intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
    }

    private void RegisterBecomingNoisyReceiver()
    {
        if (_noisyReceiverRegistered || _noisyReceiver == null)
            return;

        try
        {
            var filter = new IntentFilter(AudioManager.ActionAudioBecomingNoisy);
            if (OperatingSystem.IsAndroidVersionAtLeast(33))
            {
                RegisterReceiver(_noisyReceiver, filter, ReceiverFlags.NotExported);
            }
            else
            {
                RegisterReceiver(_noisyReceiver, filter);
            }
            _noisyReceiverRegistered = true;
        }
        catch { }
    }

    private void UnregisterBecomingNoisyReceiver()
    {
        if (!_noisyReceiverRegistered || _noisyReceiver == null)
            return;

        try
        {
            UnregisterReceiver(_noisyReceiver);
        }
        catch { }
        finally
        {
            _noisyReceiverRegistered = false;
        }
    }

    private sealed class MediaSessionCallback : MediaSession.Callback
    {
        private readonly AndroidMediaPlaybackService _service;

        public MediaSessionCallback(AndroidMediaPlaybackService service)
        {
            _service = service;
        }

        public override void OnPlay()
        {
            _ = AndroidMediaNotificationController.PlaybackService?.PlayAsync();
        }

        public override void OnPause()
        {
            _ = AndroidMediaNotificationController.PlaybackService?.PauseAsync();
        }

        public override void OnStop()
        {
            AndroidMediaNotificationController.MarkNotificationDismissed();
            _ = AndroidMediaNotificationController.PlaybackService?.PauseAsync();
            _service.StopAndRemoveNotification();
        }

        public override void OnSeekTo(long pos)
        {
            _ = AndroidMediaNotificationController.PlaybackService?.SeekAsync(TimeSpan.FromMilliseconds(Math.Max(0, pos)));
        }

        public override void OnRewind()
        {
            _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(-10));
        }

        public override void OnFastForward()
        {
            _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(10));
        }

        public override void OnCustomAction(string action, Bundle? extras)
        {
            if (action == CustomActionRewind10)
            {
                _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(-10));
            }
            else if (action == CustomActionForward10)
            {
                _ = AndroidMediaNotificationController.PlaybackService?.SkipRelativeAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    private sealed class BecomingNoisyReceiver : BroadcastReceiver
    {
        public override void OnReceive(Context? context, Intent? intent)
        {
            if (intent?.Action == AudioManager.ActionAudioBecomingNoisy)
            {
                _ = AndroidMediaNotificationController.PlaybackService?.PauseAsync();
            }
        }
    }
}
