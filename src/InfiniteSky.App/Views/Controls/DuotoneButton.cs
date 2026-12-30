using System.Windows.Input;
using Microsoft.Maui.Controls.Shapes;

namespace InfiniteSky.App.Views.Controls;

public enum DuotoneButtonVariant
{
    Secondary,
    Primary,
    SoftAccent,
    Ghost
}

/// <summary>
/// Cross-platform button pairing a Soft Duotone vector icon with an optional text label.
/// Renders identically on Android and Windows with theme-aware colors, disabled opacity,
/// and Command / Clicked support.
/// </summary>
public sealed class DuotoneButton : ContentView
{
    public static readonly BindableProperty IconProperty =
        BindableProperty.Create(nameof(Icon), typeof(DuotoneIconKind), typeof(DuotoneButton), DuotoneIconKind.None, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty IconSizeProperty =
        BindableProperty.Create(nameof(IconSize), typeof(double), typeof(DuotoneButton), 15.0, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(DuotoneButton), string.Empty, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty FontSizeProperty =
        BindableProperty.Create(nameof(FontSize), typeof(double), typeof(DuotoneButton), 12.0, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty FontAttributesProperty =
        BindableProperty.Create(nameof(FontAttributes), typeof(FontAttributes), typeof(DuotoneButton), FontAttributes.None, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty VariantProperty =
        BindableProperty.Create(nameof(Variant), typeof(DuotoneButtonVariant), typeof(DuotoneButton), DuotoneButtonVariant.Secondary, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty CornerRadiusProperty =
        BindableProperty.Create(nameof(CornerRadius), typeof(double), typeof(DuotoneButton), 6.0, propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty ButtonPaddingProperty =
        BindableProperty.Create(nameof(ButtonPadding), typeof(Thickness), typeof(DuotoneButton), new Thickness(10, 5), propertyChanged: OnAppearanceChanged);

    public static readonly BindableProperty CommandProperty =
        BindableProperty.Create(nameof(Command), typeof(ICommand), typeof(DuotoneButton));

    public static readonly BindableProperty CommandParameterProperty =
        BindableProperty.Create(nameof(CommandParameter), typeof(object), typeof(DuotoneButton));

    public DuotoneIconKind Icon
    {
        get => (DuotoneIconKind)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontAttributes FontAttributes
    {
        get => (FontAttributes)GetValue(FontAttributesProperty);
        set => SetValue(FontAttributesProperty, value);
    }

    public DuotoneButtonVariant Variant
    {
        get => (DuotoneButtonVariant)GetValue(VariantProperty);
        set => SetValue(VariantProperty, value);
    }

    public double CornerRadius
    {
        get => (double)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public Thickness ButtonPadding
    {
        get => (Thickness)GetValue(ButtonPaddingProperty);
        set => SetValue(ButtonPaddingProperty, value);
    }

    public ICommand? Command
    {
        get => (ICommand?)GetValue(CommandProperty);
        set => SetValue(CommandProperty, value);
    }

    public object? CommandParameter
    {
        get => GetValue(CommandParameterProperty);
        set => SetValue(CommandParameterProperty, value);
    }

    public event EventHandler? Clicked;

    private readonly Border _border;
    private readonly HorizontalStackLayout _stack;
    private readonly DuotoneIcon _iconView;
    private readonly Label _label;
    private bool _isThemeSubscribed;
    private double _appliedCornerRadius = -1;

    public DuotoneButton()
    {
        _iconView = new DuotoneIcon { Size = IconSize };
        _label = new Label
        {
            VerticalTextAlignment = TextAlignment.Center,
            HorizontalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            InputTransparent = true
        };

        _stack = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true,
            Children = { _iconView, _label }
        };

        _border = new Border
        {
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(CornerRadius) },
            Padding = ButtonPadding,
            Content = _stack
        };

        var tap = new TapGestureRecognizer();
        tap.Tapped += OnTapped;
        _border.GestureRecognizers.Add(tap);

        Content = _border;
        MinimumHeightRequest = 28;
        VerticalOptions = LayoutOptions.Center;

        PropertyChanged += OnSelfPropertyChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        ApplyAppearance();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (!_isThemeSubscribed && Application.Current != null)
        {
            Application.Current.RequestedThemeChanged += OnThemeChanged;
            _isThemeSubscribed = true;
        }
        ApplyAppearance();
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
        MainThread.BeginInvokeOnMainThread(ApplyAppearance);
    }

    private void OnSelfPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IsEnabled))
        {
            _border.Opacity = IsEnabled ? 1.0 : 0.42;
        }
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (!IsEnabled)
            return;

        Clicked?.Invoke(this, EventArgs.Empty);

        if (Command != null && Command.CanExecute(CommandParameter))
        {
            Command.Execute(CommandParameter);
        }
    }

    private static void OnAppearanceChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is DuotoneButton btn)
        {
            btn.ApplyAppearance();
        }
    }

    private void ApplyAppearance()
    {
        bool isDark = (Application.Current?.RequestedTheme ?? AppTheme.Light) == AppTheme.Dark;

        _iconView.Icon = Icon;
        _iconView.Size = IconSize;
        _iconView.IsVisible = Icon != DuotoneIconKind.None;

        bool hasText = !string.IsNullOrEmpty(Text);
        _label.Text = Text;
        _label.IsVisible = hasText;
        _label.FontSize = FontSize;
        _label.FontAttributes = FontAttributes == FontAttributes.None && Variant == DuotoneButtonVariant.Primary
            ? FontAttributes.Bold
            : FontAttributes;

        _stack.Spacing = (_iconView.IsVisible && hasText) ? 6 : 0;
        _border.Padding = ButtonPadding;
        if (Math.Abs(_appliedCornerRadius - CornerRadius) > 0.01)
        {
            _border.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(CornerRadius) };
            _appliedCornerRadius = CornerRadius;
        }
        _border.Opacity = IsEnabled ? 1.0 : 0.42;

        Color primary = isDark ? Color.FromArgb("#14B8A6") : Color.FromArgb("#0D9488");
        Color onPrimary = isDark ? Color.FromArgb("#042F2E") : Colors.White;
        Color surface = isDark ? Color.FromArgb("#1C2432") : Color.FromArgb("#F1F5F9");
        Color border = isDark ? Color.FromArgb("#263143") : Color.FromArgb("#D8E1EC");
        Color textPrimary = isDark ? Color.FromArgb("#E6EDF7") : Color.FromArgb("#0F172A");
        Color softAccentBg = isDark ? Color.FromArgb("#2414B8A6") : Color.FromArgb("#1C0D9488");
        Color softAccentBorder = isDark ? Color.FromArgb("#7314B8A6") : Color.FromArgb("#730D9488");

        switch (Variant)
        {
            case DuotoneButtonVariant.Primary:
                _border.BackgroundColor = primary;
                _border.Stroke = primary;
                _border.StrokeThickness = 1;
                _label.TextColor = onPrimary;
                _iconView.Color = onPrimary;
                break;

            case DuotoneButtonVariant.SoftAccent:
                _border.BackgroundColor = softAccentBg;
                _border.Stroke = softAccentBorder;
                _border.StrokeThickness = 1;
                _label.TextColor = primary;
                _iconView.Color = primary;
                break;

            case DuotoneButtonVariant.Ghost:
                _border.BackgroundColor = Colors.Transparent;
                _border.Stroke = Colors.Transparent;
                _border.StrokeThickness = 0;
                _label.TextColor = textPrimary;
                _iconView.Color = textPrimary;
                break;

            default: // Secondary
                _border.BackgroundColor = surface;
                _border.Stroke = border;
                _border.StrokeThickness = 1;
                _label.TextColor = textPrimary;
                _iconView.Color = textPrimary;
                break;
        }
    }
}
