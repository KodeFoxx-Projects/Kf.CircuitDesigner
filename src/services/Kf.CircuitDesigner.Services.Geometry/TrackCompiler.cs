using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Kf.CircuitDesigner.Core.Application.Abstractions;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry;

/// <summary>
/// Compiles an editable TrackDraft into an immutable CompiledTrack snapshot with uniform arc-length
/// samples, deterministic CW/CCW direction mapping, intelligent live auto-kerbs, 3 explicit sectors (S1/S2/S3),
/// auto-named corners (T1..Tn), pit lane, speed traps, and scenery.
/// </summary>
public sealed class TrackCompiler : ITrackCompiler
{
    public static IReadOnlyList<TrackDiagnostic> ValidateDraft(TrackDraft draft)
    {
        var diagnostics = new List<TrackDiagnostic>();

        if (draft.Nodes.Count < TrackDraft.MinimumNodes)
        {
            diagnostics.Add(new TrackDiagnostic(
                "too-few-nodes",
                "error",
                "A closed circuit requires at least 4 control nodes."));
        }

        if (draft.DefaultRoadWidthMeters is < TrackDraft.MinRoadWidthMeters or > TrackDraft.MaxRoadWidthMeters)
        {
            diagnostics.Add(new TrackDiagnostic(
                "width-out-of-range",
                "error",
                "Default road width must be between 4 m and 30 m."));
        }

        if (draft.Sectors.S1Fraction <= 0
            || draft.Sectors.S2Fraction <= draft.Sectors.S1Fraction
            || draft.Sectors.S2Fraction >= 1)
        {
            diagnostics.Add(new TrackDiagnostic(
                "invalid-sectors",
                "error",
                "Sector fractions must satisfy 0 < S1 < S2 < 1."));
        }

        for (var i = 0; i < draft.Nodes.Count; i++)
        {
            var a = draft.Nodes[i];
            var b = draft.Nodes[(i + 1) % draft.Nodes.Count];
            if ((b.PositionMeters - a.PositionMeters).Length < 0.5)
            {
                diagnostics.Add(new TrackDiagnostic(
                    "duplicate-nodes",
                    "error",
                    $"Control nodes {i} and {(i + 1) % draft.Nodes.Count} are closer than 0.5 m.",
                    LocationMeters: a.PositionMeters));
            }
        }

        return diagnostics;
    }

