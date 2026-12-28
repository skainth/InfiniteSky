using InfiniteSky.App.Services;
using InfiniteSky.Core.Interfaces;
using InfiniteSky.Core.Models;
using Microsoft.Maui.Controls.Shapes;

namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Compact Option A top-bar button that cycles Light -> Dark -> System on tap,
/// displaying the active theme icon with a mini L / D / A corner badge.
/// </summary>
public sealed class ThemeCycleButton : ContentView
{
    public event EventHandler<string>? ThemeCycled;

    private readonly Border _buttonBorder;
    private readonly DuotoneIcon _icon;
    private readonly Border _badgeBorder;
    private readonly Label _badgeLabel;
    private bool _isSubscribed;

    public ThemeCycleButton()
    {
        WidthRequest = 34;
        HeightRequest = 34;
        VerticalOptions = LayoutOptions.Center;

        _icon = new DuotoneIcon
        {
            Size = 16,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        };

        _buttonBorder = new Border
        {
            WidthRequest = 34,
            HeightRequest = 34,
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(8) },
            Padding = 0,
            Content = _icon
        };

        _badgeLabel = new Label
        {
            FontSize = 8.5,
            FontFamily = "Monospace",
            FontAttributes = FontAttributes.Bold,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            InputTransparent = true
        };

        _badgeBorder = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(4) },
            Padding = new Thickness(3, 0.5),
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            TranslationX = 2,
            TranslationY = 2,
            InputTransparent = true,
            Content = _badgeLabel
        };

        var root = new Grid
        {
            WidthRequest = 34,
            HeightRequest = 34,
            Children = { _buttonBorder, _badgeBorder }
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        root.GestureRecognizers.Add(tap);

        Content = root;
        UpdateVisuals();
    }

    protected override void OnParentChanged()
    {
        base.OnParentChanged();
        if (Parent != null && !_isSubscribed)
        {
            AppThemeHelper.ThemePreferenceChanged += OnThemePreferenceChanged;
            if (Application.Current != null)
                Application.Current.RequestedThemeChanged += OnRequestedThemeChanged;
            _isSubscribed = true;
            UpdateVisuals();
        }
        else if (Parent == null && _isSubscribed)
        {
            AppThemeHelper.ThemePreferenceChanged -= OnThemePreferenceChanged;
            if (Application.Current != null)
                Application.Current.RequestedThemeChanged -= OnRequestedThemeChanged;
            _isSubscribed = false;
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

    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        var next = AppThemeHelper.CycleNext(AppThemeHelper.CurrentPreference);
        AppThemeHelper.Apply(next);
        UpdateVisuals();
        ThemeCycled?.Invoke(this, AppThemeHelper.GetToastLabel(next));

        try
        {
            var settingsService = Handler?.MauiContext?.Services.GetService<ISettingsService>();
            if (settingsService != null)
            {
                var settings = await settingsService.LoadAsync();
                settings.ThemePreference = next;
                await settingsService.SaveAsync(settings);
            }
        }
        catch
        {
            // Theme is already applied and cached in Preferences; ignore transient DB errors.
        }
    }

    private void UpdateVisuals()
    {
        var pref = AppThemeHelper.CurrentPreference;
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;

        _icon.Icon = pref switch
        {
            AppThemePreference.Light => DuotoneIconKind.Sun,
            AppThemePreference.Dark => DuotoneIconKind.Moon,
            _ => DuotoneIconKind.ThemeSystem
        };
        _icon.Color = isDark ? Color.FromArgb("#E6EDF7") : Color.FromArgb("#0F172A");

        _buttonBorder.BackgroundColor = isDark ? Color.FromArgb("#1C2432") : Color.FromArgb("#F1F5F9");
        _buttonBorder.Stroke = isDark ? Color.FromArgb("#263143") : Color.FromArgb("#D8E1EC");

        _badgeBorder.BackgroundColor = isDark ? Color.FromArgb("#14B8A6") : Color.FromArgb("#0D9488");
        _badgeLabel.TextColor = isDark ? Color.FromArgb("#042F2E") : Colors.White;
        _badgeLabel.Text = AppThemeHelper.GetBadgeLetter(pref);

        var desc = $"Switch theme ({pref}). Tap to cycle Light, Dark, or System.";
        SemanticProperties.SetDescription(this, desc);
        ToolTipProperties.SetText(this, desc);
    }
}
