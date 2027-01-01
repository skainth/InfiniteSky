using InfiniteSky.App.Services;
using InfiniteSky.App.Views.Controls;
using InfiniteSky.Core.Models;
using InfiniteSky.Core.Services.Tagging;
using Microsoft.Maui.Handlers;

#if WINDOWS
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using PlatformView = Microsoft.UI.Xaml.Controls.AutoSuggestBox;
#elif ANDROID
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.InputMethods;
using Android.Widget;
using AndroidX.AppCompat.Widget;
using Google.Android.Material.TextField;
using Java.Lang;
using Microsoft.Maui.Platform;
using AColor = Android.Graphics.Color;
using AMotionEventActions = Android.Views.MotionEventActions;
using AView = Android.Views.View;
using PlatformView = Google.Android.Material.TextField.TextInputLayout;
#else
using PlatformView = System.Object;
#endif

namespace InfiniteSky.App.Handlers;

public sealed class GenreAutoCompleteHandler : ViewHandler<GenreAutoCompleteView, PlatformView>
{
    private const int MaxDropdownResults = 40;

    public static readonly IPropertyMapper<GenreAutoCompleteView, GenreAutoCompleteHandler> Mapper =
        new PropertyMapper<GenreAutoCompleteView, GenreAutoCompleteHandler>(ViewHandler.ViewMapper)
        {
            [nameof(GenreAutoCompleteView.Text)] = MapText,
            [nameof(GenreAutoCompleteView.Suggestions)] = MapSuggestions,
            [nameof(GenreAutoCompleteView.Label)] = MapLabel,
            [nameof(GenreAutoCompleteView.UseOutlinedBox)] = MapOutlinedState,
            [nameof(GenreAutoCompleteView.IsModified)] = MapOutlinedState,
            [nameof(GenreAutoCompleteView.HasTrailingAction)] = MapOutlinedState,
            [nameof(GenreAutoCompleteView.Placeholder)] = MapPlaceholder,
            [nameof(GenreAutoCompleteView.IsCompactBorderless)] = MapIsCompactBorderless,
            [nameof(GenreAutoCompleteView.FontSize)] = MapFontSize,
            [nameof(GenreAutoCompleteView.TextColor)] = MapTextColor,
            [nameof(GenreAutoCompleteView.PlaceholderColor)] = MapPlaceholderColor,
            [nameof(GenreAutoCompleteView.InputBackgroundColor)] = MapInputBackgroundColor
        };

#if WINDOWS
    private bool _isUpdatingText;
#elif ANDROID
    private bool _isUpdatingText;
    private GenreMultiAutoCompleteTextView? _editText;
    private GenreFilterAdapter? _adapter;
    private ChevronDownDrawable? _chevronDrawable;
#endif

    public GenreAutoCompleteHandler() : base(Mapper)
    {
    }

    protected override PlatformView CreatePlatformView()
    {
#if WINDOWS
        var box = new AutoSuggestBox
        {
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Center,
            UpdateTextOnSelect = false,
            QueryIcon = new FontIcon
            {
                Glyph = "\uE70D",
                FontSize = 11
            }
        };
        ApplyWinUiListHighlightResources(box);
        return box;
#elif ANDROID
        var layout = AndroidOutlinedBoxStyler.CreateLayout(Context);
        layout.Id = AView.GenerateViewId();
        layout.Hint = "Genre";

        // Instantiate using layout.Context so metrics match Material 3 TextInputLayout cutout overlay.
        _editText = new GenreMultiAutoCompleteTextView(layout.Context ?? Context)
        {
            Hint = null,
            Background = null,
            BackgroundTintList = ColorStateList.ValueOf(AColor.Transparent)
        };
        _editText.SetSingleLine(true);
        _editText.SetMinHeight(0);
        _editText.SetMinimumHeight(0);
        _editText.SetIncludeFontPadding(false);
        _editText.InputType = InputTypes.ClassText | InputTypes.TextFlagCapWords | InputTypes.TextFlagNoSuggestions;
        _editText.ImeOptions = ImeAction.Done;
        _editText.Threshold = 1; // EnoughToFilter() always returns true so empty/post-delimiter opens dropdown
        _editText.SetTokenizer(new GenreDelimiterTokenizer());
        _editText.DropDownAnchor = layout.Id;
        _editText.DropDownHeight = DpToPx(Context, 220);
        _editText.DropDownWidth = ViewGroup.LayoutParams.MatchParent;
        _editText.DropDownVerticalOffset = DpToPx(Context, 4);

        _adapter = new GenreFilterAdapter(Context, MaxDropdownResults);
        _editText.Adapter = _adapter;

        _chevronDrawable = new ChevronDownDrawable(Context);
        _editText.SetCompoundDrawablesRelativeWithIntrinsicBounds(null, null, _chevronDrawable, null);
        _editText.CompoundDrawablePadding = DpToPx(Context, 6);

        layout.AddView(
            _editText,
            new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.WrapContent));

