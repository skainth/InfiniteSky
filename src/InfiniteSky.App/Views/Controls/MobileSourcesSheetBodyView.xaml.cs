using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views.Controls;

public partial class MobileSourcesSheetBodyView : ContentView
{
    private bool _isUpdatingSyncSlider;

    public event EventHandler<ArtCandidateDisplayItem?>? LightboxRequested;
    public event EventHandler<double>? SyncSliderUserChanged;

    public MobileSourcesSheetBodyView()
    {
        InitializeComponent();
    }

    public void UpdateSyncSlider(double value)
    {
        _isUpdatingSyncSlider = true;
        try
        {
            MobileSyncSlider.Value = value;
        }
        finally
        {
            _isUpdatingSyncSlider = false;
        }
    }

    public void ScrollToSyncLine(int index)
    {
        try
        {
            MobileSyncLinesCollection.ScrollTo(index, position: ScrollToPosition.Center, animate: true);
        }
        catch
        {
            // Ignore transient scroll failures if the collection is still laying out.
        }
    }

    private void OnMobileSyncSliderValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (_isUpdatingSyncSlider) return;
        SyncSliderUserChanged?.Invoke(this, e.NewValue);
    }

    private void OnOpenLightboxClicked(object? sender, EventArgs e)
    {
        var clicked = (sender as Button)?.CommandParameter as ArtCandidateDisplayItem;
        LightboxRequested?.Invoke(this, clicked);
    }
}
