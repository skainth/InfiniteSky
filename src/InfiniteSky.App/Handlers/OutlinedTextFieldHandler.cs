using InfiniteSky.App.Services;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Models;
using Microsoft.Maui.Handlers;

#if WINDOWS
using Microsoft.UI.Text;
using Microsoft.UI.Xaml.Controls;
using WinFontFamily = Microsoft.UI.Xaml.Media.FontFamily;
using WinSolidColorBrush = Microsoft.UI.Xaml.Media.SolidColorBrush;
using PlatformView = Microsoft.UI.Xaml.Controls.TextBox;
#elif ANDROID
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using Google.Android.Material.TextField;
using AColor = Android.Graphics.Color;
using AView = Android.Views.View;
using PlatformView = Google.Android.Material.TextField.TextInputLayout;
#else
using PlatformView = System.Object;
#endif

namespace InfiniteSky.App.Handlers;

public sealed class OutlinedTextFieldHandler : ViewHandler<OutlinedTextFieldView, PlatformView>
{
    public static readonly IPropertyMapper<OutlinedTextFieldView, OutlinedTextFieldHandler> Mapper =
        new PropertyMapper<OutlinedTextFieldView, OutlinedTextFieldHandler>(ViewHandler.ViewMapper)
        {
            [nameof(OutlinedTextFieldView.Text)] = MapText,
            [nameof(OutlinedTextFieldView.Label)] = MapLabel,
            [nameof(OutlinedTextFieldView.IsModified)] = MapVisualState,
            [nameof(OutlinedTextFieldView.HasTrailingAction)] = MapPaddingAndState,
            [nameof(OutlinedTextFieldView.IsCompactPadding)] = MapPaddingAndState,
            [nameof(OutlinedTextFieldView.FontSize)] = MapFontSize,
            [nameof(OutlinedTextFieldView.IsBold)] = MapTypography,
            [nameof(OutlinedTextFieldView.IsMonospace)] = MapTypography,
            [nameof(OutlinedTextFieldView.IsNumeric)] = MapInputOptions,
            [nameof(OutlinedTextFieldView.MaxLength)] = MapInputOptions,
            [nameof(OutlinedTextFieldView.HorizontalTextAlignment)] = MapInputOptions,
            [nameof(OutlinedTextFieldView.IsLastField)] = MapInputOptions
        };

#if WINDOWS
    private bool _isUpdatingText;
#elif ANDROID
    private bool _isUpdatingText;
    private TextInputEditText? _editText;
#endif

    public OutlinedTextFieldHandler() : base(Mapper)
    {
    }

