using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views.Controls;

public partial class GenreChipPickerView : ContentView
{
    private CancellationTokenSource? _pendingCloseCts;
    private long _lastDropdownInteractionTicks;

    public static readonly BindableProperty IsCompactBorderlessProperty =
        BindableProperty.Create(
            nameof(IsCompactBorderless),
            typeof(bool),
            typeof(GenreChipPickerView),
            defaultValue: false,
            propertyChanged: OnIsCompactBorderlessChanged);

    public bool IsCompactBorderless
    {
        get => (bool)GetValue(IsCompactBorderlessProperty);
        set => SetValue(IsCompactBorderlessProperty, value);
    }

    public GenreChipPickerView()
    {
        InitializeComponent();
    }

    private static void OnIsCompactBorderlessChanged(BindableObject bindable, object oldValue, object newValue)
    {
        if (bindable is GenreChipPickerView view && newValue is bool compact && compact)
        {
            view.InputContainerBorder.StrokeThickness = 0;
            view.InputContainerBorder.BackgroundColor = Colors.Transparent;
            view.InputContainerBorder.Padding = new Thickness(0, 2);
            view.GenreSearchEntry.StyleId = "BorderlessInline";
            view.GenreSearchEntry.MinimumHeightRequest = 28;
            view.DropdownToggleButton.MinimumHeightRequest = 28;
            view.GenreSearchEntry.Handler?.UpdateValue("BorderlessInlineEntry");
        }
    }

    private EditMetadataViewModel? ViewModel => BindingContext as EditMetadataViewModel;

    private void CancelPendingClose()
    {
        _pendingCloseCts?.Cancel();
        _pendingCloseCts?.Dispose();
        _pendingCloseCts = null;
    }

    private void MarkDropdownInteraction()
    {
        CancelPendingClose();
        _lastDropdownInteractionTicks = Environment.TickCount64;
    }

    private async void OnEntryFocused(object? sender, FocusEventArgs e)
    {
        CancelPendingClose();
        if (ViewModel is { } vm)
        {
            await vm.OpenGenreDropdownAsync();
        }
    }

    private async void OnEntryUnfocused(object? sender, FocusEventArgs e)
    {
        CancelPendingClose();
        var cts = new CancellationTokenSource();
        _pendingCloseCts = cts;

        try
        {
            // Short delay so tapping a dropdown option or chip completes before evaluating auto-close.
            await Task.Delay(220, cts.Token);
            if (cts.Token.IsCancellationRequested)
                return;

            // Keep open if user just interacted with a dropdown item/chip inside this control.
            if (Environment.TickCount64 - _lastDropdownInteractionTicks < 350)
                return;

            if (!GenreSearchEntry.IsFocused && ViewModel is { IsGenreDropdownOpen: true } vm)
            {
                vm.CloseGenreDropdown();
            }
        }
        catch (TaskCanceledException)
        {
            // Expected when focus returns or user taps an option
        }
    }

    private void OnEntryCompleted(object? sender, EventArgs e)
    {
        MarkDropdownInteraction();
        ViewModel?.CommitGenreInputOrClose();
    }

    private async void OnToggleDropdownClicked(object? sender, EventArgs e)
    {
        MarkDropdownInteraction();
        if (ViewModel is not { } vm)
            return;

        if (vm.IsGenreDropdownOpen)
        {
            vm.CloseGenreDropdown();
            GenreSearchEntry.Unfocus();
        }
        else
        {
            await vm.OpenGenreDropdownAsync();
            GenreSearchEntry.Focus();
        }
    }

    private void OnDoneClicked(object? sender, EventArgs e)
    {
        CancelPendingClose();
        if (ViewModel is { } vm)
        {
            // Commit any typed manual text before closing so user work isn't lost.
            if (!string.IsNullOrWhiteSpace(vm.GenreInputText))
            {
                vm.AddCustomGenre();
            }
            vm.CloseGenreDropdown();
        }
        GenreSearchEntry.Unfocus();
    }

    private void OnOptionTapped(object? sender, TappedEventArgs e)
    {
        MarkDropdownInteraction();
        if (sender is BindableObject { BindingContext: GenreOptionItem item } && ViewModel is { } vm)
        {
            vm.ToggleGenreOption(item.Name);
#if WINDOWS
            // Keep focus in the entry on Windows so clicking outside closes the dropdown naturally.
            GenreSearchEntry.Focus();
#endif
        }
    }

    private void OnAddCustomTapped(object? sender, TappedEventArgs e)
    {
        MarkDropdownInteraction();
        if (ViewModel is { } vm)
        {
            vm.AddCustomGenre();
#if WINDOWS
            GenreSearchEntry.Focus();
#endif
        }
    }

    private void OnRemoveChipTapped(object? sender, TappedEventArgs e)
    {
        MarkDropdownInteraction();
        if (sender is BindableObject { BindingContext: string genreName } && ViewModel is { } vm)
        {
            vm.RemoveGenreChip(genreName);
        }
    }
}
