using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite.Stores;

public sealed class SqliteSessionLogStore(IDbContextFactory<CircuitDesignerDbContext> dbFactory) : ISessionLogStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task SaveAsync(SessionLogRecord record, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var json = JsonSerializer.Serialize(record, JsonOptions);
        var existing = await db.SessionLogs.FirstOrDefaultAsync(x => x.Id == record.Id, cancellationToken);
        if (existing is null)
        {
            db.SessionLogs.Add(new SessionLogEntity
            {
                Id = record.Id,
                TrackDraftId = record.TrackDraftId,
                TrackName = record.TrackName,
                VehicleProfileId = record.VehicleProfileId,
                ProgramMode = record.ProgramMode.ToString(),
                BestLapSeconds = record.BestLapSeconds,
                PayloadJson = json,
                StartedAtUtc = record.StartedAtUtc
            });
        }
        else
        {
            existing.TrackName = record.TrackName;
            existing.ProgramMode = record.ProgramMode.ToString();
            existing.BestLapSeconds = record.BestLapSeconds;
            existing.PayloadJson = json;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SessionLogRecord>> ListAsync(
        Guid? trackDraftId = null,
        int limit = 25,
        CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var query = db.SessionLogs.AsNoTracking();
        if (trackDraftId.HasValue)
            query = query.Where(x => x.TrackDraftId == trackDraftId.Value);

        var rows = (await query.ToListAsync(cancellationToken))
            .OrderByDescending(x => x.StartedAtUtc)
            .Take(Math.Clamp(limit, 1, 100))
            .ToList();

        var list = new List<SessionLogRecord>(rows.Count);
        foreach (var row in rows)
        {
            var parsed = JsonSerializer.Deserialize<SessionLogRecord>(row.PayloadJson, JsonOptions);
            if (parsed is not null)
                list.Add(parsed);
        }

        return list;
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await EnsureTableAsync(db, cancellationToken);

        var entity = await db.SessionLogs.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (entity is not null)
        {
            db.SessionLogs.Remove(entity);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task EnsureTableAsync(CircuitDesignerDbContext db, CancellationToken cancellationToken)
    {
        await db.Database.EnsureCreatedAsync(cancellationToken);
        await db.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS session_logs (
                Id TEXT NOT NULL CONSTRAINT PK_session_logs PRIMARY KEY,
                TrackDraftId TEXT NOT NULL,
                TrackName TEXT NOT NULL,
                VehicleProfileId TEXT NOT NULL,
                ProgramMode TEXT NOT NULL,
                BestLapSeconds REAL NOT NULL,
                PayloadJson TEXT NOT NULL,
                StartedAtUtc TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS IX_session_logs_TrackDraftId_StartedAtUtc
                ON session_logs (TrackDraftId, StartedAtUtc);
            """,
            cancellationToken);
    }
}