    protected override PlatformView CreatePlatformView()
    {
#if WINDOWS
        return new TextBox
        {
            PlaceholderText = string.Empty,
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center
        };
#elif ANDROID
        var layout = AndroidOutlinedBoxStyler.CreateLayout(Context);
        // Must use layout.Context (not base Context) so TextInputEditText inherits materialThemeOverlay metrics.
        _editText = new TextInputEditText(layout.Context ?? Context)
        {
            Hint = null
        };
        _editText.SetSingleLine(true);
        _editText.SetMinHeight(0);
        _editText.SetMinimumHeight(0);
        _editText.SetIncludeFontPadding(false);

        layout.AddView(
            _editText,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        AndroidOutlinedBoxStyler.ApplyEditTextPadding(_editText, Context, isCompact: false, extraRightDp: 0);
        AndroidOutlinedBoxStyler.ApplyThemeAndState(layout, _editText, isModified: false);
        return layout;
#else
        return new object();
#endif
    }

    protected override void ConnectHandler(PlatformView platformView)
    {
        base.ConnectHandler(platformView);
#if WINDOWS
        platformView.TextChanged += OnWinTextChanged;
#elif ANDROID
        if (_editText != null)
        {
            _editText.TextChanged += OnAndroidTextChanged;
            _editText.FocusChange += OnAndroidFocusChange;
            _editText.EditorAction += OnAndroidEditorAction;
        }
        if (Application.Current != null)
            Application.Current.RequestedThemeChanged += OnAndroidAppThemeChanged;
        AppThemeHelper.ThemePreferenceChanged += OnAndroidThemePreferenceChanged;
#endif
    }

    protected override void DisconnectHandler(PlatformView platformView)
    {
#if WINDOWS
        platformView.TextChanged -= OnWinTextChanged;
#elif ANDROID
        if (_editText != null)
        {
            _editText.TextChanged -= OnAndroidTextChanged;
            _editText.FocusChange -= OnAndroidFocusChange;
            _editText.EditorAction -= OnAndroidEditorAction;
        }
        if (Application.Current != null)
            Application.Current.RequestedThemeChanged -= OnAndroidAppThemeChanged;
        AppThemeHelper.ThemePreferenceChanged -= OnAndroidThemePreferenceChanged;
        _editText = null;
#endif
        base.DisconnectHandler(platformView);
    }

#if ANDROID
    public override Microsoft.Maui.Graphics.Size GetDesiredSize(double widthConstraint, double heightConstraint)
        => AndroidOutlinedBoxStyler.MeasureDesiredSize(PlatformView, Context, widthConstraint, heightConstraint);

    public override void PlatformArrange(Microsoft.Maui.Graphics.Rect rect)
    {
        AndroidOutlinedBoxStyler.EnsureMeasuredForArrange(PlatformView, Context, rect);
        base.PlatformArrange(rect);
    }
#endif

    private static void MapText(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if WINDOWS
        if (handler._isUpdatingText) return;
        var target = view.Text ?? string.Empty;
        if (!string.Equals(handler.PlatformView.Text, target, StringComparison.Ordinal))
        {
            handler._isUpdatingText = true;
            try { handler.PlatformView.Text = target; }
            finally { handler._isUpdatingText = false; }
        }
#elif ANDROID
        if (handler._isUpdatingText || handler._editText == null) return;
        var target = view.Text ?? string.Empty;
        if (!string.Equals(handler._editText.Text, target, StringComparison.Ordinal))
        {
            handler._isUpdatingText = true;
            try
            {
                handler._editText.Text = target;
                handler._editText.SetSelection(target.Length);
            }
            finally
            {
                handler._isUpdatingText = false;
            }
        }
#endif
    }

    private static void MapLabel(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if WINDOWS
        handler.PlatformView.Header = view.Label ?? string.Empty;
        handler.PlatformView.PlaceholderText = string.Empty;
#elif ANDROID
        handler.PlatformView.Hint = view.Label ?? string.Empty;
        handler.PlatformView.PlaceholderText = null;
        if (handler._editText != null)
            handler._editText.Hint = null;
#endif
    }

    private static void MapVisualState(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if WINDOWS
        if (view.IsModified)
        {
            var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
            var accent = isDark
                ? Windows.UI.Color.FromArgb(0xFF, 0x14, 0xB8, 0xA6)
                : Windows.UI.Color.FromArgb(0xFF, 0x0D, 0x94, 0x88);
            handler.PlatformView.BorderBrush = new WinSolidColorBrush(accent);
        }
        else
        {
            handler.PlatformView.ClearValue(Control.BorderBrushProperty);
        }
#elif ANDROID
        if (handler._editText != null)
        {
            AndroidOutlinedBoxStyler.ApplyThemeAndState(handler.PlatformView, handler._editText, view.IsModified);
        }
#endif
    }

    private static void MapPaddingAndState(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if ANDROID
        if (handler._editText != null)
        {
            var extraRightDp = view.HasTrailingAction ? 28 : 0;
            AndroidOutlinedBoxStyler.ApplyEditTextPadding(handler._editText, handler.Context, view.IsCompactPadding, extraRightDp);
            AndroidOutlinedBoxStyler.ApplyThemeAndState(handler.PlatformView, handler._editText, view.IsModified);
        }
#endif
    }

    private static void MapFontSize(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
        if (view.FontSize <= 0) return;
#if WINDOWS
        handler.PlatformView.FontSize = view.FontSize;
#elif ANDROID
        handler._editText?.SetTextSize(ComplexUnitType.Sp, (float)view.FontSize);
#endif
    }

    private static void MapTypography(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if WINDOWS
        handler.PlatformView.FontWeight = view.IsBold ? Microsoft.UI.Text.FontWeights.SemiBold : Microsoft.UI.Text.FontWeights.Normal;
        if (view.IsMonospace)
            handler.PlatformView.FontFamily = new WinFontFamily("Cascadia Mono, Consolas, monospace");
#elif ANDROID
        if (handler._editText == null) return;
        var baseTf = view.IsMonospace ? Typeface.Monospace : Typeface.Default;
        var style = view.IsBold ? TypefaceStyle.Bold : TypefaceStyle.Normal;
        handler._editText.Typeface = Typeface.Create(baseTf, style);
#endif
    }

    private static void MapInputOptions(OutlinedTextFieldHandler handler, OutlinedTextFieldView view)
    {
#if WINDOWS
        handler.PlatformView.MaxLength = view.MaxLength > 0 ? view.MaxLength : 0;
        handler.PlatformView.TextAlignment = view.HorizontalTextAlignment == TextAlignment.Center
            ? Microsoft.UI.Xaml.TextAlignment.Center
            : Microsoft.UI.Xaml.TextAlignment.Left;
#elif ANDROID
        if (handler._editText == null) return;

        handler._editText.InputType = view.IsNumeric
            ? InputTypes.ClassNumber
            : (InputTypes.ClassText | InputTypes.TextFlagCapSentences);

        handler._editText.ImeOptions = view.IsLastField ? ImeAction.Done : ImeAction.Next;

        handler._editText.Gravity =
            (view.HorizontalTextAlignment == Microsoft.Maui.TextAlignment.Center ? GravityFlags.CenterHorizontal : GravityFlags.Start)
            | GravityFlags.CenterVertical;

        handler._editText.SetFilters(view.MaxLength > 0
            ? new IInputFilter[] { new InputFilterLengthFilter(view.MaxLength) }
            : Array.Empty<IInputFilter>());
#endif
    }

#if WINDOWS
    private void OnWinTextChanged(object sender, Microsoft.UI.Xaml.Controls.TextChangedEventArgs e)
    {
        if (_isUpdatingText || VirtualView == null) return;
        var current = PlatformView.Text ?? string.Empty;
        if (!string.Equals(VirtualView.Text, current, StringComparison.Ordinal))
        {
            _isUpdatingText = true;
            try { VirtualView.Text = current; }
            finally { _isUpdatingText = false; }
        }
    }
#elif ANDROID
    private void OnAndroidTextChanged(object? sender, Android.Text.TextChangedEventArgs e)
    {
        if (_isUpdatingText || _editText == null || VirtualView == null) return;
        var current = _editText.Text ?? string.Empty;
        if (!string.Equals(VirtualView.Text, current, StringComparison.Ordinal))
        {
            _isUpdatingText = true;
            try { VirtualView.Text = current; }
            finally { _isUpdatingText = false; }
        }
    }

    private void OnAndroidFocusChange(object? sender, AView.FocusChangeEventArgs e)
    {
        if (_editText == null) return;
        AndroidOutlinedBoxStyler.ApplyThemeAndState(PlatformView, _editText, VirtualView?.IsModified == true);
    }

    private void OnAndroidEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        if (_editText == null)
        {
            e.Handled = false;
            return;
        }

        if (e.ActionId is ImeAction.Done or ImeAction.Unspecified)
        {
            _editText.ClearFocus();
            if (Context.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
            {
                imm.HideSoftInputFromWindow(_editText.WindowToken, HideSoftInputFlags.None);
            }
            e.Handled = true;
            return;
        }

        e.Handled = false;
    }

    private void OnAndroidAppThemeChanged(object? sender, AppThemeChangedEventArgs e)
        => RefreshAndroidTheme();

    private void OnAndroidThemePreferenceChanged(object? sender, AppThemePreference e)
        => RefreshAndroidTheme();

    private void RefreshAndroidTheme()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_editText != null)
            {
                AndroidOutlinedBoxStyler.ApplyThemeAndState(PlatformView, _editText, VirtualView?.IsModified == true);
            }
        });
    }
