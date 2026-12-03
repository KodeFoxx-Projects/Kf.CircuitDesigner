using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Services.Geometry.RacingLines;
using Microsoft.Extensions.DependencyInjection;

namespace Kf.CircuitDesigner.Services.Geometry;

public static class DependencyInjection
{
    public static IServiceCollection AddAndConfigureGeometry(this IServiceCollection services)
    {
        services.AddSingleton<ITrackCompiler, TrackCompiler>();
        services.AddSingleton<ITrackFurnishingGenerator, TrackFurnishingGenerator>();
        services.AddSingleton<IRacingLineSolver, RacingLineSolver>();
        services.AddSingleton<IAssetCatalogProvider>(_ => new FileAssetCatalogProvider());
        return services;
    }
}
