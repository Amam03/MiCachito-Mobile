using MiCachito.Mobile.ViewModels;

namespace MiCachito.Mobile.Views;

public partial class TiempoAirePage : ContentPage
{
    private readonly TiempoAireViewModel _viewModel;

    public TiempoAirePage(TiempoAireViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        BindingContext = viewModel;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await _viewModel.AlAparecerAsync();
    }
}