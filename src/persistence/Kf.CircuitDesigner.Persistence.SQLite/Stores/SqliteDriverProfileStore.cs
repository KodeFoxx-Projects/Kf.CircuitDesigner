using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite.Stores;

public sealed class SqliteDriverProfileStore(IDbContextFactory<CircuitDesignerDbContext> dbFactory) : IDriverProfileStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<DriverProfile>> ListCustomAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var rows = (await db.DriverProfiles.AsNoTracking().ToListAsync(cancellationToken))
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var list = new List<DriverProfile>(rows.Count);
        foreach (var row in rows)
        {
            var parsed = JsonSerializer.Deserialize<DriverProfile>(row.PayloadJson, JsonOptions);
            if (parsed is not null)
                list.Add(parsed.Normalized() with { IsBuiltIn = false });
        }
        return list;
    }

    public async Task SaveCustomAsync(DriverProfile profile, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var normalized = profile.Normalized() with { IsBuiltIn = false };
        var json = JsonSerializer.Serialize(normalized, JsonOptions);

        var existing = await db.DriverProfiles.FirstOrDefaultAsync(x => x.Id == normalized.Id, cancellationToken);
        if (existing is null)
        {
            db.DriverProfiles.Add(new DriverProfileEntity
            {
                Id = normalized.Id,
                Name = normalized.Name,
                PayloadJson = json,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.Name = normalized.Name;
            existing.PayloadJson = json;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteCustomAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var existing = await db.DriverProfiles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (existing is not null)
        {
            db.DriverProfiles.Remove(existing);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task EnsureTableAsync(CircuitDesignerDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS driver_profiles (
                Id TEXT NOT NULL CONSTRAINT PK_driver_profiles PRIMARY KEY,
                Name TEXT NOT NULL,
                PayloadJson TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            """,
            cancellationToken);
    }
}
