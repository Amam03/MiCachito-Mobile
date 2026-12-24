using MiCachito.Mobile.Views;
using Microsoft.Extensions.DependencyInjection;

namespace MiCachito.Mobile;

public partial class App : Application
{
    private readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();

        // Rediseño Ticket 7-17: la interfaz es oscura (azul noche) en todos los dispositivos;
        // evita que el modo oscuro/claro del teléfono cambie los controles nativos.
        UserAppTheme = AppTheme.Dark;

        _services = services;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(_services.GetRequiredService<SplashPage>());
    }
}
