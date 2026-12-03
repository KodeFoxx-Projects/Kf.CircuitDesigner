using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Detects true geometric defects (severe inner-edge foldovers and centreline self-intersections)
/// while permitting realistic tight chicanes, hairpins, and 90° street-circuit apexes.
/// </summary>
public static class EdgePinchDetector
{
    /// <summary>
    /// Advisory non-blocking threshold: inner apex is very sharp (e.g. tight street chicane / Monaco hairpin).
    /// </summary>
    public const double TightApexWarningRatio = 1.25;

    /// <summary>
    /// Severe foldover threshold: inner road edge collapses/loops deeply backward onto itself.
    /// </summary>
    public const double SeverePinchErrorRatio = 1.75;

    public static List<TrackDiagnostic> Analyze(IReadOnlyList<TrackSample> samples)
    {
        var diagnostics = new List<TrackDiagnostic>();
        var n = samples.Count;
        if (n < 8) return diagnostics;

        // 1. Curvature-induced inner-edge pinch / tight-apex detection (grouped by contiguous span).
        var inSpan = false;
        var worstRatio = 0.0;
        TrackSample worstSample = default;

        for (var i = 0; i < n; i++)
        {
            var s = samples[i];
            var innerHalf = s.CurvatureInvMeters >= 0 ? s.LeftHalfWidthMeters : s.RightHalfWidthMeters;
            var ratio = Math.Abs(s.CurvatureInvMeters) * innerHalf;
            if (ratio >= TightApexWarningRatio)
            {
                if (!inSpan || ratio > worstRatio)
                {
                    inSpan = true;
                    worstRatio = ratio;
                    worstSample = s;
                }
            }
            else if (inSpan)
            {
                EmitPinch(diagnostics, worstSample, worstRatio);
                inSpan = false;
                worstRatio = 0.0;
            }
        }

        if (inSpan)
        {
            EmitPinch(diagnostics, worstSample, worstRatio);
        }

        // 2. Non-adjacent centreline self-intersection check (stride ~4 m for fast interactive checks).
        var stride = Math.Max(1, n / 220);
        var pts = new List<(int SampleIdx, Vec2 Pos)>(n / stride + 1);
        for (var i = 0; i < n; i += stride)
        {
            pts.Add((i, samples[i].PositionMeters));
        }

        var m = pts.Count;
        var foundOverlap = false;
        for (var i = 0; i < m && !foundOverlap; i++)
        {
            var a1 = pts[i].Pos;
            var a2 = pts[(i + 1) % m].Pos;

            for (var j = i + 2; j < m; j++)
            {
                if (i == 0 && j == m - 1) continue;

                var b1 = pts[j].Pos;
                var b2 = pts[(j + 1) % m].Pos;

                if (SegmentsIntersect(a1, a2, b1, b2, out var hit))
                {
                    var sample = samples[pts[i].SampleIdx];
                    diagnostics.Add(new TrackDiagnostic(
                        Code: "self-intersection",
                        Severity: "error",
                        Message: $"Track centreline crosses itself near s = {sample.SMeters:0} m.",
                        SMeters: sample.SMeters,
                        LocationMeters: hit));
                    foundOverlap = true;
                    break;
                }
            }
        }

        return diagnostics;
    }

    private static void EmitPinch(List<TrackDiagnostic> diagnostics, TrackSample sample, double ratio)
    {
        var radius = Math.Abs(sample.CurvatureInvMeters) > 1e-6 ? 1.0 / Math.Abs(sample.CurvatureInvMeters) : double.PositiveInfinity;
        var innerEdge = sample.CurvatureInvMeters >= 0 ? sample.LeftEdgeMeters : sample.RightEdgeMeters;

        if (ratio >= SeverePinchErrorRatio)
        {
            diagnostics.Add(new TrackDiagnostic(
                Code: "edge-pinch",
                Severity: "error",
                Message: $"Severe inner-edge foldover at s = {sample.SMeters:0} m (R = {radius:0.0} m). Widen the corner or narrow road width.",
                SMeters: sample.SMeters,
                LocationMeters: innerEdge));
        }
        else
        {
            diagnostics.Add(new TrackDiagnostic(
                Code: "tight-apex",
                Severity: "warning",
                Message: $"Tight chicane / hairpin apex at s = {sample.SMeters:0} m (R = {radius:0.0} m) — drivable slow corner.",
                SMeters: sample.SMeters,
                LocationMeters: innerEdge));
        }
    }

    private static bool SegmentsIntersect(Vec2 a1, Vec2 a2, Vec2 b1, Vec2 b2, out Vec2 intersection)
    {
        intersection = Vec2.Zero;
        var r = a2 - a1;
        var s = b2 - b1;
        var denom = Vec2.Cross(r, s);
        if (Math.Abs(denom) < 1e-9) return false;

        var qp = b1 - a1;
        var t = Vec2.Cross(qp, s) / denom;
        var u = Vec2.Cross(qp, r) / denom;
        if (t is > 1e-4 and < 1.0 - 1e-4 && u is > 1e-4 and < 1.0 - 1e-4)
        {
            intersection = a1 + r * t;
            return true;
        }

        return false;
    }
}
