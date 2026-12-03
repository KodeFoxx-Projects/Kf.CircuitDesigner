using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Persistence.SQLite;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kf.CircuitDesigner.IntegrationTests;

public sealed class SqliteTrackProjectStoreTests
{
    [Fact]
    public async Task SaveGetListDelete_RoundTripsOnPhysicalSqliteDatabase()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kf-circuitdesigner-tests", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "test.db");

        try
        {
            var services = new ServiceCollection();
            services.AddAndConfigureSqlite(dbPath);
            await using var provider = services.BuildServiceProvider();

            var store = provider.GetRequiredService<ITrackProjectStore>();
            var id = Guid.NewGuid();
            var draft = new TrackDraft
            {
                Id = id,
                Name = "Test Club Circuit",
                Revision = 2,
                DefaultRoadWidthMeters = 13.5,
                Nodes =
                [
                    new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0), CrossfallDegrees = 3.5 },
                    new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, 0) },
                    new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, 75) },
                    new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 75) }
                ]
            };

            await store.SaveAsync(draft);

            var loaded = await store.GetByIdAsync(id);
            Assert.NotNull(loaded);
            Assert.Equal("Test Club Circuit", loaded.Name);
            Assert.Equal(13.5, loaded.DefaultRoadWidthMeters);
            Assert.Equal(4, loaded.Nodes.Count);
            Assert.Equal(3.5, loaded.Nodes[0].CrossfallDegrees);

            var list = await store.ListAsync();
            Assert.Single(list);
            Assert.Equal(id, list[0].Id);

            await store.DeleteAsync(id);
            Assert.Null(await store.GetByIdAsync(id));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
