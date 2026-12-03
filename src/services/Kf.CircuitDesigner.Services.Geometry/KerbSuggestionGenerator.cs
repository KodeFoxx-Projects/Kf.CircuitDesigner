using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Intelligent FIA-inspired kerb &amp; gravel trap generator:
/// - Places SHORT, realistic kerbs (12–28 m max) tightly around genuine corner apexes/exits only — NEVER long kerb lines down straights.
/// - Places realistic gravel ("grind") runoff beds on the outside of sharp braking/apex/exit zones.
/// - Always respects user-locked strips.
/// </summary>
public static class KerbSuggestionGenerator
{
    private const double MinKerbPeakKappa = 0.0155;     // R <= ~65 m; gentle bends & straights stay kerb-free
    private const double MinKerbDeflectionDeg = 30.0;
    private const double MinApexKerbLengthMeters = 12.0;
    private const double MaxApexKerbLengthMeters = 26.0;
    private const double MinExitKerbLengthMeters = 14.0;
    private const double MaxExitKerbLengthMeters = 28.0;
    private const double ApexKerbWidthMeters = 1.05;
    private const double ExitKerbWidthMeters = 1.25;

    private const double MinGravelPeakKappa = 0.018;    // R <= ~55 m
    private const double MinGravelDeflectionDeg = 42.0;

    public static List<SurfaceStripDraft> SuggestForDraft(TrackDraft draft, CompiledTrack compiled) =>
        SuggestKerbsForSamples(draft, compiled.Samples, compiled.LengthMeters, CornerDetector.Detect(compiled.Samples, compiled.LengthMeters));

    public static List<SurfaceStripDraft> SuggestKerbsForSamples(
        TrackDraft draft,
        IReadOnlyList<TrackSample> activeSamples,
        double totalLengthMeters,
        IReadOnlyList<CornerDetector.DetectedCorner> corners)
    {
        if (activeSamples.Count < 16 || totalLengthMeters < 40 || corners.Count == 0)
            return [];

        var isReversed = draft.DrivingDirection != draft.AuthoringDirection;
        var lockedRanges = BuildLockedActiveRanges(draft.SurfaceStrips, totalLengthMeters, isReversed);
        var suggestions = new List<SurfaceStripDraft>();

        for (var i = 0; i < corners.Count; i++)
        {
            var c = corners[i];
            if (c.PeakAbsKappa < MinKerbPeakKappa || c.DeflectionDegrees < MinKerbDeflectionDeg)
                continue;

            var cornerSpan = Math.Max(1.0, c.EndSMeters - c.StartSMeters);

            // 1. Short, tight Inside Apex Kerb strictly centered on peak curvature (12–26 m max).
            var insideActive = c.Sign > 0 ? TrackSide.Left : TrackSide.Right;
            var apexLen = Math.Clamp(cornerSpan * 0.28, MinApexKerbLengthMeters, MaxApexKerbLengthMeters);
            var apexStartS = WrapS(c.ApexSMeters - apexLen * 0.48, totalLengthMeters);
            var apexEndS = WrapS(c.ApexSMeters + apexLen * 0.52, totalLengthMeters);

            if (!OverlapsLocked(lockedRanges, insideActive, apexStartS, apexEndS, totalLengthMeters))
            {
                suggestions.Add(MakeAuthoredStrip(
                    SurfaceMaterial.Kerb,
                    insideActive,
                    apexStartS / totalLengthMeters,
                    apexEndS / totalLengthMeters,
                    ApexKerbWidthMeters,
                    isReversed));
            }

            // 2. Short Outside Exit Kerb (14–28 m max) right at the turn exit — never stretching down straights.
            var nextCorner = corners[(i + 1) % corners.Count];
            var gapToNext = i + 1 < corners.Count
                ? nextCorner.StartSMeters - c.EndSMeters
                : (totalLengthMeters - c.EndSMeters) + nextCorner.StartSMeters;

            var immediateOpposite = nextCorner.Sign != c.Sign && gapToNext < 30.0;
            if (!immediateOpposite && c.DeflectionDegrees >= 42.0 && c.PeakAbsKappa >= 0.017)
            {
                var outsideActive = c.Sign > 0 ? TrackSide.Right : TrackSide.Left;
                var exitLen = Math.Clamp(cornerSpan * 0.30, MinExitKerbLengthMeters, MaxExitKerbLengthMeters);
                var exitStartS = WrapS(c.ApexSMeters + apexLen * 0.45, totalLengthMeters);
                var exitEndS = WrapS(exitStartS + exitLen, totalLengthMeters);

                if (!OverlapsLocked(lockedRanges, outsideActive, exitStartS, exitEndS, totalLengthMeters))
                {
                    suggestions.Add(MakeAuthoredStrip(
                        SurfaceMaterial.Kerb,
                        outsideActive,
                        exitStartS / totalLengthMeters,
                        exitEndS / totalLengthMeters,
                        ExitKerbWidthMeters,
                        isReversed));
                }
            }
        }

        return suggestions;
    }

