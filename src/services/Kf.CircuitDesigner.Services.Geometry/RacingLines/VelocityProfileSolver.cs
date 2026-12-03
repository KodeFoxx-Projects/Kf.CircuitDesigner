using Kf.CircuitDesigner.Core.Domain.RacingLines;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Units;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

public sealed record VelocityProfileResult(
    double[] SpeedMps,
    double[] AxMps2,
    double[] AyMps2,
    double[] ThrottleDemand,
    double[] BrakeDemand,
    double[] FrictionUtilization,
    double LapTimeSeconds,
    double[] SectorTimesSeconds,
    double TopSpeedMps,
    double MinCornerSpeedMps,
    double PeakLateralG,
    double PeakBrakingG,
    double PeakAccelG,
    double PeakCurvatureInvMeters);

/// <summary>
/// Stage 2: Exact combined-grip friction-ellipse velocity profile solver with:
/// - Speed-dependent aerodynamic downforce & drag
/// - Signed world-space banking (respecting track.BankingMode)
/// - Driven-axle traction & powertrain P/v curve
/// - Two-pass closed-loop forward acceleration and backward trail-braking sweeps
/// Strictly preserves physical tyre friction mu (strategy utilization <= 1.0).
/// </summary>
public static class VelocityProfileSolver
{
    private const double AirDensity = 1.225;
    private const double RollingResistanceCoeff = 0.015;
    private const double MinSpeedFloorMps = 4.0;
    private const double KerbGripFactor = 0.94;

    public static double ComputeTopSpeedMps(VehicleProfile vehicle)
    {
        var m = Math.Max(50.0, vehicle.MassKg);
        var cD = 0.5 * AirDensity * vehicle.DragAreaCdA / m;
        var pPerKg = vehicle.MaxEnginePowerWatts / m;
        var rr = RollingResistanceCoeff * UnitConversions.StandardGravityMps2;

        // Solve cD * v^3 + rr * v = pPerKg via Newton-Raphson
        var v = Math.Pow(pPerKg / Math.Max(1e-6, cD), 1.0 / 3.0);
        for (var i = 0; i < 10; i++)
        {
            var f = cD * v * v * v + rr * v - pPerKg;
            var df = 3.0 * cD * v * v + rr;
            v = Math.Max(10.0, v - f / Math.Max(1e-9, df));
        }

        return Math.Clamp(v, 15.0, 125.0);
    }

    /// <summary>
    /// Ultra-fast evaluation of integrated closed-loop lap time (used inside Stage 3 minimum-time optimization).
    /// </summary>
    public static double EvaluateLapTimeSeconds(
        TrackCorridor corridor,
        PathGeometry geom,
        double[] alpha,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        var speeds = SolveSpeedsOnly(corridor, geom, alpha, vehicle, strategy);
        var n = corridor.Count;
        var time = 0.0;
        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            var vAvg = Math.Max(MinSpeedFloorMps, 0.5 * (speeds[i] + speeds[next]));
            time += geom.SegmentLengths[i] / vAvg;
        }

