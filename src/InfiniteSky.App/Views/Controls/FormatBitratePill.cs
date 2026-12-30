using InfiniteSky.App.Services;
using InfiniteSky.Core.Models;
using Microsoft.Maui.Controls.Shapes;

namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Dual-zone Split Hi-Res Cap (Mock 3) format and bitrate micro-pill with live theme reactivity.
/// Subscribes to theme changes in Loaded/Unloaded so CollectionView items update cleanly in place
/// without relying on one-shot IValueConverter evaluation.
/// </summary>
public sealed class FormatBitratePill : ContentView
{
    private static readonly Color DarkFlacCapBg = Color.FromArgb("#A78BFA");
    private static readonly Color DarkFlacCapFg = Color.FromArgb("#0F1020");
    private static readonly Color DarkFlacBitrateBg = Color.FromArgb("#1D1B32");
    private static readonly Color DarkFlacBitrateFg = Color.FromArgb("#EDE9FE");
    private static readonly Color DarkFlacBorder = DarkFlacCapBg.WithAlpha(0.55f);

    private static readonly Color DarkMp3CapBg = Color.FromArgb("#334155");
    private static readonly Color DarkMp3CapFg = Color.FromArgb("#F8FAFC");
    private static readonly Color DarkMp3BitrateBg = Color.FromArgb("#1B2335");
    private static readonly Color DarkMp3BitrateFg = Color.FromArgb("#CBD5E1");
    private static readonly Color DarkMp3Border = Color.FromArgb("#94A3B8").WithAlpha(0.45f);

    private static readonly Color LightFlacCapBg = Color.FromArgb("#6D28D9");
    private static readonly Color LightFlacCapFg = Color.FromArgb("#FFFFFF");
    private static readonly Color LightFlacBitrateBg = Color.FromArgb("#F5F3FF");
    private static readonly Color LightFlacBitrateFg = Color.FromArgb("#4C1D95");
    private static readonly Color LightFlacBorder = Color.FromArgb("#7C3AED").WithAlpha(0.45f);

    private static readonly Color LightMp3CapBg = Color.FromArgb("#475569");
    private static readonly Color LightMp3CapFg = Color.FromArgb("#FFFFFF");
    private static readonly Color LightMp3BitrateBg = Color.FromArgb("#F1F5F9");
    private static readonly Color LightMp3BitrateFg = Color.FromArgb("#334155");
    private static readonly Color LightMp3Border = Color.FromArgb("#64748B").WithAlpha(0.38f);

    public static readonly BindableProperty FormatProperty =
        BindableProperty.Create(
            nameof(Format),
            typeof(AudioFormat),
            typeof(FormatBitratePill),
            AudioFormat.Unknown,
            propertyChanged: OnDataPropertyChanged);

    public static readonly BindableProperty BitrateKbpsProperty =
        BindableProperty.Create(
            nameof(BitrateKbps),
            typeof(int),
            typeof(FormatBitratePill),
            0,
            propertyChanged: OnDataPropertyChanged);

