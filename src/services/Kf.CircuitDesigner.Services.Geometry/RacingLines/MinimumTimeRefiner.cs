using Kf.CircuitDesigner.Core.Domain.Vehicles;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

/// <summary>
/// Stage 3: Smooth Minimum-Time Refinement starting from the Stage 1 Minimum-Curvature QP solution.
/// Directly minimizes Stage 2 integrated lap time T(alpha) over smooth periodic corner-localized basis functions:
/// - Antisymmetric dipole basis: discovers real LATE APEXES before long acceleration straights
/// - Asymmetric exit/entry basis + linked-corner pairwise coupling: discovers sacrificing Turn 1 in chicanes/S-bends
///   to maximize Turn 2 exit speed onto the following straight
/// - Mid-corner radial basis: balances arc-length shortening vs. cornering radius
/// Strictly accepts updates ONLY when true Stage 2 lap time improves and corridor + smoothness constraints hold.
/// </summary>
public static class MinimumTimeRefiner
{
    private readonly record struct CornerRegion(int CenterIdx, double Sign, double SigmaMeters, double PeakKappa);

    public static (double[] Alpha, PathGeometry Geometry, double LapTimeSeconds, int AcceptedMoves) Refine(
        TrackCorridor corridor,
        double[] minCurvatureAlpha,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        var n = corridor.Count;
        var alpha = (double[])minCurvatureAlpha.Clone();
        var geom = MinimumCurvatureQpSolver.EvaluatePath(corridor, alpha);
        var bestTime = VelocityProfileSolver.EvaluateLapTimeSeconds(corridor, geom, alpha, vehicle, strategy);
        var bestObj = ObjectiveWithSmoothness(bestTime, geom, corridor);

        var corners = DetectCornerRegions(corridor);
        if (corners.Count == 0)
            return (alpha, geom, bestTime, 0);

        var trial = new double[n];
        var basisA = new double[n];
        var basisB = new double[n];
        var accepted = 0;

        // Multi-scale step amplitudes (in metres of smooth lateral adjustment)
        ReadOnlySpan<double> stepScales = [1.4, 0.75, 0.35];

        for (var sweep = 0; sweep < stepScales.Length; sweep++)
        {
            var amp = stepScales[sweep];
            var sweepImproved = false;

            // 1. Single-corner smooth basis optimization (Late-Apex Dipole, Exit/Entry Shift, Mid-Corner Radial)
            for (var c = 0; c < corners.Count; c++)
            {
                var corner = corners[c];

                // Mode A: Antisymmetric Dipole (shifts apex later or earlier while staying smooth C^infty)
                BuildDipoleBasis(corridor, corner, basisA);
                if (TryStep(corridor, alpha, basisA, amp, vehicle, strategy, trial, ref geom, ref bestTime, ref bestObj))
                {
                    accepted++;
                    sweepImproved = true;
                }

                // Mode B: Downstream Exit / Turn-2 Setup Bump (straightens exit or sets up next turn)
                BuildShiftedGaussianBasis(corridor, corner, offsetRatio: +0.65, widthScale: 0.90, basisA);
                if (TryStep(corridor, alpha, basisA, amp * 0.9, vehicle, strategy, trial, ref geom, ref bestTime, ref bestObj))
                {
                    accepted++;
                    sweepImproved = true;
                }

                // Mode C: Upstream Entry Widening / Turn-1 Sacrifice Bump
                BuildShiftedGaussianBasis(corridor, corner, offsetRatio: -0.65, widthScale: 0.90, basisA);
                if (TryStep(corridor, alpha, basisA, amp * 0.9, vehicle, strategy, trial, ref geom, ref bestTime, ref bestObj))
                {
                    accepted++;
                    sweepImproved = true;
                }

                // Mode D: Mid-corner apex radial compromise (shortens distance vs. opens radius)
                BuildShiftedGaussianBasis(corridor, corner, offsetRatio: 0.0, widthScale: 0.85, basisA);
                if (TryStep(corridor, alpha, basisA, amp * 0.85, vehicle, strategy, trial, ref geom, ref bestTime, ref bestObj))
                {
                    accepted++;
                    sweepImproved = true;
                }
            }

            // 2. Linked-corner coupled optimization (S-bends, chicanes, double-apexes within 160 m!)
            // Jointly adjusts Corner i's exit + Corner i+1's entry/apex so the solver sees upcoming corners!
            for (var c = 0; c < corners.Count; c++)
            {
                var first = corners[c];
                var second = corners[(c + 1) % corners.Count];
                var gap = ForwardArcDistance(corridor.S[first.CenterIdx], corridor.S[second.CenterIdx], corridor.TotalLengthMeters);
                if (gap <= 12.0 || gap > 170.0) continue;

                BuildShiftedGaussianBasis(corridor, first, offsetRatio: +0.45, widthScale: 0.85, basisA);
                BuildDipoleBasis(corridor, second, basisB);

                // Coupled sacrifice-first / late-apex-second mode
                for (var i = 0; i < n; i++)
                    basisA[i] = 0.75 * basisA[i] + 0.85 * basisB[i];

                if (TryStep(corridor, alpha, basisA, amp, vehicle, strategy, trial, ref geom, ref bestTime, ref bestObj))
                {
                    accepted++;
                    sweepImproved = true;
                }
            }

            if (!sweepImproved && sweep >= 1)
                break;
        }

        return (alpha, geom, bestTime, accepted);
    }

