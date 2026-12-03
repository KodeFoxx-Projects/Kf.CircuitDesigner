using Kf.CircuitDesigner.Core.Application;
using Kf.CircuitDesigner.Core.Application.Features.RacingLines;
using Kf.CircuitDesigner.Core.Application.Features.Tracks;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Persistence.SQLite;
using Kf.CircuitDesigner.Services.Geometry;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kf.CircuitDesigner.IntegrationTests;

public sealed class TrackLibraryMediatRTests
{
    [Fact]
    public async Task FullCqrsLifecycle_CreateEditSaveListOpenDelete_UsesPhysicalSqlite()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kf-circuitdesigner-cqrs", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "cqrs.db");

        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services
                .AddAndConfigureApplication()
                .AddAndConfigureGeometry()
                .AddAndConfigureSqlite(dbPath);

            await using var provider = services.BuildServiceProvider();
            var mediator = provider.GetRequiredService<IMediator>();

            // 1. Create blank circuit via CQRS
            var created = await mediator.Send(new CreateNewCircuit.Command("CQRS Test GP"));
            Assert.True(created.IsSuccess);
            var draft = created.Value!.Draft;

            // 2. Mutate node via CQRS EditTrackDraft
            var nodeId = draft.Nodes[1].Id;
            var edited = await mediator.Send(new EditTrackDraft.MoveNodeCommand(draft, nodeId, new Vec2(40, -190)));
            Assert.True(edited.IsSuccess);
            Assert.NotEqual(created.Value.Compiled.GeometryHash, edited.Value!.Compiled.GeometryHash);

            // 3. Persist to physical SQLite via SaveTrackDraft
            var saved = await mediator.Send(new SaveTrackDraft.Command(edited.Value.Draft));
            Assert.True(saved.IsSuccess);
            Assert.Equal(2, saved.Value);

            // 4. Verify ListCircuitLibrary surfaces our saved circuit + 5 starters with real SVG paths
            var library = await mediator.Send(new ListCircuitLibrary.Query());
            Assert.Equal(6, library.Count);
            var customCard = Assert.Single(library, c => c.Id == draft.Id);
            Assert.True(customCard.IsSavedInDatabase);
            Assert.NotEmpty(customCard.SvgPathData);
            Assert.True(customCard.LengthMeters > 500);

            // 5. Re-open from SQLite and verify mutated node survived persistence
            var reopened = await mediator.Send(new OpenCircuit.Query(draft.Id));
            Assert.True(reopened.IsSuccess);
            Assert.Equal(new Vec2(40, -190), reopened.Value!.Draft.Nodes[1].PositionMeters);

            // 6. Delete from SQLite
            await mediator.Send(new DeleteTrackProject.Command(draft.Id));
            var afterDelete = await mediator.Send(new ListCircuitLibrary.Query());
            Assert.Equal(5, afterDelete.Count);

            // 7. Live unsaved edits update thumbnail silhouette + edited state & racing-line CQRS query works end-to-end
            var starter = StarterCircuitFactory.CreateClubGrandPrix();
            var stockCard = Assert.Single(afterDelete, c => c.Id == starter.Id);
            Assert.False(stockCard.IsEdited);
            Assert.False(stockCard.HasUnsavedEdits);

            var editedStarter = await mediator.Send(new EditTrackDraft.MoveNodeCommand(
                starter,
                starter.Nodes[3].Id,
                new Vec2(620, 90)));
            Assert.True(editedStarter.IsSuccess);

            var liveLibrary = await mediator.Send(new ListCircuitLibrary.Query(editedStarter.Value!.Draft));
            var editedCard = Assert.Single(liveLibrary, c => c.Id == starter.Id);
            Assert.True(editedCard.IsEdited);
            Assert.True(editedCard.HasUnsavedEdits);
            Assert.NotEqual(stockCard.SvgPathData, editedCard.SvgPathData);
            Assert.NotEmpty(editedCard.PitLaneSvgPathData);

            var racingLine = await mediator.Send(new ComputeRacingLine.Query(
                editedStarter.Value.Compiled,
                "openwheel-formula",
                DriverStrategy.Balanced));
            Assert.True(racingLine.IsSuccess);
            Assert.True(racingLine.Value!.MinimumTime.PredictedLapTimeSeconds < racingLine.Value.Centreline.PredictedLapTimeSeconds);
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