    public Result<CompiledTrack> Compile(TrackDraft draft)
    {
        var blockers = ValidateDraft(draft);
        if (blockers.Count > 0)
        {
            return Result<CompiledTrack>.Failure(blockers[0].Code, blockers[0].Message);
        }

        var (authoredSamples, totalLength) = PeriodicSplineBuilder.BuildAuthoringSamples(draft);
        if (totalLength < 20.0 || authoredSamples.Count < 16)
        {
            return Result<CompiledTrack>.Failure("track-too-short", "Compiled circuit must be at least 20 m long.");
        }

        var isReversed = draft.DrivingDirection != draft.AuthoringDirection;
        var activeSamples = isReversed
            ? PeriodicSplineBuilder.ReverseDirection(authoredSamples, totalLength)
            : authoredSamples;

        var detectedCorners = CornerDetector.Detect(activeSamples, totalLength);

        // Auto-draw FIA pit lane (>= 10 pit boxes) first so gravel traps & scenery stay strictly clear of the pit zone.
        var effectivePitDraft = draft.PitLane;
        if (effectivePitDraft is null && draft.AutoPitLane)
        {
            var autoSide = ChooseCleanerPitSide(activeSamples, totalLength);
            effectivePitDraft = PitLaneCompiler.GenerateStarterPitLane(activeSamples, totalLength, autoSide, isReversed);
        }
        var pitLane = PitLaneCompiler.Compile(effectivePitDraft);

        // Combine user-authored strips + live auto-arranged short corner kerbs & gravel traps (clearing pit lane).
        var combinedStripDrafts = new List<SurfaceStripDraft>(draft.SurfaceStrips);
        if (draft.AutoKerbs || draft.AutoGravel)
        {
            combinedStripDrafts.RemoveAll(s => !s.LockedByUser);
            if (draft.AutoGravel)
            {
                combinedStripDrafts.AddRange(KerbSuggestionGenerator.SuggestGravelTrapsForSamples(draft, activeSamples, totalLength, detectedCorners, pitLane));
            }
            if (draft.AutoKerbs)
            {
                combinedStripDrafts.AddRange(KerbSuggestionGenerator.SuggestKerbsForSamples(draft, activeSamples, totalLength, detectedCorners));
            }
        }

        var surfaceStrips = MapSurfaceStrips(combinedStripDrafts, activeSamples, totalLength, isReversed);

        var (sectorGates, sectorZones) = BuildThreeSectors(activeSamples, totalLength, draft.Sectors);
        var cornerLabels = BuildCornerLabels(draft.CornerLabels, detectedCorners, activeSamples, totalLength, isReversed);
        var speedTraps = BuildSpeedTraps(draft.SpeedTraps, activeSamples, totalLength, isReversed);
        if (speedTraps.Count == 0)
        {
            var autoTrap = AutoTrackDresser.GenerateAutoSpeedTrap(activeSamples, totalLength);
            if (autoTrap is not null) speedTraps.Add(autoTrap);
        }

        var scenery = new List<CompiledSceneryItem>();
        if (draft.AutoScenery)
        {
            var seed = draft.Id.GetHashCode();
            scenery.AddRange(AutoTrackDresser.GenerateAutoScenery(activeSamples, totalLength, pitLane, detectedCorners, sectorGates, seed));
        }
        scenery.AddRange(draft.Scenery
            .Select(s => new CompiledSceneryItem(s.Id, s.AssetId, s.PositionMeters, s.RotationRadians, s.Scale)));

        var diagnostics = EdgePinchDetector.Analyze(activeSamples);
        var bounds = ComputeBounds(activeSamples, pitLane);
        var minRadius = ComputeMinRadius(activeSamples);
        var hash = ComputeGeometryHash(draft, activeSamples, surfaceStrips, pitLane);
        var compiledNodes = BuildCompiledNodes(draft);

        var compiled = new CompiledTrack
        {
            DraftId = draft.Id,
            DraftRevision = draft.Revision,
            GeometryHash = hash,
            AuthoringDirection = draft.AuthoringDirection,
            DrivingDirection = draft.DrivingDirection,
            BankingMode = draft.BankingMode,
            AutoKerbsEnabled = draft.AutoKerbs,
            LengthMeters = totalLength,
            MinCornerRadiusMeters = minRadius,
            EstimatedCornerCount = detectedCorners.Count,
            BoundsMeters = bounds,
            ControlNodes = compiledNodes,
            Samples = activeSamples,
            SurfaceStrips = surfaceStrips,
            PitLane = pitLane,
            SectorGates = sectorGates,
            SectorZones = sectorZones,
            CornerLabels = cornerLabels,
            SpeedTraps = speedTraps,
            Scenery = scenery,
            Diagnostics = diagnostics
        };

        return Result<CompiledTrack>.Success(compiled);
    }

    private static TrackSide ChooseCleanerPitSide(IReadOnlyList<TrackSample> samples, double totalLength)
    {
        // Prefer the inside of the circuit loop (larger clearance from outer corners).
        double signedArea = 0;
        var stride = Math.Max(1, samples.Count / 120);
        for (var i = 0; i < samples.Count; i += stride)
        {
            var a = samples[i].PositionMeters;
            var b = samples[(i + stride) % samples.Count].PositionMeters;
            signedArea += (a.X * b.Y - b.X * a.Y);
        }

        // Positive signed area = CCW loop -> Left is inside; negative = CW loop -> Right is inside.
        return signedArea >= 0 ? TrackSide.Left : TrackSide.Right;
    }

