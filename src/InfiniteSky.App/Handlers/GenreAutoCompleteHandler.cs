using InfiniteSky.App.Views.Controls;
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
using Java.Lang;
using Microsoft.Maui.Platform;
using AColor = Android.Graphics.Color;
using AMotionEventActions = Android.Views.MotionEventActions;
using AView = Android.Views.View;
using PlatformView = InfiniteSky.App.Handlers.GenreMultiAutoCompleteTextView;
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
        var textView = new GenreMultiAutoCompleteTextView(Context);
        textView.SetSingleLine(true);
        textView.InputType = InputTypes.ClassText | InputTypes.TextFlagCapWords | InputTypes.TextFlagNoSuggestions;
        textView.ImeOptions = ImeAction.Done;
        textView.Threshold = 1; // EnoughToFilter() always returns true so empty/post-delimiter opens dropdown
        textView.SetTokenizer(new GenreDelimiterTokenizer());
        textView.DropDownHeight = DpToPx(Context, 220);
        textView.DropDownWidth = ViewGroup.LayoutParams.MatchParent;

        _adapter = new GenreFilterAdapter(Context, MaxDropdownResults);
        textView.Adapter = _adapter;

        _chevronDrawable = new ChevronDownDrawable(Context);
        textView.SetCompoundDrawablesRelativeWithIntrinsicBounds(null, null, _chevronDrawable, null);
        textView.CompoundDrawablePadding = DpToPx(Context, 6);

        ApplyAndroidPopupTheme(textView);
        return textView;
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
        platformView.TextChanged += OnAndroidTextChanged;
        platformView.FocusChange += OnAndroidFocusChange;
        platformView.Click += OnAndroidClick;
        platformView.ItemClick += OnAndroidItemClick;
        platformView.Touch += OnAndroidTouch;
        platformView.EditorAction += OnAndroidEditorAction;
        if (Application.Current != null)
            Application.Current.RequestedThemeChanged += OnAndroidAppThemeChanged;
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
        platformView.TextChanged -= OnAndroidTextChanged;
        platformView.FocusChange -= OnAndroidFocusChange;
        platformView.Click -= OnAndroidClick;
        platformView.ItemClick -= OnAndroidItemClick;
        platformView.Touch -= OnAndroidTouch;
        platformView.EditorAction -= OnAndroidEditorAction;
        if (Application.Current != null)
            Application.Current.RequestedThemeChanged -= OnAndroidAppThemeChanged;
        _adapter?.Dispose();
        _adapter = null;
        _chevronDrawable?.Dispose();
        _chevronDrawable = null;
