using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views;

public partial class SourcesPage : ContentPage
{
    private readonly SourcesViewModel _viewModel;
    private bool _isLoading;

    public SourcesPage(SourcesViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _isLoading = true;
        try
        {
            await _viewModel.LoadAsync();
        }
        finally
        {
            _isLoading = false;
        }
    }

    private void OnProviderSwitchToggled(object? sender, ToggledEventArgs e)
    {
        if (!_isLoading)
        {
            _viewModel.SaveToggleCommand.Execute(null);
        }
    }
}
