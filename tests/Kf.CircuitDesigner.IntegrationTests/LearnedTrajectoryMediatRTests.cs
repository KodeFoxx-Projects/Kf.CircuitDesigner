using Kf.CircuitDesigner.Core.Application;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Application.Features.RacingLines;
using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Persistence.SQLite;
using Kf.CircuitDesigner.Services.Geometry;
using Kf.CircuitDesigner.Services.Simulation;
using MediatR;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kf.CircuitDesigner.IntegrationTests;

public sealed class LearnedTrajectoryMediatRTests
{
    [Fact]
    public async Task AutoLearnHotlap_PersistsAndReloadsEmpiricalTrajectory_FromPhysicalSqlite()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kf-circuitdesigner-learned", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "learned.db");

        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services
                .AddAndConfigureApplication()
                .AddAndConfigureGeometry()
                .AddAndConfigureSimulation()
                .AddAndConfigureSqlite(dbPath);

            await using var provider = services.BuildServiceProvider();
            var mediator = provider.GetRequiredService<IMediator>();
            var compiler = provider.GetRequiredService<ITrackCompiler>();
            var sim = provider.GetRequiredService<ISimulationSessionService>();

            var draft = StarterCircuitFactory.CreateClubGrandPrix();
            var track = compiler.Compile(draft).Value!;
            var car = VehicleProfileCatalog.All[0].Profile;

            var solved = await mediator.Send(new ComputeRacingLine.Query(track, car.Id, DriverStrategy.Balanced));
            Assert.True(solved.IsSuccess);

            sim.SetPlaybackRate(4.0);
            sim.StartHotlap(
                track,
                car,
                solved.Value!.MinimumTime,
                DriverStrategy.Balanced,
                "#E10600",
                "#111111",
                rollingStart: true,
                programMode: HotlapProgramMode.QualifyingPush,
                targetLaps: 2,
                driver: DriverProfileCatalog.DefaultPredictable,
                sessionSeed: 42,
                surfaceCondition: TrackSurfaceCondition.Dry,
                autoLearn: true);

            SimulationSessionSnapshot snap = sim.GetSnapshot();
            for (var i = 0; i < 650 && snap.CompletedLaps.Count < 2; i++)
            {
                snap = sim.AdvanceWallClock(0.05);
            }

            Assert.True(snap.CompletedLaps.Count >= 2, $"Expected >= 2 laps, completed {snap.CompletedLaps.Count}.");
            Assert.NotNull(snap.LearningFeedback);

            var updated = sim.ConsumeUpdatedLearnedProfiles();
            Assert.NotEmpty(updated);

            foreach (var profile in updated)
            {
                var saveRes = await mediator.Send(new SaveLearnedTrajectory.Command(profile));
                Assert.True(saveRes.IsSuccess);
            }

            // Reload from physical SQLite database and verify round-trip integrity
            var reloaded = await mediator.Send(new ListLearnedTrajectories.Query(track.GeometryHash, car.Id));
            var stored = Assert.Single(reloaded);
            Assert.Equal(track.GeometryHash, stored.GeometryHash);
            Assert.Equal(car.Id, stored.VehicleProfileId);
            Assert.True(stored.CleanLapsAnalyzed >= 1);
            Assert.NotEmpty(stored.CornerInsights);
            Assert.Equal(RacingLineObjective.EmpiricalLearned, stored.LearnedTrajectory.Objective);
            Assert.True(stored.BestRealizedLapSeconds > 10.0);

            // Clear via CQRS and verify removal
            var cleared = await mediator.Send(new ClearLearnedTrajectory.Command(track.GeometryHash, car.Id));
            Assert.True(cleared.IsSuccess);
            var afterClear = await mediator.Send(new ListLearnedTrajectories.Query(track.GeometryHash, car.Id));
            Assert.Empty(afterClear);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
