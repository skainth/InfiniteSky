using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views;

public partial class OnboardingPage : ContentPage
{
    private readonly OnboardingViewModel _viewModel;
    private Window? _subscribedWindow;

    public OnboardingPage(OnboardingViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        SubscribeWindowResumed();
        await _viewModel.InitializeAsync();
    }

    protected override void OnDisappearing()
    {
        UnsubscribeWindowResumed();
        base.OnDisappearing();
    }

    private void SubscribeWindowResumed()
    {
        var window = Window;
        if (window == null || ReferenceEquals(_subscribedWindow, window))
            return;

        UnsubscribeWindowResumed();
        _subscribedWindow = window;
        _subscribedWindow.Resumed += OnWindowResumed;
    }

    private void UnsubscribeWindowResumed()
    {
        if (_subscribedWindow != null)
        {
            _subscribedWindow.Resumed -= OnWindowResumed;
            _subscribedWindow = null;
        }
    }

    private void OnWindowResumed(object? sender, EventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try
            {
                _viewModel.RefreshPermissionState();
                await _viewModel.RetryFolderChecksCommand.ExecuteAsync(null);
            }
            catch
            {
                // Ignore transient resume refresh errors.
            }
        });
    }
}
