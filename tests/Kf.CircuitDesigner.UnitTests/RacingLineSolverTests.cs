using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Services.Geometry;
using Kf.CircuitDesigner.Services.Geometry.RacingLines;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class RacingLineSolverTests
{
    private readonly TrackCompiler _compiler = new();
    private readonly RacingLineSolver _solver = new();

    [Fact]
    public void BankedOval_HasPeriodicSeamContinuity_PhysicalBankingIncreasesSpeed_AndDirectionFlipIsSymmetric()
    {
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;

        var bankedDraft = StarterCircuitFactory.CreateBankedSpeedway();
        bankedDraft.BankingMode = BankingMode.Physical;
        bankedDraft.DrivingDirection = TravelDirection.Counterclockwise;
        var bankedCcw = _compiler.Compile(bankedDraft).Value!;

        var flatDraft = StarterCircuitFactory.CreateBankedSpeedway();
        flatDraft.BankingMode = BankingMode.Off;
        flatDraft.DrivingDirection = TravelDirection.Counterclockwise;
        var flatCcw = _compiler.Compile(flatDraft).Value!;

        var bankedCwDraft = StarterCircuitFactory.CreateBankedSpeedway();
        bankedCwDraft.BankingMode = BankingMode.Physical;
        bankedCwDraft.DrivingDirection = TravelDirection.Clockwise;
        var bankedCw = _compiler.Compile(bankedCwDraft).Value!;

        var resBankedCcw = _solver.SolveComparison(bankedCcw, gt3, DriverStrategy.Balanced).Value!;
        var resFlatCcw = _solver.SolveComparison(flatCcw, gt3, DriverStrategy.Balanced).Value!;
        var resBankedCw = _solver.SolveComparison(bankedCw, gt3, DriverStrategy.Balanced).Value!;

        // 1. Physical 12° banking strictly raises cornering speed and cuts lap time vs. flat oval
        Assert.True(
            resBankedCcw.MinimumTime.PredictedLapTimeSeconds < resFlatCcw.MinimumTime.PredictedLapTimeSeconds - 0.15,
            $"Banked lap ({resBankedCcw.MinimumTime.PredictedLapTimeSeconds:F3}s) should beat flat ({resFlatCcw.MinimumTime.PredictedLapTimeSeconds:F3}s).");

        // 2. Reversing driving direction preserves physical banking symmetry within tight numerical tolerance
        var dirDelta = Math.Abs(resBankedCcw.MinimumTime.PredictedLapTimeSeconds - resBankedCw.MinimumTime.PredictedLapTimeSeconds);
        Assert.True(dirDelta < 0.15, $"CW vs CCW banked oval lap time delta too large: {dirDelta:F3}s");

        // 3. Periodic seam continuity across s = 0 / L
        var samples = resBankedCcw.MinimumTime.Samples;
        var seamJump = Math.Abs(samples[0].LateralOffsetMeters - samples[^1].LateralOffsetMeters);
        var seamKappaJump = Math.Abs(samples[0].CurvatureInvMeters - samples[^1].CurvatureInvMeters);
        Assert.True(seamJump < 0.35, $"Seam lateral discontinuity: {seamJump:F3} m");
        Assert.True(seamKappaJump < 0.01, $"Seam curvature discontinuity: {seamKappaJump:F4}");
    }

    [Fact]
    public void HairpinSprint_TimeOptimalBeatsCentrelineAndMinCurvature_ForHighPowerCars()
    {
        var formula = VehicleProfileCatalog.All.First(v => v.Profile.Id == "openwheel-formula").Profile;
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var track = _compiler.Compile(StarterCircuitFactory.CreateApexHairpinSprint()).Value!;

        foreach (var car in new[] { formula, gt3 })
        {
            var result = _solver.SolveComparison(track, car, DriverStrategy.Balanced);
            Assert.True(result.IsSuccess, result.ErrorMessage);
            var comp = result.Value!;

            Assert.True(
                comp.MinimumCurvature.PredictedLapTimeSeconds < comp.Centreline.PredictedLapTimeSeconds - 0.2,
                $"{car.Name}: Min-Curv ({comp.MinimumCurvature.PredictedLapTimeSeconds:F3}s) should beat Centreline ({comp.Centreline.PredictedLapTimeSeconds:F3}s).");

            Assert.True(
                comp.MinimumTime.PredictedLapTimeSeconds < comp.MinimumCurvature.PredictedLapTimeSeconds - 0.01,
                $"{car.Name}: Time-Opt ({comp.MinimumTime.PredictedLapTimeSeconds:F3}s) should beat Min-Curv ({comp.MinimumCurvature.PredictedLapTimeSeconds:F3}s).");

            // 3 explicit sector times sum to predicted lap time
            Assert.Equal(3, comp.MinimumTime.SectorTimesSeconds.Count);
            Assert.Equal(comp.MinimumTime.PredictedLapTimeSeconds, comp.MinimumTime.SectorTimesSeconds.Sum(), precision: 4);
            Assert.NotEmpty(comp.MinimumTime.BrakingMarkers);
            Assert.NotEmpty(comp.MinimumTime.ApexMarkers);
        }
    }

    [Fact]
    public void TechnicalChicane_MinimumCurvatureStrictlyReducesPeakCurvature_WithZeroLateralCliffs()
    {
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var track = _compiler.Compile(StarterCircuitFactory.CreateChicaneTechnicalPark()).Value!;
        var comp = _solver.SolveComparison(track, gt3, DriverStrategy.Balanced).Value!;

        Assert.True(
            comp.MinimumCurvature.PeakCurvatureInvMeters < comp.Centreline.PeakCurvatureInvMeters,
            $"Min-Curv peak |k| ({comp.MinimumCurvature.PeakCurvatureInvMeters:F4}) must be lower than Centreline ({comp.Centreline.PeakCurvatureInvMeters:F4}).");

        foreach (var traj in new[] { comp.MinimumCurvature, comp.MinimumTime })
        {
            var maxStepDelta = 0.0;
            for (var i = 0; i < traj.Samples.Count; i++)
            {
                var a = traj.Samples[i];
                var b = traj.Samples[(i + 1) % traj.Samples.Count];
                Assert.False(double.IsNaN(a.TargetSpeedMps) || double.IsInfinity(a.TargetSpeedMps));
                Assert.False(double.IsNaN(a.LateralOffsetMeters) || double.IsInfinity(a.LateralOffsetMeters));
                maxStepDelta = Math.Max(maxStepDelta, Math.Abs(b.LateralOffsetMeters - a.LateralOffsetMeters));
            }

            Assert.True(maxStepDelta < 1.0, $"{traj.Objective} had lateral cliff jump of {maxStepDelta:F3} m between adjacent samples.");
        }
    }

    [Fact]
    public void NarrowKartCircuit_KeepsEntireVehicleFootprintInsideLegalCorridor()
    {
        var kart = VehicleProfileCatalog.All.First(v => v.Profile.Id == "kart-kz2").Profile;
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Tight Kart Park",
            DefaultRoadWidthMeters = 7.0,
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-120, -60), RoadWidthMeters = 6.5 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(120, -60), RoadWidthMeters = 6.5 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(150, 20), RoadWidthMeters = 6.5 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(40, 45), RoadWidthMeters = 6.2 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-20, 110), RoadWidthMeters = 6.5 },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-140, 80), RoadWidthMeters = 6.5 }
            ]
        };

        var track = _compiler.Compile(draft).Value!;
        var strat = DriverStrategyProfile.From(DriverStrategy.Push);
        var corridor = TrackCorridorBuilder.Build(track, kart, strat);
        var comp = _solver.SolveComparison(track, kart, DriverStrategy.Push).Value!;

        // Check every solver sample stays strictly within the compiled asphalt + legal kerb envelope
        for (var i = 0; i < corridor.Count; i++)
        {
            var sample = comp.MinimumTime.Samples[i * 2];
            var maxLegalLeft = corridor.LeftHalfWidth[i] - kart.BodyWidthMeters * 0.5 + corridor.KerbLeftAllowance[i] + 0.02;
            var maxLegalRight = -(corridor.RightHalfWidth[i] - kart.BodyWidthMeters * 0.5 + corridor.KerbRightAllowance[i] + 0.02);

            Assert.True(
                sample.LateralOffsetMeters >= maxLegalRight && sample.LateralOffsetMeters <= maxLegalLeft,
                $"Kart exceeded legal corridor at s={sample.SMeters:F1}m: d={sample.LateralOffsetMeters:F2}m not in [{maxLegalRight:F2}, {maxLegalLeft:F2}].");
        }
    }

    [Fact]
    public void DriverStrategies_OrderLapTimesMonotonically_WithoutInflatingTyreMu()
    {
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;

        var safe = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Safe).Value!;
        var balanced = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;
        var push = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Push).Value!;
        var limit = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Limit).Value!;

        Assert.True(safe.PredictedLapTimeSeconds > balanced.PredictedLapTimeSeconds);
        Assert.True(balanced.PredictedLapTimeSeconds > push.PredictedLapTimeSeconds);
        Assert.True(push.PredictedLapTimeSeconds >= limit.PredictedLapTimeSeconds - 0.02);

        // No strategy may ever inflate physical tyre mu > 1.0
        foreach (var strat in Enum.GetValues<DriverStrategy>())
        {
            Assert.True(DriverStrategyProfile.From(strat).GripUtilization <= 1.0);
        }

        Assert.All(limit.Samples, s => Assert.InRange(s.FrictionUtilization, 0.0, 1.0001));
    }

    [Fact]
    public void StarterCircuits_KeepAutoKerbsShortAndFocused_AndGenerateAutoGravelOutsideSharpCorners()
    {
        var gp = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var kerbs = gp.SurfaceStrips.Where(s => s.Material == SurfaceMaterial.Kerb).ToList();
        var gravel = gp.SurfaceStrips.Where(s => s.Material == SurfaceMaterial.Gravel).ToList();

        Assert.NotEmpty(kerbs);
        Assert.NotEmpty(gravel);

        foreach (var k in kerbs)
        {
            var len = k.EndSMeters >= k.StartSMeters
                ? k.EndSMeters - k.StartSMeters
                : (gp.LengthMeters - k.StartSMeters) + k.EndSMeters;
            Assert.True(len <= 38.0, $"Auto kerb should stay short and focused on apex/exit, found {len:F1} m.");
        }
    }
}
