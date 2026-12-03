using Kf.CircuitDesigner.Core.Application.Features.Assets;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Services.Geometry;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class TrackFurnishingsTests
{
    private readonly TrackCompiler _compiler = new();

    [Fact]
    public void KerbSuggestionGenerator_GeneratesQuads_AndRespectsUserLockedStrips()
    {
        var draft = StarterCircuitFactory.CreateClubGrandPrix();
        var lockedGravel = draft.AddSurfaceStrip(SurfaceMaterial.Gravel, TrackSide.Right, 0.40, 0.48, 7.0, lockedByUser: true);

        var baseCompiled = _compiler.Compile(draft).Value!;
        var suggested = KerbSuggestionGenerator.SuggestForDraft(draft, baseCompiled);

        Assert.NotEmpty(suggested);
        Assert.All(suggested, s => Assert.False(s.LockedByUser));

        draft.ClearUnlockedSurfaceStrips();
        draft.SurfaceStrips.AddRange(suggested);

        var finalCompiled = _compiler.Compile(draft).Value!;
        Assert.Contains(finalCompiled.SurfaceStrips, s => s.Id == lockedGravel.Id && s.LockedByUser);
        Assert.All(finalCompiled.SurfaceStrips, s => Assert.NotEmpty(s.Quads));
    }

    [Fact]
    public void PitLaneGeneratorAndCompiler_BuildsDriveableBranchWithPitBoxes()
    {
        var draft = StarterCircuitFactory.CreateClubGrandPrix();
        var baseCompiled = _compiler.Compile(draft).Value!;

        var pitDraft = PitLaneCompiler.GenerateStarterPitLane(
            baseCompiled.Samples,
            baseCompiled.LengthMeters,
            TrackSide.Right,
            isDrivingReversed: draft.DrivingDirection != draft.AuthoringDirection,
            widthMeters: 10.0,
            speedLimitMps: 22.22);

        draft.SetPitLane(pitDraft);
        var compiled = _compiler.Compile(draft).Value!;

        Assert.NotNull(compiled.PitLane);
        Assert.True(compiled.PitLane.LengthMeters > 100);
        Assert.True(compiled.PitLane.Samples.Count >= 50);
        Assert.True(compiled.PitLane.PitBoxes.Count >= 10, $"Expected >= 10 pit boxes, got {compiled.PitLane.PitBoxes.Count}");
        Assert.True(compiled.PitLane.LimiterEndSampleIndex > compiled.PitLane.LimiterStartSampleIndex);
    }

    [Fact]
    public void ReversingDirection_RemapsCornerOrderAndSpeedTrapStations()
    {
        var draft = StarterCircuitFactory.CreateApexHairpinSprint();
        draft.AuthoringDirection = TravelDirection.Counterclockwise;
        draft.DrivingDirection = TravelDirection.Counterclockwise;
        draft.AddCornerLabel("Alpha", 0.20);
        draft.AddCornerLabel("Omega", 0.75);
        draft.AddSpeedTrap("Main Trap", 0.15);

        var ccw = _compiler.Compile(draft).Value!;
        var alphaCcw = Assert.Single(ccw.CornerLabels, c => c.Name == "Alpha");
        var omegaCcw = Assert.Single(ccw.CornerLabels, c => c.Name == "Omega");
        Assert.True(alphaCcw.ActiveNumber < omegaCcw.ActiveNumber);

        draft.FlipDrivingDirection();
        var cw = _compiler.Compile(draft).Value!;

        // In CW direction, 0.75 authored -> 0.25 active (comes BEFORE 0.20 authored -> 0.80 active).
        var alphaCw = Assert.Single(cw.CornerLabels, c => c.Name == "Alpha");
        var omegaCw = Assert.Single(cw.CornerLabels, c => c.Name == "Omega");
        Assert.True(omegaCw.ActiveNumber < alphaCw.ActiveNumber);

        // Speed trap mirrors cleanly from 0.15 * L to 0.85 * L.
        Assert.Equal(0.85 * cw.LengthMeters, cw.SpeedTraps[0].ActiveSMeters, precision: 0);
    }

    [Fact]
    public async Task AssetCatalogQuery_ReturnsBundledStarterAndKenneyPlaceableProps()
    {
        var handler = new ListAssetCatalog.Handler(new FileAssetCatalogProvider());
        var props = await handler.Handle(new ListAssetCatalog.Query(), CancellationToken.None);

        Assert.True(props.Count >= 24, $"Expected at least 24 placeable props, found {props.Count}");
        Assert.Contains(props, p => p.Id == "starter.grandstand");
        Assert.Contains(props, p => p.Id == "kenney.tree-large");
    }
}
