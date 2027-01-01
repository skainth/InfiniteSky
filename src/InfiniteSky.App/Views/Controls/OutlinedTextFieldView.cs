namespace InfiniteSky.App.Views.Controls;

/// <summary>
/// Cross-platform native outlined text field with a permanently notched top-border label
/// and zero placeholder text inside the input box.
/// Maps to Google Material 3 TextInputLayout (OutlinedBox.Dense) on Android and WinUI 3 TextBox on Windows.
/// </summary>
public sealed class OutlinedTextFieldView : View
{
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(
            nameof(Text),
            typeof(string),
            typeof(OutlinedTextFieldView),
            defaultValue: string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly BindableProperty LabelProperty =
        BindableProperty.Create(
            nameof(Label),
            typeof(string),
            typeof(OutlinedTextFieldView),
            defaultValue: string.Empty);

    public static readonly BindableProperty IsModifiedProperty =
        BindableProperty.Create(
            nameof(IsModified),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty HasTrailingActionProperty =
        BindableProperty.Create(
            nameof(HasTrailingAction),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty FontSizeProperty =
        BindableProperty.Create(
            nameof(FontSize),
            typeof(double),
            typeof(OutlinedTextFieldView),
            defaultValue: 13.0);

    public static readonly BindableProperty IsBoldProperty =
        BindableProperty.Create(
            nameof(IsBold),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty IsMonospaceProperty =
        BindableProperty.Create(
            nameof(IsMonospace),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty IsNumericProperty =
        BindableProperty.Create(
            nameof(IsNumeric),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty MaxLengthProperty =
        BindableProperty.Create(
            nameof(MaxLength),
            typeof(int),
            typeof(OutlinedTextFieldView),
            defaultValue: 0);

    public static readonly BindableProperty HorizontalTextAlignmentProperty =
        BindableProperty.Create(
            nameof(HorizontalTextAlignment),
            typeof(TextAlignment),
            typeof(OutlinedTextFieldView),
            defaultValue: TextAlignment.Start);

    public static readonly BindableProperty IsCompactPaddingProperty =
        BindableProperty.Create(
            nameof(IsCompactPadding),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public static readonly BindableProperty IsLastFieldProperty =
        BindableProperty.Create(
            nameof(IsLastField),
            typeof(bool),
            typeof(OutlinedTextFieldView),
            defaultValue: false);

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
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

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public bool IsBold
    {
        get => (bool)GetValue(IsBoldProperty);
        set => SetValue(IsBoldProperty, value);
    }

    public bool IsMonospace
    {
        get => (bool)GetValue(IsMonospaceProperty);
        set => SetValue(IsMonospaceProperty, value);
    }

    public bool IsNumeric
    {
        get => (bool)GetValue(IsNumericProperty);
        set => SetValue(IsNumericProperty, value);
    }

    public int MaxLength
    {
        get => (int)GetValue(MaxLengthProperty);
        set => SetValue(MaxLengthProperty, value);
    }

    public TextAlignment HorizontalTextAlignment
    {
        get => (TextAlignment)GetValue(HorizontalTextAlignmentProperty);
        set => SetValue(HorizontalTextAlignmentProperty, value);
    }

    public bool IsCompactPadding
    {
        get => (bool)GetValue(IsCompactPaddingProperty);
        set => SetValue(IsCompactPaddingProperty, value);
    }

    public bool IsLastField
    {
        get => (bool)GetValue(IsLastFieldProperty);
        set => SetValue(IsLastFieldProperty, value);
    }
}