        _editText.SetPadding(DpToPx(Context, 11), DpToPx(Context, 9), DpToPx(Context, 8), DpToPx(Context, 9));
        AndroidOutlinedBoxStyler.ApplyThemeAndState(layout, _editText, isModified: false);
        ApplyAndroidPopupTheme(_editText);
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
        platformView.SuggestionChosen += OnWinSuggestionChosen;
        platformView.QuerySubmitted += OnWinQuerySubmitted;
        platformView.GotFocus += OnWinGotFocus;
        platformView.ActualThemeChanged += OnWinActualThemeChanged;
#elif ANDROID
        if (_editText != null)
        {
            _editText.TextChanged += OnAndroidTextChanged;
            _editText.FocusChange += OnAndroidFocusChange;
            _editText.Click += OnAndroidClick;
            _editText.ItemClick += OnAndroidItemClick;
            _editText.Touch += OnAndroidTouch;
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
        platformView.SuggestionChosen -= OnWinSuggestionChosen;
        platformView.QuerySubmitted -= OnWinQuerySubmitted;
        platformView.GotFocus -= OnWinGotFocus;
        platformView.ActualThemeChanged -= OnWinActualThemeChanged;
#elif ANDROID
        if (_editText != null)
        {
            _editText.TextChanged -= OnAndroidTextChanged;
            _editText.FocusChange -= OnAndroidFocusChange;
            _editText.Click -= OnAndroidClick;
            _editText.ItemClick -= OnAndroidItemClick;
            _editText.Touch -= OnAndroidTouch;
            _editText.EditorAction -= OnAndroidEditorAction;
        }
        if (Application.Current != null)
            Application.Current.RequestedThemeChanged -= OnAndroidAppThemeChanged;
        AppThemeHelper.ThemePreferenceChanged -= OnAndroidThemePreferenceChanged;
        _adapter?.Dispose();
        _adapter = null;
        _chevronDrawable?.Dispose();
        _chevronDrawable = null;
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

    private static void MapText(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if WINDOWS
        if (handler._isUpdatingText)
            return;

        var target = view.Text ?? string.Empty;
        if (!string.Equals(handler.PlatformView.Text, target, StringComparison.Ordinal))
        {
            handler._isUpdatingText = true;
            try
            {
                handler.PlatformView.Text = target;
            }
            finally
            {
                handler._isUpdatingText = false;
            }
        }
#elif ANDROID
        if (handler._isUpdatingText || handler._editText == null)
            return;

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

    private static void MapSuggestions(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if WINDOWS
        if (handler.PlatformView.IsSuggestionListOpen)
        {
            handler.PlatformView.ItemsSource = GenreSuggestionFilter.FilterSuggestions(
                view.Suggestions, handler.PlatformView.Text, MaxDropdownResults);
        }
#elif ANDROID
        if (handler._editText == null)
            return;

        handler._adapter?.UpdateSource(view.Suggestions, handler._editText.Text);
        if (handler._editText.IsPopupShowing)
        {
            handler.TriggerAndroidFilter();
        }
#endif
    }

    private static void MapLabel(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if ANDROID
        handler.PlatformView.Hint = !string.IsNullOrEmpty(view.Label) ? view.Label : "Genre";
        handler.PlatformView.PlaceholderText = null;
        if (handler._editText != null)
            handler._editText.Hint = null;
#endif
    }

    private static void MapOutlinedState(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if ANDROID
        if (handler._editText == null)
            return;

        // Keep chevron pinned at 8dp from right edge; widen CompoundDrawablePadding when ↺ sits to its left.
        handler._editText.CompoundDrawablePadding = DpToPx(handler.Context, view.HasTrailingAction ? 30 : 6);
        handler._editText.SetPadding(
            DpToPx(handler.Context, 11),
            DpToPx(handler.Context, 9),
            DpToPx(handler.Context, 8),
            DpToPx(handler.Context, 9));
        AndroidOutlinedBoxStyler.ApplyThemeAndState(handler.PlatformView, handler._editText, view.IsModified);
#endif
    }

    private static void MapPlaceholder(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if WINDOWS
        handler.PlatformView.PlaceholderText = view.Placeholder ?? string.Empty;
#elif ANDROID
        // Zero placeholder text inside Material 3 outlined box; label is permanently notched on top border.
        handler.PlatformView.PlaceholderText = null;
        if (handler._editText != null)
            handler._editText.Hint = null;
#endif
    }

    private static void MapIsCompactBorderless(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if ANDROID
        if (handler._editText == null || view.UseOutlinedBox)
            return;

        if (view.IsCompactBorderless)
        {
            handler._editText.Background = null;
            handler._editText.BackgroundTintList = ColorStateList.ValueOf(AColor.Transparent);
            handler._editText.SetPadding(0, DpToPx(handler.Context, 6), DpToPx(handler.Context, 2), DpToPx(handler.Context, 6));
        }
        else
        {
            handler._editText.SetPadding(DpToPx(handler.Context, 8), DpToPx(handler.Context, 6), DpToPx(handler.Context, 6), DpToPx(handler.Context, 6));
        }
#endif
    }

    private static void MapFontSize(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
        if (view.FontSize <= 0)
            return;
#if WINDOWS
        handler.PlatformView.FontSize = view.FontSize;
#elif ANDROID
        handler._editText?.SetTextSize(ComplexUnitType.Sp, (float)view.FontSize);
#endif
    }

    private static void MapTextColor(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
        if (view.TextColor == null)
            return;
#if WINDOWS
        handler.PlatformView.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(view.TextColor));
#elif ANDROID
        if (handler._editText == null)
            return;

        var c = view.TextColor.ToPlatform();
        handler._editText.SetTextColor(c);
        handler._adapter?.SetTextColor(c);
        handler.ApplyAndroidPopupTheme(handler._editText);
#endif
    }

    private static void MapPlaceholderColor(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
        if (view.PlaceholderColor == null)
            return;
#if WINDOWS
        var brush = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(view.PlaceholderColor));
        handler.PlatformView.Resources["TextControlPlaceholderForeground"] = brush;
        handler.PlatformView.Resources["TextControlPlaceholderForegroundPointerOver"] = brush;
        handler.PlatformView.Resources["TextControlPlaceholderForegroundFocused"] = brush;
#elif ANDROID
        var c = view.PlaceholderColor.ToPlatform();
        handler._chevronDrawable?.SetStrokeColor(c);
        handler._editText?.Invalidate();
#endif
    }

