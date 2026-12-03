using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Preferences;
using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite.Stores;

public sealed class SqliteUserPreferencesStore(IDbContextFactory<CircuitDesignerDbContext> dbFactory) : IUserPreferencesStore
{
    private const string AppearanceKey = "appearance-v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private sealed record AppearanceStorageDto(
        string ActiveAccentId,
        string? CustomAccentHex,
        List<VehicleLiveryOverride> VehicleLiveries);

    public async Task<UserAppearancePreferences> GetAppearanceAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var row = await db.UserPreferences.AsNoTracking().FirstOrDefaultAsync(x => x.Key == AppearanceKey, cancellationToken);
        if (row is null)
        {
            return new UserAppearancePreferences();
        }

        var dto = JsonSerializer.Deserialize<AppearanceStorageDto>(row.PayloadJson, JsonOptions);
        return dto is null
            ? new UserAppearancePreferences()
            : UserAppearancePreferences.Restore(dto.ActiveAccentId, dto.CustomAccentHex, dto.VehicleLiveries);
    }

    public async Task SaveAppearanceAsync(UserAppearancePreferences preferences, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var dto = new AppearanceStorageDto(
            preferences.ActiveAccentId,
            preferences.CustomAccentHex,
            preferences.VehicleLiveries.Values.ToList());
        var json = JsonSerializer.Serialize(dto, JsonOptions);

        var existing = await db.UserPreferences.FirstOrDefaultAsync(x => x.Key == AppearanceKey, cancellationToken);
        if (existing is null)
        {
            db.UserPreferences.Add(new UserPreferenceEntity
            {
                Key = AppearanceKey,
                PayloadJson = json,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.PayloadJson = json;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsureTableAsync(CircuitDesignerDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS user_preferences (
                Key TEXT NOT NULL CONSTRAINT PK_user_preferences PRIMARY KEY,
                PayloadJson TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """,
            cancellationToken);
    }
}
