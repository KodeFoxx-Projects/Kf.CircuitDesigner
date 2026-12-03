using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Services.Geometry;
using Kf.CircuitDesigner.Services.Geometry.RacingLines;
using Kf.CircuitDesigner.Services.Simulation;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class TrajectoryLearningTests
{
    private readonly TrackCompiler _compiler = new();
    private readonly RacingLineSolver _solver = new();

    [Fact]
    public void LearnFromLap_RejectsOffTrackAndCollisionLaps_WithoutCorruptingTrajectory()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var car = VehicleProfileCatalog.All[0].Profile;
        var baseline = _solver.Solve(track, car, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

        var syntheticSamples = BuildSyntheticTelemetry(baseline, speedScale: 1.03, lateralShiftMeters: 1.2);
        var offTrackLap = new RecordedLap(
            LapNumber: 1,
            LapTimeSeconds: baseline.PredictedLapTimeSeconds * 0.97,
            SectorTimesSeconds: [15.0, 16.0, 15.0],
            PeakSpeedMps: baseline.TopSpeedMps,
            PeakLateralG: 2.5,
            PeakBrakingG: 3.5,
            Samples: syntheticSamples,
            IsCleanLap: false,
            HadOffTrack: true,
            DriverName: "Corner Cutter");

        var outcome = TrajectoryLearningEngine.LearnFromLap(track, car, baseline, offTrackLap, existingProfile: null);

        Assert.False(outcome.Accepted);
        Assert.Equal(0, outcome.Profile.CleanLapsAnalyzed);
        Assert.Equal(1, outcome.Profile.RejectedLapsCount);
        Assert.Equal(0, outcome.Profile.AcceptedCornerUpdates);
        Assert.Contains("off-track", outcome.StatusMessage, StringComparison.OrdinalIgnoreCase);

        var collisionLap = offTrackLap with { HadOffTrack = false, HadCollision = true };
        var outcome2 = TrajectoryLearningEngine.LearnFromLap(track, car, baseline, collisionLap, outcome.Profile);
        Assert.False(outcome2.Accepted);
        Assert.Equal(2, outcome2.Profile.RejectedLapsCount);
        Assert.Contains("contact", outcome2.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LearnFromLap_Level1And2_CapturesBestLapInsightsAndRefinesCornersWithinCorridor()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var car = VehicleProfileCatalog.All[0].Profile;
        var baseline = _solver.Solve(track, car, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

        // Clean Lap 1: baseline empirical run
        var lap1Samples = BuildSyntheticTelemetry(baseline, speedScale: 0.94, lateralShiftMeters: 0.0);
        var lap1 = new RecordedLap(
            LapNumber: 1,
            LapTimeSeconds: baseline.PredictedLapTimeSeconds / 0.94,
            SectorTimesSeconds: [18.0, 19.0, 18.0],
            PeakSpeedMps: baseline.TopSpeedMps * 0.94,
            PeakLateralG: 2.2,
            PeakBrakingG: 3.0,
            Samples: lap1Samples,
            IsCleanLap: true,
            AverageTyreCondition: 1.0,
            SurfaceCondition: TrackSurfaceCondition.Dry,
            DriverName: "Predictable");

        var res1 = TrajectoryLearningEngine.LearnFromLap(track, car, baseline, lap1, existingProfile: null);
        Assert.True(res1.Accepted);
        Assert.True(res1.NewBestRealizedLap);
        Assert.Equal(TrajectoryCircumstance.DryQualifying, res1.Circumstance);
        Assert.NotEmpty(res1.Profile.CornerInsights);
        Assert.NotEmpty(res1.Profile.BestRealizedLapSamples);

        // Clean Lap 2: faster real line shifted +0.65 m inside safe corridor
        var lap2Samples = BuildSyntheticTelemetry(baseline, speedScale: 0.99, lateralShiftMeters: 0.65);
        var lap2 = lap1 with
        {
            LapNumber = 2,
            LapTimeSeconds = baseline.PredictedLapTimeSeconds / 0.99,
            Samples = lap2Samples,
            DriverName = "M. Apex"
        };

        var res2 = TrajectoryLearningEngine.LearnFromLap(track, car, baseline, lap2, res1.Profile);
        Assert.True(res2.Accepted);
        Assert.True(res2.NewBestRealizedLap);
        Assert.True(res2.CornersImproved > 0, "Faster clean Lap 2 should improve corner windows.");
        Assert.True(res2.Profile.BestRealizedLapSeconds < res1.Profile.BestRealizedLapSeconds);
        Assert.True(res2.Profile.CompositeBestLapSeconds <= res2.Profile.BestRealizedLapSeconds + 1e-6);
        Assert.Equal(RacingLineObjective.EmpiricalLearned, res2.Profile.LearnedTrajectory.Objective);

        // Every learned trajectory sample MUST stay strictly inside the legal vehicle-width track corridor!
        var halfCar = car.BodyWidthMeters * 0.5 + 0.25;
        var totalL = track.LengthMeters;
        foreach (var s in res2.Profile.LearnedTrajectory.Samples)
        {
            var idx = Math.Clamp((int)Math.Floor(s.SMeters / totalL * track.Samples.Count) % track.Samples.Count, 0, track.Samples.Count - 1);
            var trk = track.Samples[idx];
            Assert.InRange(s.LateralOffsetMeters, -(trk.RightHalfWidthMeters - halfCar) - 0.1, (trk.LeftHalfWidthMeters - halfCar) + 0.1);
        }
    }

    [Fact]
    public void Level3Circumstances_SeparateDryWornWetAndPassingArcs_AndBiasTacticalPlanner()
    {
        var track = _compiler.Compile(StarterCircuitFactory.CreateClubGrandPrix()).Value!;
        var gt3 = VehicleProfileCatalog.All.First(v => v.Profile.Id == "gt3-endurance").Profile;
        var baseline = _solver.Solve(track, gt3, RacingLineObjective.MinimumTime, DriverStrategy.Balanced).Value!;

        Assert.Equal(TrajectoryCircumstance.DryQualifying, TrajectoryLearningEngine.ClassifyCircumstance(TrackSurfaceCondition.Dry, false, 0.99));
        Assert.Equal(TrajectoryCircumstance.DryWornTyres, TrajectoryLearningEngine.ClassifyCircumstance(TrackSurfaceCondition.Dry, false, 0.92));
        Assert.Equal(TrajectoryCircumstance.WetTrack, TrajectoryLearningEngine.ClassifyCircumstance(TrackSurfaceCondition.Wet, false, 1.00));
        Assert.Equal(TrajectoryCircumstance.RaceTrafficAlternate, TrajectoryLearningEngine.ClassifyCircumstance(TrackSurfaceCondition.Dry, true, 0.99));

        // Record empirically validated Right-side clean passes at Turn 1
        var seed = TrajectoryLearningEngine.CreateSeedProfile(track, gt3, baseline, TrajectoryCircumstance.RaceTrafficAlternate);
        var t1S = track.CornerLabels.OrderBy(c => c.ActiveSMeters).First().ActiveSMeters;
        var updated = TrajectoryLearningEngine.RecordCleanPassingArc(track, seed, t1S, TrackSide.Right, -2.2, 48.0);
        updated = TrajectoryLearningEngine.RecordCleanPassingArc(track, updated, t1S, TrackSide.Right, -2.0, 50.0);

        var arc = Assert.Single(updated.PassingArcs);
        Assert.Equal(TrackSide.Right, arc.PreferredSide);
        Assert.Equal(2, arc.CleanPassCount);
        Assert.Equal(50.0, arc.AchievedSpeedMps);

        // Wet track physics strictly reduces peak lateral acceleration vs Dry (honest grip scaling <= 1.0)
        var dryCar = new VehiclePhysicsBody { X = track.Samples[0].PositionMeters.X, Y = track.Samples[0].PositionMeters.Y, HeadingRad = track.Samples[0].HeadingRadians, Vx = 45.0 };
        var wetCar = new VehiclePhysicsBody { X = dryCar.X, Y = dryCar.Y, HeadingRad = dryCar.HeadingRad, Vx = 45.0 };
        var steerInput = new CarActuatorInputs(0.18, Throttle: 0.4, Brake: 0.0);
        for (var i = 0; i < 40; i++)
        {
            DynamicBicycleModel.Step(dryCar, gt3, track, steerInput, SimulationClock.FixedDtSeconds, 1.0, TrackSurfaceCondition.Dry);
            DynamicBicycleModel.Step(wetCar, gt3, track, steerInput, SimulationClock.FixedDtSeconds, 1.0, TrackSurfaceCondition.Wet);
        }
        Assert.True(Math.Abs(wetCar.MeasuredAyMps2) < Math.Abs(dryCar.MeasuredAyMps2),
            $"Wet lateral acceleration ({Math.Abs(wetCar.MeasuredAyMps2):F2}) must be strictly lower than Dry ({Math.Abs(dryCar.MeasuredAyMps2):F2}).");
    }

    private static TelemetryPoint[] BuildSyntheticTelemetry(PlannedTrajectory traj, double speedScale, double lateralShiftMeters)
    {
        var pts = new List<TelemetryPoint>(traj.Samples.Count);
        var elapsed = 0.0;
        for (var i = 0; i < traj.Samples.Count; i++)
        {
            var s = traj.Samples[i];
            if (i > 0)
            {
                var ds = Math.Max(0.5, s.SMeters - traj.Samples[i - 1].SMeters);
                elapsed += ds / Math.Max(4.0, s.TargetSpeedMps * speedScale);
            }

            pts.Add(new TelemetryPoint(
                SMeters: s.SMeters,
                LapTimeSec: elapsed,
                SpeedMps: s.TargetSpeedMps * speedScale,
                Throttle: s.ThrottleDemand,
                Brake: s.BrakeDemand,
                AxMps2: s.TargetAxMps2,
                AyMps2: s.TargetAyMps2,
                TyreUtilization: s.FrictionUtilization,
                LateralOffsetMeters: s.LateralOffsetMeters + lateralShiftMeters,
                Gear: 4,
                EngineRpm: 9500,
                X: s.PositionMeters.X,
                Y: s.PositionMeters.Y,
                HeadingRadians: s.HeadingRadians,
                SteerRadians: 0.05,
                SlipAngleRad: 0.04,
                Surface: SurfaceMaterial.Asphalt));
        }

        return pts.ToArray();
    }
}
