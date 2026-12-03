using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Deterministically auto-places vivid motorsport trackside furniture &amp; parkland scenery:
/// - Start/Finish Gantry, Pit Building, Paddock Hospitality Tents, Main &amp; Corner Grandstands
/// - Multi-segment Tyre Walls backing outside gravel traps, Marshal Huts near sector gates
/// - Lush wooded tree groves &amp; foliage clusters framing infield and outfield meadows
/// Strictly stays clear of asphalt, kerbs, gravel traps, and pit lane so circuit geometry stays the crisp hero.
/// </summary>
public static class AutoTrackDresser
{
    private static readonly string[] TreeAssets =
    [
        "starter.tree-oak",
        "starter.tree-pine",
        "kenney.tree-large",
        "kenney.tree-small"
    ];

    private static readonly string[] TentAssets =
    [
        "kenney.tent-red",
        "kenney.tent-blue"
    ];

    public static CompiledSpeedTrap? GenerateAutoSpeedTrap(
        IReadOnlyList<TrackSample> samples,
        double totalLengthMeters)
    {
        var n = samples.Count;
        if (n < 20) return null;

        var bestStart = 0;
        var bestLen = 0;
        var curStart = 0;
        var curLen = 0;

        for (var i = 0; i < n * 2; i++)
        {
            var idx = i % n;
            if (Math.Abs(samples[idx].CurvatureInvMeters) < 0.0055)
            {
                if (curLen == 0) curStart = idx;
                curLen++;
                if (curLen > bestLen && curLen < n)
                {
                    bestLen = curLen;
                    bestStart = curStart;
                }
            }
            else
            {
                curLen = 0;
            }
        }

        var trapIdx = bestLen >= 25
            ? (bestStart + (int)(bestLen * 0.72)) % n
            : (int)(n * 0.12);

        var s = samples[trapIdx];
        return new CompiledSpeedTrap(
            Guid.Empty,
            "Speed Trap",
            s.SMeters,
            s.LeftEdgeMeters,
            s.RightEdgeMeters);
    }

