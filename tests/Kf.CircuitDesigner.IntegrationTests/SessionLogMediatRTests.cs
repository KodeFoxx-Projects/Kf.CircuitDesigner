using Kf.CircuitDesigner.Core.Application;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Application.Features.RacingLines;
using Kf.CircuitDesigner.Core.Application.Features.Simulation;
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

public sealed class SessionLogMediatRTests
{
    [Fact]
    public async Task HotlapLongRun_PersistsTelemetryAndBrakingZones_ToPhysicalSqlite_AndExportsJsonCsv()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "kf-circuitdesigner-logs", Guid.NewGuid().ToString("N"));
        var dbPath = Path.Combine(tempDir, "sessions.db");
        var exportDir = Path.Combine(tempDir, "exports");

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

            // Run a 2-lap Long Run at 4x single-clock speed to collect factual laps + braking zones
            sim.SetPlaybackRate(4.0);
            sim.StartHotlap(
                track,
                car,
                solved.Value!.MinimumTime,
                DriverStrategy.Balanced,
                "#E10600",
                "#111111",
                rollingStart: true,
                programMode: HotlapProgramMode.LongRun,
                targetLaps: 2);

            SimulationSessionSnapshot snap = sim.GetSnapshot();
            for (var i = 0; i < 400 && snap.CompletedLaps.Count < 1; i++)
            {
                snap = sim.AdvanceWallClock(0.05); // 0.20 s sim per iteration -> up to 80 s sim
            }

            Assert.NotEmpty(snap.CompletedLaps);
            Assert.NotEmpty(snap.LatestBrakingZones);
            Assert.All(snap.LatestBrakingZones, z =>
            {
                Assert.True(z.EntrySpeedMps > z.ApexSpeedMps);
                Assert.True(z.PeakBrakingG >= 0.45);
                Assert.True(z.BrakingDistanceMeters >= 10.0);
            });

            var record = new SessionLogRecord(
                Id: Guid.NewGuid(),
                TrackDraftId: draft.Id,
                TrackName: draft.Name,
                GeometryHash: track.GeometryHash,
                VehicleProfileId: car.Id,
                VehicleName: car.Name,
                ProgramMode: HotlapProgramMode.LongRun,
                Strategy: DriverStrategy.Balanced,
                StartedAtUtc: DateTimeOffset.UtcNow,
                BestLapSeconds: snap.CompletedLaps.Min(l => l.LapTimeSeconds),
                AverageLapSeconds: snap.CompletedLaps.Average(l => l.LapTimeSeconds),
                PeakSpeedMps: snap.CompletedLaps.Max(l => l.PeakSpeedMps),
                PeakLateralG: snap.CompletedLaps.Max(l => l.PeakLateralG),
                PeakBrakingG: snap.LatestBrakingZones.Max(b => b.PeakBrakingG),
                Laps: snap.CompletedLaps.Select(l => new RecordedLapSummary(l.LapNumber, l.LapTimeSeconds, l.SectorTimesSeconds, l.PeakSpeedMps, l.PeakLateralG, l.PeakBrakingG)).ToArray(),
                BrakingZones: snap.LatestBrakingZones);

            // Persist to real SQLite file via CQRS
            var saved = await mediator.Send(new SaveSessionLog.Command(record));
            Assert.True(saved.IsSuccess);

            var loaded = await mediator.Send(new ListSessionLogs.Query(draft.Id));
            var item = Assert.Single(loaded);
            Assert.Equal(HotlapProgramMode.LongRun, item.ProgramMode);
            Assert.Equal(record.Laps.Count, item.Laps.Count);
            Assert.Equal(record.BrakingZones.Count, item.BrakingZones.Count);

            // Export both JSON and CSV files and verify content on disk
            var jsonExport = await mediator.Send(new ExportSessionLog.Command(item, "json", exportDir));
            var csvExport = await mediator.Send(new ExportSessionLog.Command(item, "csv", exportDir));
            Assert.True(jsonExport.IsSuccess && File.Exists(jsonExport.Value!));
            Assert.True(csvExport.IsSuccess && File.Exists(csvExport.Value!));

            var csvText = await File.ReadAllTextAsync(csvExport.Value!);
            Assert.Contains("[LAPS]", csvText);
            Assert.Contains("[BRAKING_ZONES]", csvText);

            // Custom driver profile CRUD on physical SQLite + Race Mode grid injection
            var createdDriver = await mediator.Send(new SaveDriverProfile.Command(
                Name: "Yves Test",
                Code: "YVE",
                BrakingSkill: 0.99,
                CorneringSkill: 0.96,
                ExitSkill: 0.95,
                TyreManagement: 0.97,
                Variability: 0.15,
                Aggression: 0.85));
            Assert.True(createdDriver.IsSuccess);
            Assert.Equal("YVE", createdDriver.Value!.Code);

            var allDrivers = await mediator.Send(new ListDriverProfiles.Query());
            Assert.Contains(allDrivers, d => d.Id == createdDriver.Value.Id && !d.IsBuiltIn);
            Assert.Contains(allDrivers, d => d.Id == DriverProfileCatalog.PredictableId && d.IsBuiltIn);

            // Built-in profiles remain protected from deletion
            var delBuiltIn = await mediator.Send(new DeleteDriverProfile.Command(DriverProfileCatalog.PredictableId));
            Assert.True(delBuiltIn.IsFailure);

            // Race Mode grid includes custom driver alongside diverse built-in archetypes
            var grid = await mediator.Send(new PrepareRaceGrid.Command(track, "formula", 6, 3, true, allDrivers));
            Assert.True(grid.IsSuccess);
            Assert.Contains(grid.Value!.Configuration.Cars, c => c.Code == "YVE");
            Assert.True(grid.Value.Configuration.Cars.Select(c => c.Driver?.ArchetypeLabel).Distinct().Count() >= 3);

            var delCustom = await mediator.Send(new DeleteDriverProfile.Command(createdDriver.Value.Id));
            Assert.True(delCustom.IsSuccess);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
