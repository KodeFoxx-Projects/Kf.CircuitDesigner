using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Simulation;

/// <summary>
/// Force-coupled path-following driver controller driven by physics stopping-distance braking,
/// distinct DriverProfile traits (Braking, Cornering, Exit, Variability), and Race Mode tactical offsets.
/// Operates exclusively through CarActuatorInputs (steer, throttle, brake) — never teleports or inflates grip.
/// </summary>
public static class PathFollowingDriver
{
    private const double AirDensity = 1.225;

    public static CarActuatorInputs ComputeInputs(
        VehiclePhysicsBody body,
        VehicleProfile vehicle,
        CompiledTrack track,
        PlannedTrajectory trajectory,
        DriverStrategy strategy,
        double paceFactor = 1.0,
        double tacticalLateralShiftMeters = 0.0,
        double? tacticalSpeedCapMps = null,
        DriverProfile? driver = null,
        double tyreCondition = 1.0,
        LapCornerVariation variation = default,
        TrackSurfaceCondition surfaceCondition = TrackSurfaceCondition.Dry)
    {
        var prof = driver ?? DriverProfileCatalog.DefaultPredictable;
        var proj = TrackSurfaceSampler.Project(track, new Vec2(body.X, body.Y), body.LastTrackSampleIndex);
        body.LastTrackSampleIndex = proj.SampleIndex;

        var totalL = Math.Max(1.0, track.LengthMeters);
        var currPlan = SampleTrajectoryAt(trajectory, proj.SMeters, totalL);

        // Curvature-adaptive lookahead eliminates chord-cutting on tight hairpins while staying stable at 300 km/h
        var lookaheadMeters = Math.Clamp(
            (4.6 + body.Vx * 0.16) / (1.0 + 18.0 * Math.Abs(currPlan.CurvatureInvMeters)),
            4.0,
            15.5);
        var targetS = (proj.SMeters + lookaheadMeters) % totalL;

        var aheadPlan = SampleTrajectoryAt(trajectory, targetS, totalL);
        var aheadTrack = SampleTrackAt(track, targetS);

        // Scale human lateral aim down on narrow tracks (< 10 m) so karts never clip off-track
        var roadW = aheadTrack.LeftHalfWidthMeters + aheadTrack.RightHalfWidthMeters;
        var latScale = Math.Clamp((roadW - 6.0) / 6.0, 0.25, 1.0);
        var safeLatAim = variation.LateralAimMeters * latScale;

        var halfCar = vehicle.BodyWidthMeters * 0.5 + 0.35;
        var desiredOffset = Math.Clamp(
            aheadPlan.LateralOffsetMeters + tacticalLateralShiftMeters + safeLatAim,
            -(aheadTrack.RightHalfWidthMeters - halfCar),
            aheadTrack.LeftHalfWidthMeters - halfCar);

        var targetPoint = aheadTrack.PositionMeters + aheadTrack.LeftNormal * desiredOffset;
        var carPos = new Vec2(body.X, body.Y);
        var toTarget = targetPoint - carPos;
        var desiredHeading = Math.Atan2(toTarget.Y, toTarget.X);
        var headingErr = WrapAngle(desiredHeading - body.HeadingRad);

        // --- Off-Track & Spin Recovery Controller (100% actuator-only, prevents perpetual grass donuts!) ---
        // Use speed-normalized body sideslip angle (not raw Vy!) so healthy 280 km/h F1 cornering never false-triggers!
        var isOffTrack = body.DominantSurface is SurfaceMaterial.Grass or SurfaceMaterial.Gravel;
        var absHeadingErr = Math.Abs(headingErr);
        var bodySideslipRad = Math.Atan2(Math.Abs(body.Vy), Math.Max(2.0, body.Vx));
        var isSpinning = bodySideslipRad > 0.45 || absHeadingErr > 0.96 || (Math.Abs(body.YawRate) > 2.4 && bodySideslipRad > 0.28);

        if (isSpinning || (isOffTrack && (absHeadingErr > 0.42 || body.Vx < 14.0 || bodySideslipRad > 0.25)))
        {
            // Phase 1: Arrest high-speed spin (only while Vx > 6.5 m/s so we never brake to a dead stop!)
            if (body.Vx > 6.5 && (bodySideslipRad > 0.36 || Math.Abs(body.YawRate) > 1.65))
            {
                var stabilizeSteer = Math.Clamp(headingErr * 0.45 - body.YawRate * 0.32 - body.RearSlipRad * 0.45, -0.45, 0.45);
                return new CarActuatorInputs(stabilizeSteer, Throttle: 0.0, Brake: 0.48);
            }

            // Phase 2: Controlled low-torque rejoin toward a safe point smoothly ahead on the asphalt centreline
            var rejoinLookahead = Math.Clamp(16.0 + body.Vx * 0.45, 16.0, 34.0);
            var rejoinTrack = SampleTrackAt(track, (proj.SMeters + rejoinLookahead) % totalL);
            var rejoinPt = rejoinTrack.PositionMeters;
            var toRejoin = rejoinPt - carPos;
            var rejoinHeading = Math.Atan2(toRejoin.Y, toRejoin.X);
            var rejoinErr = WrapAngle(rejoinHeading - body.HeadingRad);

            var rejoinSteer = Math.Clamp(rejoinErr * 0.85 - body.YawRate * 0.18, -0.44, 0.44);
            var rejoinSpeedCap = Math.Abs(rejoinErr) > 0.75
                ? 9.0
                : isOffTrack ? 14.0 : 18.0;

            if (body.Vx > rejoinSpeedCap + 1.5)
            {
                return new CarActuatorInputs(rejoinSteer, Throttle: 0.0, Brake: Math.Clamp((body.Vx - rejoinSpeedCap) / 8.0, 0.15, 0.60));
            }

            // Feather throttle strictly below rear-tyre wheelspin threshold on grass/gravel so it NEVER does donuts!
            var maxSafeThrottle = isOffTrack ? 0.24 : 0.34;
            if (Math.Abs(rejoinSteer) > 0.28) maxSafeThrottle *= 0.72;
            var gentleThrottle = Math.Clamp((rejoinSpeedCap - body.Vx) / 8.0, 0.12, maxSafeThrottle);
            return new CarActuatorInputs(rejoinSteer, Throttle: gentleThrottle, Brake: 0.0);
        }

        // Lateral control: tight curvature feedforward + blended path/preview heading + Stanley cross-track + slip damping
        var currTrack = proj.Sample;
        var desiredCurrOffset = Math.Clamp(
            currPlan.LateralOffsetMeters + tacticalLateralShiftMeters + safeLatAim,
            -(currTrack.RightHalfWidthMeters - halfCar),
            currTrack.LeftHalfWidthMeters - halfCar);
        var crossTrackErr = desiredCurrOffset - proj.LateralOffsetMeters;

        var pathHeadingErr = WrapAngle(currPlan.HeadingRadians - body.HeadingRad);
        var blendedHeadingErr = 0.48 * pathHeadingErr + 0.52 * headingErr;
        var blendedKappa = 0.65 * currPlan.CurvatureInvMeters + 0.35 * aheadPlan.CurvatureInvMeters;
        var feedforward = Math.Atan(vehicle.WheelbaseMeters * blendedKappa);
        var stanleyK = strategy switch
        {
            DriverStrategy.Safe => 2.15,
            DriverStrategy.Balanced => 2.40,
            DriverStrategy.Push => 2.60,
            _ => 2.75
        };
        var stanleyTerm = Math.Atan2(stanleyK * crossTrackErr, Math.Max(4.5, body.Vx));
        var latVelDamping = -0.12 * body.Vy / Math.Max(8.0, body.Vx);
        var counterSteer = -0.36 * body.RearSlipRad;
        var steer = feedforward + blendedHeadingErr * 0.92 + stanleyTerm * 0.58 + latVelDamping + counterSteer;

        // --- Physics Stopping-Distance Multi-Horizon Braking & Cornering Speed Controller ---
        // Honest strategy & driver trait scaling (strictly <= 1.0, never inflating tyre mu!)
        var stratScale = strategy switch
        {
            DriverStrategy.Safe => 0.945,
            DriverStrategy.Balanced => 0.982,
            DriverStrategy.Push => 0.996,
            _ => 1.000
        } * Math.Clamp(paceFactor, 0.88, 1.00);

        var weatherMuScale = surfaceCondition switch
        {
            TrackSurfaceCondition.Damp => 0.86,
            TrackSurfaceCondition.Wet => 0.72,
            _ => 1.00
        };
        var effectiveMuFactor = Math.Clamp(tyreCondition, 0.86, 1.00) * weatherMuScale;

        var cornerSkillScale = (0.935 + 0.065 * prof.CorneringSkill) * Math.Clamp(variation.CornerSpeedScale == 0 ? 1.0 : variation.CornerSpeedScale, 0.94, 1.01);
        var gripFactor = Math.Sqrt(effectiveMuFactor); // v_corner scales with sqrt(mu)

        // Realistic physical deceleration budget including aero downforce + aero drag
        var m = Math.Max(50.0, vehicle.MassKg);
        var g0 = UnitConversions.StandardGravityMps2;
        var downforcePerKg = (0.5 * AirDensity * vehicle.DownforceAreaClA * body.Vx * body.Vx) / m;
        var dragPerKg = (0.5 * AirDensity * vehicle.DragAreaCdA * body.Vx * body.Vx) / m;
        var maxPhysBrakeDecel = Math.Min(
            vehicle.MaxBrakeForceNewtons / m,
            vehicle.PeakDryMu * effectiveMuFactor * (g0 + downforcePerKg)) + dragPerKg;

        // Driver braking skill determines how close to physical stopping limit they brake (never > 0.92 so cars stay safe!)
        var brakeConfidence = (0.76 + 0.16 * prof.BrakingSkill) * (strategy switch
        {
            DriverStrategy.Safe => 0.88,
            DriverStrategy.Balanced => 0.94,
            DriverStrategy.Push => 0.985,
            _ => 1.00
        });
        var usableDecel = Math.Max(6.5, maxPhysBrakeDecel * brakeConfidence);

        // Scan multiple horizons ahead to find the tightest braking constraint
        var safeEntrySpeed = currPlan.TargetSpeedMps * stratScale * cornerSkillScale * gripFactor;
        var brakingDemandFromHorizon = 0.0;

        // Clamp human braking shift conservatively on very sharp hairpins so drivers don't crash into gravel!
        var sharpCornerGuard = Math.Abs(aheadPlan.CurvatureInvMeters) > 0.025 ? 0.45 : 1.0;
        var driverBrakeBuffer = Math.Max(1.0, (1.0 - prof.BrakingSkill) * 42.0 + variation.BrakingShiftMeters * sharpCornerGuard);

        ReadOnlySpan<double> horizons = [12.0, 24.0, 42.0, 68.0, 102.0];
        for (var h = 0; h < horizons.Length; h++)
        {
            var dist = horizons[h];
            var planH = SampleTrajectoryAt(trajectory, (proj.SMeters + dist) % totalL, totalL);
            var vLimitH = planH.TargetSpeedMps * stratScale * cornerSkillScale * gripFactor;

            if (body.Vx > vLimitH + 0.5)
            {
                var effDist = Math.Max(3.0, dist - driverBrakeBuffer);
                var reqDecel = (body.Vx * body.Vx - vLimitH * vLimitH) / (2.0 * effDist);
                var ratio = reqDecel / usableDecel;
                if (ratio > brakingDemandFromHorizon)
                    brakingDemandFromHorizon = ratio;
            }

            if (dist <= 16.0 && vLimitH < safeEntrySpeed)
                safeEntrySpeed = vLimitH;
        }

        if (tacticalSpeedCapMps.HasValue)
            safeEntrySpeed = Math.Min(safeEntrySpeed, tacticalSpeedCapMps.Value);

        if (Math.Abs(crossTrackErr) > 3.2)
            safeEntrySpeed *= 0.85;
        if (isOffTrack)
            safeEntrySpeed = Math.Min(safeEntrySpeed, 16.0);

        double throttle = 0.0;
        double brake = 0.0;

        // Engage crisp threshold braking whenever stopping-distance demand >= 0.86 or current speed exceeds safe corner limit
        var speedErr = safeEntrySpeed - body.Vx;
        if (brakingDemandFromHorizon >= 0.86 || speedErr < -0.6)
        {
            var horizonBrake = brakingDemandFromHorizon >= 0.86
                ? Math.Clamp((brakingDemandFromHorizon - 0.72) * 2.1, 0.0, 1.0)
                : 0.0;
            var errBrake = speedErr < 0 ? Math.Clamp(-speedErr / 3.8, 0.0, 1.0) : 0.0;
            brake = Math.Max(horizonBrake, errBrake);

            // Front-slip threshold modulation (avoids locking front tyres during trail braking)
            var absFrontSlip = Math.Abs(body.FrontSlipRad);
            if (absFrontSlip > 0.145)
                brake *= Math.Clamp(1.0 - (absFrontSlip - 0.145) * 4.5, 0.40, 1.0);

            // Overspeed emergency front-grip recovery: slightly unwind excessive steer if heavily overspeed
            if (speedErr < -7.0 && absFrontSlip > 0.16)
                steer *= 0.82;
        }
        else
        {
            // ExitSkill controls crispness of throttle pickup & rear-slip traction discipline!
            var exitResponsiveness = 0.78 + 0.22 * prof.ExitSkill;
            throttle = Math.Clamp((speedErr / 3.2 + 0.22) * exitResponsiveness, 0.0, 1.0);

            // Respect rear-axle traction when steering sharply at low speed or touching off-track grass/gravel
            if (isOffTrack)
                throttle = Math.Min(throttle, 0.25);
            else if (body.Vx < 18.0 && Math.Abs(steer) > 0.22)
                throttle = Math.Min(throttle, 0.55);

            var slipLimit = (strategy == DriverStrategy.Limit ? 0.155 : 0.125) * (0.94 + 0.06 * prof.ExitSkill);
            var absRearSlip = Math.Abs(body.RearSlipRad);
            if (absRearSlip > slipLimit)
            {
                var tcGain = 5.5 + (1.0 - prof.ExitSkill) * 14.0;
                throttle *= Math.Clamp(1.0 - (absRearSlip - slipLimit) * tcGain, 0.12, 1.0);
            }
        }

        return new CarActuatorInputs(steer, throttle, brake);
    }

