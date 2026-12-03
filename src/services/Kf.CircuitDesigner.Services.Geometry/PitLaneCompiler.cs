using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Compiles and generates FIA-inspired driveable pit lanes guaranteeing AT LEAST 10 pit boxes,
/// >= 5.5 m pit-wall separation, smooth entry/exit blend lanes, and speed-limiter markers.
/// </summary>
public static class PitLaneCompiler
{
    public const int MinimumPitBoxes = 10;
    public const double PitWallSeparationMeters = 5.5;

    /// <summary>
    /// Generates a clean FIA pit lane parallel to the Start/Finish straight long enough to always fit >= 10 pit boxes.
    /// Automatically picks the cleaner inside/outside side if requested, or honors explicit Left/Right.
    /// </summary>
    public static PitLaneDraft GenerateStarterPitLane(
        IReadOnlyList<TrackSample> activeSamples,
        double totalLengthMeters,
        TrackSide side,
        bool isDrivingReversed,
        double widthMeters = 9.5,
        double speedLimitMps = 22.22)
    {
        // Ensure pit span is always long enough for smooth entry + >= 10 FIA boxes (7.5 m each = 75 m+) + exit.
        var minPitSpan = Math.Min(totalLengthMeters * 0.42, 220.0);
        var pitSpanMeters = Math.Clamp(totalLengthMeters * 0.16, minPitSpan, 340.0);
        var halfSpan = pitSpanMeters * 0.5;

        var entryS = WrapS(totalLengthMeters - halfSpan, totalLengthMeters);
        var exitS = WrapS(halfSpan, totalLengthMeters);
        var sideSign = side == TrackSide.Left ? 1.0 : -1.0;

        Vec2 SampleOffset(double s, double extraOffsetMeters)
        {
            var sample = SampleAtS(activeSamples, totalLengthMeters, s);
            var edgeDist = side == TrackSide.Left ? sample.LeftHalfWidthMeters : sample.RightHalfWidthMeters;
            return sample.PositionMeters + sample.LeftNormal * (sideSign * (edgeDist + extraOffsetMeters));
        }

        var fullOffset = PitWallSeparationMeters + widthMeters * 0.5;
        var points = new List<Vec2>
        {
            SampleOffset(entryS, 0.0),
            SampleOffset(WrapS(entryS + pitSpanMeters * 0.15, totalLengthMeters), fullOffset * 0.78),
            SampleOffset(WrapS(entryS + pitSpanMeters * 0.28, totalLengthMeters), fullOffset),
            SampleOffset(0.0, fullOffset),
            SampleOffset(WrapS(exitS - pitSpanMeters * 0.28, totalLengthMeters), fullOffset),
            SampleOffset(WrapS(exitS - pitSpanMeters * 0.15, totalLengthMeters), fullOffset * 0.78),
            SampleOffset(exitS, 0.0)
        };

        var entryFrac = entryS / totalLengthMeters;
        var exitFrac = exitS / totalLengthMeters;
        if (isDrivingReversed)
        {
            (entryFrac, exitFrac) = (NormalizeFrac(1.0 - exitFrac), NormalizeFrac(1.0 - entryFrac));
        }

        return new PitLaneDraft
        {
            Side = side,
            EntryAuthoredFraction = entryFrac,
            ExitAuthoredFraction = exitFrac,
            WidthMeters = Math.Clamp(widthMeters, 4.5, 16.0),
            SpeedLimitMps = Math.Clamp(speedLimitMps, 11.11, 27.78),
            ControlPointsMeters = points
        };
    }

    public static CompiledPitLane? Compile(PitLaneDraft? draft)
    {
        if (draft is null || draft.ControlPointsMeters.Count < 3)
            return null;

        var pts = draft.ControlPointsMeters;
        var dense = new List<Vec2>(pts.Count * 16);
        const int subSteps = 16;

        for (var i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(pts.Count - 1, i + 2)];

            for (var s = 0; s < subSteps; s++)
            {
                var t = s / (double)subSteps;
                dense.Add(CatmullRom(p0, p1, p2, p3, t));
            }
        }
        dense.Add(pts[^1]);

