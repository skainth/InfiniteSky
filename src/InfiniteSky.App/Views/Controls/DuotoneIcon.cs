namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Semantic icon catalog rendered in Soft Duotone (Phosphor Duotone) vector style
/// across both Android and Windows via MAUI GraphicsView.
/// </summary>
public enum DuotoneIconKind
{
    None,
    Brand,
    Search,
    Fingerprint,
    Folder,
    FolderPlus,
    Refresh,
    Revert,
    Moon,
    Sun,
    Key,
    Settings,
    Chart,
    Image,
    Lyrics,
    Save,
    Info,
    Play,
    Pause,
    MusicNote,
    Disc,
    Check,
    Alert,
    Upload,
    Command,
    Sort,
    More,
    Sparkles,
    Clock,
    Bolt,
    Copy,
    Paste,
    Link,
    Eye,
    QuestionMark,
    Trash,
    WaveLossless,
    WaveLossy,
    ArrowLeft,
    ThemeSystem
}

/// <summary>
/// Hardware-accelerated cross-platform Soft Duotone (Phosphor Duotone style) vector icon.
/// Draws a translucent tint layer (~20% alpha) underneath a crisp rounded-cap geometric stroke
/// in a 24x24 coordinate space so icons scale cleanly on both Android and Windows HiDPI displays.
/// </summary>
public sealed class DuotoneIcon : GraphicsView
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(
            nameof(Icon),
            typeof(DuotoneIconKind),
            typeof(DuotoneIcon),
            DuotoneIconKind.None,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ColorProperty =
        BindableProperty.Create(
            nameof(Color),
            typeof(Color),
            typeof(DuotoneIcon),
            Colors.Teal,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty SizeProperty =
        BindableProperty.Create(
            nameof(Size),
            typeof(double),
            typeof(DuotoneIcon),
            16.0,
            propertyChanged: OnSizePropertyChanged);

    public static readonly BindableProperty FillOpacityProperty =
        BindableProperty.Create(
            nameof(FillOpacity),
            typeof(float),
            typeof(DuotoneIcon),
            0.20f,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty StrokeWidthProperty =
        BindableProperty.Create(
            nameof(StrokeWidth),
            typeof(float),
            typeof(DuotoneIcon),
            1.7f,
            propertyChanged: OnVisualPropertyChanged);

    public DuotoneIconKind Icon
    {
        get => (DuotoneIconKind)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public Color Color
    {
        get => (Color)GetValue(ColorProperty);
        set => SetValue(ColorProperty, value);
    }

    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    public float FillOpacity
    {
        get => (float)GetValue(FillOpacityProperty);
        set => SetValue(FillOpacityProperty, value);
    }

    public float StrokeWidth
    {
        get => (float)GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    private bool _isThemeSubscribed;

    public DuotoneIcon()
    {
        Drawable = new DuotoneDrawable(this);
        WidthRequest = Size;
        HeightRequest = Size;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (!_isThemeSubscribed && Application.Current != null)
        {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
            _isThemeSubscribed = true;
        }
        Invalidate();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (_isThemeSubscribed && Application.Current != null)
        {
            Application.Current.RequestedThemeChanged -= OnThemeChanged;
            _isThemeSubscribed = false;
        }
    }

    private void OnThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(Invalidate);
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is DuotoneIcon icon)
        {
            icon.Invalidate();
        }
    }

    private static void OnSizePropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is DuotoneIcon icon && newValue is double size && size > 0)
        {
            icon.WidthRequest = size;
            icon.HeightRequest = size;
            icon.Invalidate();
        }
    }

    private sealed class DuotoneDrawable : IDrawable
    {
        private readonly DuotoneIcon _owner;

        public DuotoneDrawable(DuotoneIcon owner) => _owner = owner;

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (_owner.Icon == DuotoneIconKind.None)
                return;

            float w = dirtyRect.Width;
            float h = dirtyRect.Height;
            if (w <= 0 || h <= 0)
                return;

            var strokeColor = _owner.Color ?? Colors.Teal;
            var fillColor = strokeColor.WithAlpha(Math.Clamp(_owner.FillOpacity, 0f, 1f));

            float scale = MathF.Min(w, h) / 24f;
            float offsetX = (w - 24f * scale) * 0.5f;
            float offsetY = (h - 24f * scale) * 0.5f;

            canvas.SaveState();
            canvas.Antialias = true;
            canvas.Translate(offsetX, offsetY);
            canvas.Scale(scale, scale);
            canvas.StrokeColor = strokeColor;
            canvas.StrokeSize = _owner.StrokeWidth;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;
            canvas.FillColor = fillColor;

            DrawGlyph(canvas, _owner.Icon, strokeColor, fillColor);

            canvas.RestoreState();
        }

        private static void DrawGlyph(ICanvas canvas, DuotoneIconKind kind, Color stroke, Color fill)
        {
            switch (kind)
            {
                case DuotoneIconKind.Brand:
                    // Infinity Soundwave brand mark (∞ loops + central equalizer bars)
                    var infinityPath = new PathF();
                    infinityPath.MoveTo(12f, 12f);
                    infinityPath.CurveTo(9.4f, 7.6f, 6.4f, 6.6f, 4.2f, 8.2f);
                    infinityPath.CurveTo(2.0f, 9.8f, 2.0f, 14.2f, 4.2f, 15.8f);
                    infinityPath.CurveTo(6.4f, 17.4f, 9.4f, 16.4f, 12f, 12f);
                    infinityPath.CurveTo(14.6f, 7.6f, 17.6f, 6.6f, 19.8f, 8.2f);
                    infinityPath.CurveTo(22.0f, 9.8f, 22.0f, 14.2f, 19.8f, 15.8f);
                    infinityPath.CurveTo(17.6f, 17.4f, 14.6f, 16.4f, 12f, 12f);
                    canvas.DrawPath(infinityPath);
                    canvas.DrawLine(12f, 6.8f, 12f, 17.2f);
                    canvas.DrawLine(9.8f, 9.0f, 9.8f, 15.0f);
                    canvas.DrawLine(14.2f, 9.0f, 14.2f, 15.0f);
                    break;

                case DuotoneIconKind.MusicNote:
                    canvas.FillColor = fill;
                    canvas.FillCircle(6.5f, 17.8f, 3f);
                    canvas.FillCircle(18f, 15.8f, 3f);
                    var noteStem = new PathF();
                    noteStem.MoveTo(9.5f, 17.8f);
                    noteStem.LineTo(9.5f, 5.2f);
                    noteStem.LineTo(21f, 3.2f);
                    noteStem.LineTo(21f, 15.8f);
                    canvas.DrawPath(noteStem);
                    canvas.DrawCircle(6.5f, 17.8f, 3f);
                    canvas.DrawCircle(18f, 15.8f, 3f);
                    break;

                case DuotoneIconKind.Search:
                    canvas.FillCircle(10.8f, 10.8f, 6.8f);
                    canvas.DrawCircle(10.8f, 10.8f, 6.8f);
                    canvas.DrawLine(15.8f, 15.8f, 20.5f, 20.5f);
                    break;

                case DuotoneIconKind.Fingerprint:
                    canvas.FillCircle(12f, 12f, 9.2f);
                    // Outer radar/ridge arc
                    DrawArcPath(canvas, 12f, 12f, 7.6f, 205f, 345f);
                    // Middle ridge arc
                    DrawArcPath(canvas, 12f, 12.2f, 4.6f, 180f, 360f);
                    canvas.DrawLine(7.4f, 12.2f, 7.4f, 16.4f);
                    canvas.DrawLine(16.6f, 12.2f, 16.6f, 15.8f);
                    // Inner core ridge
                    canvas.DrawLine(12f, 10.8f, 12f, 18.6f);
                    break;

                case DuotoneIconKind.Folder:
                    var folder = BuildFolderPath();
                    canvas.FillPath(folder);
                    canvas.DrawPath(folder);
                    break;

                case DuotoneIconKind.FolderPlus:
                    var folderPlus = BuildFolderPath();
                    canvas.FillPath(folderPlus);
                    canvas.DrawPath(folderPlus);
                    canvas.DrawLine(12f, 10.8f, 12f, 16.2f);
                    canvas.DrawLine(9.3f, 13.5f, 14.7f, 13.5f);
                    break;

                case DuotoneIconKind.Refresh:
                    canvas.FillCircle(12f, 12f, 8.4f);
                    DrawArcPath(canvas, 12f, 12f, 7.8f, 35f, 325f);
                    var arrowR = new PathF();
                    arrowR.MoveTo(19.8f, 4.4f);
                    arrowR.LineTo(19.8f, 8.8f);
                    arrowR.LineTo(15.4f, 8.8f);
                    canvas.DrawPath(arrowR);
                    break;

                case DuotoneIconKind.Revert:
                    canvas.FillCircle(12f, 12f, 8.4f);
                    DrawArcPath(canvas, 12f, 12f, 7.8f, 215f, 505f);
                    var arrowL = new PathF();
                    arrowL.MoveTo(4.2f, 4.4f);
                    arrowL.LineTo(4.2f, 8.8f);
                    arrowL.LineTo(8.6f, 8.8f);
                    canvas.DrawPath(arrowL);
                    break;

                case DuotoneIconKind.Moon:
                    var moon = new PathF();
                    moon.MoveTo(13.2f, 3.3f);
                    moon.CurveTo(8.2f, 3.8f, 4.4f, 8.0f, 4.4f, 13.0f);
                    moon.CurveTo(4.4f, 17.9f, 8.4f, 21.4f, 13.3f, 20.9f);
                    moon.CurveTo(16.6f, 20.6f, 19.3f, 18.6f, 20.6f, 15.8f);
                    moon.CurveTo(15.4f, 16.2f, 11.4f, 12.1f, 12.1f, 6.8f);
                    moon.CurveTo(12.3f, 5.5f, 12.6f, 4.3f, 13.2f, 3.3f);
                    moon.Close();
                    canvas.FillPath(moon);
                    canvas.DrawPath(moon);
                    break;

                case DuotoneIconKind.Sun:
                    canvas.FillCircle(12f, 12f, 4.4f);
                    canvas.DrawCircle(12f, 12f, 4.4f);
                    for (int i = 0; i < 8; i++)
                    {
                        float angle = i * MathF.PI / 4f;
                        float x1 = 12f + MathF.Cos(angle) * 7.2f;
                        float y1 = 12f + MathF.Sin(angle) * 7.2f;
                        float x2 = 12f + MathF.Cos(angle) * 9.5f;
                        float y2 = 12f + MathF.Sin(angle) * 9.5f;
                        canvas.DrawLine(x1, y1, x2, y2);
                    }
                    break;

                case DuotoneIconKind.Key:
                    canvas.FillCircle(7.8f, 15.8f, 4.3f);
                    canvas.DrawCircle(7.8f, 15.8f, 4.3f);
                    canvas.DrawLine(11.0f, 12.6f, 20.2f, 3.4f);
                    canvas.DrawLine(16.5f, 7.1f, 19.2f, 9.8f);
                    canvas.DrawLine(13.8f, 9.8f, 16.0f, 12.0f);
                    break;

                case DuotoneIconKind.Settings:
                    canvas.FillCircle(12f, 12f, 7.2f);
                    canvas.DrawCircle(12f, 12f, 6.5f);
                    canvas.DrawCircle(12f, 12f, 2.7f);
                    for (int i = 0; i < 6; i++)
                    {
                        float angle = i * MathF.PI / 3f;
                        float x1 = 12f + MathF.Cos(angle) * 6.8f;
                        float y1 = 12f + MathF.Sin(angle) * 6.8f;
                        float x2 = 12f + MathF.Cos(angle) * 9.6f;
                        float y2 = 12f + MathF.Sin(angle) * 9.6f;
                        canvas.DrawLine(x1, y1, x2, y2);
                    }
                    break;

                case DuotoneIconKind.Chart:
                    canvas.FillRoundedRectangle(3.5f, 13f, 4f, 7.5f, 1.2f);
                    canvas.DrawRoundedRectangle(3.5f, 13f, 4f, 7.5f, 1.2f);
                    canvas.FillRoundedRectangle(10f, 8f, 4f, 12.5f, 1.2f);
                    canvas.DrawRoundedRectangle(10f, 8f, 4f, 12.5f, 1.2f);
                    canvas.FillRoundedRectangle(16.5f, 4f, 4f, 16.5f, 1.2f);
                    canvas.DrawRoundedRectangle(16.5f, 4f, 4f, 16.5f, 1.2f);
                    break;

                case DuotoneIconKind.Image:
                    canvas.FillRoundedRectangle(3.2f, 3.2f, 17.6f, 17.6f, 2.8f);
                    canvas.DrawRoundedRectangle(3.2f, 3.2f, 17.6f, 17.6f, 2.8f);
                    canvas.FillColor = stroke;
                    canvas.FillCircle(8.6f, 8.6f, 1.4f);
                    var mtn = new PathF();
                    mtn.MoveTo(5.2f, 18.8f);
                    mtn.LineTo(11.2f, 12.5f);
                    mtn.LineTo(14.6f, 15.6f);
                    mtn.LineTo(17.2f, 13.0f);
                    mtn.LineTo(20.4f, 16.6f);
                    canvas.DrawPath(mtn);
                    break;

                case DuotoneIconKind.Lyrics:
                    canvas.FillRoundedRectangle(3f, 4f, 11.5f, 15f, 2f);
                    canvas.DrawLine(4.6f, 7.2f, 12.8f, 7.2f);
                    canvas.DrawLine(4.6f, 11.4f, 12.8f, 11.4f);
                    canvas.DrawLine(4.6f, 15.6f, 9.8f, 15.6f);
                    var lyricNote = new PathF();
                    lyricNote.MoveTo(17.5f, 17.2f);
                    lyricNote.LineTo(17.5f, 8.6f);
                    lyricNote.LineTo(21.2f, 7.6f);
                    lyricNote.LineTo(21.2f, 14.5f);
                    canvas.DrawPath(lyricNote);
                    canvas.FillColor = fill;
                    canvas.FillCircle(15.7f, 17.6f, 1.9f);
                    canvas.DrawCircle(15.7f, 17.6f, 1.9f);
                    break;

                case DuotoneIconKind.Save:
                    var save = new PathF();
                    save.MoveTo(5f, 3.5f);
                    save.LineTo(16f, 3.5f);
                    save.LineTo(20.5f, 8f);
                    save.LineTo(20.5f, 19f);
                    save.LineTo(19f, 20.5f);
                    save.LineTo(5f, 20.5f);
                    save.LineTo(3.5f, 19f);
                    save.LineTo(3.5f, 5f);
                    save.Close();
                    canvas.FillPath(save);
                    canvas.DrawPath(save);
                    canvas.DrawRoundedRectangle(7.2f, 13.2f, 9.6f, 7.3f, 1f);
                    canvas.DrawRoundedRectangle(7.2f, 3.5f, 7.6f, 4.8f, 0.8f);
                    break;

                case DuotoneIconKind.Info:
                    canvas.FillCircle(12f, 12f, 9f);
                    canvas.DrawCircle(12f, 12f, 9f);
                    canvas.DrawLine(12f, 11.5f, 12f, 16.4f);
                    canvas.FillColor = stroke;
                    canvas.FillCircle(12f, 8.0f, 1.0f);
                    break;

                case DuotoneIconKind.Play:
                    var play = new PathF();
                    play.MoveTo(7.5f, 4.8f);
                    play.LineTo(19.6f, 12f);
                    play.LineTo(7.5f, 19.2f);
                    play.Close();
                    canvas.FillColor = stroke.WithAlpha(0.32f);
                    canvas.FillPath(play);
                    canvas.DrawPath(play);
                    break;

                case DuotoneIconKind.Pause:
                    canvas.FillRoundedRectangle(6.2f, 4.8f, 4f, 14.4f, 1.2f);
                    canvas.DrawRoundedRectangle(6.2f, 4.8f, 4f, 14.4f, 1.2f);
                    canvas.FillRoundedRectangle(13.8f, 4.8f, 4f, 14.4f, 1.2f);
                    canvas.DrawRoundedRectangle(13.8f, 4.8f, 4f, 14.4f, 1.2f);
                    break;

                case DuotoneIconKind.Disc:
                    canvas.FillCircle(12f, 12f, 9f);
                    canvas.DrawCircle(12f, 12f, 9f);
                    canvas.DrawCircle(12f, 12f, 2.8f);
                    break;

                case DuotoneIconKind.Check:
                    canvas.FillCircle(12f, 12f, 9f);
                    var chk = new PathF();
                    chk.MoveTo(7.2f, 12.2f);
                    chk.LineTo(10.6f, 15.6f);
                    chk.LineTo(17.2f, 8.8f);
                    canvas.DrawPath(chk);
                    break;

                case DuotoneIconKind.Alert:
                    canvas.FillCircle(12f, 12f, 9f);
                    canvas.DrawCircle(12f, 12f, 9f);
                    canvas.DrawLine(12f, 7.8f, 12f, 12.8f);
                    canvas.FillColor = stroke;
                    canvas.FillCircle(12f, 16.0f, 1.05f);
                    break;

                case DuotoneIconKind.Upload:
                    canvas.FillRoundedRectangle(3.5f, 15.2f, 17f, 5.4f, 1.8f);
                    canvas.DrawLine(12f, 15.5f, 12f, 4.2f);
                    var upHead = new PathF();
                    upHead.MoveTo(8f, 8.2f);
                    upHead.LineTo(12f, 4.2f);
                    upHead.LineTo(16f, 8.2f);
                    canvas.DrawPath(upHead);
                    var tray = new PathF();
                    tray.MoveTo(4f, 16.8f);
                    tray.LineTo(4f, 19.2f);
                    tray.LineTo(20f, 19.2f);
                    tray.LineTo(20f, 16.8f);
                    canvas.DrawPath(tray);
                    break;

                case DuotoneIconKind.Command:
                    canvas.FillRoundedRectangle(4f, 4f, 16f, 16f, 3f);
                    canvas.DrawRoundedRectangle(8.5f, 8.5f, 7f, 7f, 0.8f);
                    canvas.DrawCircle(6.5f, 6.5f, 2.1f);
                    canvas.DrawCircle(17.5f, 6.5f, 2.1f);
                    canvas.DrawCircle(6.5f, 17.5f, 2.1f);
                    canvas.DrawCircle(17.5f, 17.5f, 2.1f);
                    break;

                case DuotoneIconKind.Sort:
                    var up = new PathF();
                    up.MoveTo(7.5f, 9.2f);
                    up.LineTo(12f, 4.6f);
                    up.LineTo(16.5f, 9.2f);
                    up.Close();
                    canvas.FillPath(up);
                    canvas.DrawPath(up);
                    var dn = new PathF();
                    dn.MoveTo(7.5f, 14.8f);
                    dn.LineTo(12f, 19.4f);
                    dn.LineTo(16.5f, 14.8f);
                    dn.Close();
                    canvas.FillPath(dn);
                    canvas.DrawPath(dn);
                    break;

                case DuotoneIconKind.More:
                    canvas.FillCircle(12f, 5.5f, 1.7f);
                    canvas.DrawCircle(12f, 5.5f, 1.7f);
                    canvas.FillCircle(12f, 12f, 1.7f);
                    canvas.DrawCircle(12f, 12f, 1.7f);
                    canvas.FillCircle(12f, 18.5f, 1.7f);
                    canvas.DrawCircle(12f, 18.5f, 1.7f);
                    break;

                case DuotoneIconKind.Sparkles:
                    var star = new PathF();
                    star.MoveTo(12f, 3f);
                    star.LineTo(14.1f, 9.9f);
                    star.LineTo(21f, 12f);
                    star.LineTo(14.1f, 14.1f);
                    star.LineTo(12f, 21f);
                    star.LineTo(9.9f, 14.1f);
                    star.LineTo(3f, 12f);
                    star.LineTo(9.9f, 9.9f);
                    star.Close();
                    canvas.FillPath(star);
                    canvas.DrawPath(star);
                    break;

                case DuotoneIconKind.Clock:
                    canvas.FillCircle(12f, 12f, 8.8f);
                    canvas.DrawCircle(12f, 12f, 8.8f);
                    canvas.DrawLine(12f, 7.2f, 12f, 12.2f);
                    canvas.DrawLine(12f, 12.2f, 15.6f, 14.2f);
                    break;

                case DuotoneIconKind.Bolt:
                    var bolt = new PathF();
                    bolt.MoveTo(13.2f, 2.8f);
                    bolt.LineTo(5.2f, 13.4f);
                    bolt.LineTo(11.6f, 13.4f);
                    bolt.LineTo(10.8f, 21.2f);
                    bolt.LineTo(18.8f, 10.6f);
                    bolt.LineTo(12.4f, 10.6f);
                    bolt.Close();
                    canvas.FillPath(bolt);
                    canvas.DrawPath(bolt);
                    break;

                case DuotoneIconKind.Copy:
                    canvas.FillRoundedRectangle(8.5f, 8.5f, 11.5f, 11.5f, 2f);
                    canvas.DrawRoundedRectangle(8.5f, 8.5f, 11.5f, 11.5f, 2f);
                    var back = new PathF();
                    back.MoveTo(15.5f, 8.5f);
                    back.LineTo(15.5f, 5.5f);
                    back.LineTo(5.5f, 5.5f);
                    back.LineTo(5.5f, 15.5f);
                    back.LineTo(8.5f, 15.5f);
                    canvas.DrawPath(back);
                    break;

                case DuotoneIconKind.Paste:
                    canvas.FillRoundedRectangle(5f, 5.5f, 14f, 15f, 2f);
                    canvas.DrawRoundedRectangle(5f, 5.5f, 14f, 15f, 2f);
                    canvas.DrawRoundedRectangle(8.8f, 3.2f, 6.4f, 3.4f, 1.2f);
                    break;

                case DuotoneIconKind.Link:
                    canvas.FillRoundedRectangle(3.5f, 9f, 8.2f, 6f, 3f);
                    canvas.DrawRoundedRectangle(3.5f, 9f, 8.2f, 6f, 3f);
                    canvas.FillRoundedRectangle(12.3f, 9f, 8.2f, 6f, 3f);
                    canvas.DrawRoundedRectangle(12.3f, 9f, 8.2f, 6f, 3f);
                    canvas.DrawLine(9.2f, 12f, 14.8f, 12f);
                    break;

                case DuotoneIconKind.Eye:
                    var eye = new PathF();
                    eye.MoveTo(2.6f, 12f);
                    eye.QuadTo(12f, 4.4f, 21.4f, 12f);
                    eye.QuadTo(12f, 19.6f, 2.6f, 12f);
                    eye.Close();
                    canvas.FillPath(eye);
                    canvas.DrawPath(eye);
                    canvas.DrawCircle(12f, 12f, 2.8f);
                    break;

                case DuotoneIconKind.QuestionMark:
                    canvas.FillCircle(12f, 12f, 9f);
                    var q = new PathF();
                    q.MoveTo(9.1f, 9.0f);
                    q.CurveTo(9.1f, 6.0f, 15.1f, 6.0f, 15.1f, 9.2f);
                    q.CurveTo(15.1f, 11.4f, 12.0f, 11.6f, 12.0f, 14.2f);
                    canvas.DrawPath(q);
                    canvas.FillColor = stroke;
                    canvas.FillCircle(12.0f, 17.8f, 1.3f);
                    break;

                case DuotoneIconKind.Trash:
                    canvas.FillRoundedRectangle(6.0f, 6.6f, 12.0f, 13.8f, 1.8f);
                    canvas.DrawLine(4.2f, 6.6f, 19.8f, 6.6f);
                    canvas.DrawRoundedRectangle(9.2f, 3.6f, 5.6f, 3.0f, 1.2f);
                    canvas.DrawRoundedRectangle(6.0f, 6.6f, 12.0f, 13.8f, 1.8f);
                    canvas.DrawLine(10.0f, 10.4f, 10.0f, 16.8f);
                    canvas.DrawLine(14.0f, 10.4f, 14.0f, 16.8f);
                    break;

                case DuotoneIconKind.WaveLossless:
                    canvas.StrokeSize = 2.4f;
                    canvas.DrawLine(3.8f, 9.6f, 3.8f, 14.4f);
                    canvas.DrawLine(7.9f, 6.0f, 7.9f, 18.0f);
                    canvas.DrawLine(12.0f, 3.0f, 12.0f, 21.0f);
                    canvas.DrawLine(16.1f, 6.0f, 16.1f, 18.0f);
                    canvas.DrawLine(20.2f, 9.6f, 20.2f, 14.4f);
                    break;

                case DuotoneIconKind.WaveLossy:
                    canvas.StrokeSize = 2.4f;
                    canvas.DrawLine(6.0f, 8.8f, 6.0f, 15.2f);
                    canvas.DrawLine(12.0f, 6.2f, 12.0f, 17.8f);
                    canvas.DrawLine(18.0f, 8.8f, 18.0f, 15.2f);
                    break;

                case DuotoneIconKind.ArrowLeft:
                    canvas.DrawLine(19.0f, 12.0f, 5.2f, 12.0f);
                    canvas.DrawLine(11.4f, 5.8f, 5.2f, 12.0f);
                    canvas.DrawLine(11.4f, 18.2f, 5.2f, 12.0f);
                    break;

                case DuotoneIconKind.ThemeSystem:
                    canvas.DrawCircle(12f, 12f, 8.5f);
                    var half = new PathF();
                    half.MoveTo(12f, 3.5f);
                    for (int i = 0; i <= 16; i++)
                    {
                        float deg = -90f + (180f * i / 16f);
                        float rad = deg * MathF.PI / 180f;
                        half.LineTo(12f + MathF.Cos(rad) * 8.5f, 12f + MathF.Sin(rad) * 8.5f);
                    }
                    half.Close();
                    canvas.FillColor = stroke.WithAlpha(0.35f);
                    canvas.FillPath(half);
                    canvas.DrawLine(12f, 3.5f, 12f, 20.5f);
                    break;
            }
        }

        private static PathF BuildFolderPath()
        {
            var path = new PathF();
            path.MoveTo(3.2f, 6.2f);
            path.LineTo(8.4f, 6.2f);
            path.LineTo(10.5f, 8.4f);
            path.LineTo(20.8f, 8.4f);
            path.LineTo(20.8f, 18.6f);
            path.LineTo(3.2f, 18.6f);
            path.Close();
            return path;
        }

        private static void DrawArcPath(ICanvas canvas, float cx, float cy, float radius, float startDeg, float endDeg)
        {
            const int segments = 24;
            var path = new PathF();
            for (int i = 0; i <= segments; i++)
            {
                float t = (float)i / segments;
                float rad = (startDeg + (endDeg - startDeg) * t) * MathF.PI / 180f;
                float x = cx + MathF.Cos(rad) * radius;
                float y = cy + MathF.Sin(rad) * radius;
                if (i == 0) path.MoveTo(x, y);
                else path.LineTo(x, y);
            }
            canvas.DrawPath(path);
        }
    }
}