    public static List<SurfaceStripDraft> SuggestGravelTrapsForSamples(
        TrackDraft draft,
        IReadOnlyList<TrackSample> activeSamples,
        double totalLengthMeters,
        IReadOnlyList<CornerDetector.DetectedCorner> corners,
        CompiledPitLane? pitLane = null)
    {
        if (activeSamples.Count < 16 || totalLengthMeters < 40 || corners.Count == 0)
            return [];

        var isReversed = draft.DrivingDirection != draft.AuthoringDirection;
        var lockedRanges = BuildLockedActiveRanges(draft.SurfaceStrips, totalLengthMeters, isReversed);
        var traps = new List<SurfaceStripDraft>();

        foreach (var c in corners)
        {
            if (c.PeakAbsKappa < MinGravelPeakKappa || c.DeflectionDegrees < MinGravelDeflectionDeg)
                continue;

            // Place gravel trap strictly on the OUTSIDE of the corner (where cars run wide under braking/apex).
            var outsideActive = c.Sign > 0 ? TrackSide.Right : TrackSide.Left;

            // Keep auto-gravel clear of the pit-lane corridor around Start/Finish.
            if (pitLane is not null && pitLane.Side == outsideActive)
            {
                var distToSf = Math.Min(c.ApexSMeters, totalLengthMeters - c.ApexSMeters);
                if (distToSf < pitLane.LengthMeters * 0.65)
                    continue;
            }

            var cornerSpan = Math.Max(1.0, c.EndSMeters - c.StartSMeters);
            var gravelLen = Math.Clamp(cornerSpan * 0.65, 24.0, 62.0);
            var startS = WrapS(c.ApexSMeters - gravelLen * 0.38, totalLengthMeters);
            var endS = WrapS(startS + gravelLen, totalLengthMeters);
            var depthMeters = c.MinRadiusMeters <= 25 ? 8.5 : 6.5;

            if (!OverlapsLocked(lockedRanges, outsideActive, startS, endS, totalLengthMeters))
            {
                traps.Add(MakeAuthoredStrip(
                    SurfaceMaterial.Gravel,
                    outsideActive,
                    startS / totalLengthMeters,
                    endS / totalLengthMeters,
                    depthMeters,
                    isReversed));
            }
        }

        return traps;
    }

    private static List<(TrackSide Side, double StartS, double EndS)> BuildLockedActiveRanges(
        IReadOnlyList<SurfaceStripDraft> strips,
        double totalLength,
        bool isReversed)
    {
        var list = new List<(TrackSide, double, double)>();
        foreach (var s in strips)
        {
            if (!s.LockedByUser) continue;
            var a = Normalize(s.AuthoredStartFraction);
            var b = Normalize(s.AuthoredEndFraction);
            if (!isReversed)
            {
                list.Add((s.AuthoredSide, a * totalLength, b * totalLength));
            }
            else
            {
                var side = s.AuthoredSide switch
                {
                    TrackSide.Left => TrackSide.Right,
                    TrackSide.Right => TrackSide.Left,
                    _ => TrackSide.Both
                };
                list.Add((side, Normalize(1.0 - b) * totalLength, Normalize(1.0 - a) * totalLength));
            }
        }
        return list;
    }

    private static bool OverlapsLocked(
        List<(TrackSide Side, double StartS, double EndS)> locked,
        TrackSide side,
        double startS,
        double endS,
        double totalLength)
    {
        var midS = startS <= endS
            ? 0.5 * (startS + endS)
            : WrapS(startS + 0.5 * ((totalLength - startS) + endS), totalLength);

        foreach (var l in locked)
        {
            if (l.Side != TrackSide.Both && l.Side != side) continue;
            if (InSpan(midS, l.StartS, l.EndS) || InSpan(startS, l.StartS, l.EndS) || InSpan(endS, l.StartS, l.EndS))
                return true;
        }
        return false;
    }

    private static bool InSpan(double s, double a, double b) =>
        a <= b ? (s >= a && s <= b) : (s >= a || s <= b);

    private static SurfaceStripDraft MakeAuthoredStrip(
        SurfaceMaterial material,
        TrackSide activeSide,
        double activeStartFrac,
        double activeEndFrac,
        double widthMeters,
        bool isReversed)
    {
        if (!isReversed)
        {
            return new SurfaceStripDraft
            {
                Id = Guid.NewGuid(),
                Material = material,
                AuthoredSide = activeSide,
                AuthoredStartFraction = Normalize(activeStartFrac),
                AuthoredEndFraction = Normalize(activeEndFrac),
                WidthMeters = widthMeters,
                LockedByUser = false
            };
        }

        var authoredSide = activeSide switch
        {
            TrackSide.Left => TrackSide.Right,
            TrackSide.Right => TrackSide.Left,
            _ => TrackSide.Both
        };

        return new SurfaceStripDraft
        {
            Id = Guid.NewGuid(),
            Material = material,
            AuthoredSide = authoredSide,
            AuthoredStartFraction = Normalize(1.0 - activeEndFrac),
            AuthoredEndFraction = Normalize(1.0 - activeStartFrac),
            WidthMeters = widthMeters,
            LockedByUser = false
        };
    }

    private static double WrapS(double s, double length)
    {
        var mod = s % length;
        return mod < 0 ? mod + length : mod;
    }

    private static double Normalize(double f)
    {
        var mod = f % 1.0;
        return mod < 0 ? mod + 1.0 : mod;
    }
}
