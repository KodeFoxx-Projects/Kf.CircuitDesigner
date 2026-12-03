using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Simulation;

public readonly record struct TrackProjection(
    int SampleIndex,
    double SMeters,
    double LateralOffsetMeters,
    TrackSample Sample);

/// <summary>
/// Spatial projection and 4-wheel surface footprint sampler against an immutable CompiledTrack.
/// Keeps Services.Simulation 100% decoupled from Services.Geometry.
/// </summary>
public static class TrackSurfaceSampler
{
    public static TrackProjection Project(CompiledTrack track, Vec2 worldPos, int? hintIndex = null)
    {
        var samples = track.Samples;
        var n = samples.Count;
        var bestIdx = 0;
        var bestDistSq = double.PositiveInfinity;

        if (hintIndex.HasValue && n > 0)
        {
            var center = ((hintIndex.Value % n) + n) % n;
            const int window = 36;
            for (var d = -window; d <= window; d++)
            {
                var idx = (center + d + n) % n;
                var distSq = (worldPos - samples[idx].PositionMeters).LengthSquared;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIdx = idx;
                }
            }
        }

        // Fall back to coarse + local full-track search if far from hint (e.g., reset or spin)
        if (!hintIndex.HasValue || bestDistSq > 45.0 * 45.0)
        {
            var stride = Math.Max(1, n / 120);
            for (var i = 0; i < n; i += stride)
            {
                var distSq = (worldPos - samples[i].PositionMeters).LengthSquared;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIdx = i;
                }
            }

            var refineCenter = bestIdx;
            for (var d = -stride; d <= stride; d++)
            {
                var idx = (refineCenter + d + n) % n;
                var distSq = (worldPos - samples[idx].PositionMeters).LengthSquared;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestIdx = idx;
                }
            }
        }

        var s = samples[bestIdx];
        var rel = worldPos - s.PositionMeters;
        var along = Vec2.Dot(rel, s.Tangent);
        var lateral = Vec2.Dot(rel, s.LeftNormal);
        var totalL = Math.Max(1.0, track.LengthMeters);
        var projS = ((s.SMeters + along) % totalL + totalL) % totalL;

        return new TrackProjection(bestIdx, projS, lateral, s);
    }

    public static WheelSurfaceSample SampleWheel(CompiledTrack track, Vec2 wheelPos, int hintIndex)
    {
        var proj = Project(track, wheelPos, hintIndex);
        var d = proj.LateralOffsetMeters;
        var s = proj.Sample;

        // Inside asphalt road boundaries
        if (d <= s.LeftHalfWidthMeters && d >= -s.RightHalfWidthMeters)
            return new WheelSurfaceSample(SurfaceMaterial.Asphalt, GripFactor: 1.00, RollingResistanceCoeff: 0.015);

        // Outside asphalt edge: check compiled surface strips (Kerb, Concrete, Gravel, Grass)
        var side = d > 0 ? TrackSide.Left : TrackSide.Right;
        var overEdge = d > 0 ? d - s.LeftHalfWidthMeters : -d - s.RightHalfWidthMeters;

        SurfaceMaterial? bestMat = null;
        for (var i = 0; i < track.SurfaceStrips.Count; i++)
        {
            var strip = track.SurfaceStrips[i];
            if (strip.ActiveSide != TrackSide.Both && strip.ActiveSide != side)
                continue;
            if (!CoversStation(strip.StartSMeters, strip.EndSMeters, proj.SMeters))
                continue;
            if (overEdge <= strip.WidthMeters)
            {
                // Prefer Kerb > Concrete > Gravel > Grass when strips overlap at edge
                if (bestMat is null || SurfacePriority(strip.Material) < SurfacePriority(bestMat.Value))
                    bestMat = strip.Material;
            }
        }

        return bestMat switch
        {
            SurfaceMaterial.Kerb => new WheelSurfaceSample(SurfaceMaterial.Kerb, GripFactor: 0.92, RollingResistanceCoeff: 0.022),
            SurfaceMaterial.Concrete => new WheelSurfaceSample(SurfaceMaterial.Concrete, GripFactor: 0.95, RollingResistanceCoeff: 0.017),
            SurfaceMaterial.Gravel => new WheelSurfaceSample(SurfaceMaterial.Gravel, GripFactor: 0.50, RollingResistanceCoeff: 0.145),
            _ => new WheelSurfaceSample(SurfaceMaterial.Grass, GripFactor: 0.46, RollingResistanceCoeff: 0.080)
        };
    }

    private static int SurfacePriority(SurfaceMaterial mat) => mat switch
    {
        SurfaceMaterial.Kerb => 0,
        SurfaceMaterial.Concrete => 1,
        SurfaceMaterial.Gravel => 2,
        _ => 3
    };

    private static bool CoversStation(double startS, double endS, double s) =>
        startS <= endS ? (s >= startS && s <= endS) : (s >= startS || s <= endS);
}
