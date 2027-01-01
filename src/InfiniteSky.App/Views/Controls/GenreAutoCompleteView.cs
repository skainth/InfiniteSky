namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Cross-platform native editable autocomplete input for multi-value genre tags.
/// Maps to WinUI 3 AutoSuggestBox on Windows and AndroidX AppCompatMultiAutoCompleteTextView on Android.
/// </summary>
public sealed class GenreAutoCompleteView : View
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(
            nameof(Text),
            typeof(string),
            typeof(GenreAutoCompleteView),
            defaultValue: string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly BindableProperty SuggestionsProperty =
        BindableProperty.Create(
            nameof(Suggestions),
            typeof(IReadOnlyList<string>),
            typeof(GenreAutoCompleteView),
            defaultValue: null);

    public static readonly BindableProperty LabelProperty =
        BindableProperty.Create(
            nameof(Label),
            typeof(string),
            typeof(GenreAutoCompleteView),
            defaultValue: string.Empty);

    public static readonly BindableProperty UseOutlinedBoxProperty =
        BindableProperty.Create(
            nameof(UseOutlinedBox),
            typeof(bool),
            typeof(GenreAutoCompleteView),
            defaultValue: false);

    public static readonly BindableProperty IsModifiedProperty =
        BindableProperty.Create(
            nameof(IsModified),
            typeof(bool),
            typeof(GenreAutoCompleteView),
            defaultValue: false);

    public static readonly BindableProperty HasTrailingActionProperty =
        BindableProperty.Create(
            nameof(HasTrailingAction),
            typeof(bool),
            typeof(GenreAutoCompleteView),
            defaultValue: false);

    public static readonly BindableProperty PlaceholderProperty =
        BindableProperty.Create(
            nameof(Placeholder),
            typeof(string),
            typeof(GenreAutoCompleteView),
            defaultValue: string.Empty);

    public static readonly BindableProperty IsCompactBorderlessProperty =
        BindableProperty.Create(
            nameof(IsCompactBorderless),
            typeof(bool),
            typeof(GenreAutoCompleteView),
            defaultValue: false);

    public static readonly BindableProperty FontSizeProperty =
        BindableProperty.Create(
            nameof(FontSize),
            typeof(double),
            typeof(GenreAutoCompleteView),
            defaultValue: 12.5);

    public static readonly BindableProperty TextColorProperty =
        BindableProperty.Create(
            nameof(TextColor),
            typeof(Color),
            typeof(GenreAutoCompleteView),
            defaultValue: null);

    public static readonly BindableProperty PlaceholderColorProperty =
        BindableProperty.Create(
            nameof(PlaceholderColor),
            typeof(Color),
            typeof(GenreAutoCompleteView),
            defaultValue: null);

    public static readonly BindableProperty InputBackgroundColorProperty =
        BindableProperty.Create(
            nameof(InputBackgroundColor),
            typeof(Color),
            typeof(GenreAutoCompleteView),
            defaultValue: null);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public IReadOnlyList<string>? Suggestions
    {
        get => (IReadOnlyList<string>?)GetValue(SuggestionsProperty);
        set => SetValue(SuggestionsProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    public bool UseOutlinedBox
    {
        get => (bool)GetValue(UseOutlinedBoxProperty);
        set => SetValue(UseOutlinedBoxProperty, value);
    }

    public bool IsModified
    {
        get => (bool)GetValue(IsModifiedProperty);
        set => SetValue(IsModifiedProperty, value);
    }

    public bool HasTrailingAction
    {
        get => (bool)GetValue(HasTrailingActionProperty);
        set => SetValue(HasTrailingActionProperty, value);
    }

    public string Placeholder
    {
        get => (string)GetValue(PlaceholderProperty);
        set => SetValue(PlaceholderProperty, value);
    }

    public bool IsCompactBorderless
    {
        get => (bool)GetValue(IsCompactBorderlessProperty);
        set => SetValue(IsCompactBorderlessProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public Color? TextColor
    {
        get => (Color?)GetValue(TextColorProperty);
        set => SetValue(TextColorProperty, value);
    }

    public Color? PlaceholderColor
    {
        get => (Color?)GetValue(PlaceholderColorProperty);
        set => SetValue(PlaceholderColorProperty, value);
    }

    public Color? InputBackgroundColor
    {
        get => (Color?)GetValue(InputBackgroundColorProperty);
        set => SetValue(InputBackgroundColorProperty, value);
    }
}