    private static List<CompiledControlNode> BuildCompiledNodes(TrackDraft draft)
    {
        var list = new List<CompiledControlNode>(draft.Nodes.Count);
        for (var i = 0; i < draft.Nodes.Count; i++)
        {
            var n = draft.Nodes[i];
            var (hIn, hOut) = PeriodicSplineBuilder.ResolveHandles(draft.Nodes, i);
            list.Add(new CompiledControlNode(
                Id: n.Id,
                PositionMeters: n.PositionMeters,
                HandleInMeters: hIn,
                HandleOutMeters: hOut,
                SymmetricHandles: n.SymmetricHandles,
                HasExplicitHandles: n.HandleInMeters.HasValue || n.HandleOutMeters.HasValue,
                RoadWidthMeters: n.RoadWidthMeters ?? draft.DefaultRoadWidthMeters,
                CrossfallDegrees: n.CrossfallDegrees));
        }

        return list;
    }

    private static List<CompiledSurfaceStrip> MapSurfaceStrips(
        IReadOnlyList<SurfaceStripDraft> authoredStrips,
        IReadOnlyList<TrackSample> activeSamples,
        double totalLength,
        bool isReversed)
    {
        var list = new List<CompiledSurfaceStrip>(authoredStrips.Count);
        foreach (var strip in authoredStrips)
        {
            var a = NormalizeFraction(strip.AuthoredStartFraction);
            var b = NormalizeFraction(strip.AuthoredEndFraction);

            double startS;
            double endS;
            TrackSide side;

            if (!isReversed)
            {
                startS = a * totalLength;
                endS = b * totalLength;
                side = strip.AuthoredSide;
            }
            else
            {
                startS = NormalizeFraction(1.0 - b) * totalLength;
                endS = NormalizeFraction(1.0 - a) * totalLength;
                side = strip.AuthoredSide switch
                {
                    TrackSide.Left => TrackSide.Right,
                    TrackSide.Right => TrackSide.Left,
                    _ => TrackSide.Both
                };
            }

            var width = Math.Clamp(strip.WidthMeters, 0.5, 25.0);
            var quads = BuildStripQuads(activeSamples, side, startS, endS, width, strip.Material);

            list.Add(new CompiledSurfaceStrip(
                strip.Id,
                strip.Material,
                side,
                startS,
                endS,
                width,
                strip.LockedByUser,
                quads));
        }

        return list;
    }

    private static List<SurfaceStripQuad> BuildStripQuads(
        IReadOnlyList<TrackSample> samples,
        TrackSide side,
        double startS,
        double endS,
        double widthMeters,
        SurfaceMaterial material)
    {
        var n = samples.Count;
        var quads = new List<SurfaceStripQuad>();
        var stride = material == SurfaceMaterial.Kerb ? 2 : 3;

        var sides = side == TrackSide.Both ? new[] { TrackSide.Left, TrackSide.Right } : new[] { side };

        foreach (var sSide in sides)
        {
            var sideSign = sSide == TrackSide.Left ? 1.0 : -1.0;
            var segIdx = 0;

            for (var i = 0; i < n; i += stride)
            {
                var nextIdx = (i + stride) % n;
                var a = samples[i];
                var b = samples[nextIdx];

                if (!IsInArcSpan(a.SMeters, startS, endS)) continue;

                var aInner = sSide == TrackSide.Left ? a.LeftEdgeMeters : a.RightEdgeMeters;
                var bInner = sSide == TrackSide.Left ? b.LeftEdgeMeters : b.RightEdgeMeters;
                var aOuter = aInner + a.LeftNormal * (sideSign * widthMeters);
                var bOuter = bInner + b.LeftNormal * (sideSign * widthMeters);

                quads.Add(new SurfaceStripQuad(aInner, aOuter, bOuter, bInner, segIdx++));
            }
        }

        return quads;
    }

    private static bool IsInArcSpan(double s, double startS, double endS)
    {
        if (startS <= endS)
            return s >= startS && s <= endS;
        return s >= startS || s <= endS;
    }

