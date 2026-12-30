using InfiniteSky.Core.Models;

namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Cross-platform forensic frequency spectrum roll-off chart (0–22 kHz) rendered via MAUI GraphicsView.
/// Displays the averaged dB spectrum curve, dashed cutoff marker, and shaded empty/upscaled zone
/// for Mock C across both Windows Desktop and Android Mobile.
/// </summary>
public sealed class SpectrumChartView : GraphicsView
{
    public static readonly BindableProperty SpectrumDbProperty =
        BindableProperty.Create(
            nameof(SpectrumDb),
            typeof(double[]),
            typeof(SpectrumChartView),
            Array.Empty<double>(),
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty CutoffKhzProperty =
        BindableProperty.Create(
            nameof(CutoffKhz),
            typeof(double),
            typeof(SpectrumChartView),
            0.0,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty NyquistKhzProperty =
        BindableProperty.Create(
            nameof(NyquistKhz),
            typeof(double),
            typeof(SpectrumChartView),
            22.05,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty QualityStatusProperty =
        BindableProperty.Create(
            nameof(QualityStatus),
            typeof(AudioQualityStatus),
            typeof(SpectrumChartView),
            AudioQualityStatus.Unknown,
            propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty IsCompactProperty =
        BindableProperty.Create(
            nameof(IsCompact),
            typeof(bool),
            typeof(SpectrumChartView),
            false,
            propertyChanged: OnVisualPropertyChanged);

    public double[] SpectrumDb
    {
        get => (double[])GetValue(SpectrumDbProperty);
        set => SetValue(SpectrumDbProperty, value);
    }

    public double CutoffKhz
    {
        get => (double)GetValue(CutoffKhzProperty);
        set => SetValue(CutoffKhzProperty, value);
    }

    public double NyquistKhz
    {
        get => (double)GetValue(NyquistKhzProperty);
        set => SetValue(NyquistKhzProperty, value);
    }

    public AudioQualityStatus QualityStatus
    {
        get => (AudioQualityStatus)GetValue(QualityStatusProperty);
        set => SetValue(QualityStatusProperty, value);
    }

    public bool IsCompact
    {
        get => (bool)GetValue(IsCompactProperty);
        set => SetValue(IsCompactProperty, value);
    }

    private readonly SpectrumDrawable _drawable;
    private bool _isThemeSubscribed;

    public SpectrumChartView()
    {
        _drawable = new SpectrumDrawable(this);
        Drawable = _drawable;
        HeightRequest = 126;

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
        if (bindable is SpectrumChartView view)
        {
            view.Invalidate();
        }
    }

    private sealed class SpectrumDrawable : IDrawable
    {
        private readonly SpectrumChartView _owner;

        public SpectrumDrawable(SpectrumChartView owner)
        {
            _owner = owner;
        }

        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            float w = dirtyRect.Width;
            float h = dirtyRect.Height;
            if (w < 40 || h < 40) return;

            bool isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            bool compact = _owner.IsCompact || w < 300;

            Color gridColor = isDark ? Color.FromArgb("#263143") : Color.FromArgb("#DCE3EE");
            Color mutedText = isDark ? Color.FromArgb("#93A3B8") : Color.FromArgb("#64748B");
            Color fgText = isDark ? Color.FromArgb("#E6EDF7") : Color.FromArgb("#0F172A");

            Color accent = _owner.QualityStatus switch
            {
                AudioQualityStatus.Pass => isDark ? Color.FromArgb("#22C55E") : Color.FromArgb("#16A34A"),
                AudioQualityStatus.Warn => isDark ? Color.FromArgb("#F59E0B") : Color.FromArgb("#D97706"),
                AudioQualityStatus.Fail => isDark ? Color.FromArgb("#EF4444") : Color.FromArgb("#DC2626"),
                _ => isDark ? Color.FromArgb("#14B8A6") : Color.FromArgb("#0D9488")
            };

            float padL = compact ? 28f : 34f;
            float padR = 10f;
            float padT = 14f;
            float padB = 18f;
            float plotW = w - padL - padR;
            float plotH = h - padT - padB;
            if (plotW <= 10 || plotH <= 10) return;

            canvas.SaveState();
            canvas.Antialias = true;

            // Horizontal dB grid lines
            canvas.StrokeColor = gridColor;
            canvas.StrokeSize = 1f;
            canvas.FontColor = mutedText;
            canvas.FontSize = 10f;

            int[] dbTicks = compact ? new[] { 0, -40, -80 } : new[] { 0, -20, -40, -60, -80 };
            foreach (var db in dbTicks)
            {
                float y = padT + (float)((-db) / 80.0) * plotH;
                canvas.DrawLine(padL, y, w - padR, y);
                canvas.DrawString(db.ToString(), 0, y - 6, padL - 4, 14, HorizontalAlignment.Right, VerticalAlignment.Center);
            }

            var curve = _owner.SpectrumDb;
            double maxKhz = 22.0;
            double cutoff = Math.Clamp(_owner.CutoffKhz, 0.0, maxKhz);
            float cutoffX = padL + (float)(cutoff / maxKhz) * plotW;

            // Shaded empty / upscaled zone above cutoff for FAIL / WARN
            if (_owner.QualityStatus is AudioQualityStatus.Fail or AudioQualityStatus.Warn && cutoff > 0)
            {
                canvas.FillColor = accent.WithAlpha(0.13f);
                canvas.FillRectangle(cutoffX, padT, (w - padR) - cutoffX, plotH);
            }

            // Spectrum curve & filled area
            if (curve is { Length: >= 2 })
            {
                var areaPath = new PathF();
                var linePath = new PathF();

                for (int i = 0; i < curve.Length; i++)
                {
                    float x = padL + (float)i / (curve.Length - 1) * plotW;
                    double clampedDb = Math.Clamp(curve[i], -80.0, 0.0);
                    float y = padT + (float)((-clampedDb) / 80.0) * plotH;

                    if (i == 0)
                    {
                        areaPath.MoveTo(x, padT + plotH);
                        areaPath.LineTo(x, y);
                        linePath.MoveTo(x, y);
                    }
                    else
                    {
                        areaPath.LineTo(x, y);
                        linePath.LineTo(x, y);
                    }
                }

                areaPath.LineTo(padL + plotW, padT + plotH);
                areaPath.Close();

                canvas.FillColor = accent.WithAlpha(0.18f);
                canvas.FillPath(areaPath);

                canvas.StrokeColor = accent;
                canvas.StrokeSize = 2f;
                canvas.DrawPath(linePath);
            }

            // Dashed vertical cutoff marker
            if (cutoff > 0)
            {
                canvas.SaveState();
                canvas.StrokeColor = accent;
                canvas.StrokeSize = 1.5f;
                canvas.StrokeDashPattern = new float[] { 4f, 3f };
                canvas.DrawLine(cutoffX, padT, cutoffX, padT + plotH);
                canvas.RestoreState();

                // Cutoff label
                canvas.FontColor = fgText;
                canvas.FontSize = 10f;
                string label = $"{cutoff:F1} kHz";
                float labelW = 48f;
                float lx = Math.Clamp(cutoffX - labelW / 2f, padL + 2f, w - padR - labelW);
                canvas.DrawString(label, lx, 0, labelW, padT, HorizontalAlignment.Center, VerticalAlignment.Center);
            }

            // X-axis kHz ticks
            canvas.FontColor = mutedText;
            canvas.FontSize = 10f;
            int[] xTicks = compact ? new[] { 0, 8, 16, 22 } : new[] { 0, 4, 8, 12, 16, 20, 22 };
            foreach (var khz in xTicks)
            {
                float x = padL + (float)(khz / maxKhz) * plotW;
                canvas.DrawString($"{khz}k", x - 14f, padT + plotH + 2f, 28f, padB - 2f, HorizontalAlignment.Center, VerticalAlignment.Center);
            }

            canvas.RestoreState();
        }
    }
}
