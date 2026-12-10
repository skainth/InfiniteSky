using InfiniteSky.App.ViewModels;
using InfiniteSky.App.Views.Controls;

namespace InfiniteSky.App.Views;

public partial class FileDetailsPage : ContentPage
{
    private readonly FileDetailsViewModel _viewModel;

    public FileDetailsPage(FileDetailsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    private async void OnAlbumArtTapped(object? sender, TappedEventArgs e)
    {
        var embedded = _viewModel.CreateEmbeddedArtCandidate();
        if (embedded != null)
        {
            await Navigation.PushModalAsync(new AlbumArtLightboxPage(new[] { embedded }, 0));
        }
    }
}