        return time;
    }

    public static VelocityProfileResult SolveFull(
        CompiledTrack track,
        TrackCorridor corridor,
        PathGeometry geom,
        double[] alpha,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        var n = corridor.Count;
        var speeds = SolveSpeedsOnly(corridor, geom, alpha, vehicle, strategy);

        var ax = new double[n];
        var ay = new double[n];
        var throttle = new double[n];
        var brake = new double[n];
        var util = new double[n];

        var m = Math.Max(50.0, vehicle.MassKg);
        var cL = 0.5 * AirDensity * vehicle.DownforceAreaClA / m;
        var cD = 0.5 * AirDensity * vehicle.DragAreaCdA / m;
        var g0 = UnitConversions.StandardGravityMps2;
        var maxBrakeAccel = vehicle.MaxBrakeForceNewtons / m;
        var maxDriveForcePerKg = vehicle.MaxDriveForceNewtons / m;
        var powerPerKg = vehicle.MaxEnginePowerWatts / m;

        var totalTime = 0.0;
        var sectorTimes = new double[3];
        var s1End = track.SectorZones.Count >= 1 ? track.SectorZones[0].EndSMeters : track.LengthMeters / 3.0;
        var s2End = track.SectorZones.Count >= 2 ? track.SectorZones[1].EndSMeters : track.LengthMeters * (2.0 / 3.0);

        var topV = 0.0;
        var minV = double.MaxValue;
        var peakLatG = 0.0;
        var peakBrkG = 0.0;
        var peakAccG = 0.0;
        var peakKappa = 0.0;

        for (var i = 0; i < n; i++)
        {
            var next = (i + 1) % n;
            var v0 = speeds[i];
            var v1 = speeds[next];
            var ds = Math.Max(0.05, geom.SegmentLengths[i]);
            var dt = ds / Math.Max(MinSpeedFloorMps, 0.5 * (v0 + v1));
            totalTime += dt;

            var sStation = corridor.S[i];
            if (sStation < s1End) sectorTimes[0] += dt;
            else if (sStation < s2End) sectorTimes[1] += dt;
            else sectorTimes[2] += dt;

            var aLong = (v1 * v1 - v0 * v0) / (2.0 * ds);
            var kappa = geom.Curvatures[i];
            var beta = corridor.CrossfallRadians[i];
            var gNorm = g0 * Math.Cos(beta) + cL * v0 * v0;
            var gLat = -g0 * Math.Sin(beta);

            var aLat = kappa * v0 * v0;
            var aLatTyre = aLat - gLat;
            var mu = EffectiveMu(corridor, alpha[i], i, vehicle, strategy);
            var aMax = Math.Max(0.5, mu * gNorm);

            var drag = cD * v0 * v0 + RollingResistanceCoeff * gNorm;
            var netLongTyre = aLong + drag;

            ax[i] = aLong;
            ay[i] = aLat;

            var fRatio = Math.Sqrt((aLatTyre / aMax) * (aLatTyre / aMax) + (netLongTyre / aMax) * (netLongTyre / aMax));
            util[i] = Math.Clamp(fRatio, 0.0, 1.0);

            if (netLongTyre >= 0)
            {
                var engAvail = Math.Min(maxDriveForcePerKg, powerPerKg / Math.Max(5.0, v0));
                throttle[i] = Math.Clamp(netLongTyre / Math.Max(0.5, engAvail), 0.0, 1.0);
                brake[i] = 0.0;
            }
            else
            {
                throttle[i] = 0.0;
                brake[i] = Math.Clamp(-netLongTyre / Math.Max(1.0, Math.Min(maxBrakeAccel, aMax)), 0.0, 1.0);
            }

            if (v0 > topV) topV = v0;
            if (v0 < minV) minV = v0;
            peakLatG = Math.Max(peakLatG, Math.Abs(aLat) / g0);
            if (aLong < 0) peakBrkG = Math.Max(peakBrkG, -aLong / g0);
            if (aLong > 0) peakAccG = Math.Max(peakAccG, aLong / g0);
            peakKappa = Math.Max(peakKappa, Math.Abs(kappa));
        }

        return new VelocityProfileResult(
            SpeedMps: speeds,
            AxMps2: ax,
            AyMps2: ay,
            ThrottleDemand: throttle,
            BrakeDemand: brake,
            FrictionUtilization: util,
            LapTimeSeconds: totalTime,
            SectorTimesSeconds: sectorTimes,
            TopSpeedMps: topV,
            MinCornerSpeedMps: minV == double.MaxValue ? 0 : minV,
            PeakLateralG: peakLatG,
            PeakBrakingG: peakBrkG,
            PeakAccelG: peakAccG,
            PeakCurvatureInvMeters: peakKappa);
    }

    private static double[] SolveSpeedsOnly(
        TrackCorridor corridor,
        PathGeometry geom,
        double[] alpha,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        var n = corridor.Count;
        var v = new double[n];
        var vLim = new double[n];
        var muArr = new double[n];

        var m = Math.Max(50.0, vehicle.MassKg);
        var cL = 0.5 * AirDensity * vehicle.DownforceAreaClA / m;
        var cD = 0.5 * AirDensity * vehicle.DragAreaCdA / m;
        var g0 = UnitConversions.StandardGravityMps2;
        var vTop = ComputeTopSpeedMps(vehicle);
        var powerPerKg = vehicle.MaxEnginePowerWatts / m;
        var maxDrivePerKg = vehicle.MaxDriveForceNewtons / m;
        var maxBrakePerKg = vehicle.MaxBrakeForceNewtons / m;

        // Realistic driven-axle normal load fraction (rear static load + dynamic weight transfer under acceleration)
        var drivenAxleFraction = Math.Clamp((vehicle.FrontAxleDistanceMeters / Math.Max(0.5, vehicle.WheelbaseMeters)) + 0.16, 0.55, 0.85);

        // Step A: Steady-state cornering speed limit with banking + aerodynamic downforce
        var minIdx = 0;
        var minLimit = double.MaxValue;
        for (var i = 0; i < n; i++)
        {
            var mu = EffectiveMu(corridor, alpha[i], i, vehicle, strategy);
            muArr[i] = mu;

            var kappa = geom.Curvatures[i];
            var absK = Math.Abs(kappa);
            var beta = corridor.CrossfallRadians[i];
            var gLat = -g0 * Math.Sin(beta); // signed in active driving-left frame
            var signK = kappa >= 0 ? 1.0 : -1.0;

            var denom = absK - mu * cL;
            var numer = mu * g0 * Math.Cos(beta) + signK * gLat;

            double limit;
            if (denom <= 1e-6)
            {
                limit = vTop; // Aero downforce exceeds centrifugal demand (flat-out)
            }
            else if (numer <= 0.1)
            {
                limit = MinSpeedFloorMps;
            }
            else
            {
                limit = Math.Min(vTop, Math.Sqrt(numer / denom));
            }

            limit = Math.Max(MinSpeedFloorMps, limit);
            vLim[i] = limit;
            v[i] = limit;

            if (limit < minLimit)
            {
                minLimit = limit;
                minIdx = i;
            }
        }

        // Step B: Closed-loop forward acceleration sweep (2 passes starting from slowest apex)
        for (var step = 0; step < 2 * n; step++)
        {
            var i = (minIdx + step) % n;
            var next = (i + 1) % n;
            var ds = geom.SegmentLengths[i];

            var vi = v[i];
            var aAvail = ComputeForwardAccel(
                vi, geom.Curvatures[i], corridor.CrossfallRadians[i], muArr[i],
                cL, cD, g0, powerPerKg, maxDrivePerKg, drivenAxleFraction);

            var vPredSq = Math.Max(MinSpeedFloorMps * MinSpeedFloorMps, vi * vi + 2.0 * aAvail * ds);
            var vPred = Math.Min(vLim[next], Math.Sqrt(vPredSq));

            // Midpoint corrector for accurate friction-ellipse integration across curved exits
            var vMid = 0.5 * (vi + vPred);
            var kMid = 0.5 * (geom.Curvatures[i] + geom.Curvatures[next]);
            var bMid = 0.5 * (corridor.CrossfallRadians[i] + corridor.CrossfallRadians[next]);
            var muMid = 0.5 * (muArr[i] + muArr[next]);
            var aMid = ComputeForwardAccel(
                vMid, kMid, bMid, muMid,
                cL, cD, g0, powerPerKg, maxDrivePerKg, drivenAxleFraction);

            var vNextSq = Math.Max(MinSpeedFloorMps * MinSpeedFloorMps, vi * vi + 2.0 * aMid * ds);
            var vNext = Math.Min(vLim[next], Math.Sqrt(vNextSq));
            if (vNext < v[next])
                v[next] = vNext;
        }

        // Step C: Closed-loop backward trail-braking sweep (2 passes)
        for (var step = 0; step < 2 * n; step++)
        {
            var next = (minIdx - step % n + n) % n;
            var i = (next - 1 + n) % n;
            var ds = geom.SegmentLengths[i];

            var vNext = v[next];
            if (v[i] <= vNext) continue;

            var aBrk = ComputeBackwardDecel(
                vNext, geom.Curvatures[next], corridor.CrossfallRadians[next], muArr[next],
                cL, cD, g0, maxBrakePerKg);

            var vPred = Math.Min(v[i], Math.Sqrt(vNext * vNext + 2.0 * aBrk * ds));

            var vMid = 0.5 * (vNext + vPred);
            var kMid = 0.5 * (geom.Curvatures[i] + geom.Curvatures[next]);
            var bMid = 0.5 * (corridor.CrossfallRadians[i] + corridor.CrossfallRadians[next]);
            var muMid = 0.5 * (muArr[i] + muArr[next]);
            var aBrkMid = ComputeBackwardDecel(
                vMid, kMid, bMid, muMid,
                cL, cD, g0, maxBrakePerKg);

            var vPrev = Math.Sqrt(vNext * vNext + 2.0 * aBrkMid * ds);
            if (vPrev < v[i])
                v[i] = vPrev;
        }

        return v;
    }

    private static double ComputeForwardAccel(
        double v,
        double kappa,
        double beta,
        double mu,
        double cL,
        double cD,
        double g0,
        double powerPerKg,
        double maxDrivePerKg,
        double drivenAxleFraction)
    {
        var gNorm = g0 * Math.Cos(beta) + cL * v * v;
        var gLat = -g0 * Math.Sin(beta);
        var aYMax = Math.Max(0.5, mu * gNorm);
        var aYTyre = kappa * v * v - gLat;
        var ratio = Math.Min(1.0, Math.Abs(aYTyre) / aYMax);
        var uLong = Math.Sqrt(Math.Max(0.0, 1.0 - ratio * ratio));

        var tyreDrive = drivenAxleFraction * aYMax * uLong;
        var engineDrive = Math.Min(maxDrivePerKg, powerPerKg / Math.Max(5.0, v));
        var drag = cD * v * v + RollingResistanceCoeff * gNorm;
        return Math.Min(tyreDrive, engineDrive) - drag;
    }

    private static double ComputeBackwardDecel(
        double v,
        double kappa,
        double beta,
        double mu,
        double cL,
        double cD,
        double g0,
        double maxBrakePerKg)
    {
        var gNorm = g0 * Math.Cos(beta) + cL * v * v;
        var gLat = -g0 * Math.Sin(beta);
        var aYMax = Math.Max(0.5, mu * gNorm);
        var aYTyre = kappa * v * v - gLat;
        var ratio = Math.Min(1.0, Math.Abs(aYTyre) / aYMax);
        var uLong = Math.Sqrt(Math.Max(0.0, 1.0 - ratio * ratio));

        var tyreBrake = Math.Min(maxBrakePerKg, aYMax * uLong);
        var drag = cD * v * v + RollingResistanceCoeff * gNorm;
        return Math.Max(0.5, tyreBrake + drag);
    }

    private static double EffectiveMu(
        TrackCorridor corridor,
        double alpha,
        int index,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        // Strictly <= vehicle.PeakDryMu (never inflate grip!)
        var baseMu = vehicle.PeakDryMu * strategy.GripUtilization;
        var onKerb = alpha > corridor.AsphaltAlphaMax[index] + 0.05 || alpha < corridor.AsphaltAlphaMin[index] - 0.05;
        return onKerb ? baseMu * KerbGripFactor : baseMu;
    }

    public static (List<BrakingMarker> Braking, List<ApexMarker> Apexes) DetectMarkers(
        CompiledTrack track,
        TrackCorridor corridor,
        PathGeometry geom,
        double[] alpha,
        VelocityProfileResult profile)
    {
        var n = corridor.Count;
        var braking = new List<BrakingMarker>();
        var apexes = new List<ApexMarker>();

        // 1. Detect genuine braking zones (contiguous runs where BrakeDemand >= 0.35 and speed drops >= 12 m/s)
        var inZone = false;
        var zoneStart = 0;
        var minSpeed = double.MaxValue;
        var startSpeed = 0.0;
        var dist = 0.0;

        for (var k = 0; k < n + 20; k++)
        {
            var i = k % n;
            var isBraking = profile.BrakeDemand[i] >= 0.35 && profile.AxMps2[i] < -2.5;
            if (isBraking && !inZone && k < n)
            {
                inZone = true;
                zoneStart = i;
                startSpeed = profile.SpeedMps[i];
                minSpeed = startSpeed;
                dist = 0.0;
            }
            else if (inZone)
            {
                if (isBraking)
                {
                    dist += geom.SegmentLengths[i];
                    if (profile.SpeedMps[i] < minSpeed) minSpeed = profile.SpeedMps[i];
                }
                else
                {
                    if (startSpeed - minSpeed >= 10.0 && dist >= 12.0 &&
                        braking.All(b => WrapDist(b.SMeters, corridor.S[zoneStart], track.LengthMeters) > 45.0))
                    {
                        braking.Add(new BrakingMarker(
                            SMeters: corridor.S[zoneStart],
                            PositionMeters: geom.Positions[zoneStart],
                            EntrySpeedMps: startSpeed,
                            ApexSpeedMps: minSpeed,
                            BrakingDistanceMeters: dist));
                    }
                    inZone = false;
                }
            }
        }

        // 2. Detect genuine local speed minima (corner apexes)
        var window = Math.Max(3, (int)Math.Round(22.0 / corridor.StepMeters));
        for (var i = 0; i < n; i++)
        {
            var vCurr = profile.SpeedMps[i];
            if (Math.Abs(geom.Curvatures[i]) < 0.0055) continue;

            var isLocalMin = true;
            for (var d = -window; d <= window; d++)
            {
                if (d == 0) continue;
                var idx = (i + d + n) % n;
                if (profile.SpeedMps[idx] < vCurr - 1e-4)
                {
                    isLocalMin = false;
                    break;
                }
            }

            if (!isLocalMin) continue;
            var s = corridor.S[i];
            if (apexes.Any(a => WrapDist(a.SMeters, s, track.LengthMeters) < 40.0)) continue;

            // Match nearest compiled corner name if within 55 m
            var cornerName = track.CornerLabels
                .OrderBy(c => WrapDist(c.ActiveSMeters, s, track.LengthMeters))
                .FirstOrDefault(c => WrapDist(c.ActiveSMeters, s, track.LengthMeters) <= 55.0)
                ?.Name ?? $"T{apexes.Count + 1}";

            apexes.Add(new ApexMarker(
                SMeters: s,
                PositionMeters: geom.Positions[i],
                SpeedMps: vCurr,
                LateralOffsetMeters: alpha[i],
                CurvatureInvMeters: geom.Curvatures[i],
                CornerName: cornerName));
        }

        return (braking, apexes);
    }

    private static double WrapDist(double a, double b, double totalL)
    {
        var d = Math.Abs(a - b);
        return Math.Min(d, Math.Max(0.0, totalL - d));
    }
}
