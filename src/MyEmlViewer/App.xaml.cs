using Microsoft.Extensions.DependencyInjection;

namespace MyEmlViewer;

public partial class App : Application
{
    readonly IServiceProvider _services;

    public App(IServiceProvider services)
    {
        InitializeComponent();
        _services = services;
    }

    // The page is resolved here, after InitializeComponent, so the app-level styles/colors it uses
    // as StaticResources are already loaded.
    protected override Window CreateWindow(IActivationState? activationState) =>
        new(_services.GetRequiredService<MainPage>())
        {
            Title = "EML Viewer",
            Width = 1280,
            Height = 820,
            MinimumWidth = 900,
            MinimumHeight = 560,
        };
}
