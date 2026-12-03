using Microsoft.Extensions.DependencyInjection;

namespace Kf.CircuitDesigner.Services.Analysis;

public static class DependencyInjection
{
    public static IServiceCollection AddAndConfigureAnalysis(this IServiceCollection services)
    {
        return services;
    }
}
