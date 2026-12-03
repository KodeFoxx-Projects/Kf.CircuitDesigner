using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;

namespace Kf.CircuitDesigner.Services.Simulation;

public readonly record struct TacticalDecision(
    TacticalState State,
    double LateralShiftMeters,
    double? SpeedCapMps,
    string? EventMessage);

public readonly record struct CarRoadContext(
    string CarId,
    string Code,
    double SMeters,
    double LateralOffsetMeters,
    double SpeedMps,
    double BodyWidthMeters,
    double BodyLengthMeters,
    double PlannedOffsetMeters,
    TacticalState PreviousState,
    double Brake = 0.0,
    double Aggression = 0.75);

/// <summary>
/// Opponent-aware local tactical planner for Multi-Car Race Mode (Milestone 5).
/// Evaluates feasible 2–4 s candidate corridors (Follow, PassLeft, PassRight, SideBySide, Defend, Abort, Rejoin)
/// using exact car widths, upcoming track half-widths, and relative closing speeds.
/// </summary>
public static class TacticalRacePlanner
{
    private const double LateralClearanceMarginMeters = 0.75;

    public static TacticalDecision Evaluate(
        in CarRoadContext self,
        IReadOnlyList<CarRoadContext> allCars,
        CompiledTrack track,
        double trackLengthMeters,
        IReadOnlyList<LearnedPassingArc>? learnedPassingArcs = null)
    {
        var trackSample = SampleAtS(track, self.SMeters);
        var aheadTrack = SampleAtS(track, (self.SMeters + Math.Clamp(self.SpeedMps * 2.2, 22.0, 95.0)) % trackLengthMeters);

        // 0. If currently off asphalt, prioritize smooth safe rejoin
        var halfSelf = self.BodyWidthMeters * 0.5;
        if (self.LateralOffsetMeters > trackSample.LeftHalfWidthMeters - halfSelf + 0.6 ||
            self.LateralOffsetMeters < -(trackSample.RightHalfWidthMeters - halfSelf + 0.6))
        {
            return new TacticalDecision(TacticalState.Rejoin, 0.0, Math.Max(14.0, self.SpeedMps * 0.90), null);
        }

        // 1. Find nearest car ahead within 38 m, nearest car alongside within +/- 7 m, and nearest car behind attacking within 18 m
        CarRoadContext? ahead = null;
        var aheadGap = double.MaxValue;
        CarRoadContext? alongside = null;
        var alongsideLatGap = double.MaxValue;
        CarRoadContext? behind = null;
        var behindGap = double.MaxValue;

        for (var i = 0; i < allCars.Count; i++)
        {
            var other = allCars[i];
            if (other.CarId == self.CarId) continue;

            var ds = SignedForwardGap(self.SMeters, other.SMeters, trackLengthMeters);
            var minOverlapLen = 0.5 * (self.BodyLengthMeters + other.BodyLengthMeters) + 1.4;

            if (Math.Abs(ds) <= minOverlapLen)
            {
                var latGap = Math.Abs(other.LateralOffsetMeters - self.LateralOffsetMeters);
                if (latGap < alongsideLatGap)
                {
                    alongsideLatGap = latGap;
                    alongside = other;
                }
            }
            else if (ds > minOverlapLen && ds < 40.0 && ds < aheadGap)
            {
                aheadGap = ds;
                ahead = other;
            }
            else if (ds < -minOverlapLen && ds > -18.0 && -ds < behindGap)
            {
                behindGap = -ds;
                behind = other;
            }
        }

        // 2. Side-by-side spatial respect: leave at least one full car width + clearance!
        if (alongside is CarRoadContext sideCar)
        {
            var requiredCenterDist = 0.5 * (self.BodyWidthMeters + sideCar.BodyWidthMeters) + LateralClearanceMarginMeters;
            var isOtherOnLeft = sideCar.LateralOffsetMeters >= self.LateralOffsetMeters;

            double targetOffset;
            if (isOtherOnLeft)
            {
                // Keep right of sideCar
                targetOffset = Math.Min(self.PlannedOffsetMeters, sideCar.LateralOffsetMeters - requiredCenterDist);
            }
            else
            {
                // Keep left of sideCar
                targetOffset = Math.Max(self.PlannedOffsetMeters, sideCar.LateralOffsetMeters + requiredCenterDist);
            }

            var minLegal = -(trackSample.RightHalfWidthMeters - halfSelf - 0.35);
            var maxLegal = trackSample.LeftHalfWidthMeters - halfSelf - 0.35;
            targetOffset = Math.Clamp(targetOffset, minLegal, maxLegal);

            string? evt = self.PreviousState != TacticalState.SideBySide
                ? $"Side-by-side with {sideCar.Code} near {NearestCornerTag(track, self.SMeters)}"
                : null;

            return new TacticalDecision(
                TacticalState.SideBySide,
                targetOffset - self.PlannedOffsetMeters,
                null,
                evt);
        }

        // 3. Evaluate overtaking car ahead when closing or faster (with brake-light anti-pileup safety!)
        if (ahead is CarRoadContext lead)
        {
            var closingRate = self.SpeedMps - lead.SpeedMps;
            var leadBraking = lead.Brake > 0.25;
            var triggerDist = Math.Clamp(
                (leadBraking ? 22.0 : 14.0) + Math.Max(0.0, closingRate) * (leadBraking ? 2.8 : 2.1),
                14.0,
                38.0);

            if (aheadGap < triggerDist)
            {
                var passWidthNeeded = 0.5 * (self.BodyWidthMeters + lead.BodyWidthMeters) + LateralClearanceMarginMeters;
                var minTrackLeft = Math.Min(trackSample.LeftHalfWidthMeters, aheadTrack.LeftHalfWidthMeters);
                var minTrackRight = Math.Min(trackSample.RightHalfWidthMeters, aheadTrack.RightHalfWidthMeters);

                // Available lateral room to the left and right of the lead car
                var leftRoom = (minTrackLeft - halfSelf - 0.35) - (lead.LateralOffsetMeters + passWidthNeeded);
                var rightRoom = (lead.LateralOffsetMeters - passWidthNeeded) - (-(minTrackRight - halfSelf - 0.35));

                var canPassLeft = leftRoom >= 0.0;
                var canPassRight = rightRoom >= 0.0;

                // Prefer empirically proven Level 3 passing side if available; otherwise prefer corner inside or wider room
                var preferLeft = aheadTrack.CurvatureInvMeters > 0.004;
                if (learnedPassingArcs is { Count: > 0 })
                {
                    var leftScore = 0.0;
                    var rightScore = 0.0;
                    for (var a = 0; a < learnedPassingArcs.Count; a++)
                    {
                        var arc = learnedPassingArcs[a];
                        var inZone = arc.EndSMeters >= arc.StartSMeters
                            ? (aheadTrack.SMeters >= arc.StartSMeters && aheadTrack.SMeters <= arc.EndSMeters)
                            : (aheadTrack.SMeters >= arc.StartSMeters || aheadTrack.SMeters <= arc.EndSMeters);
                        if (!inZone) continue;

                        var score = arc.CleanPassCount * (1.0 + arc.AchievedSpeedMps * 0.01);
                        if (arc.PreferredSide == TrackSide.Left) leftScore += score;
                        else rightScore += score;
                    }
                    if (leftScore > rightScore + 0.25) preferLeft = true;
                    else if (rightScore > leftScore + 0.25) preferLeft = false;
                }
                var chooseLeft = (canPassLeft && !canPassRight) || (canPassLeft && canPassRight && (preferLeft ? leftRoom >= -0.1 : leftRoom > rightRoom + 0.6));

                // Require clean room + positive closing speed (or aggressive lunge if room is generous)
                var wantsPass = closingRate > (0.4 - self.Aggression * 0.9) || aheadGap < 18.0;
                if ((canPassLeft || canPassRight) && wantsPass)
                {
                    var passOffset = chooseLeft
                        ? lead.LateralOffsetMeters + passWidthNeeded + Math.Min(0.6, leftRoom * 0.4)
                        : lead.LateralOffsetMeters - passWidthNeeded - Math.Min(0.6, rightRoom * 0.4);

                    var nextState = chooseLeft ? TacticalState.PassLeft : TacticalState.PassRight;
                    var sideWord = chooseLeft ? "left" : "right";
                    string? evt = (self.PreviousState is TacticalState.Follow or TacticalState.Defend)
                        ? $"Committed {sideWord} pass on {lead.Code} into {NearestCornerTag(track, aheadTrack.SMeters)}"
                        : null;

                    return new TacticalDecision(nextState, passOffset - self.PlannedOffsetMeters, null, evt);
                }

                // Corridor too narrow (or lead car braking hard directly ahead) -> Abort & match braking safely!
                var shortfall = Math.Max(0.1, -Math.Max(leftRoom, rightRoom));
                var safeGap = leadBraking ? 14.0 : 11.0;
                var safeSpeed = aheadGap < safeGap
                    ? Math.Max(5.0, lead.SpeedMps - (leadBraking ? 3.5 : 2.2))
                    : Math.Max(6.0, lead.SpeedMps + (aheadGap - safeGap) * 0.32);

                var abortState = self.PreviousState is TacticalState.PassLeft or TacticalState.PassRight
                    ? TacticalState.Abort
                    : TacticalState.Follow;

                string? abortMsg = abortState == TacticalState.Abort
                    ? $"Aborted pass on {lead.Code}: corridor {shortfall:0.0} m short at {NearestCornerTag(track, aheadTrack.SMeters)}"
                    : null;

                return new TacticalDecision(abortState, 0.0, safeSpeed, abortMsg);
            }
        }

        // 4. Defend inside line cleanly when an attacker closes rapidly behind within 14 m
        if (behind is CarRoadContext attacker && behindGap < 14.0 && attacker.SpeedMps > self.SpeedMps + 1.5 && Math.Abs(aheadTrack.CurvatureInvMeters) > 0.008)
        {
            var insideSign = aheadTrack.CurvatureInvMeters > 0 ? 1.0 : -1.0;
            var defendShift = insideSign * 1.45;
            return new TacticalDecision(TacticalState.Defend, defendShift, null, null);
        }

        return new TacticalDecision(TacticalState.Follow, 0.0, null, null);
    }

    private static double SignedForwardGap(double fromS, double toS, double length)
    {
        var d = toS - fromS;
        if (d > length * 0.5) d -= length;
        if (d < -length * 0.5) d += length;
        return d;
    }

    private static TrackSample SampleAtS(CompiledTrack track, double s)
    {
        var total = Math.Max(1.0, track.LengthMeters);
        var wrapped = ((s % total) + total) % total;
        var idx = Math.Clamp((int)Math.Floor(wrapped / total * track.Samples.Count) % track.Samples.Count, 0, track.Samples.Count - 1);
        return track.Samples[idx];
    }

    private static string NearestCornerTag(CompiledTrack track, double s)
    {
        if (track.CornerLabels.Count == 0) return "sector";
        var total = Math.Max(1.0, track.LengthMeters);
        var best = track.CornerLabels[0];
        var bestDist = double.MaxValue;
        for (var i = 0; i < track.CornerLabels.Count; i++)
        {
            var c = track.CornerLabels[i];
            var d = Math.Abs(c.ActiveSMeters - s);
            d = Math.Min(d, total - d);
            if (d < bestDist)
            {
                bestDist = d;
                best = c;
            }
        }
        return $"T{best.ActiveNumber}";
    }
}
