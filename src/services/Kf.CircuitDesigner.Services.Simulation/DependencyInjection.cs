using Kf.CircuitDesigner.Core.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Kf.CircuitDesigner.Services.Simulation;

public static class DependencyInjection
{
    public static IServiceCollection AddAndConfigureSimulation(this IServiceCollection services)
    {
        services.AddSingleton<SimulationClock>();
        services.AddScoped<ISimulationSessionService, RaceSessionEngine>();
        return services;
    }
}