    private static bool TryStep(
        TrackCorridor corridor,
        double[] alpha,
        double[] basis,
        double amplitude,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy,
        double[] trial,
        ref PathGeometry bestGeom,
        ref double bestTime,
        ref double bestObj)
    {
        var n = corridor.Count;
        var bestSign = 0.0;
        var candBestTime = bestTime;
        var candBestObj = bestObj;
        PathGeometry? candBestGeom = null;

        // Test both +amplitude and -amplitude (and 0.5x if full step clips/overshoots)
        ReadOnlySpan<double> scales = [1.0, -1.0, 0.5, -0.5];
        for (var s = 0; s < scales.Length; s++)
        {
            var delta = amplitude * scales[s];
            for (var i = 0; i < n; i++)
                trial[i] = SmoothBoxClamp(alpha[i] + delta * basis[i], corridor.AlphaMin[i], corridor.AlphaMax[i]);

            var geom = MinimumCurvatureQpSolver.EvaluatePath(corridor, trial);
            if (!IsPathSmooth(geom, bestGeom))
                continue;

            var time = VelocityProfileSolver.EvaluateLapTimeSeconds(corridor, geom, trial, vehicle, strategy);
            var obj = ObjectiveWithSmoothness(time, geom, corridor);

            // Strict acceptance: true integrated lap time MUST improve!
            if (time < candBestTime - 1.5e-4 && obj < candBestObj)
            {
                candBestTime = time;
                candBestObj = obj;
                candBestGeom = geom;
                bestSign = scales[s];
            }
        }

        if (candBestGeom is null)
            return false;

        var chosenDelta = amplitude * bestSign;
        for (var i = 0; i < n; i++)
            alpha[i] = SmoothBoxClamp(alpha[i] + chosenDelta * basis[i], corridor.AlphaMin[i], corridor.AlphaMax[i]);

        bestGeom = candBestGeom;
        bestTime = candBestTime;
        bestObj = candBestObj;
        return true;
    }

    /// <summary>
    /// Smooth C¹ soft-knee clamp near corridor walls so activating a track boundary never introduces a sharp kink.
    /// Guarantees strict containment inside [min, max].
    /// </summary>
    private static double SmoothBoxClamp(double val, double min, double max)
    {
        if (max - min <= 1e-4) return 0.5 * (min + max);
        var knee = Math.Min(0.35, 0.20 * (max - min));
        if (val > max - knee)
        {
            var excess = (val - (max - knee)) / knee;
            return (max - knee) + knee * Math.Tanh(excess);
        }
        if (val < min + knee)
        {
            var excess = ((min + knee) - val) / knee;
            return (min + knee) - knee * Math.Tanh(excess);
        }
        return Math.Clamp(val, min, max);
    }

    private static double ObjectiveWithSmoothness(double lapTimeSeconds, PathGeometry geom, TrackCorridor corridor)
    {
        // Tiny curvature-jerk penalty prevents micro-oscillations while letting genuine late-apex gains dominate.
        var n = corridor.Count;
        var jerkSum = 0.0;
        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            var dk = (geom.Curvatures[next] - geom.Curvatures[i]) / Math.Max(0.5, geom.SegmentLengths[i]);
            jerkSum += dk * dk * geom.SegmentLengths[i];
        }

