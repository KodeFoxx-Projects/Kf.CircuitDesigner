using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

/// <summary>
/// Builds uniform periodic solver stations and exact vehicle-footprint lateral bounds [AlphaMin, AlphaMax]
/// from a CompiledTrack, VehicleProfile, and DriverStrategyProfile.
/// Legal kerb clipping is allowed ONLY where a compiled Kerb strip exists; grass/gravel are never included.
/// </summary>
public sealed class TrackCorridor
{
    public required int Count { get; init; }
    public required double TotalLengthMeters { get; init; }
    public required double StepMeters { get; init; }
    public required double[] S { get; init; }
    public required Vec2[] Center { get; init; }
    public required Vec2[] Tangent { get; init; }
    public required Vec2[] LeftNormal { get; init; }
    public required double[] CenterCurvature { get; init; }
    public required double[] CrossfallRadians { get; init; }
    public required double[] LeftHalfWidth { get; init; }
    public required double[] RightHalfWidth { get; init; }
    public required double[] KerbLeftAllowance { get; init; }
    public required double[] KerbRightAllowance { get; init; }
    public required double[] AlphaMin { get; init; }
    public required double[] AlphaMax { get; init; }
    public required double[] AsphaltAlphaMin { get; init; }
    public required double[] AsphaltAlphaMax { get; init; }
}

public static class TrackCorridorBuilder
{
    private const double TargetSolverStepMeters = 4.5;
    private const int MinSolverNodes = 140;
    private const int MaxSolverNodes = 360;

    public static TrackCorridor Build(
        CompiledTrack track,
        VehicleProfile vehicle,
        DriverStrategyProfile strategy)
    {
        var totalL = Math.Max(10.0, track.LengthMeters);
        var n = Math.Clamp((int)Math.Round(totalL / TargetSolverStepMeters), MinSolverNodes, MaxSolverNodes);
        var step = totalL / n;

        var sArr = new double[n];
        var center = new Vec2[n];
        var tangent = new Vec2[n];
        var normal = new Vec2[n];
        var kappa = new double[n];
        var crossfallRad = new double[n];
        var leftW = new double[n];
        var rightW = new double[n];
        var kerbL = new double[n];
        var kerbR = new double[n];
        var alphaMin = new double[n];
        var alphaMax = new double[n];
        var asphaltMin = new double[n];
        var asphaltMax = new double[n];

        var halfCar = vehicle.BodyWidthMeters * 0.5;
        var margin = strategy.EdgeMarginMeters;
        var maxKerbClip = vehicle.BodyWidthMeters * 0.48;
        var physicalBanking = track.BankingMode == BankingMode.Physical;

        var kerbStrips = track.SurfaceStrips
            .Where(st => st.Material == SurfaceMaterial.Kerb && st.WidthMeters > 0.05)
            .ToArray();

        for (var i = 0; i < n; i++)
        {
            var s = i * step;
            sArr[i] = s;

            var sample = SampleTrackAt(track, s);
            center[i] = sample.PositionMeters;
            tangent[i] = sample.Tangent;
            normal[i] = sample.LeftNormal;
            kappa[i] = sample.CurvatureInvMeters;
            crossfallRad[i] = physicalBanking
                ? sample.ActiveCrossfallDegrees * (Math.PI / 180.0)
                : 0.0;
            leftW[i] = sample.LeftHalfWidthMeters;
            rightW[i] = sample.RightHalfWidthMeters;

            // Compute legal kerb-clip allowance on each side at station s.
            var kL = 0.0;
            var kR = 0.0;
            for (var k = 0; k < kerbStrips.Length; k++)
            {
                var strip = kerbStrips[k];
                if (!CoversStation(strip.StartSMeters, strip.EndSMeters, s, totalL))
                    continue;

                var allow = Math.Min(strip.WidthMeters, maxKerbClip) * strategy.KerbAllowanceFactor;
                if (strip.ActiveSide is TrackSide.Left or TrackSide.Both)
                    kL = Math.Max(kL, allow);
                if (strip.ActiveSide is TrackSide.Right or TrackSide.Both)
                    kR = Math.Max(kR, allow);
            }

            kerbL[i] = kL;
            kerbR[i] = kR;

            // Pure asphalt corridor (for surface friction checks when wheels clip a kerb)
            var aLeft = leftW[i] - halfCar;
            var aRight = -(rightW[i] - halfCar);
            asphaltMax[i] = aLeft;
            asphaltMin[i] = aRight;

            // Effective legal corridor including strategy edge margin and legal kerb clipping.
            var maxBound = leftW[i] - halfCar - margin + kL;
            var minBound = -(rightW[i] - halfCar - margin + kR);

            // Never exceed absolute physical track + kerb boundary even on ultra-narrow kart tracks.
            var hardMax = leftW[i] - halfCar + kL;
            var hardMin = -(rightW[i] - halfCar + kR);
            maxBound = Math.Min(maxBound, hardMax);
            minBound = Math.Max(minBound, hardMin);

            // Prevent geometric foldover on extreme tight hairpins (1 - kappa * alpha >= 0.20).
            var absK = Math.Abs(kappa[i]);
            if (absK > 1e-4)
            {
                var maxInside = 0.80 / absK;
                if (kappa[i] > 0)
                    maxBound = Math.Min(maxBound, maxInside);
                else
                    minBound = Math.Max(minBound, -maxInside);
            }

            if (minBound > maxBound)
            {
                var mid = 0.5 * (hardMin + hardMax);
                minBound = mid;
                maxBound = mid;
            }

            alphaMin[i] = minBound;
            alphaMax[i] = maxBound;
        }

        return new TrackCorridor
        {
            Count = n,
            TotalLengthMeters = totalL,
            StepMeters = step,
            S = sArr,
            Center = center,
            Tangent = tangent,
            LeftNormal = normal,
            CenterCurvature = kappa,
            CrossfallRadians = crossfallRad,
            LeftHalfWidth = leftW,
            RightHalfWidth = rightW,
            KerbLeftAllowance = kerbL,
            KerbRightAllowance = kerbR,
            AlphaMin = alphaMin,
            AlphaMax = alphaMax,
            AsphaltAlphaMin = asphaltMin,
            AsphaltAlphaMax = asphaltMax
        };
    }

