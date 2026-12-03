using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Persistence.SQLite.Stores;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Kf.CircuitDesigner.Persistence.SQLite;

public static class DependencyInjection
{
    public static IServiceCollection AddAndConfigureSqlite(this IServiceCollection services, string databasePath)
    {
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        services.AddDbContextFactory<CircuitDesignerDbContext>(options =>
            options.UseSqlite($"Data Source={databasePath}"));
        services.AddSingleton<ITrackProjectStore, SqliteTrackProjectStore>();
        services.AddSingleton<IUserPreferencesStore, SqliteUserPreferencesStore>();
        services.AddSingleton<ISessionLogStore, SqliteSessionLogStore>();
        services.AddSingleton<IDriverProfileStore, SqliteDriverProfileStore>();
        services.AddSingleton<ILearnedTrajectoryStore, SqliteLearnedTrajectoryStore>();
        return services;
    }
}