    public AudioFormat Format
    {
        get => (AudioFormat)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    public int BitrateKbps
    {
        get => (int)GetValue(BitrateKbpsProperty);
        set => SetValue(BitrateKbpsProperty, value);
    }

    private readonly Border _outerBorder;
    private readonly Border _capBorder;
    private readonly DuotoneIcon _icon;
    private readonly Label _formatLabel;
    private readonly Border _bitrateBorder;
    private readonly Label _bitrateLabel;

    private bool _isThemeSubscribed;
    private bool _hasApplied;
    private AudioFormat _appliedFormat;
    private int _appliedBitrate;
    private bool _appliedIsDark;

    public FormatBitratePill()
    {
        VerticalOptions = LayoutOptions.Center;
        HorizontalOptions = LayoutOptions.Start;
        InputTransparent = true;

        _icon = new DuotoneIcon
        {
            Size = 11,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center,
            InputTransparent = true
        };

        _formatLabel = new Label
        {
            FontSize = 9.5,
            FontAttributes = FontAttributes.Bold,
            VerticalOptions = LayoutOptions.Center,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.NoWrap,
            InputTransparent = true
        };

        var capContent = new HorizontalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
            Children = { _icon, _formatLabel }
        };

        _capBorder = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4, 0, 4, 0) },
            Padding = new Thickness(5, 1.5),
            VerticalOptions = LayoutOptions.Fill,
            InputTransparent = true,
            Content = capContent
        };

        _bitrateLabel = new Label
        {
            FontSize = 9.5,
#if WINDOWS
            FontFamily = "Consolas",
#else
            FontFamily = "Monospace",
#endif
            Opacity = 1.0,
            VerticalOptions = LayoutOptions.Center,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.NoWrap,
            InputTransparent = true
        };

        _bitrateBorder = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0, 4, 0, 4) },
            Padding = new Thickness(5.5, 1.5),
            VerticalOptions = LayoutOptions.Fill,
            InputTransparent = true,
            Content = _bitrateLabel
        };

        var grid = new Grid
        {
            ColumnDefinitions =
            {
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            },
            ColumnSpacing = 0,
            RowSpacing = 0,
            InputTransparent = true
        };
        grid.Add(_capBorder, 0, 0);
        grid.Add(_bitrateBorder, 1, 0);

        _outerBorder = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(5) },
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Start,
            InputTransparent = true,
            Content = grid
        };

        Content = _outerBorder;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        UpdateVisuals();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (!_isThemeSubscribed)
        {
            AppThemeHelper.ThemePreferenceChanged += OnThemePreferenceChanged;
            if (Application.Current != null)
            {
                Application.Current.RequestedThemeChanged += OnRequestedThemeChanged;
            }
            _isThemeSubscribed = true;
        }

        UpdateVisuals();
    }

    private void OnUnloaded(object? sender, EventArgs e)
    {
        if (_isThemeSubscribed)
        {
            AppThemeHelper.ThemePreferenceChanged -= OnThemePreferenceChanged;
            if (Application.Current != null)
            {
                Application.Current.RequestedThemeChanged -= OnRequestedThemeChanged;
            }
            _isThemeSubscribed = false;
        }
    }

    private void OnThemePreferenceChanged(object? sender, AppThemePreference e)
    {
        MainThread.BeginInvokeOnMainThread(UpdateVisuals);
    }

    private void OnRequestedThemeChanged(object? sender, AppThemeChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(UpdateVisuals);
    }

    private static void OnDataPropertyChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is FormatBitratePill pill)
        {
            pill.UpdateVisuals();
        }
    }

    private void UpdateVisuals()
    {
        var format = Format;
        var bitrate = BitrateKbps;
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;

        if (_hasApplied &&
            _appliedFormat == format &&
            _appliedBitrate == bitrate &&
            _appliedIsDark == isDark)
        {
            return;
        }

        _hasApplied = true;
        _appliedFormat = format;
        _appliedBitrate = bitrate;
        _appliedIsDark = isDark;

        var isFlac = format == AudioFormat.Flac;
        _icon.Icon = isFlac ? DuotoneIconKind.WaveLossless : DuotoneIconKind.WaveLossy;
        _formatLabel.Text = format switch
        {
            AudioFormat.Flac => "FLAC",
            AudioFormat.Mp3 => "MP3",
            _ => "AUDIO"
        };
        _bitrateLabel.Text = $"{bitrate} kbps";

        Color outerBorder;
        Color capBg;
        Color capFg;
        Color bitrateBg;
        Color bitrateFg;

        if (isDark)
        {
            if (isFlac)
            {
                outerBorder = DarkFlacBorder;
                capBg = DarkFlacCapBg;
                capFg = DarkFlacCapFg;
                bitrateBg = DarkFlacBitrateBg;
                bitrateFg = DarkFlacBitrateFg;
            }
            else
            {
                outerBorder = DarkMp3Border;
                capBg = DarkMp3CapBg;
                capFg = DarkMp3CapFg;
                bitrateBg = DarkMp3BitrateBg;
                bitrateFg = DarkMp3BitrateFg;
            }
        }
        else
        {
            if (isFlac)
            {
                outerBorder = LightFlacBorder;
                capBg = LightFlacCapBg;
                capFg = LightFlacCapFg;
                bitrateBg = LightFlacBitrateBg;
                bitrateFg = LightFlacBitrateFg;
            }
            else
            {
                outerBorder = LightMp3Border;
                capBg = LightMp3CapBg;
                capFg = LightMp3CapFg;
                bitrateBg = LightMp3BitrateBg;
                bitrateFg = LightMp3BitrateFg;
            }
        }

        _outerBorder.Stroke = outerBorder;
        _capBorder.BackgroundColor = capBg;
        _icon.Color = capFg;
        _formatLabel.TextColor = capFg;
        _bitrateBorder.BackgroundColor = bitrateBg;
        _bitrateLabel.TextColor = bitrateFg;
    }
}
