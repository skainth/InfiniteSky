using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views;

public partial class ProviderDetailPage : ContentPage
{
    public ProviderDetailPage(ProviderDetailViewModel viewModel)
    {
        InitializeComponent();
        BindingContext = viewModel;
    }
}
