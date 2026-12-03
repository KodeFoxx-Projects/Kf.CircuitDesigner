using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Simulation;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Simulation;

/// <summary>
/// Mutable internal physical state of a single simulated vehicle (SI units only).
/// </summary>
public sealed class VehiclePhysicsBody
{
    public double X;
    public double Y;
    public double HeadingRad;
    public double Vx;
    public double Vy;
    public double YawRate;

    // Rate-limited actuator states
    public double SteerRad;
    public double Throttle;
    public double Brake;

    // Measured outputs (including centripetal terms!)
    public double MeasuredAxMps2;
    public double MeasuredAyMps2;
    public double FrontSlipRad;
    public double RearSlipRad;
    public double TyreUtilization;
    public int Gear = 1;
    public double EngineRpm;
    public SurfaceMaterial DominantSurface = SurfaceMaterial.Asphalt;
    public int LastTrackSampleIndex;
}

/// <summary>
/// Fixed-step (1/120 s) 3-DOF Dynamic Bicycle + Longitudinal Load Transfer vehicle dynamics engine:
/// - Smooth Pacejka Magic Formula lateral tyres with genuine post-peak understeer/oversteer saturation
/// - Per-axle combined-slip friction ellipse (braking limits turn-in; throttle limits rear lateral grip)
/// - 4-wheel surface footprint sampling (Asphalt, Kerb, Concrete, Gravel, Grass)
/// - Signed world-space banking + speed-dependent aero downforce & drag
/// - Semi-implicit RK2 (midpoint) integration for stability across karts to F1 aero loads
/// - Honest body acceleration reporting: ax = dvx/dt - r*vy, ay = dvy/dt + r*vx
/// </summary>
public static class DynamicBicycleModel
{
    private const double AirDensity = 1.225;
    private const double MaxSteerRadians = 0.52; // ~30 deg max road-wheel steer
    private const double SteerRateLimitRadPerSec = 3.8;
    private const double PedalRateLimitPerSec = 9.5;

    // Smooth Pacejka parameters calibrated for realistic motorsport tyres (peak at ~8–10 deg slip)
    private const double PacejkaB = 10.5;
    private const double PacejkaC = 1.45;
    private const double PacejkaE = 0.35;

