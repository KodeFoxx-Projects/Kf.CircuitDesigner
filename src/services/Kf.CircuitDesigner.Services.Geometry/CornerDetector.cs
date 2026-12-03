using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Detects genuine corners from compiled curvature + total turn deflection angle,
/// giving each corner its peak apex station, radius, handedness, and realistic motorsport classification.
/// </summary>
public static class CornerDetector
{
    private const double EnterKappa = 0.0085;     // R <= ~118 m enters corner region
    private const double ExitKappa = 0.0050;      // hysteresis exit
    private const double MinCornerArcMeters = 10.0;
    private const double MinDeflectionRadians = 20.0 * Math.PI / 180.0; // ignore gentle <20° kinks

    public sealed record DetectedCorner(
        double StartSMeters,
        double EndSMeters,
        double ApexSMeters,
        int Sign, // +1 = Left, -1 = Right
        double PeakAbsKappa,
        double MinRadiusMeters,
        double DeflectionDegrees,
        Vec2 ApexPositionMeters,
        Vec2 LabelPositionMeters,
        string AutoName);

    public static List<DetectedCorner> Detect(IReadOnlyList<TrackSample> samples, double totalLengthMeters)
    {
        var n = samples.Count;
        if (n < 16 || totalLengthMeters < 40) return [];

        var raw = new List<(double StartS, double EndS, double ApexS, int Sign, double PeakK, double DeflectionRad, int ApexIdx)>();

        var inCorner = false;
        var sign = 0;
        var startS = 0.0;
        var peakK = 0.0;
        var apexS = 0.0;
        var apexIdx = 0;
        var accumAngle = 0.0;
        var stepDs = totalLengthMeters / n;

        void Flush(double endS)
        {
            if (endS - startS >= MinCornerArcMeters && accumAngle >= MinDeflectionRadians)
            {
                raw.Add((startS, endS, apexS, sign, peakK, accumAngle, apexIdx));
            }
        }

        for (var i = 0; i < n; i++)
        {
            var s = samples[i];
            var absK = Math.Abs(s.CurvatureInvMeters);
            var kSign = Math.Sign(s.CurvatureInvMeters);

            if (!inCorner)
            {
                if (absK >= EnterKappa)
                {
                    inCorner = true;
                    sign = kSign;
                    startS = s.SMeters;
                    peakK = absK;
                    apexS = s.SMeters;
                    apexIdx = i;
                    accumAngle = absK * stepDs;
                }
            }
            else
            {
                var signFlipped = kSign != 0 && kSign != sign && absK >= EnterKappa;
                if (absK < ExitKappa || signFlipped)
                {
                    Flush(s.SMeters);
                    if (signFlipped)
                    {
                        sign = kSign;
                        startS = s.SMeters;
                        peakK = absK;
                        apexS = s.SMeters;
                        apexIdx = i;
                        accumAngle = absK * stepDs;
                    }
                    else
                    {
                        inCorner = false;
                    }
                }
                else
                {
                    accumAngle += absK * stepDs;
                    if (absK > peakK)
                    {
                        peakK = absK;
                        apexS = s.SMeters;
                        apexIdx = i;
                    }
                }
            }
        }

        if (inCorner)
        {
            Flush(samples[^1].SMeters);
        }

        // Convert to rich DetectedCorner records with realistic auto-names (detecting chicanes/esses too).
        var result = new List<DetectedCorner>(raw.Count);
        for (var i = 0; i < raw.Count; i++)
        {
            var c = raw[i];
            var prevGap = i > 0 ? c.StartS - raw[i - 1].EndS : double.PositiveInfinity;
            var nextGap = i + 1 < raw.Count ? raw[i + 1].StartS - c.EndS : double.PositiveInfinity;
            var oppositeNeighbor =
                (i > 0 && raw[i - 1].Sign != c.Sign && prevGap < 65)
                || (i + 1 < raw.Count && raw[i + 1].Sign != c.Sign && nextGap < 65);

            var minRadius = c.PeakK > 1e-6 ? 1.0 / c.PeakK : double.PositiveInfinity;
            var deflectionDeg = c.DeflectionRad * 180.0 / Math.PI;
            var dirWord = c.Sign > 0 ? "Left" : "Right";

            var autoName = ClassifyCornerName(minRadius, deflectionDeg, dirWord, oppositeNeighbor);

            var apexSample = samples[c.ApexIdx];
            // Place corner label neatly outside the apex so it never overlaps asphalt or inside kerbs.
            var outSign = c.Sign > 0 ? -1.0 : 1.0;
            var edgeDist = outSign > 0 ? apexSample.LeftHalfWidthMeters : apexSample.RightHalfWidthMeters;
            var labelPos = apexSample.PositionMeters + apexSample.LeftNormal * (outSign * (edgeDist + 13.0));

            result.Add(new DetectedCorner(
                StartSMeters: c.StartS,
                EndSMeters: c.EndS,
                ApexSMeters: c.ApexS,
                Sign: c.Sign,
                PeakAbsKappa: c.PeakK,
                MinRadiusMeters: minRadius,
                DeflectionDegrees: deflectionDeg,
                ApexPositionMeters: apexSample.PositionMeters,
                LabelPositionMeters: labelPos,
                AutoName: autoName));
        }

        return result;
    }

    private static string ClassifyCornerName(double minRadiusMeters, double deflectionDeg, string dirWord, bool oppositeNeighbor)
    {
        if (deflectionDeg >= 135 && minRadiusMeters <= 38) return "Hairpin";
        if (oppositeNeighbor && minRadiusMeters <= 32) return $"Chicane {dirWord}";
        if (oppositeNeighbor && minRadiusMeters <= 80) return $"Esses {dirWord}";
        if (minRadiusMeters <= 22) return $"Tight {dirWord}";
        if (minRadiusMeters <= 48) return $"Medium {dirWord}";
        if (minRadiusMeters <= 95) return $"Fast {dirWord}";
        return $"Sweeper {dirWord}";
    }
}