#endif
}

#if ANDROID
/// <summary>
/// Shared Material 3 Outlined TextInputLayout builder and live theme/dirty-state styler for Android Editor fields.
/// Guarantees permanently notched top-border labels with zero placeholder text inside the input box.
/// </summary>
internal static class AndroidOutlinedBoxStyler
{
    public static TextInputLayout CreateLayout(Context baseContext)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var themeRes = isDark ? Resource.Style.Theme_Material3_Dark : Resource.Style.Theme_Material3_Light;
        var themedContext = new ContextThemeWrapper(baseContext, themeRes);

        var layout = new TextInputLayout(themedContext, null, Resource.Attribute.textInputOutlinedDenseStyle)
        {
            BoxBackgroundMode = TextInputLayout.BoxBackgroundOutline,
            HintEnabled = true,
            HintAnimationEnabled = false,
            ExpandedHintEnabled = false, // Label stays permanently notched even when empty & unfocused.
            PlaceholderText = null,
            EndIconMode = TextInputLayout.EndIconNone
        };

        float radiusPx = DpToPx(baseContext, 8f);
        layout.SetBoxCornerRadii(radiusPx, radiusPx, radiusPx, radiusPx);
        layout.BoxStrokeWidth = DpToPx(baseContext, 1f);
        layout.BoxStrokeWidthFocused = DpToPx(baseContext, 2f);
        layout.LayoutParameters = new ViewGroup.LayoutParams(
            ViewGroup.LayoutParams.MatchParent,
            ViewGroup.LayoutParams.WrapContent);