    private static void MapInputBackgroundColor(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if WINDOWS
        if (view.InputBackgroundColor != null)
        {
            handler.PlatformView.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(view.InputBackgroundColor));
        }
#elif ANDROID
        if (!view.IsCompactBorderless && !view.UseOutlinedBox && view.InputBackgroundColor != null && handler._editText != null)
        {
            handler._editText.SetBackgroundColor(view.InputBackgroundColor.ToPlatform());
        }
#endif
    }

#if WINDOWS
    private void OnWinTextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_isUpdatingText)
            return;

        if (VirtualView != null && !string.Equals(VirtualView.Text, sender.Text, StringComparison.Ordinal))
        {
            VirtualView.Text = sender.Text ?? string.Empty;
        }

        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            var filtered = GenreSuggestionFilter.FilterSuggestions(VirtualView?.Suggestions, sender.Text, MaxDropdownResults);
            sender.ItemsSource = filtered;
            sender.IsSuggestionListOpen = filtered.Count > 0;
        }
    }

    private void OnWinGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not AutoSuggestBox box)
            return;

        var filtered = GenreSuggestionFilter.FilterSuggestions(VirtualView?.Suggestions, box.Text, MaxDropdownResults);
        box.ItemsSource = filtered;
        if (filtered.Count > 0)
            box.IsSuggestionListOpen = true;
    }

    private void OnWinSuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string chosen)
        {
            ApplyWinSelection(sender, chosen);
        }
    }

    private void OnWinQuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (args.ChosenSuggestion is string chosen)
        {
            ApplyWinSelection(sender, chosen);
            return;
        }

        // Clicking the QueryIcon chevron (or pressing Enter with no active suggestion) toggles the popup.
        if (sender.IsSuggestionListOpen)
        {
            sender.IsSuggestionListOpen = false;
        }
        else
        {
            var filtered = GenreSuggestionFilter.FilterSuggestions(VirtualView?.Suggestions, sender.Text, MaxDropdownResults);
            sender.ItemsSource = filtered;
            sender.IsSuggestionListOpen = filtered.Count > 0;
        }
    }

    private void ApplyWinSelection(AutoSuggestBox sender, string chosen)
    {
        var next = GenreSuggestionFilter.ReplaceActiveToken(sender.Text, chosen);
        _isUpdatingText = true;
        try
        {
            sender.Text = next;
        }
        finally
        {
            _isUpdatingText = false;
        }

        if (VirtualView != null && !string.Equals(VirtualView.Text, next, StringComparison.Ordinal))
        {
            VirtualView.Text = next;
        }

        sender.IsSuggestionListOpen = false;
    }

    private void OnWinActualThemeChanged(FrameworkElement sender, object args)
    {
        if (sender is AutoSuggestBox box)
        {
            ApplyWinUiListHighlightResources(box);
        }
    }

    private static void ApplyWinUiListHighlightResources(AutoSuggestBox box)
    {
        // Platforms/Windows/App.xaml overrides ListViewItemBackground* to Transparent globally
        // so CollectionView rows have zero native chrome. Restore crisp hover/selection brushes
        // strictly inside this AutoSuggestBox popup.
        var isDark = box.ActualTheme == ElementTheme.Dark
                     || (box.ActualTheme == ElementTheme.Default
                         && Microsoft.Maui.Controls.Application.Current?.RequestedTheme == AppTheme.Dark);

        if (isDark)
        {
            box.Resources["ListViewItemBackgroundPointerOver"] = BrushFromArgb(0xFF, 0x24, 0x2F, 0x42);
            box.Resources["ListViewItemBackgroundPressed"] = BrushFromArgb(0x24, 0x14, 0xB8, 0xA6);
            box.Resources["ListViewItemBackgroundSelected"] = BrushFromArgb(0x24, 0x14, 0xB8, 0xA6);
            box.Resources["ListViewItemBackgroundSelectedPointerOver"] = BrushFromArgb(0x36, 0x14, 0xB8, 0xA6);
            box.Resources["ListViewItemBackgroundSelectedPressed"] = BrushFromArgb(0x36, 0x14, 0xB8, 0xA6);
        }
        else
        {
            box.Resources["ListViewItemBackgroundPointerOver"] = BrushFromArgb(0xFF, 0xE9, 0xF0, 0xF7);
            box.Resources["ListViewItemBackgroundPressed"] = BrushFromArgb(0x1C, 0x0D, 0x94, 0x88);
            box.Resources["ListViewItemBackgroundSelected"] = BrushFromArgb(0x1C, 0x0D, 0x94, 0x88);
            box.Resources["ListViewItemBackgroundSelectedPointerOver"] = BrushFromArgb(0x2B, 0x0D, 0x94, 0x88);
            box.Resources["ListViewItemBackgroundSelectedPressed"] = BrushFromArgb(0x2B, 0x0D, 0x94, 0x88);
        }
    }

    private static Microsoft.UI.Xaml.Media.SolidColorBrush BrushFromArgb(byte a, byte r, byte g, byte b)
        => new(Windows.UI.Color.FromArgb(a, r, g, b));

    private static Windows.UI.Color ToWinColor(Color color)
    {
        color.ToRgba(out var r, out var g, out var b, out var a);
        return Windows.UI.Color.FromArgb(a, r, g, b);
    }