    public static void Step(
        VehiclePhysicsBody body,
        VehicleProfile vehicle,
        CompiledTrack track,
        CarActuatorInputs targetInput,
        double dt,
        double tyreConditionFactor = 1.0,
        TrackSurfaceCondition surfaceCondition = TrackSurfaceCondition.Dry)
    {
        // 1. First-order rate-limited actuators
        var clampedSteer = Math.Clamp(targetInput.SteerRadians, -MaxSteerRadians, MaxSteerRadians);
        var clampedThrottle = Math.Clamp(targetInput.Throttle, 0.0, 1.0);
        var clampedBrake = Math.Clamp(targetInput.Brake, 0.0, 1.0);

        body.SteerRad = MoveTowards(body.SteerRad, clampedSteer, SteerRateLimitRadPerSec * dt);
        body.Throttle = MoveTowards(body.Throttle, clampedThrottle, PedalRateLimitPerSec * dt);
        body.Brake = MoveTowards(body.Brake, clampedBrake, PedalRateLimitPerSec * dt);

        // 2. Sample track center projection + 4-wheel surface footprint (FL, FR, RL, RR)
        var centerProj = TrackSurfaceSampler.Project(track, new Vec2(body.X, body.Y), body.LastTrackSampleIndex);
        body.LastTrackSampleIndex = centerProj.SampleIndex;

        var cosH = Math.Cos(body.HeadingRad);
        var sinH = Math.Sin(body.HeadingRad);
        var fwd = new Vec2(cosH, sinH);
        var left = new Vec2(-sinH, cosH);
        var halfTrackW = vehicle.BodyWidthMeters * 0.44;
        var pos = new Vec2(body.X, body.Y);

        var fl = TrackSurfaceSampler.SampleWheel(track, pos + fwd * vehicle.FrontAxleDistanceMeters + left * halfTrackW, centerProj.SampleIndex);
        var fr = TrackSurfaceSampler.SampleWheel(track, pos + fwd * vehicle.FrontAxleDistanceMeters - left * halfTrackW, centerProj.SampleIndex);
        var rl = TrackSurfaceSampler.SampleWheel(track, pos - fwd * vehicle.RearAxleDistanceMeters + left * halfTrackW, centerProj.SampleIndex);
        var rr = TrackSurfaceSampler.SampleWheel(track, pos - fwd * vehicle.RearAxleDistanceMeters - left * halfTrackW, centerProj.SampleIndex);

        // Strictly clamp tyre condition in [0.86, 1.00] and surface weather factor <= 1.0 so grip NEVER exceeds physical PeakDryMu
        var cond = Math.Clamp(tyreConditionFactor, 0.86, 1.00);
        var muFront = vehicle.PeakDryMu * cond * 0.5 * (WeatherAdjustedGrip(fl, surfaceCondition) + WeatherAdjustedGrip(fr, surfaceCondition));
        var muRear = vehicle.PeakDryMu * cond * 0.5 * (WeatherAdjustedGrip(rl, surfaceCondition) + WeatherAdjustedGrip(rr, surfaceCondition));
        var crr = 0.25 * (fl.RollingResistanceCoeff + fr.RollingResistanceCoeff + rl.RollingResistanceCoeff + rr.RollingResistanceCoeff);

        // Asymmetric off-track drag yaw torque when left/right wheels are on different surfaces
        var crrLeft = 0.5 * (fl.RollingResistanceCoeff + rl.RollingResistanceCoeff);
        var crrRight = 0.5 * (fr.RollingResistanceCoeff + rr.RollingResistanceCoeff);

        body.DominantSurface = WorstSurface(fl.Material, fr.Material, rl.Material, rr.Material);

        var bankingRad = track.BankingMode == BankingMode.Physical
            ? centerProj.Sample.ActiveCrossfallDegrees * (Math.PI / 180.0)
            : 0.0;

        // Project world banking onto car's local left axis (accounts for car heading relative to track tangent)
        var headingAlign = Vec2.Dot(left, centerProj.Sample.LeftNormal);
        var localBankRad = bankingRad * headingAlign;

        // 3. Semi-implicit RK2 (midpoint) integration of (vx, vy, r, X, Y, psi)
        var d1 = EvaluateDerivatives(
            body.Vx, body.Vy, body.YawRate,
            body.SteerRad, body.Throttle, body.Brake,
            body.MeasuredAxMps2,
            vehicle, muFront, muRear, crr, crrLeft - crrRight, localBankRad);

        var midVx = Math.Max(0.0, body.Vx + 0.5 * dt * d1.Dvx);
        var midVy = body.Vy + 0.5 * dt * d1.Dvy;
        var midR = body.YawRate + 0.5 * dt * d1.Dr;
        var midHeading = body.HeadingRad + 0.5 * dt * body.YawRate;

        var d2 = EvaluateDerivatives(
            midVx, midVy, midR,
            body.SteerRad, body.Throttle, body.Brake,
            d1.MeasuredAx,
            vehicle, muFront, muRear, crr, crrLeft - crrRight, localBankRad);

        body.Vx = Math.Max(0.0, body.Vx + dt * d2.Dvx);
        body.Vy = body.Vy + dt * d2.Dvy;
        body.YawRate = body.YawRate + dt * d2.Dr;

        // Natural low-speed tyre scrub damping so a spun or stalled car settles cleanly instead of spinning in place
        if (body.Vx < 2.5)
        {
            var damp = body.Vx < 0.6 ? 0.82 : 0.94;
            body.Vy *= damp;
            body.YawRate *= damp;
        }

        // Physical yaw-rate clamp to prevent numerical windup on extreme off-track impacts
        body.YawRate = Math.Clamp(body.YawRate, -4.5, 4.5);

        // Integrate world pose using midpoint heading & velocity
        var mCos = Math.Cos(midHeading);
        var mSin = Math.Sin(midHeading);
        body.X += dt * (midVx * mCos - midVy * mSin);
        body.Y += dt * (midVx * mSin + midVy * mCos);
        body.HeadingRad = WrapAngle(body.HeadingRad + dt * midR);

        body.MeasuredAxMps2 = d2.MeasuredAx;
        body.MeasuredAyMps2 = d2.MeasuredAy;
        body.FrontSlipRad = d2.AlphaF;
        body.RearSlipRad = d2.AlphaR;
        body.TyreUtilization = d2.TyreUtil;

        UpdatePowertrain(body, vehicle);
    }

    /// <summary>
    /// Evaluates pure Pacejka lateral tyre force for unit testing and physics evaluation.
    /// Peak occurs around ~9 deg slip angle, with smooth post-peak falloff (genuine understeer saturation).
    /// </summary>
    public static double EvaluatePacejkaLateralForce(double slipAngleRad, double normalLoadN, double mu)
    {
        var bAlpha = PacejkaB * slipAngleRad;
        var shaped = bAlpha - PacejkaE * (bAlpha - Math.Atan(bAlpha));
        return mu * normalLoadN * Math.Sin(PacejkaC * Math.Atan(shaped));
    }