    public static List<CompiledSceneryItem> GenerateAutoScenery(
        IReadOnlyList<TrackSample> samples,
        double totalLengthMeters,
        CompiledPitLane? pitLane,
        IReadOnlyList<CornerDetector.DetectedCorner> corners,
        IReadOnlyList<CompiledSectorGate> sectorGates,
        int seed)
    {
        var items = new List<CompiledSceneryItem>();
        if (samples.Count < 16) return items;

        // 1. Start / Finish Gantry right over the start line
        var s0 = samples[0];
        items.Add(new CompiledSceneryItem(
            Guid.Empty,
            "starter.start-gantry",
            s0.PositionMeters,
            s0.HeadingRadians + Math.PI * 0.5,
            Math.Clamp((s0.LeftHalfWidthMeters + s0.RightHalfWidthMeters) / 16.0, 0.8, 1.5)));

        // 2. Pit Building + Paddock Hospitality Tents + Twin Main Grandstands opposite pit lane
        if (pitLane is not null && pitLane.Samples.Count >= 6)
        {
            var midPit = pitLane.Samples[pitLane.Samples.Count / 2];
            var garageDir = pitLane.Side == TrackSide.Left ? 1.0 : -1.0;
            var pitHeading = Math.Atan2(midPit.Tangent.Y, midPit.Tangent.X);

            var pitBuildingPos = midPit.PositionMeters + midPit.LeftNormal * (garageDir * (pitLane.WidthMeters * 0.5 + 9.0));
            items.Add(new CompiledSceneryItem(Guid.Empty, "starter.pit-building", pitBuildingPos, pitHeading, 1.35));

            // Paddock hospitality tents behind pit building
            for (var t = -1; t <= 1; t += 2)
            {
                var tentPos = pitBuildingPos
                    + midPit.LeftNormal * (garageDir * 15.0)
                    + midPit.Tangent * (t * 28.0);
                if (IsSafeScenerySpot(tentPos, samples, pitLane, minTrackClearance: 14.0, minPitClearance: 14.0))
                {
                    var tentAsset = TentAssets[t < 0 ? 0 : 1];
                    items.Add(new CompiledSceneryItem(Guid.Empty, tentAsset, tentPos, pitHeading, 1.25));
                }
            }

            // Main Grandstand complex across the start/finish straight opposite the pit lane
            var oppositeSign = -garageDir;
            var oppEdge = oppositeSign > 0 ? s0.LeftHalfWidthMeters : s0.RightHalfWidthMeters;
            for (var g = -1; g <= 1; g++)
            {
                var standPos = s0.PositionMeters
                    + s0.LeftNormal * (oppositeSign * (oppEdge + 16.0))
                    + s0.Tangent * (g * 38.0);
                if (IsSafeScenerySpot(standPos, samples, pitLane, minTrackClearance: 12.0, minPitClearance: 12.0))
                {
                    items.Add(new CompiledSceneryItem(Guid.Empty, "starter.grandstand", standPos, s0.HeadingRadians, g == 0 ? 1.30 : 1.05));
                }
            }
        }

        // 3. Multi-segment Tyre Walls behind outside of sharp corners + spectator corner grandstands
        var spectatorStandCount = 0;
        foreach (var c in corners.Where(c => c.PeakAbsKappa >= 0.017 && c.DeflectionDegrees >= 40.0))
        {
            var outSign = c.Sign > 0 ? -1.0 : 1.0;
            for (var offset = -14.0; offset <= 14.0; offset += 14.0)
            {
                var wallSample = SampleAtS(samples, totalLengthMeters, c.ApexSMeters + offset);
                var edge = outSign > 0 ? wallSample.LeftHalfWidthMeters : wallSample.RightHalfWidthMeters;
                var wallPos = wallSample.PositionMeters + wallSample.LeftNormal * (outSign * (edge + 10.5));

                if (IsSafeScenerySpot(wallPos, samples, pitLane, minTrackClearance: 7.5, minPitClearance: 9.0))
                {
                    items.Add(new CompiledSceneryItem(Guid.Empty, "starter.tyre-wall", wallPos, wallSample.HeadingRadians, 1.2));
                }
            }

            // Place a spectator grandstand overlooking up to 3 signature corners
            if (spectatorStandCount < 3 && c.DeflectionDegrees >= 55.0)
            {
                var apexSample = SampleAtS(samples, totalLengthMeters, c.ApexSMeters);
                var edge = outSign > 0 ? apexSample.LeftHalfWidthMeters : apexSample.RightHalfWidthMeters;
                var standPos = apexSample.PositionMeters + apexSample.LeftNormal * (outSign * (edge + 24.0));
                if (IsSafeScenerySpot(standPos, samples, pitLane, minTrackClearance: 18.0, minPitClearance: 18.0))
                {
                    items.Add(new CompiledSceneryItem(Guid.Empty, "starter.grandstand", standPos, apexSample.HeadingRadians, 1.05));
                    spectatorStandCount++;
                }
            }
        }

        // 4. Marshal Huts near Sector 1 & Sector 2 gates
        foreach (var gate in sectorGates.Where(g => g.SectorNumber is 1 or 2))
        {
            var gs = SampleAtS(samples, totalLengthMeters, gate.SMeters);
            var hutPos = gs.PositionMeters + gs.LeftNormal * (gs.LeftHalfWidthMeters + 11.5);
            if (IsSafeScenerySpot(hutPos, samples, pitLane, minTrackClearance: 9.0, minPitClearance: 11.0))
            {
                items.Add(new CompiledSceneryItem(Guid.Empty, "starter.marshal-hut", hutPos, gs.HeadingRadians, 1.05));
            }
        }

        // 5. Lush wooded parkland tree groves framing both sides of the circuit (strictly clear of track/gravel/pit!)
        var rng = new Random(seed);
        var stride = Math.Max(26, samples.Count / 44);
        for (var i = stride / 2; i < samples.Count; i += stride)
        {
            var s = samples[i];
            for (var sidePass = 0; sidePass < 2; sidePass++)
            {
                if (rng.NextDouble() < 0.30) continue; // Natural clearings so vistas stay open
                var sideSign = sidePass == 0 ? 1.0 : -1.0;
                var distFromEdge = 24.0 + rng.NextDouble() * 44.0;
                var edge = sideSign > 0 ? s.LeftHalfWidthMeters : s.RightHalfWidthMeters;
                var groveCenter = s.PositionMeters + s.LeftNormal * (sideSign * (edge + distFromEdge));

                var clusterCount = 2 + rng.Next(4); // 2-5 trees per grove
                for (var k = 0; k < clusterCount; k++)
                {
                    var jitter = new Vec2((rng.NextDouble() - 0.5) * 24.0, (rng.NextDouble() - 0.5) * 24.0);
                    var pos = groveCenter + jitter;
                    if (!IsSafeScenerySpot(pos, samples, pitLane, minTrackClearance: 19.0, minPitClearance: 22.0))
                        continue;

                    var asset = TreeAssets[rng.Next(TreeAssets.Length)];
                    var rot = rng.NextDouble() * Math.PI * 2.0;
                    var scale = 0.85 + rng.NextDouble() * 0.65;
                    items.Add(new CompiledSceneryItem(Guid.Empty, asset, pos, rot, scale));
                }
            }
        }

        return items;
    }

    private static bool IsSafeScenerySpot(
        Vec2 pos,
        IReadOnlyList<TrackSample> samples,
        CompiledPitLane? pitLane,
        double minTrackClearance,
        double minPitClearance)
    {
        var stride = Math.Max(1, samples.Count / 220);
        for (var i = 0; i < samples.Count; i += stride)
        {
            var s = samples[i];
            var clearance = Math.Max(s.LeftHalfWidthMeters, s.RightHalfWidthMeters) + minTrackClearance;
            if ((pos - s.PositionMeters).LengthSquared < clearance * clearance)
                return false;
        }

        if (pitLane is not null)
        {
            var pitClear = pitLane.WidthMeters * 0.5 + minPitClearance;
            var pitClearSq = pitClear * pitClear;
            for (var i = 0; i < pitLane.Samples.Count; i += 3)
            {
                if ((pos - pitLane.Samples[i].PositionMeters).LengthSquared < pitClearSq)
                    return false;
            }
        }

        return true;
    }

    private static TrackSample SampleAtS(IReadOnlyList<TrackSample> samples, double totalLength, double s)
    {
        var frac = ((s % totalLength) + totalLength) % totalLength / Math.Max(1e-6, totalLength);
        var idx = Math.Clamp((int)Math.Round(frac * samples.Count) % samples.Count, 0, samples.Count - 1);
        return samples[idx];
    }
}