#elif ANDROID
    private void OnAndroidAppThemeChanged(object? sender, AppThemeChangedEventArgs e)
        => RefreshAndroidTheme();

    private void OnAndroidThemePreferenceChanged(object? sender, AppThemePreference e)
        => RefreshAndroidTheme();

    private void RefreshAndroidTheme()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_editText == null)
                return;

            AndroidOutlinedBoxStyler.ApplyThemeAndState(PlatformView, _editText, VirtualView?.IsModified == true);
            ApplyAndroidPopupTheme(_editText);
        });
    }

    private void ApplyAndroidPopupTheme(GenreMultiAutoCompleteTextView textView)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var bg = isDark ? AColor.Rgb(0x1C, 0x24, 0x32) : AColor.White;
        var border = isDark ? AColor.Rgb(0x35, 0x44, 0x5C) : AColor.Rgb(0xB8, 0xC7, 0xD9);
        var fg = isDark ? AColor.Rgb(0xE6, 0xED, 0xF7) : AColor.Rgb(0x0F, 0x17, 0x2A);
        var dim = isDark ? AColor.Rgb(0x64, 0x74, 0x8B) : AColor.Rgb(0x7B, 0x8C, 0xA3);

        var drawable = new GradientDrawable();
        drawable.SetColor(bg);
        drawable.SetCornerRadius(DpToPx(Context, 10));
        drawable.SetStroke(DpToPx(Context, 1), border);
        textView.SetDropDownBackgroundDrawable(drawable);

        _adapter?.SetTextColor(VirtualView?.TextColor != null ? VirtualView.TextColor.ToPlatform() : fg);
        _chevronDrawable?.SetStrokeColor(VirtualView?.PlaceholderColor != null ? VirtualView.PlaceholderColor.ToPlatform() : dim);
        textView.Invalidate();
    }

    private void OnAndroidTextChanged(object? sender, Android.Text.TextChangedEventArgs e)
    {
        if (_isUpdatingText || _editText == null || VirtualView == null)
            return;

        var current = _editText.Text ?? string.Empty;
        if (!string.Equals(VirtualView.Text, current, StringComparison.Ordinal))
        {
            _isUpdatingText = true;
            try
            {
                VirtualView.Text = current;
            }
            finally
            {
                _isUpdatingText = false;
            }
        }
    }

    private void OnAndroidFocusChange(object? sender, AView.FocusChangeEventArgs e)
    {
        if (_editText == null)
            return;

        AndroidOutlinedBoxStyler.ApplyThemeAndState(PlatformView, _editText, VirtualView?.IsModified == true);
        if (!e.HasFocus)
            return;

        _editText.Post(() =>
        {
            if (_editText != null && _editText.IsAttachedToWindow && _editText.HasFocus)
            {
                OpenAndroidDropdownIfAvailable();
            }
        });
    }

    private void OnAndroidClick(object? sender, EventArgs e)
    {
        if (_editText != null && !_editText.IsPopupShowing)
        {
            OpenAndroidDropdownIfAvailable();
        }
    }

    private void OnAndroidTouch(object? sender, AView.TouchEventArgs e)
    {
        e.Handled = false;
        if (_editText == null || e.Event == null || e.Event.Action != AMotionEventActions.Up || _chevronDrawable == null)
            return;

        var rightZoneWidth = _chevronDrawable.IntrinsicWidth + _editText.PaddingRight + DpToPx(Context, 6);
        if (e.Event.GetX() >= _editText.Width - rightZoneWidth)
        {
            if (_editText.IsPopupShowing)
            {
                _editText.DismissDropDown();
            }
            else
            {
                _editText.RequestFocus();
                OpenAndroidDropdownIfAvailable();
            }
            e.Handled = true;
        }
    }

    private void OnAndroidItemClick(object? sender, AdapterView.ItemClickEventArgs e)
    {
        if (_editText == null)
            return;

        var current = _editText.Text ?? string.Empty;
        _editText.SetSelection(current.Length);
        if (VirtualView != null && !string.Equals(VirtualView.Text, current, StringComparison.Ordinal))
        {
            _isUpdatingText = true;
            try
            {
                VirtualView.Text = current;
            }
            finally
            {
                _isUpdatingText = false;
            }
        }
        _editText.DismissDropDown();
    }

    private void OnAndroidEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        if (_editText == null)
        {
            e.Handled = false;
            return;
        }

        if (e.ActionId is ImeAction.Done or ImeAction.Next or ImeAction.Unspecified)
        {
            _editText.DismissDropDown();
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

    private void TriggerAndroidFilter()
    {
        if (_adapter == null || _editText == null)
            return;

        var token = GenreSuggestionFilter.ExtractActiveToken(_editText.Text);
        _adapter.Filter?.InvokeFilter(token);
    }

    private void OpenAndroidDropdownIfAvailable()
    {
        if (_adapter == null || _editText == null)
            return;

        _adapter.ApplyImmediateFilter(_editText.Text);
        if (_adapter.Count > 0)
        {
            _editText.ShowDropDown();
        }
    }

    internal static int DpToPx(Context context, float dp)
    {
        var metrics = context.Resources?.DisplayMetrics;
        return metrics == null ? (int)dp : (int)TypedValue.ApplyDimension(ComplexUnitType.Dip, dp, metrics);
    }
#endif
}