    private static (List<CompiledSectorGate> Gates, List<CompiledSectorZone> Zones) BuildThreeSectors(
        IReadOnlyList<TrackSample> samples,
        double totalLength,
        SectorGatesDraft sectors)
    {
        var f1 = Math.Clamp(sectors.S1Fraction, 0.08, 0.84);
        var f2 = Math.Clamp(sectors.S2Fraction, f1 + 0.08, 0.92);

        var gate1Sample = SampleAtActiveFraction(samples, f1);
        var gate2Sample = SampleAtActiveFraction(samples, f2);
        var finishSample = samples[0];

        // All 3 sector finish lines: S1 line (end of Sector 1), S2 line (end of Sector 2), S3 line (Start/Finish, end of Sector 3).
        var gates = new List<CompiledSectorGate>(3)
        {
            new(1, gate1Sample.SMeters, gate1Sample.LeftEdgeMeters, gate1Sample.RightEdgeMeters),
            new(2, gate2Sample.SMeters, gate2Sample.LeftEdgeMeters, gate2Sample.RightEdgeMeters),
            new(3, totalLength, finishSample.LeftEdgeMeters, finishSample.RightEdgeMeters)
        };

        Vec2 ZoneBadgeAt(double midFrac)
        {
            var s = SampleAtActiveFraction(samples, midFrac);
            var outSign = s.CurvatureInvMeters >= 0 ? -1.0 : 1.0;
            var edge = outSign > 0 ? s.LeftHalfWidthMeters : s.RightHalfWidthMeters;
            return s.PositionMeters + s.LeftNormal * (outSign * (edge + 17.0));
        }

        var s1End = f1 * totalLength;
        var s2End = f2 * totalLength;

        var zones = new List<CompiledSectorZone>(3)
        {
            new(1, 0.0, s1End, s1End, ZoneBadgeAt(f1 * 0.5)),
            new(2, s1End, s2End, s2End - s1End, ZoneBadgeAt((f1 + f2) * 0.5)),
            new(3, s2End, totalLength, totalLength - s2End, ZoneBadgeAt((f2 + 1.0) * 0.5))
        };

        return (gates, zones);
    }

    private static List<CompiledCornerLabel> BuildCornerLabels(
        IReadOnlyList<CornerLabelDraft> userLabels,
        IReadOnlyList<CornerDetector.DetectedCorner> detectedCorners,
        IReadOnlyList<TrackSample> activeSamples,
        double totalLength,
        bool isReversed)
    {
        var items = new List<(Guid Id, string Name, double ActiveS, Vec2 Position, bool IsAuto)>();

        // 1. User-authored corner labels first
        foreach (var c in userLabels)
        {
            var activeFrac = isReversed ? NormalizeFraction(1.0 - c.AuthoredFraction) : NormalizeFraction(c.AuthoredFraction);
            var sample = SampleAtActiveFraction(activeSamples, activeFrac);
            var outSign = sample.CurvatureInvMeters >= 0 ? -1.0 : 1.0;
            var edgeDist = outSign > 0 ? sample.LeftHalfWidthMeters : sample.RightHalfWidthMeters;
            var pos = sample.PositionMeters + sample.LeftNormal * (outSign * (edgeDist + 13.0));
            items.Add((c.Id, c.Name, sample.SMeters, pos, false));
        }

        // 2. Auto-named corners for every detected turn not already covered by a nearby custom label
        for (var i = 0; i < detectedCorners.Count; i++)
        {
            var dc = detectedCorners[i];
            var coveredByUser = items.Any(u => CircularArcDistance(u.ActiveS, dc.ApexSMeters, totalLength) < 35.0);
            if (coveredByUser) continue;

            items.Add((Guid.Empty, dc.AutoName, dc.ApexSMeters, dc.LabelPositionMeters, true));
        }

        // Order cleanly T1..Tn in active driving direction from Start/Finish.
        var ordered = items.OrderBy(x => x.ActiveS).ToList();
        var results = new List<CompiledCornerLabel>(ordered.Count);
        for (var i = 0; i < ordered.Count; i++)
        {
            var item = ordered[i];
            results.Add(new CompiledCornerLabel(item.Id, i + 1, item.Name, item.ActiveS, item.Position, item.IsAuto));
        }

        return results;
    }

