using Kf.CircuitDesigner.Core.Application;
using Kf.CircuitDesigner.Persistence.SQLite;
using Kf.CircuitDesigner.Presentation.UI.Services;
using Kf.CircuitDesigner.Services.Analysis;
using Kf.CircuitDesigner.Services.Geometry;
using Kf.CircuitDesigner.Services.Simulation;
using Microsoft.Extensions.Logging;
using MudBlazor.Services;

namespace Kf.CircuitDesigner.Presentation.Desktop;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddMudServices();
        builder.Services.AddScoped<CircuitRendererBridge>();

#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif

        var dbPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Kf.CircuitDesigner",
            "circuitdesigner.db");

        builder.Services
            .AddAndConfigureApplication()
            .AddAndConfigureGeometry()
            .AddAndConfigureSimulation()
            .AddAndConfigureAnalysis()
            .AddAndConfigureSqlite(dbPath);

        return builder.Build();
    }
}