#if ANDROID
public sealed class GenreMultiAutoCompleteTextView : AppCompatMultiAutoCompleteTextView
{
    public GenreMultiAutoCompleteTextView(Context context) : base(context)
    {
    }

    // Android clamps Threshold=0 to 1; returning true allows showing cached suggestions on focus or after a delimiter.
    public override bool EnoughToFilter() => true;
}

internal sealed class GenreDelimiterTokenizer : Java.Lang.Object, MultiAutoCompleteTextView.ITokenizer
{
    private static bool IsDelimiter(char ch) => ch is '/' or ',' or ';';

    public int FindTokenStart(ICharSequence? text, int cursor)
    {
        if (text == null || cursor <= 0)
            return 0;

        int i = System.Math.Min(cursor, text.Length());
        while (i > 0 && !IsDelimiter(text.CharAt(i - 1)))
        {
            i--;
        }

        while (i < cursor && char.IsWhiteSpace(text.CharAt(i)))
        {
            i++;
        }

        return i;
    }

    public int FindTokenEnd(ICharSequence? text, int cursor)
    {
        if (text == null)
            return 0;

        int len = text.Length();
        int i = System.Math.Max(0, cursor);
        while (i < len && !IsDelimiter(text.CharAt(i)))
        {
            i++;
        }
        return i;
    }

