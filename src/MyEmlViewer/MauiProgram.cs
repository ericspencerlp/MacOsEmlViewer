using MyEmlViewer.Core.History;
using MyEmlViewer.Services;
using MyEmlViewer.ViewModels;

namespace MyEmlViewer;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddSingleton(_ => new AppStateStore(Path.Combine(AppPaths.DataFolder, "state.json")));

        // FileDialogService has one implementation per platform (Platforms/Windows, Platforms/MacCatalyst);
        // only the current platform's folder is compiled.
        builder.Services.AddSingleton<IFileDialogService, FileDialogService>();

        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddSingleton<MainPage>(); // one window; resolved in App.CreateWindow

        return builder.Build();
    }
}