    private static double CircularArcDistance(double a, double b, double length)
    {
        var diff = Math.Abs(a - b);
        return Math.Min(diff, length - diff);
    }

    private static List<CompiledSpeedTrap> BuildSpeedTraps(
        IReadOnlyList<SpeedTrapDraft> authoredTraps,
        IReadOnlyList<TrackSample> activeSamples,
        double totalLength,
        bool isReversed)
    {
        var list = new List<CompiledSpeedTrap>(authoredTraps.Count);
        foreach (var trap in authoredTraps)
        {
            var activeFrac = isReversed ? NormalizeFraction(1.0 - trap.AuthoredFraction) : NormalizeFraction(trap.AuthoredFraction);
            var sample = SampleAtActiveFraction(activeSamples, activeFrac);
            list.Add(new CompiledSpeedTrap(trap.Id, trap.Label, sample.SMeters, sample.LeftEdgeMeters, sample.RightEdgeMeters));
        }
        return list;
    }

    private static TrackSample SampleAtActiveFraction(IReadOnlyList<TrackSample> samples, double fraction)
    {
        var idx = Math.Clamp((int)Math.Round(NormalizeFraction(fraction) * samples.Count) % samples.Count, 0, samples.Count - 1);
        return samples[idx];
    }

    private static TrackBounds ComputeBounds(IReadOnlyList<TrackSample> samples, CompiledPitLane? pitLane)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        void Expand(Vec2 p)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }

        foreach (var s in samples)
        {
            Expand(s.LeftEdgeMeters);
            Expand(s.RightEdgeMeters);
        }

        if (pitLane is not null)
        {
            foreach (var p in pitLane.Samples)
            {
                Expand(p.LeftEdgeMeters);
                Expand(p.RightEdgeMeters);
            }
        }

        return new TrackBounds(minX, minY, maxX, maxY);
    }

    private static double ComputeMinRadius(IReadOnlyList<TrackSample> samples)
    {
        var maxAbsK = 0.0;
        foreach (var s in samples)
        {
            var absK = Math.Abs(s.CurvatureInvMeters);
            if (absK > maxAbsK) maxAbsK = absK;
        }

        return maxAbsK > 1e-6 ? 1.0 / maxAbsK : double.PositiveInfinity;
    }

    private static string ComputeGeometryHash(
        TrackDraft draft,
        IReadOnlyList<TrackSample> samples,
        IReadOnlyList<CompiledSurfaceStrip> strips,
        CompiledPitLane? pitLane)
    {
        var sb = new StringBuilder(samples.Count * 28);
        sb.Append(draft.DrivingDirection).Append('|').Append(draft.BankingMode).Append('|')
            .Append(draft.AutoKerbs).Append('|').Append(draft.AutoGravel).Append('|')
            .Append(draft.AutoPitLane).Append('|').Append(draft.AutoScenery).Append('|');
        for (var i = 0; i < samples.Count; i += Math.Max(1, samples.Count / 256))
        {
            var s = samples[i];
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "{0:F2},{1:F2},{2:F2},{3:F2},{4:F2};",
                s.PositionMeters.X,
                s.PositionMeters.Y,
                s.LeftHalfWidthMeters,
                s.RightHalfWidthMeters,
                s.ActiveCrossfallDegrees);
        }

        foreach (var st in strips)
        {
            sb.AppendFormat(
                CultureInfo.InvariantCulture,
                "S:{0}:{1}:{2:F1}:{3:F1}:{4:F1};",
                st.Material,
                st.ActiveSide,
                st.StartSMeters,
                st.EndSMeters,
                st.WidthMeters);
        }

        if (pitLane is not null)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture, "PIT:{0}:{1:F1}:{2:F1};", pitLane.Side, pitLane.WidthMeters, pitLane.LengthMeters);
        }

        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
    }

    private static double NormalizeFraction(double value)
    {
        var mod = value % 1.0;
        return mod < 0 ? mod + 1.0 : mod;
    }
}
