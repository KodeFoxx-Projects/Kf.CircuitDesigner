using System.Text.Json;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Persistence.SQLite.Entities;
using Microsoft.EntityFrameworkCore;

namespace Kf.CircuitDesigner.Persistence.SQLite.Stores;

public sealed class SqliteTrackProjectStore(IDbContextFactory<CircuitDesignerDbContext> dbFactory) : ITrackProjectStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    public async Task SaveAsync(TrackDraft draft, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var json = JsonSerializer.Serialize(draft, JsonOptions);
        var existing = await db.TrackProjects.FirstOrDefaultAsync(x => x.Id == draft.Id, cancellationToken);
        if (existing is null)
        {
            db.TrackProjects.Add(new TrackProjectEntity
            {
                Id = draft.Id,
                Name = draft.Name,
                Revision = draft.Revision,
                DraftJson = json,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            });
        }
        else
        {
            existing.Name = draft.Name;
            existing.Revision = draft.Revision;
            existing.DraftJson = json;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<TrackDraft?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var entity = await db.TrackProjects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        return entity is null ? null : JsonSerializer.Deserialize<TrackDraft>(entity.DraftJson, JsonOptions);
    }

    public async Task<IReadOnlyList<TrackProjectSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        var rows = await db.TrackProjects
            .AsNoTracking()
            .Select(x => new { x.Id, x.Name, x.Revision, x.UpdatedAtUtc })
            .ToListAsync(cancellationToken);

        return rows
            .OrderByDescending(x => x.UpdatedAtUtc)
            .Select(x => new TrackProjectSummary(x.Id, x.Name, x.Revision, x.UpdatedAtUtc))
            .ToList();
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await db.Database.EnsureCreatedAsync(cancellationToken);

        await db.TrackProjects.Where(x => x.Id == id).ExecuteDeleteAsync(cancellationToken);
    }
}
