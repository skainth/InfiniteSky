using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views;

public partial class TrackIdentificationPage : ContentPage
{
    public TrackIdentificationPage(TrackIdentificationViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