    public ICharSequence TerminateTokenFormatted(ICharSequence? text)
        => text ?? new Java.Lang.String(string.Empty);
}

internal sealed class GenreFilterAdapter : BaseAdapter<string>, IFilterable
{
    private readonly Context _context;
    private readonly int _maxResults;
    private readonly GenreFilter _filter;
    private IReadOnlyList<string> _allItems = Array.Empty<string>();
    private List<string> _filteredItems = new();
    private AColor _textColor = AColor.Rgb(0x0F, 0x17, 0x2A);

    public GenreFilterAdapter(Context context, int maxResults)
    {
        _context = context;
        _maxResults = maxResults;
        _filter = new GenreFilter(this);
    }

    public override int Count => _filteredItems.Count;

    public override string this[int position] => _filteredItems[position];

    public override long GetItemId(int position) => position;

    public Filter Filter => _filter;

    public void SetTextColor(AColor color)
    {
        _textColor = color;
        NotifyDataSetChanged();
    }

    public void UpdateSource(IReadOnlyList<string>? items, string? currentText)
    {
        _allItems = items ?? Array.Empty<string>();
        ApplyImmediateFilter(currentText);
    }

    public void ApplyImmediateFilter(string? fullText)
    {
        _filteredItems = GenreSuggestionFilter.FilterSuggestions(_allItems, fullText, _maxResults);
        NotifyDataSetChanged();
    }

