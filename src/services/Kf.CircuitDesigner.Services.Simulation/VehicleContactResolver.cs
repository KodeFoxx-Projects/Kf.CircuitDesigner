using Kf.CircuitDesigner.Core.Domain.Vehicles;
using Kf.CircuitDesigner.Core.Shared.Math;

namespace Kf.CircuitDesigner.Services.Simulation;

public readonly record struct ContactResult(
    bool Collided,
    double PenetrationMeters,
    double ImpulseMagnitude);

/// <summary>
/// Oriented Bounding Box (OBB) Separating Axis Theorem (SAT) collision detector &amp; elastic-damped
/// impulse resolver so multi-car racing never teleports or ghosts cars through each other.
/// </summary>
public static class VehicleContactResolver
{
    public static ContactResult ResolvePair(
        VehiclePhysicsBody a,
        VehicleProfile profA,
        VehiclePhysicsBody b,
        VehicleProfile profB)
    {
        var posA = new Vec2(a.X, a.Y);
        var posB = new Vec2(b.X, b.Y);
        var centerDelta = posB - posA;

        // Fast bounding-circle rejection
        var maxRad = 0.55 * (Math.Max(profA.BodyLengthMeters, profA.BodyWidthMeters) + Math.Max(profB.BodyLengthMeters, profB.BodyWidthMeters));
        if (centerDelta.LengthSquared > maxRad * maxRad)
            return default;

        var fwdA = new Vec2(Math.Cos(a.HeadingRad), Math.Sin(a.HeadingRad));
        var leftA = new Vec2(-fwdA.Y, fwdA.X);
        var fwdB = new Vec2(Math.Cos(b.HeadingRad), Math.Sin(b.HeadingRad));
        var leftB = new Vec2(-fwdB.Y, fwdB.X);

        var halfLA = profA.BodyLengthMeters * 0.5;
        var halfWA = profA.BodyWidthMeters * 0.5;
        var halfLB = profB.BodyLengthMeters * 0.5;
        var halfWB = profB.BodyWidthMeters * 0.5;

        Span<Vec2> axes = [fwdA, leftA, fwdB, leftB];
        var minOverlap = double.PositiveInfinity;
        var mtvAxis = new Vec2(1, 0);

        for (var i = 0; i < axes.Length; i++)
        {
            var axis = axes[i];
            var projA = halfLA * Math.Abs(Vec2.Dot(fwdA, axis)) + halfWA * Math.Abs(Vec2.Dot(leftA, axis));
            var projB = halfLB * Math.Abs(Vec2.Dot(fwdB, axis)) + halfWB * Math.Abs(Vec2.Dot(leftB, axis));
            var dist = Math.Abs(Vec2.Dot(centerDelta, axis));
            var overlap = (projA + projB) - dist;

            if (overlap <= 0.0)
                return default; // Separating axis found -> no contact

            if (overlap < minOverlap)
            {
                minOverlap = overlap;
                mtvAxis = Vec2.Dot(centerDelta, axis) >= 0 ? axis : axis * -1.0;
            }
        }

        // Positional separation proportional to inverse mass
        var invMassA = 1.0 / Math.Max(50.0, profA.MassKg);
        var invMassB = 1.0 / Math.Max(50.0, profB.MassKg);
        var invMassSum = invMassA + invMassB;

        var sep = mtvAxis * (minOverlap + 0.02);
        a.X -= sep.X * (invMassA / invMassSum);
        a.Y -= sep.Y * (invMassA / invMassSum);
        b.X += sep.X * (invMassB / invMassSum);
        b.Y += sep.Y * (invMassB / invMassSum);

        // World velocities
        var velA = fwdA * a.Vx + leftA * a.Vy;
        var velB = fwdB * b.Vx + leftB * b.Vy;
        var relVel = velB - velA;
        var velAlongNormal = Vec2.Dot(relVel, mtvAxis);

        var impulseMag = 0.0;
        if (velAlongNormal < 0.0)
        {
            const double restitution = 0.22; // Mild motorsport rub/bump bounce
            impulseMag = -(1.0 + restitution) * velAlongNormal / invMassSum;
            var impulse = mtvAxis * impulseMag;

            var newVelA = velA - impulse * invMassA;
            var newVelB = velB + impulse * invMassB;

            a.Vx = Math.Max(0.0, Vec2.Dot(newVelA, fwdA));
            a.Vy = Vec2.Dot(newVelA, leftA);
            b.Vx = Math.Max(0.0, Vec2.Dot(newVelB, fwdB));
            b.Vy = Vec2.Dot(newVelB, leftB);

            // Mild yaw disturbance on side-to-side contact
            a.YawRate = Math.Clamp(a.YawRate - 0.12 * Math.Sign(Vec2.Dot(mtvAxis, leftA)), -2.5, 2.5);
            b.YawRate = Math.Clamp(b.YawRate + 0.12 * Math.Sign(Vec2.Dot(mtvAxis, leftB)), -2.5, 2.5);
        }

        return new ContactResult(true, minOverlap, impulseMag);
    }
}
