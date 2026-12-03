using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Evaluates a closed piecewise cubic Bezier spline from authored control nodes and resamples it
/// at uniform arc-length intervals with exact analytical tangent and curvature.
/// </summary>
public static class PeriodicSplineBuilder
{
    public const double DefaultSampleSpacingMeters = 1.0;
    private const int SubStepsPerSegment = 48;

    private readonly record struct BezierSegment(
        Vec2 P0,
        Vec2 P1,
        Vec2 P2,
        Vec2 P3,
        double Width0,
        double Width1,
        double Crossfall0,
        double Crossfall1);

    private readonly record struct DensePoint(
        double S,
        Vec2 Position,
        Vec2 FirstDerivative,
        Vec2 SecondDerivative,
        double Width,
        double Crossfall);

    public static (Vec2 HandleIn, Vec2 HandleOut) ResolveHandles(IReadOnlyList<TrackControlNode> nodes, int index)
    {
        var n = nodes.Count;
        var prev = nodes[(index - 1 + n) % n].PositionMeters;
        var curr = nodes[index].PositionMeters;
        var next = nodes[(index + 1) % n].PositionMeters;

        // Smooth Catmull-Rom-equivalent default tangent (1/6 of chord between neighbours).
        var autoOut = (next - prev) * (1.0 / 6.0);
        var autoIn = autoOut * -1.0;

        var node = nodes[index];
        var handleOut = node.HandleOutMeters ?? autoOut;
        var handleIn = node.HandleInMeters ?? (node.SymmetricHandles ? handleOut * -1.0 : autoIn);
        return (handleIn, handleOut);
    }

    public static (List<TrackSample> Samples, double TotalLengthMeters) BuildAuthoringSamples(
        TrackDraft draft,
        double spacingMeters = DefaultSampleSpacingMeters)
    {
        var nodes = draft.Nodes;
        var n = nodes.Count;
        var segments = new BezierSegment[n];

        for (var i = 0; i < n; i++)
        {
            var nextIdx = (i + 1) % n;
            var (_, outI) = ResolveHandles(nodes, i);
            var (inNext, _) = ResolveHandles(nodes, nextIdx);

            var p0 = nodes[i].PositionMeters;
            var p3 = nodes[nextIdx].PositionMeters;

            segments[i] = new BezierSegment(
                P0: p0,
                P1: p0 + outI,
                P2: p3 + inNext,
                P3: p3,
                Width0: nodes[i].RoadWidthMeters ?? draft.DefaultRoadWidthMeters,
                Width1: nodes[nextIdx].RoadWidthMeters ?? draft.DefaultRoadWidthMeters,
                Crossfall0: nodes[i].CrossfallDegrees,
                Crossfall1: nodes[nextIdx].CrossfallDegrees);
        }

        // Dense arc-length table across all closed segments.
        var dense = new List<DensePoint>(n * SubStepsPerSegment + 1);
        var accumS = 0.0;
        Vec2? prevPos = null;

        for (var segIdx = 0; segIdx < n; segIdx++)
        {
            var seg = segments[segIdx];
            for (var step = 0; step < SubStepsPerSegment; step++)
            {
                var t = step / (double)SubStepsPerSegment;
                var pos = EvalCubic(seg.P0, seg.P1, seg.P2, seg.P3, t);
                if (prevPos.HasValue)
                {
                    accumS += Vec2.Distance(prevPos.Value, pos);
                }

                var d1 = EvalCubicFirstDerivative(seg.P0, seg.P1, seg.P2, seg.P3, t);
                var d2 = EvalCubicSecondDerivative(seg.P0, seg.P1, seg.P2, seg.P3, t);
                var smoothT = SmoothStep(t);
                var width = seg.Width0 + (seg.Width1 - seg.Width0) * smoothT;
                var crossfall = seg.Crossfall0 + (seg.Crossfall1 - seg.Crossfall0) * smoothT;

                dense.Add(new DensePoint(accumS, pos, d1, d2, width, crossfall));
                prevPos = pos;
            }
        }

        // Close loop length back to start point.
        var closingPos = segments[0].P0;
        var totalLength = accumS + (prevPos.HasValue ? Vec2.Distance(prevPos.Value, closingPos) : 0.0);
        dense.Add(new DensePoint(
            totalLength,
            closingPos,
            dense[0].FirstDerivative,
            dense[0].SecondDerivative,
            dense[0].Width,
            dense[0].Crossfall));

        var sampleCount = Math.Max(16, (int)Math.Round(totalLength / Math.Max(0.25, spacingMeters)));
        var exactStep = totalLength / sampleCount;
        var samples = new List<TrackSample>(sampleCount);

        var cursor = 0;
        for (var i = 0; i < sampleCount; i++)
        {
            var targetS = i * exactStep;
            while (cursor < dense.Count - 2 && dense[cursor + 1].S < targetS)
            {
                cursor++;
            }

            var a = dense[cursor];
            var b = dense[cursor + 1];
            var span = Math.Max(1e-9, b.S - a.S);
            var alpha = Math.Clamp((targetS - a.S) / span, 0.0, 1.0);

            var pos = a.Position + (b.Position - a.Position) * alpha;
            var d1 = a.FirstDerivative + (b.FirstDerivative - a.FirstDerivative) * alpha;
            var d2 = a.SecondDerivative + (b.SecondDerivative - a.SecondDerivative) * alpha;
            var width = a.Width + (b.Width - a.Width) * alpha;
            var crossfall = a.Crossfall + (b.Crossfall - a.Crossfall) * alpha;

            var speed = d1.Length;
            var tangent = speed > 1e-9 ? d1 / speed : new Vec2(1, 0);
            var leftNormal = tangent.LeftNormal();
            var heading = Math.Atan2(tangent.Y, tangent.X);
            var curvature = speed > 1e-6 ? Vec2.Cross(d1, d2) / (speed * speed * speed) : 0.0;
            var halfW = width * 0.5;

            samples.Add(new TrackSample(
                SMeters: targetS,
                PositionMeters: pos,
                Tangent: tangent,
                LeftNormal: leftNormal,
                HeadingRadians: heading,
                CurvatureInvMeters: curvature,
                LeftHalfWidthMeters: halfW,
                RightHalfWidthMeters: halfW,
                ActiveCrossfallDegrees: crossfall));
        }

        return (samples, totalLength);
    }