    public static TrajectorySample SampleTrajectoryAt(PlannedTrajectory trajectory, double sMeters, double totalLength)
    {
        var samples = trajectory.Samples;
        var count = samples.Count;
        var wrapped = ((sMeters % totalLength) + totalLength) % totalLength;
        var exactIdx = wrapped / totalLength * count;
        var i0 = ((int)Math.Floor(exactIdx)) % count;
        var i1 = (i0 + 1) % count;
        var t = exactIdx - Math.Floor(exactIdx);

        var a = samples[i0];
        var b = samples[i1];
        return new TrajectorySample(
            SMeters: wrapped,
            LateralOffsetMeters: a.LateralOffsetMeters + (b.LateralOffsetMeters - a.LateralOffsetMeters) * t,
            PositionMeters: a.PositionMeters + (b.PositionMeters - a.PositionMeters) * t,
            HeadingRadians: a.HeadingRadians + WrapAngle(b.HeadingRadians - a.HeadingRadians) * t,
            CurvatureInvMeters: a.CurvatureInvMeters + (b.CurvatureInvMeters - a.CurvatureInvMeters) * t,
            TargetSpeedMps: a.TargetSpeedMps + (b.TargetSpeedMps - a.TargetSpeedMps) * t,
            TargetAxMps2: a.TargetAxMps2 + (b.TargetAxMps2 - a.TargetAxMps2) * t,
            TargetAyMps2: a.TargetAyMps2 + (b.TargetAyMps2 - a.TargetAyMps2) * t,
            ThrottleDemand: a.ThrottleDemand + (b.ThrottleDemand - a.ThrottleDemand) * t,
            BrakeDemand: a.BrakeDemand + (b.BrakeDemand - a.BrakeDemand) * t,
            FrictionUtilization: a.FrictionUtilization + (b.FrictionUtilization - a.FrictionUtilization) * t);
    }

    private static TrackSample SampleTrackAt(CompiledTrack track, double sMeters)
    {
        var samples = track.Samples;
        var count = samples.Count;
        var totalL = Math.Max(1.0, track.LengthMeters);
        var wrapped = ((sMeters % totalL) + totalL) % totalL;
        var idx = Math.Clamp((int)Math.Floor(wrapped / totalL * count) % count, 0, count - 1);
        return samples[idx];
    }

    private static double WrapAngle(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }
}