    private static bool CoversStation(double startS, double endS, double s, double totalL)
    {
        if (startS <= endS)
            return s >= startS && s <= endS;
        return s >= startS || s <= endS;
    }

    public static TrackSample SampleTrackAt(CompiledTrack track, double sMeters)
    {
        var samples = track.Samples;
        var count = samples.Count;
        var totalL = Math.Max(1e-6, track.LengthMeters);
        var wrapped = ((sMeters % totalL) + totalL) % totalL;
        var exactIdx = wrapped / totalL * count;
        var i0 = ((int)Math.Floor(exactIdx)) % count;
        var i1 = (i0 + 1) % count;
        var t = exactIdx - Math.Floor(exactIdx);

        var a = samples[i0];
        var b = samples[i1];

        var pos = a.PositionMeters + (b.PositionMeters - a.PositionMeters) * t;
        var rawTan = a.Tangent + (b.Tangent - a.Tangent) * t;
        var tan = rawTan.Length > 1e-9 ? rawTan.Normalized() : a.Tangent;
        var nrm = tan.LeftNormal();
        var heading = Math.Atan2(tan.Y, tan.X);

        return new TrackSample(
            SMeters: wrapped,
            PositionMeters: pos,
            Tangent: tan,
            LeftNormal: nrm,
            HeadingRadians: heading,
            CurvatureInvMeters: a.CurvatureInvMeters + (b.CurvatureInvMeters - a.CurvatureInvMeters) * t,
            LeftHalfWidthMeters: a.LeftHalfWidthMeters + (b.LeftHalfWidthMeters - a.LeftHalfWidthMeters) * t,
            RightHalfWidthMeters: a.RightHalfWidthMeters + (b.RightHalfWidthMeters - a.RightHalfWidthMeters) * t,
            ActiveCrossfallDegrees: a.ActiveCrossfallDegrees + (b.ActiveCrossfallDegrees - a.ActiveCrossfallDegrees) * t);
    }
}
