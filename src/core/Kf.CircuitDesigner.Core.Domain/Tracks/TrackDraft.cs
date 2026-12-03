using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Core.Domain.Tracks;

/// <summary>
/// Editable authored circuit definition stored in canonical authoring coordinates (world metres).
/// Owns all structural editing invariants (minimum nodes, width/banking bounds, surfaces, pit lane, sectors, scenery).
/// </summary>
public sealed class TrackDraft
{
    public const int MinimumNodes = 4;
    public const double MinRoadWidthMeters = 4.0;
    public const double MaxRoadWidthMeters = 30.0;
    public const double MaxAbsCrossfallDegrees = 25.0;

    public required Guid Id { get; init; }
    public required string Name { get; set; }
    public string Description { get; set; } = string.Empty;
    public int Revision { get; set; } = 1;
    public TravelDirection AuthoringDirection { get; set; } = TravelDirection.Counterclockwise;
    public TravelDirection DrivingDirection { get; set; } = TravelDirection.Counterclockwise;
    public double DefaultRoadWidthMeters { get; set; } = 12.0;
    public BankingMode BankingMode { get; set; } = BankingMode.Physical;
    /// <summary>When true, TrackCompiler automatically places short realistic apex &amp; exit kerbs on corners.</summary>
    public bool AutoKerbs { get; set; } = true;
    /// <summary>When true, TrackCompiler automatically places FIA gravel runoff traps outside sharp corners.</summary>
    public bool AutoGravel { get; set; } = true;
    /// <summary>When true and no custom PitLane is authored, TrackCompiler auto-draws a pit lane with >= 10 pit boxes.</summary>
    public bool AutoPitLane { get; set; } = true;
    /// <summary>When true, TrackCompiler automatically dresses start gantry, pit building, grandstands, tyre walls, and trees.</summary>
    public bool AutoScenery { get; set; } = true;

    public List<TrackControlNode> Nodes { get; set; } = [];
    public List<SurfaceStripDraft> SurfaceStrips { get; set; } = [];
    public PitLaneDraft? PitLane { get; set; }
    public SectorGatesDraft Sectors { get; set; } = new();
    public List<CornerLabelDraft> CornerLabels { get; set; } = [];
    public List<SpeedTrapDraft> SpeedTraps { get; set; } = [];
    public List<SceneryItemDraft> Scenery { get; set; } = [];

    public Result<TrackControlNode> MoveNode(Guid nodeId, Vec2 positionMeters)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
            return Result<TrackControlNode>.Failure("node-not-found", "Control node not found.");

        if (!double.IsFinite(positionMeters.X) || !double.IsFinite(positionMeters.Y))
            return Result<TrackControlNode>.Failure("invalid-position", "Node coordinates must be finite.");

