using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite.Stores;

public sealed class SqliteLearnedTrajectoryStore(IDbContextFactory<CircuitDesignerDbContext> dbFactory) : ILearnedTrajectoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<LearnedTrajectoryProfile?> GetAsync(
        string geometryHash,
        string vehicleProfileId,
        TrajectoryCircumstance circumstance,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var key = LearnedTrajectoryProfile.BuildKey(geometryHash, vehicleProfileId, circumstance);
        var row = await db.LearnedTrajectories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == key, cancellationToken);
        if (row is null) return null;

        return JsonSerializer.Deserialize<LearnedTrajectoryProfile>(row.PayloadJson, JsonOptions);
    }

    public async Task<IReadOnlyList<LearnedTrajectoryProfile>> ListForGeometryAsync(
        string geometryHash,
        string? vehicleProfileId = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var query = db.LearnedTrajectories.AsNoTracking().Where(x => x.GeometryHash == geometryHash);
        if (!string.IsNullOrWhiteSpace(vehicleProfileId))
            query = query.Where(x => x.VehicleProfileId == vehicleProfileId);

        var rows = (await query.ToListAsync(cancellationToken))
            .OrderByDescending(x => x.UpdatedAtUtc)
            .ToList();

        var list = new List<LearnedTrajectoryProfile>(rows.Count);
        foreach (var row in rows)
        {
            var parsed = JsonSerializer.Deserialize<LearnedTrajectoryProfile>(row.PayloadJson, JsonOptions);
            if (parsed is not null)
                list.Add(parsed);
        }

        return list;
    }

    public async Task SaveAsync(LearnedTrajectoryProfile profile, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var key = LearnedTrajectoryProfile.BuildKey(profile.GeometryHash, profile.VehicleProfileId, profile.Circumstance);
        var normalized = profile with { Id = key, UpdatedAtUtc = DateTimeOffset.UtcNow };
        var json = JsonSerializer.Serialize(normalized, JsonOptions);

        var existing = await db.LearnedTrajectories.FirstOrDefaultAsync(x => x.Id == key, cancellationToken);
        if (existing is null)
        {
            db.LearnedTrajectories.Add(new LearnedTrajectoryEntity
            {
                Id = key,
                GeometryHash = normalized.GeometryHash,
                VehicleProfileId = normalized.VehicleProfileId,
                Circumstance = normalized.Circumstance.ToString(),
                BestRealizedLapSeconds = normalized.BestRealizedLapSeconds,
                CompositeBestLapSeconds = normalized.CompositeBestLapSeconds,
                CleanLapsAnalyzed = normalized.CleanLapsAnalyzed,
                PayloadJson = json,
                UpdatedAtUtc = normalized.UpdatedAtUtc
            });
        }
        else
        {
            existing.BestRealizedLapSeconds = normalized.BestRealizedLapSeconds;
            existing.CompositeBestLapSeconds = normalized.CompositeBestLapSeconds;
            existing.CleanLapsAnalyzed = normalized.CleanLapsAnalyzed;
            existing.PayloadJson = json;
            existing.UpdatedAtUtc = normalized.UpdatedAtUtc;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteAsync(string id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var existing = await db.LearnedTrajectories.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (existing is not null)
        {
            db.LearnedTrajectories.Remove(existing);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task ClearForTrackVehicleAsync(
        string geometryHash,
        string vehicleProfileId,
        TrajectoryCircumstance? circumstance = null,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var query = db.LearnedTrajectories.Where(x => x.GeometryHash == geometryHash && x.VehicleProfileId == vehicleProfileId);
        if (circumstance.HasValue)
        {
            var cStr = circumstance.Value.ToString();
            query = query.Where(x => x.Circumstance == cStr);
        }

        var rows = await query.ToListAsync(cancellationToken);
        if (rows.Count > 0)
        {
            db.LearnedTrajectories.RemoveRange(rows);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task EnsureTableAsync(CircuitDesignerDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS learned_trajectories (
                Id TEXT NOT NULL CONSTRAINT PK_learned_trajectories PRIMARY KEY,
                GeometryHash TEXT NOT NULL,
                VehicleProfileId TEXT NOT NULL,
                Circumstance TEXT NOT NULL,
                BestRealizedLapSeconds REAL NOT NULL,
                CompositeBestLapSeconds REAL NOT NULL,
                CleanLapsAnalyzed INTEGER NOT NULL,
                PayloadJson TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_learned_trajectories_Geo_Veh
                ON learned_trajectories (GeometryHash, VehicleProfileId);
            """,
            cancellationToken);
    }
}