    public override AView GetView(int position, AView? convertView, ViewGroup? parent)
    {
        var tv = convertView as TextView;
        if (tv == null)
        {
            tv = new TextView(_context)
            {
                Ellipsize = TextUtils.TruncateAt.End
            };
            tv.SetSingleLine(true);
            tv.SetTextSize(ComplexUnitType.Sp, 13);
            var hPad = GenreAutoCompleteHandler.DpToPx(_context, 12);
            var vPad = GenreAutoCompleteHandler.DpToPx(_context, 10);
            tv.SetPadding(hPad, vPad, hPad, vPad);
        }

        tv.Text = _filteredItems[position];
        tv.SetTextColor(_textColor);
        return tv;
    }

    private sealed class GenreFilter : Filter
    {
        private readonly GenreFilterAdapter _adapter;

        public GenreFilter(GenreFilterAdapter adapter)
        {
            _adapter = adapter;
        }

        protected override FilterResults PerformFiltering(ICharSequence? constraint)
        {
            var filtered = GenreSuggestionFilter.FilterSuggestions(
                _adapter._allItems,
                constraint?.ToString(),
                _adapter._maxResults);

            return new FilterResults
            {
                Values = new StringListBox(filtered),
                Count = filtered.Count
            };
        }

        protected override void PublishResults(ICharSequence? constraint, FilterResults? results)
        {
            if (results?.Values is StringListBox box)
            {
                _adapter._filteredItems = box.Items;
            }
            else
            {
                _adapter._filteredItems = new List<string>();
            }

            if (_adapter._filteredItems.Count > 0)
                _adapter.NotifyDataSetChanged();
            else
                _adapter.NotifyDataSetInvalidated();
        }
    }

    private sealed class StringListBox : Java.Lang.Object
    {
        public List<string> Items { get; }
        public StringListBox(List<string> items) => Items = items;
    }
}

internal sealed class ChevronDownDrawable : Drawable
{
    private readonly int _widthPx;
    private readonly int _heightPx;
    private readonly Android.Graphics.Paint _paint;

    public ChevronDownDrawable(Context context)
    {
        _widthPx = GenreAutoCompleteHandler.DpToPx(context, 14);
        _heightPx = GenreAutoCompleteHandler.DpToPx(context, 14);
        _paint = new Android.Graphics.Paint(PaintFlags.AntiAlias)
        {
            Color = AColor.Rgb(0x7B, 0x8C, 0xA3),
            StrokeWidth = GenreAutoCompleteHandler.DpToPx(context, 1.5f),
            StrokeCap = Android.Graphics.Paint.Cap.Round,
            StrokeJoin = Android.Graphics.Paint.Join.Round
        };
        _paint.SetStyle(Android.Graphics.Paint.Style.Stroke);
    }

    public override int IntrinsicWidth => _widthPx;
    public override int IntrinsicHeight => _heightPx;
    public override int Opacity => (int)Format.Translucent;

    public void SetStrokeColor(AColor color)
    {
        _paint.Color = color;
        InvalidateSelf();
    }

    public override void Draw(Canvas canvas)
    {
        var bounds = Bounds;
        float cx = bounds.ExactCenterX();
        float cy = bounds.ExactCenterY();
        float halfW = _widthPx * 0.28f;
        float halfH = _heightPx * 0.14f;

        using var path = new Android.Graphics.Path();
        path.MoveTo(cx - halfW, cy - halfH);
        path.LineTo(cx, cy + halfH);
        path.LineTo(cx + halfW, cy - halfH);
        canvas.DrawPath(path, _paint);
    }

    public override void SetAlpha(int alpha) => _paint.Alpha = alpha;

    public override void SetColorFilter(ColorFilter? colorFilter) => _paint.SetColorFilter(colorFilter);
}
#endif