        node.PositionMeters = positionMeters;
        return Result<TrackControlNode>.Success(node);
    }

    public Result<TrackControlNode> UpdateNodeHandles(Guid nodeId, Vec2 handleInMeters, Vec2 handleOutMeters, bool symmetric)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
            return Result<TrackControlNode>.Failure("node-not-found", "Control node not found.");

        node.SymmetricHandles = symmetric;
        node.HandleOutMeters = handleOutMeters;
        node.HandleInMeters = symmetric ? handleOutMeters * -1.0 : handleInMeters;
        return Result<TrackControlNode>.Success(node);
    }

    public Result<TrackControlNode> ResetNodeHandles(Guid nodeId)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
            return Result<TrackControlNode>.Failure("node-not-found", "Control node not found.");

        node.HandleInMeters = null;
        node.HandleOutMeters = null;
        node.SymmetricHandles = true;
        return Result<TrackControlNode>.Success(node);
    }

    public Result<TrackControlNode> SetNodeGeometry(Guid nodeId, double? roadWidthMeters, double crossfallDegrees)
    {
        var node = Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null)
            return Result<TrackControlNode>.Failure("node-not-found", "Control node not found.");

        node.RoadWidthMeters = roadWidthMeters.HasValue
            ? Math.Clamp(roadWidthMeters.Value, MinRoadWidthMeters, MaxRoadWidthMeters)
            : null;
        node.CrossfallDegrees = Math.Clamp(crossfallDegrees, -MaxAbsCrossfallDegrees, MaxAbsCrossfallDegrees);
        return Result<TrackControlNode>.Success(node);
    }

    public Result<TrackControlNode> InsertNodeAfter(int afterIndex, Vec2 positionMeters)
    {
        if (Nodes.Count == 0)
            return Result<TrackControlNode>.Failure("empty-track", "Cannot insert into an empty track.");

        var clamped = Math.Clamp(afterIndex, 0, Nodes.Count - 1);
        var inserted = new TrackControlNode
        {
            Id = Guid.NewGuid(),
            PositionMeters = positionMeters,
            SymmetricHandles = true
        };
        Nodes.Insert(clamped + 1, inserted);
        return Result<TrackControlNode>.Success(inserted);
    }

    public Result<bool> RemoveNode(Guid nodeId)
    {
        if (Nodes.Count <= MinimumNodes)
            return Result<bool>.Failure("min-nodes", $"A closed circuit requires at least {MinimumNodes} control nodes.");

        var idx = Nodes.FindIndex(n => n.Id == nodeId);
        if (idx < 0)
            return Result<bool>.Failure("node-not-found", "Control node not found.");

        Nodes.RemoveAt(idx);
        return Result<bool>.Success(true);
    }

    public void UpdateSettings(
        string name,
        double defaultRoadWidthMeters,
        TravelDirection drivingDirection,
        BankingMode bankingMode,
        bool? autoKerbs = null)
    {
        if (!string.IsNullOrWhiteSpace(name))
            Name = name.Trim();

        DefaultRoadWidthMeters = Math.Clamp(defaultRoadWidthMeters, MinRoadWidthMeters, MaxRoadWidthMeters);
        DrivingDirection = drivingDirection;
        BankingMode = bankingMode;
        if (autoKerbs.HasValue)
            AutoKerbs = autoKerbs.Value;
    }

    public void FlipDrivingDirection()
    {
        DrivingDirection = DrivingDirection == TravelDirection.Clockwise
            ? TravelDirection.Counterclockwise
            : TravelDirection.Clockwise;
    }

    // --- Milestone 2: Surface Strips (Kerbs, Gravel, Grass, Runoff) ---

    public SurfaceStripDraft AddSurfaceStrip(
        SurfaceMaterial material,
        TrackSide authoredSide,
        double authoredStartFraction,
        double authoredEndFraction,
        double widthMeters,
        bool lockedByUser = true)
    {
        var strip = new SurfaceStripDraft
        {
            Id = Guid.NewGuid(),
            Material = material,
            AuthoredSide = authoredSide,
            AuthoredStartFraction = NormalizeFraction(authoredStartFraction),
            AuthoredEndFraction = NormalizeFraction(authoredEndFraction),
            WidthMeters = Math.Clamp(widthMeters, 0.5, 25.0),
            LockedByUser = lockedByUser
        };
        SurfaceStrips.Add(strip);
        return strip;
    }

    public bool ToggleSurfaceStripLock(Guid stripId)
    {
        var strip = SurfaceStrips.FirstOrDefault(s => s.Id == stripId);
        if (strip is null) return false;
        strip.LockedByUser = !strip.LockedByUser;
        return true;
    }

    public bool RemoveSurfaceStrip(Guid stripId) =>
        SurfaceStrips.RemoveAll(s => s.Id == stripId) > 0;

    public int ClearUnlockedSurfaceStrips() =>
        SurfaceStrips.RemoveAll(s => !s.LockedByUser);

    // --- Milestone 2: Driveable Pit Lane ---

    public void SetPitLane(PitLaneDraft? pitLane) => PitLane = pitLane;

    public Result<bool> MovePitLaneNode(int index, Vec2 positionMeters)
    {
        if (PitLane is null || index < 0 || index >= PitLane.ControlPointsMeters.Count)
            return Result<bool>.Failure("pit-node-not-found", "Pit lane node not found.");

        PitLane.ControlPointsMeters[index] = positionMeters;
        return Result<bool>.Success(true);
    }

    public Result<bool> UpdatePitLaneSettings(double widthMeters, double speedLimitMps)
    {
        if (PitLane is null)
            return Result<bool>.Failure("no-pit-lane", "Track does not have a pit lane yet.");

        PitLane.WidthMeters = Math.Clamp(widthMeters, 4.5, 16.0);
        PitLane.SpeedLimitMps = Math.Clamp(speedLimitMps, 11.11, 27.78); // 40–100 km/h
        return Result<bool>.Success(true);
    }

    // --- Milestone 2: Sectors, Named Corners & Speed Traps ---

    public Result<bool> SetSectorFractions(double s1Fraction, double s2Fraction)
    {
        var s1 = Math.Clamp(s1Fraction, 0.08, 0.84);
        var s2 = Math.Clamp(s2Fraction, s1 + 0.08, 0.92);
        Sectors.S1Fraction = s1;
        Sectors.S2Fraction = s2;
        return Result<bool>.Success(true);
    }

    public CornerLabelDraft AddCornerLabel(string name, double authoredFraction)
    {
        var nextNum = CornerLabels.Count + 1;
        var label = new CornerLabelDraft
        {
            Id = Guid.NewGuid(),
            Number = nextNum,
            Name = string.IsNullOrWhiteSpace(name) ? $"Turn {nextNum}" : name.Trim(),
            AuthoredFraction = NormalizeFraction(authoredFraction)
        };
        CornerLabels.Add(label);
        return label;
    }

    public bool RemoveCornerLabel(Guid id) =>
        CornerLabels.RemoveAll(c => c.Id == id) > 0;

    public SpeedTrapDraft AddSpeedTrap(string label, double authoredFraction)
    {
        var trap = new SpeedTrapDraft
        {
            Id = Guid.NewGuid(),
            Label = string.IsNullOrWhiteSpace(label) ? $"Speed Trap {SpeedTraps.Count + 1}" : label.Trim(),
            AuthoredFraction = NormalizeFraction(authoredFraction)
        };
        SpeedTraps.Add(trap);
        return trap;
    }

    public bool RemoveSpeedTrap(Guid id) =>
        SpeedTraps.RemoveAll(t => t.Id == id) > 0;

    // --- Milestone 2: Trackside Scenery ---

    public SceneryItemDraft AddSceneryItem(string assetId, Vec2 positionMeters, double rotationRadians, double scale = 1.0)
    {
        var item = new SceneryItemDraft
        {
            Id = Guid.NewGuid(),
            AssetId = assetId,
            PositionMeters = positionMeters,
            RotationRadians = rotationRadians,
            Scale = Math.Clamp(scale, 0.4, 3.0)
        };
        Scenery.Add(item);
        return item;
    }

    public Result<SceneryItemDraft> UpdateSceneryItem(Guid id, Vec2 positionMeters, double? rotationRadians = null, double? scale = null)
    {
        var item = Scenery.FirstOrDefault(s => s.Id == id);
        if (item is null)
            return Result<SceneryItemDraft>.Failure("scenery-not-found", "Scenery item not found.");

        item.PositionMeters = positionMeters;
        if (rotationRadians.HasValue) item.RotationRadians = rotationRadians.Value;
        if (scale.HasValue) item.Scale = Math.Clamp(scale.Value, 0.4, 3.0);
        return Result<SceneryItemDraft>.Success(item);
    }

    public bool RemoveSceneryItem(Guid id) =>
        Scenery.RemoveAll(s => s.Id == id) > 0;

    private static double NormalizeFraction(double value)
    {
        var mod = value % 1.0;
        return mod < 0 ? mod + 1.0 : mod;
    }
}