#endif
        base.DisconnectHandler(platformView);
    }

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
        if (handler._isUpdatingText)
            return;

        var target = view.Text ?? string.Empty;
        if (!string.Equals(handler.PlatformView.Text, target, StringComparison.Ordinal))
        {
            handler._isUpdatingText = true;
            try
            {
                handler.PlatformView.Text = target;
                handler.PlatformView.SetSelection(target.Length);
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
        handler._adapter?.UpdateSource(view.Suggestions, handler.PlatformView.Text);
        if (handler.PlatformView.IsPopupShowing)
        {
            handler.TriggerAndroidFilter();
        }
#endif
    }

    private static void MapPlaceholder(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if WINDOWS
        handler.PlatformView.PlaceholderText = view.Placeholder ?? string.Empty;
#elif ANDROID
        handler.PlatformView.Hint = view.Placeholder ?? string.Empty;
#endif
    }

    private static void MapIsCompactBorderless(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
#if ANDROID
        if (view.IsCompactBorderless)
        {
            handler.PlatformView.Background = null;
            handler.PlatformView.BackgroundTintList = ColorStateList.ValueOf(AColor.Transparent);
            handler.PlatformView.SetPadding(0, DpToPx(handler.Context, 6), DpToPx(handler.Context, 2), DpToPx(handler.Context, 6));
        }
        else
        {
            handler.PlatformView.SetPadding(DpToPx(handler.Context, 8), DpToPx(handler.Context, 6), DpToPx(handler.Context, 6), DpToPx(handler.Context, 6));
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
        handler.PlatformView.SetTextSize(ComplexUnitType.Sp, (float)view.FontSize);
#endif
    }

    private static void MapTextColor(GenreAutoCompleteHandler handler, GenreAutoCompleteView view)
    {
        if (view.TextColor == null)
            return;
#if WINDOWS
        handler.PlatformView.Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(ToWinColor(view.TextColor));
#elif ANDROID
        var c = view.TextColor.ToPlatform();
        handler.PlatformView.SetTextColor(c);
        handler._adapter?.SetTextColor(c);
        handler.ApplyAndroidPopupTheme(handler.PlatformView);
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
        handler.PlatformView.SetHintTextColor(c);
        handler._chevronDrawable?.SetStrokeColor(c);
        handler.PlatformView.Invalidate();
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
        if (!view.IsCompactBorderless && view.InputBackgroundColor != null)
        {
            handler.PlatformView.SetBackgroundColor(view.InputBackgroundColor.ToPlatform());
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
    {
        MainThread.BeginInvokeOnMainThread(() => ApplyAndroidPopupTheme(PlatformView));
    }

    private void ApplyAndroidPopupTheme(GenreMultiAutoCompleteTextView textView)
    {
        var isDark = Application.Current?.RequestedTheme == AppTheme.Dark;
        var bg = isDark ? AColor.Rgb(0x1C, 0x24, 0x32) : AColor.White;
        var border = isDark ? AColor.Rgb(0x35, 0x44, 0x5C) : AColor.Rgb(0xB8, 0xC7, 0xD9);
        var fg = isDark ? AColor.Rgb(0xE6, 0xED, 0xF7) : AColor.Rgb(0x0F, 0x17, 0x2A);

        var drawable = new GradientDrawable();
        drawable.SetColor(bg);
        drawable.SetCornerRadius(DpToPx(Context, 10));
        drawable.SetStroke(DpToPx(Context, 1), border);
        textView.SetDropDownBackgroundDrawable(drawable);

        _adapter?.SetTextColor(VirtualView?.TextColor != null ? VirtualView.TextColor.ToPlatform() : fg);
    }

    private void OnAndroidTextChanged(object? sender, Android.Text.TextChangedEventArgs e)
    {
        if (_isUpdatingText)
            return;

        var current = PlatformView.Text ?? string.Empty;
        if (VirtualView != null && !string.Equals(VirtualView.Text, current, StringComparison.Ordinal))
        {
            VirtualView.Text = current;
        }
    }

    private void OnAndroidFocusChange(object? sender, AView.FocusChangeEventArgs e)
    {
        if (!e.HasFocus)
            return;

        PlatformView.Post(() =>
        {
            if (PlatformView.IsAttachedToWindow && PlatformView.HasFocus)
            {
                OpenAndroidDropdownIfAvailable();
            }
        });
    }

    private void OnAndroidClick(object? sender, EventArgs e)
    {
        if (!PlatformView.IsPopupShowing)
        {
            OpenAndroidDropdownIfAvailable();
        }
    }

    private void OnAndroidTouch(object? sender, AView.TouchEventArgs e)
    {
        e.Handled = false;
        if (e.Event == null || e.Event.Action != AMotionEventActions.Up || _chevronDrawable == null)
            return;

        var rightZoneWidth = _chevronDrawable.IntrinsicWidth + PlatformView.PaddingRight + DpToPx(Context, 14);
        if (e.Event.GetX() >= PlatformView.Width - rightZoneWidth)
        {
            if (PlatformView.IsPopupShowing)
            {
                PlatformView.DismissDropDown();
            }
            else
            {
                PlatformView.RequestFocus();
                OpenAndroidDropdownIfAvailable();
            }
            e.Handled = true;
        }
    }

    private void OnAndroidItemClick(object? sender, AdapterView.ItemClickEventArgs e)
    {
        var current = PlatformView.Text ?? string.Empty;
        PlatformView.SetSelection(current.Length);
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
        PlatformView.DismissDropDown();
    }

    private void OnAndroidEditorAction(object? sender, TextView.EditorActionEventArgs e)
    {
        if (e.ActionId is ImeAction.Done or ImeAction.Next or ImeAction.Unspecified)
        {
            PlatformView.DismissDropDown();
            PlatformView.ClearFocus();
            if (Context.GetSystemService(Context.InputMethodService) is InputMethodManager imm)
            {
                imm.HideSoftInputFromWindow(PlatformView.WindowToken, HideSoftInputFlags.None);
            }
            e.Handled = true;
            return;
        }
        e.Handled = false;
    }

    private void TriggerAndroidFilter()
    {
        if (_adapter == null)
            return;

        var token = GenreSuggestionFilter.ExtractActiveToken(PlatformView.Text);
        _adapter.Filter?.InvokeFilter(token);
    }

    private void OpenAndroidDropdownIfAvailable()
    {
        if (_adapter == null)
            return;

        _adapter.ApplyImmediateFilter(PlatformView.Text);
        if (_adapter.Count > 0)
        {
            PlatformView.ShowDropDown();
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