    private readonly record struct DynamicsDeriv(
        double Dvx,
        double Dvy,
        double Dr,
        double MeasuredAx,
        double MeasuredAy,
        double AlphaF,
        double AlphaR,
        double TyreUtil);

    private static DynamicsDeriv EvaluateDerivatives(
        double vx,
        double vy,
        double r,
        double steer,
        double throttle,
        double brake,
        double prevAx,
        VehicleProfile vehicle,
        double muFront,
        double muRear,
        double crr,
        double crrLeftMinusRight,
        double localBankRad)
    {
        var m = vehicle.MassKg;
        var lf = vehicle.FrontAxleDistanceMeters;
        var lr = vehicle.RearAxleDistanceMeters;
        var L = Math.Max(0.5, lf + lr);
        var g0 = UnitConversions.StandardGravityMps2;

        // 1. Normal loads + aero downforce + longitudinal weight transfer
        var downforce = 0.5 * AirDensity * vehicle.DownforceAreaClA * vx * vx;
        var fzTotal = Math.Max(200.0, m * g0 * Math.Cos(localBankRad) + downforce);
        var fzFrontStatic = fzTotal * (lr / L);
        var fzRearStatic = fzTotal * (lf / L);

        var clampedPrevAx = Math.Clamp(prevAx, -45.0, 25.0);
        var transfer = (m * vehicle.CgHeightMeters * clampedPrevAx) / L;
        var fzFront = Math.Clamp(fzFrontStatic - transfer, fzTotal * 0.15, fzTotal * 0.85);
        var fzRear = Math.Clamp(fzRearStatic + transfer, fzTotal * 0.15, fzTotal * 0.85);

        // 2. Regularized slip angles (smooth floor at low speed to avoid atan2 singularity)
        var vxReg = Math.Sqrt(vx * vx + 4.0); // smoothly approaches 2.0 m/s at standstill
        var alphaF = steer - Math.Atan2(vy + lf * r, vxReg);
        var alphaR = -Math.Atan2(vy - lr * r, vxReg);

        // Smooth fade-in of lateral slip forces below 1.2 m/s
        var lowSpeedBlend = Math.Clamp(vx / 1.2, 0.0, 1.0);

        var fyFrontPure = EvaluatePacejkaLateralForce(alphaF, fzFront, muFront) * lowSpeedBlend;
        var fyRearPure = EvaluatePacejkaLateralForce(alphaR, fzRear, muRear) * lowSpeedBlend;

        // 3. Requested longitudinal drive & brake forces per axle
        // Realistic Brake-by-Wire / EBD proportions braking to dynamic axle load so heavy 4g trail-braking
        // never instantaneously locks an unloaded rear axle into a snap spin!
        var engineForce = throttle * Math.Min(vehicle.MaxDriveForceNewtons, vehicle.MaxEnginePowerWatts / Math.Max(4.5, vx));
        var brakeTotal = vx > 0.15 ? brake * vehicle.MaxBrakeForceNewtons : 0.0;
        var dynamicFrontBrakeShare = Math.Clamp((fzFront / fzTotal) + 0.04, vehicle.BrakeBiasFront, 0.84);
        var fxFrontReq = -brakeTotal * dynamicFrontBrakeShare;
        var fxRearReq = engineForce - brakeTotal * (1.0 - dynamicFrontBrakeShare);

        // 4. Combined-slip friction ellipse per axle: ||(Fx, Fy)|| <= mu * Fz
        var (fxFront, fyFront, utilF) = ApplyFrictionEllipse(fxFrontReq, fyFrontPure, muFront * fzFront);
        var (fxRear, fyRear, utilR) = ApplyFrictionEllipse(fxRearReq, fyRearPure, muRear * fzRear);

        // 5. Aerodynamic drag, rolling resistance, and signed banking gravity
        var aeroDrag = 0.5 * AirDensity * vehicle.DragAreaCdA * vx * vx;
        var rollDrag = vx > 0.1 ? crr * fzTotal : 0.0;
        var bankLatForce = -m * g0 * Math.Sin(localBankRad);

        // Rotate front tyre forces through steering angle
        var cosD = Math.Cos(steer);
        var sinD = Math.Sin(steer);
        var sumFx = fxFront * cosD - fyFront * sinD + fxRear - aeroDrag - rollDrag;
        var sumFy = fxFront * sinD + fyFront * cosD + fyRear + bankLatForce;

        // Yaw moment including mild asymmetric off-track drag pull
        var asymDragYaw = -0.35 * crrLeftMinusRight * fzTotal * (vehicle.BodyWidthMeters * 0.45);
        var yawMoment = lf * (fxFront * sinD + fyFront * cosD) - lr * fyRear + asymDragYaw;

        // Body-frame equations of motion:
        //   ax_meas = sumFx / m = dvx/dt - r*vy  =>  dvx/dt = sumFx / m + r*vy
        //   ay_meas = sumFy / m = dvy/dt + r*vx  =>  dvy/dt = sumFy / m - r*vx
        var measuredAx = sumFx / m;
        var measuredAy = sumFy / m;
        var dvx = measuredAx + r * vy;
        var dvy = measuredAy - r * vx;
        var dr = yawMoment / Math.Max(10.0, vehicle.YawInertiaKgM2);

        return new DynamicsDeriv(
            Dvx: dvx,
            Dvy: dvy,
            Dr: dr,
            MeasuredAx: measuredAx,
            MeasuredAy: measuredAy,
            AlphaF: alphaF,
            AlphaR: alphaR,
            TyreUtil: Math.Max(utilF, utilR));
    }