        return layout;
    }

    public static void ApplyEditTextPadding(EditText editText, Context context, bool isCompact, int extraRightDp)
    {
        int hPad = DpToPx(context, isCompact ? 5f : 11f);
        int vPad = DpToPx(context, 9f);
        int rPad = hPad + (extraRightDp > 0 ? DpToPx(context, extraRightDp) : 0);
        editText.SetPadding(hPad, vPad, rPad, vPad);
    }

    public static void ApplyThemeAndState(TextInputLayout layout, EditText editText, bool isModified)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;

        var primary = isDark ? AColor.Rgb(0x14, 0xB8, 0xA6) : AColor.Rgb(0x0D, 0x94, 0x88);
        var outline = isDark ? AColor.Rgb(0x3C, 0x4D, 0x66) : AColor.Rgb(0xA6, 0xB6, 0xC9);
        var textPrimary = isDark ? AColor.Rgb(0xE6, 0xED, 0xF7) : AColor.Rgb(0x0F, 0x17, 0x2A);
        var textSec = isDark ? AColor.Rgb(0x93, 0xA3, 0xB8) : AColor.Rgb(0x47, 0x55, 0x69);

        var boxBgRest = isDark ? AColor.Rgb(0x10, 0x16, 0x20) : AColor.Rgb(0xFA, 0xFB, 0xFD);
        var boxBgFocus = isDark ? AColor.Rgb(0x0B, 0x10, 0x18) : AColor.White;
        var boxBgDirty = isDark ? AColor.Rgb(0x15, 0x26, 0x2A) : AColor.Rgb(0xEB, 0xF7, 0xF5);

        var boxBg = editText.HasFocus
            ? boxBgFocus
            : (isModified ? boxBgDirty : boxBgRest);

        layout.BoxBackgroundColor = boxBg.ToArgb();

        var strokeStates = new ColorStateList(
            new int[][]
            {
                new[] { global::Android.Resource.Attribute.StateFocused },
                new[] { -global::Android.Resource.Attribute.StateEnabled },
                Array.Empty<int>()
            },
            new int[]
            {
                primary.ToArgb(),
                outline.ToArgb(),
                (isModified ? primary : outline).ToArgb()
            });

        layout.SetBoxStrokeColorStateList(strokeStates);
        layout.BoxStrokeColor = primary.ToArgb();

        var defaultLabelColor = isModified ? primary : textSec;
        layout.DefaultHintTextColor = ColorStateList.ValueOf(defaultLabelColor);
        layout.HintTextColor = ColorStateList.ValueOf(primary);

        editText.SetTextColor(textPrimary);
        editText.SetHighlightColor(AColor.Argb(isDark ? 0x44 : 0x30, primary.R, primary.G, primary.B));
        editText.Hint = null;
        layout.PlaceholderText = null;
    }

    public static int DpToPx(Context context, float dp)
    {
        var metrics = context.Resources?.DisplayMetrics;
        return metrics == null ? (int)dp : (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, dp, metrics);
    }

    public static Microsoft.Maui.Graphics.Size MeasureDesiredSize(TextInputLayout? platformView, Context? context, double widthConstraint, double heightConstraint)
    {
        if (platformView == null || context == null)
            return Microsoft.Maui.Graphics.Size.Zero;

        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        if (density <= 0f) density = 1f;

        bool hasFiniteWidth = !double.IsInfinity(widthConstraint) && !double.IsNaN(widthConstraint) && widthConstraint > 0;
        int widthSpec = hasFiniteWidth
            ? AView.MeasureSpec.MakeMeasureSpec((int)Math.Ceiling(widthConstraint * density), MeasureSpecMode.Exactly)
            : AView.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);

        bool hasFiniteHeight = !double.IsInfinity(heightConstraint) && !double.IsNaN(heightConstraint) && heightConstraint > 0;
        int heightSpec = hasFiniteHeight
            ? AView.MeasureSpec.MakeMeasureSpec((int)Math.Ceiling(heightConstraint * density), MeasureSpecMode.AtMost)
            : AView.MeasureSpec.MakeMeasureSpec(0, MeasureSpecMode.Unspecified);

        platformView.Measure(widthSpec, heightSpec);

        double measuredWidth = hasFiniteWidth ? widthConstraint : platformView.MeasuredWidth / density;
        double measuredHeight = platformView.MeasuredHeight / density;
        return new Microsoft.Maui.Graphics.Size(measuredWidth, measuredHeight);
    }

    public static void EnsureMeasuredForArrange(TextInputLayout? platformView, Context? context, Microsoft.Maui.Graphics.Rect rect)
    {
        if (platformView == null || context == null || rect.Width <= 0 || rect.Height <= 0)
            return;

        var density = context.Resources?.DisplayMetrics?.Density ?? 1f;
        if (density <= 0f) density = 1f;

        int widthPx = (int)Math.Round(rect.Width * density);
        int heightPx = (int)Math.Round(rect.Height * density);
        if (platformView.MeasuredWidth != widthPx || platformView.MeasuredHeight != heightPx)
        {
            platformView.Measure(
                AView.MeasureSpec.MakeMeasureSpec(widthPx, MeasureSpecMode.Exactly),
                AView.MeasureSpec.MakeMeasureSpec(heightPx, MeasureSpecMode.Exactly));
        }
    }
}
#endif