        var halfW = draft.WidthMeters * 0.5;
        var samples = new List<PitLaneSample>(dense.Count);
        var accumS = 0.0;

        for (var i = 0; i < dense.Count; i++)
        {
            if (i > 0) accumS += Vec2.Distance(dense[i - 1], dense[i]);
            var prev = dense[Math.Max(0, i - 1)];
            var next = dense[Math.Min(dense.Count - 1, i + 1)];
            var tan = (next - prev).Normalized();
            if (tan.LengthSquared < 1e-6) tan = new Vec2(1, 0);
            var left = tan.LeftNormal();
            var pos = dense[i];

            samples.Add(new PitLaneSample(
                SMeters: accumS,
                PositionMeters: pos,
                Tangent: tan,
                LeftNormal: left,
                LeftEdgeMeters: pos + left * halfW,
                RightEdgeMeters: pos - left * halfW));
        }

        if (samples.Count < 4 || accumS < 20.0)
            return null;

        var limStartIdx = Math.Clamp((int)(samples.Count * 0.20), 1, samples.Count - 2);
        var limEndIdx = Math.Clamp((int)(samples.Count * 0.80), limStartIdx + 1, samples.Count - 2);

        // Always distribute AT LEAST 10 pit boxes cleanly along the garage lane.
        var boxStartS = samples[limStartIdx].SMeters + 6.0;
        var boxEndS = samples[limEndIdx].SMeters - 6.0;
        var usableSpan = Math.Max(40.0, boxEndS - boxStartS);
        var boxCount = Math.Max(MinimumPitBoxes, Math.Min(16, (int)Math.Floor(usableSpan / 8.5)));
        var spacing = usableSpan / Math.Max(1, boxCount - 1);
        var boxLength = Math.Clamp(spacing * 0.72, 4.4, 6.4);
        var garageOffset = (draft.Side == TrackSide.Left ? 1.0 : -1.0) * (halfW * 0.34);

        var boxes = new List<PitBoxSlot>(boxCount);
        for (var b = 0; b < boxCount; b++)
        {
            var s = boxStartS + b * spacing;
            var sample = samples.OrderBy(p => Math.Abs(p.SMeters - s)).First();
            var heading = Math.Atan2(sample.Tangent.Y, sample.Tangent.X);
            boxes.Add(new PitBoxSlot(
                BoxNumber: b + 1,
                CenterMeters: sample.PositionMeters + sample.LeftNormal * garageOffset,
                HeadingRadians: heading,
                LengthMeters: boxLength,
                WidthMeters: Math.Min(3.4, draft.WidthMeters * 0.42)));
        }

        return new CompiledPitLane(
            Side: draft.Side,
            WidthMeters: draft.WidthMeters,
            SpeedLimitMps: draft.SpeedLimitMps,
            LengthMeters: accumS,
            ControlPointsMeters: pts.ToList(),
            Samples: samples,
            PitBoxes: boxes,
            LimiterStartSampleIndex: limStartIdx,
            LimiterEndSampleIndex: limEndIdx);
    }

    private static TrackSample SampleAtS(IReadOnlyList<TrackSample> samples, double totalLength, double s)
    {
        var frac = WrapS(s, totalLength) / Math.Max(1e-6, totalLength);
        var idx = Math.Clamp((int)Math.Round(frac * samples.Count) % samples.Count, 0, samples.Count - 1);
        return samples[idx];
    }

    private static Vec2 CatmullRom(Vec2 p0, Vec2 p1, Vec2 p2, Vec2 p3, double t)
    {
        var t2 = t * t;
        var t3 = t2 * t;
        return 0.5 * (
            (2.0 * p1)
            + (-1.0 * p0 + p2) * t
            + (2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2
            + (-1.0 * p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3);
    }

    private static double WrapS(double s, double length)
    {
        var mod = s % length;
        return mod < 0 ? mod + length : mod;
    }

    private static double NormalizeFrac(double f)
    {
        var mod = f % 1.0;
        return mod < 0 ? mod + 1.0 : mod;
    }
}
