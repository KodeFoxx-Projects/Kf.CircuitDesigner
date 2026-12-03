using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Services.Geometry;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class TrackCompilerTests
{
    private readonly TrackCompiler _compiler = new();

    [Fact]
    public void AllStarterCircuits_CompileCleanly_WithZeroErrors()
    {
        var starters = StarterCircuitFactory.CreateAll();
        Assert.Equal(5, starters.Count);

        foreach (var draft in starters)
        {
            var result = _compiler.Compile(draft);
            Assert.True(result.IsSuccess, $"{draft.Name} failed: {result.ErrorMessage}");

            var compiled = result.Value!;
            Assert.False(compiled.HasErrors, $"{draft.Name} had geometry errors: {string.Join("; ", compiled.Diagnostics.Select(d => d.Message))}");
            Assert.True(compiled.LengthMeters > 900, $"{draft.Name} unexpectedly short: {compiled.LengthMeters} m");
            Assert.True(compiled.Samples.Count > 900);
            Assert.Equal(3, compiled.SectorGates.Count);
            Assert.Equal(3, compiled.SectorZones.Count);
            Assert.NotNull(compiled.PitLane);
            Assert.True(compiled.PitLane.PitBoxes.Count >= 10, $"{draft.Name} pit lane must have >= 10 pit boxes.");
            Assert.NotEmpty(compiled.CornerLabels);
            Assert.NotEmpty(compiled.SpeedTraps);
            Assert.NotEmpty(compiled.Scenery);
            Assert.Equal(draft.Nodes.Count, compiled.ControlNodes.Count);
        }
    }

    [Fact]
    public void ClosedLoop_HasSmoothSeamContinuity_AcrossStartFinish()
    {
        var oval = StarterCircuitFactory.CreateBankedSpeedway();
        var compiled = _compiler.Compile(oval).Value!;

        var first = compiled.Samples[0];
        var last = compiled.Samples[^1];

        // Spacing between last sample and first sample should match uniform step (~1 m).
        var seamDist = Vec2.Distance(last.PositionMeters, first.PositionMeters);
        Assert.InRange(seamDist, 0.5, 1.5);

        // Tangents across start/finish seam should align smoothly.
        var dot = Vec2.Dot(last.Tangent, first.Tangent);
        Assert.True(dot > 0.995, $"Seam tangent discontinuity: dot={dot}");
    }

    [Fact]
    public void ReversingDrivingDirection_PreservesWorldBanking_AndRemapsSurfaceStrips()
    {
        var ccwDraft = StarterCircuitFactory.CreateBankedSpeedway();
        ccwDraft.AuthoringDirection = TravelDirection.Counterclockwise;
        ccwDraft.DrivingDirection = TravelDirection.Counterclockwise;
        ccwDraft.AutoKerbs = false;
        ccwDraft.AutoGravel = false;
        ccwDraft.SurfaceStrips.Add(new SurfaceStripDraft
        {
            Id = Guid.NewGuid(),
            Material = SurfaceMaterial.Kerb,
            AuthoredSide = TrackSide.Left,
            AuthoredStartFraction = 0.20,
            AuthoredEndFraction = 0.30,
            WidthMeters = 1.5
        });

        var ccw = _compiler.Compile(ccwDraft).Value!;

        ccwDraft.DrivingDirection = TravelDirection.Clockwise;
        var cw = _compiler.Compile(ccwDraft).Value!;

        Assert.Equal(ccw.LengthMeters, cw.LengthMeters, precision: 6);

        // At midpoint s = L/2, reversed driving direction must flip curvature sign AND crossfall sign
        // so the physical world-space banking slope never inverts.
        var midCcw = ccw.Samples[ccw.Samples.Count / 4];
        var mirrorIdx = (cw.Samples.Count - ccw.Samples.Count / 4) % cw.Samples.Count;
        var midCw = cw.Samples[mirrorIdx];

        Assert.Equal(-midCcw.CurvatureInvMeters, midCw.CurvatureInvMeters, precision: 4);
        Assert.Equal(-midCcw.ActiveCrossfallDegrees, midCw.ActiveCrossfallDegrees, precision: 4);

        // Authored Left kerb on [0.20, 0.30] must become Right kerb on [0.70, 0.80] in CW driving frame.
        var stripCcw = Assert.Single(ccw.SurfaceStrips);
        var stripCw = Assert.Single(cw.SurfaceStrips);
        Assert.Equal(TrackSide.Left, stripCcw.ActiveSide);
        Assert.Equal(TrackSide.Right, stripCw.ActiveSide);
        Assert.Equal(0.70 * cw.LengthMeters, stripCw.StartSMeters, precision: 3);
        Assert.Equal(0.80 * cw.LengthMeters, stripCw.EndSMeters, precision: 3);
    }

    [Fact]
    public void RealisticTightChicane_CompilesWithoutBlockingErrors()
    {
        // Tight 90-degree bus-stop chicane on a 12 m road — valid in real motorsport.
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Bus Stop Chicane",
            DefaultRoadWidthMeters = 12.0,
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-140, -60) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-20, -60), HandleOutMeters = new Vec2(18, 0), HandleInMeters = new Vec2(-18, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0), HandleOutMeters = new Vec2(18, 0), HandleInMeters = new Vec2(-18, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(140, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(140, 120) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-140, 120) }
            ]
        };

        var compiled = _compiler.Compile(draft).Value!;
        Assert.False(compiled.HasErrors, $"Tight chicane should not emit blocking errors: {string.Join("; ", compiled.Diagnostics.Select(d => d.Message))}");
    }

    [Fact]
    public void SevereCollapsedFoldover_TriggersEdgePinchError()
    {
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Collapsed Hairpin",
            DefaultRoadWidthMeters = 24.0,
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(80, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(82, 10) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 12) }
            ]
        };

        var compiled = _compiler.Compile(draft).Value!;
        Assert.Contains(compiled.Diagnostics, d => d.Code == "edge-pinch" && d.Severity == "error");
    }

    [Fact]
    public void CrossingFigureEight_TriggersSelfIntersectionDiagnostic()
    {
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Figure Eight",
            DefaultRoadWidthMeters = 10.0,
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-100, -60) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, 60) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, -60) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(-100, 60) }
            ]
        };

        var compiled = _compiler.Compile(draft).Value!;
        Assert.Contains(compiled.Diagnostics, d => d.Code == "self-intersection" && d.Severity == "error");
    }
}