    public static (double Fx, double Fy, double Utilization) ApplyFrictionEllipse(double fxReq, double fyPure, double maxGripN)
    {
        var cap = Math.Max(1.0, maxGripN);
        var mag = Math.Sqrt(fxReq * fxReq + fyPure * fyPure);
        if (mag <= cap)
            return (fxReq, fyPure, mag / cap);

        var scale = cap / mag;
        return (fxReq * scale, fyPure * scale, 1.0);
    }

    private static void UpdatePowertrain(VehiclePhysicsBody body, VehicleProfile vehicle)
    {
        if (vehicle.GearRatios.Length == 0)
        {
            body.Gear = 1;
            body.EngineRpm = vehicle.IdleRpm;
            return;
        }

        var wheelOmega = Math.Max(0.0, body.Vx) / Math.Max(0.08, vehicle.WheelRadiusMeters);
        var wheelRpm = wheelOmega * (60.0 / (2.0 * Math.PI));

        var g = Math.Clamp(body.Gear, 1, vehicle.GearRatios.Length);
        var rpm = wheelRpm * vehicle.GearRatios[g - 1] * vehicle.FinalDriveRatio;

        // Hysteresis gear selection
        while (g < vehicle.GearRatios.Length && rpm > vehicle.RedlineRpm * 0.94)
        {
            g++;
            rpm = wheelRpm * vehicle.GearRatios[g - 1] * vehicle.FinalDriveRatio;
        }
        while (g > 1 && rpm < vehicle.RedlineRpm * 0.56)
        {
            var lowerRpm = wheelRpm * vehicle.GearRatios[g - 2] * vehicle.FinalDriveRatio;
            if (lowerRpm < vehicle.RedlineRpm * 0.88)
            {
                g--;
                rpm = lowerRpm;
            }
            else break;
        }

        body.Gear = g;
        body.EngineRpm = Math.Clamp(rpm, vehicle.IdleRpm, vehicle.RedlineRpm);
    }

    private static double WeatherAdjustedGrip(WheelSurfaceSample sample, TrackSurfaceCondition condition)
    {
        var mult = condition switch
        {
            TrackSurfaceCondition.Damp => sample.Material == SurfaceMaterial.Kerb ? 0.78 : 0.86,
            TrackSurfaceCondition.Wet => sample.Material == SurfaceMaterial.Kerb ? 0.60 : 0.72,
            _ => 1.00
        };
        return Math.Clamp(sample.GripFactor * mult, 0.15, 1.00);
    }

    private static SurfaceMaterial WorstSurface(SurfaceMaterial a, SurfaceMaterial b, SurfaceMaterial c, SurfaceMaterial d)
    {
        static int Rank(SurfaceMaterial m) => m switch
        {
            SurfaceMaterial.Gravel => 4,
            SurfaceMaterial.Grass => 3,
            SurfaceMaterial.Kerb => 2,
            SurfaceMaterial.Concrete => 1,
            _ => 0
        };

        var worst = a;
        if (Rank(b) > Rank(worst)) worst = b;
        if (Rank(c) > Rank(worst)) worst = c;
        if (Rank(d) > Rank(worst)) worst = d;
        return worst;
    }

    private static double MoveTowards(double current, double target, double maxDelta)
    {
        if (target > current) return Math.Min(target, current + maxDelta);
        return Math.Max(target, current - maxDelta);
    }

    private static double WrapAngle(double angle)
    {
        while (angle > Math.PI) angle -= 2.0 * Math.PI;
        while (angle < -Math.PI) angle += 2.0 * Math.PI;
        return angle;
    }
}