public sealed class TrackControlNode
{
    public required Guid Id { get; init; }
    public Vec2 PositionMeters { get; set; }

    /// <summary>Optional explicit Bezier outgoing handle offset in metres (symmetric incoming unless broken).</summary>
    public Vec2? HandleOutMeters { get; set; }
    public Vec2? HandleInMeters { get; set; }
    public bool SymmetricHandles { get; set; } = true;

    public double? RoadWidthMeters { get; set; }

    /// <summary>World-fixed crossfall in degrees; positive = authored left edge higher than right edge.</summary>
    public double CrossfallDegrees { get; set; }
}

public sealed class SurfaceStripDraft
{
    public required Guid Id { get; init; }
    public SurfaceMaterial Material { get; set; } = SurfaceMaterial.Kerb;
    public TrackSide AuthoredSide { get; set; } = TrackSide.Left;
    public double AuthoredStartFraction { get; set; }
    public double AuthoredEndFraction { get; set; }
    public double WidthMeters { get; set; } = 1.1;
    public bool LockedByUser { get; set; } = true;
}

public sealed class PitLaneDraft
{
    public TrackSide Side { get; set; } = TrackSide.Right;
    public double EntryAuthoredFraction { get; set; }
    public double ExitAuthoredFraction { get; set; }
    public double WidthMeters { get; set; } = 9.0;
    public double SpeedLimitMps { get; set; } = 22.22; // 80 km/h FIA standard in SI
    public List<Vec2> ControlPointsMeters { get; set; } = [];
}

public sealed class SectorGatesDraft
{
    /// <summary>Active-lap normalized arc fractions satisfying 0 &lt; S1 &lt; S2 &lt; 1.</summary>
    public double S1Fraction { get; set; } = 1.0 / 3.0;
    public double S2Fraction { get; set; } = 2.0 / 3.0;
}

public sealed class CornerLabelDraft
{
    public required Guid Id { get; init; }
    public int Number { get; set; }
    public required string Name { get; set; }
    public double AuthoredFraction { get; set; }
}

public sealed class SpeedTrapDraft
{
    public required Guid Id { get; init; }
    public required string Label { get; set; }
    public double AuthoredFraction { get; set; }
}

public sealed class SceneryItemDraft
{
    public required Guid Id { get; init; }
    public required string AssetId { get; init; }
    public Vec2 PositionMeters { get; set; }
    public double RotationRadians { get; set; }
    public double Scale { get; set; } = 1.0;
}
