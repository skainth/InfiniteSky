using InfiniteSky.App.ViewModels;

namespace InfiniteSky.App.Views;

public partial class SettingsPage : ContentPage
{
    private const double TwoColumnBreakpoint = 860;
    private readonly SettingsViewModel _viewModel;
    private bool? _isCompactLayout;

    public SettingsPage(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = _viewModel;
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 0) return;

        bool compact = width < TwoColumnBreakpoint;
        if (_isCompactLayout == compact) return;
        _isCompactLayout = compact;

        ApplyResponsiveLayout(compact);
    }

    private void ApplyResponsiveLayout(bool compact)
    {
        if (compact)
        {
            RootContainer.Padding = new Thickness(14, 12);
            SettingsColumnsGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(GridLength.Star)
            };
            SettingsColumnsGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)
            };
            Grid.SetRow(FoldersColumn, 0);
            Grid.SetColumn(FoldersColumn, 0);
            Grid.SetRow(GeneralColumn, 1);
            Grid.SetColumn(GeneralColumn, 0);
        }
        else
        {
            RootContainer.Padding = new Thickness(20, 16);
            SettingsColumnsGrid.ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition(new GridLength(1.15, GridUnitType.Star)),
                new ColumnDefinition(new GridLength(0.85, GridUnitType.Star))
            };
            SettingsColumnsGrid.RowDefinitions = new RowDefinitionCollection
            {
                new RowDefinition(GridLength.Auto)
            };
            Grid.SetRow(FoldersColumn, 0);
            Grid.SetColumn(FoldersColumn, 0);
            Grid.SetRow(GeneralColumn, 0);
            Grid.SetColumn(GeneralColumn, 1);
        }
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.LoadAsync();
    }
}