    /// <summary>
    /// Reverses traversal order around the closed loop while preserving Start/Finish at index 0
    /// and negating driving-frame crossfall so world-space banking terrain stays physically unchanged.
    /// </summary>
    public static List<TrackSample> ReverseDirection(IReadOnlyList<TrackSample> authoredSamples, double totalLength)
    {
        var n = authoredSamples.Count;
        var reversed = new List<TrackSample>(n);

        for (var i = 0; i < n; i++)
        {
            var srcIndex = (n - i) % n;
            var src = authoredSamples[srcIndex];
            var s = i == 0 ? 0.0 : totalLength - src.SMeters;
            var tangent = src.Tangent * -1.0;
            var leftNormal = tangent.LeftNormal();
            var heading = Math.Atan2(tangent.Y, tangent.X);

            reversed.Add(new TrackSample(
                SMeters: s,
                PositionMeters: src.PositionMeters,
                Tangent: tangent,
                LeftNormal: leftNormal,
                HeadingRadians: heading,
                CurvatureInvMeters: -src.CurvatureInvMeters,
                LeftHalfWidthMeters: src.RightHalfWidthMeters,
                RightHalfWidthMeters: src.LeftHalfWidthMeters,
                ActiveCrossfallDegrees: -src.ActiveCrossfallDegrees));
        }

        return reversed;
    }

    private static Vec2 EvalCubic(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        var u = 1.0 - t;
        return p0 * (u * u * u)
             + p1 * (3.0 * u * u * t)
             + p2 * (3.0 * u * t * t)
             + p3 * (t * t * t);
    }

    private static Vec2 EvalCubicFirstDerivative(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        var u = 1.0 - t;
        return (p1 - p0) * (3.0 * u * u)
             + (p2 - p1) * (6.0 * u * t)
             + (p3 - p2) * (3.0 * t * t);
    }

    private static Vec2 EvalCubicSecondDerivative(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        var u = 1.0 - t;
        return (p2 - p1 * 2.0 + p0) * (6.0 * u)
             + (p3 - p2 * 2.0 + p1) * (6.0 * t);
    }

    private static double SmoothStep(double t) => t * t * (3.0 - 2.0 * t);
}