        return lapTimeSeconds + 1.2e-2 * jerkSum;
    }

    private static bool IsPathSmooth(PathGeometry candidate, PathGeometry baseline)
    {
        // Prevent any pathological curvature spikes
        var maxCand = 0.0;
        var maxBase = 0.0;
        for (var i = 0; i < candidate.Curvatures.Length; i++)
        {
            var ck = Math.Abs(candidate.Curvatures[i]);
            var bk = Math.Abs(baseline.Curvatures[i]);
            if (ck > maxCand) maxCand = ck;
            if (bk > maxBase) maxBase = bk;
        }

        return maxCand <= Math.Max(maxBase * 1.45, maxBase + 0.035);
    }

    private static List<CornerRegion> DetectCornerRegions(TrackCorridor corridor)
    {
        var n = corridor.Count;
        var list = new List<CornerRegion>();
        var window = Math.Max(2, (int)Math.Round(18.0 / corridor.StepMeters));

        for (var i = 0; i < n; i++)
        {
            var k = corridor.CenterCurvature[i];
            var absK = Math.Abs(k);
            if (absK < 0.0045) continue;

            var isPeak = true;
            for (var d = -window; d <= window; d++)
            {
                if (d == 0) continue;
                var idx = (i + d + n) % n;
                if (Math.Abs(corridor.CenterCurvature[idx]) > absK + 1e-6)
                {
                    isPeak = false;
                    break;
                }
            }

            if (!isPeak) continue;

            // Measure corner half-width where |kappa| stays above 30% of peak
            var spanNodes = 1;
            var thresh = absK * 0.30;
            for (var step = 1; step < n / 4; step++)
            {
                var okL = Math.Abs(corridor.CenterCurvature[(i - step + n) % n]) >= thresh;
                var okR = Math.Abs(corridor.CenterCurvature[(i + step) % n]) >= thresh;
                if (okL || okR) spanNodes++;
                else break;
            }

            var sigma = Math.Clamp(spanNodes * corridor.StepMeters * 0.95, 18.0, 75.0);
            if (list.All(c => SignedWrapDistance(corridor.S[c.CenterIdx], corridor.S[i], corridor.TotalLengthMeters) is var d && Math.Abs(d) > 28.0))
            {
                list.Add(new CornerRegion(i, k >= 0 ? 1.0 : -1.0, sigma, absK));
            }
        }

        return list;
    }

    private static void BuildDipoleBasis(TrackCorridor corridor, CornerRegion corner, double[] outBasis)
    {
        var n = corridor.Count;
        var sCenter = corridor.S[corner.CenterIdx];
        var totalL = corridor.TotalLengthMeters;
        var sigma = corner.SigmaMeters;

        // Positive weight shifts lateral offset OUTWARD on entry (s < sCenter) and INWARD on exit (s > sCenter)
        // -> textbook LATE APEX for left turn (Sign > 0) and right turn (Sign < 0)!
        const double normFactor = 1.64872127; // sqrt(e), normalizes peak to 1.0
        for (var i = 0; i < n; i++)
        {
            var ds = SignedWrapDistance(sCenter, corridor.S[i], totalL);
            var u = ds / sigma;
            outBasis[i] = corner.Sign * normFactor * u * Math.Exp(-0.5 * u * u);
        }
    }

    private static void BuildShiftedGaussianBasis(
        TrackCorridor corridor,
        CornerRegion corner,
        double offsetRatio,
        double widthScale,
        double[] outBasis)
    {
        var n = corridor.Count;
        var totalL = corridor.TotalLengthMeters;
        var sCenter = ((corridor.S[corner.CenterIdx] + offsetRatio * corner.SigmaMeters) % totalL + totalL) % totalL;
        var sigma = Math.Max(14.0, corner.SigmaMeters * widthScale);

        for (var i = 0; i < n; i++)
        {
            var ds = SignedWrapDistance(sCenter, corridor.S[i], totalL);
            var u = ds / sigma;
            outBasis[i] = corner.Sign * Math.Exp(-0.5 * u * u);
        }
    }

    private static double SignedWrapDistance(double fromS, double toS, double totalL)
    {
        var d = toS - fromS;
        if (d > totalL * 0.5) d -= totalL;
        if (d < -totalL * 0.5) d += totalL;
        return d;
    }

    private static double ForwardArcDistance(double fromS, double toS, double totalL)
    {
        var d = toS - fromS;
        if (d < 0) d += totalL;
        return d;
    }
}
