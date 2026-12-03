namespace Kf.CircuitDesigner.Core.Shared.Units;

/// <summary>SI-to-display unit conversions. All physics and geometry remain strictly SI.</summary>
public static class UnitConversions
{
    public const double StandardGravityMps2 = 9.80665;
    public const double MpsToKmhFactor = 3.6;
    public const double MpsToMphFactor = 2.2369362920544;

    public static double MpsToKmh(double mps) => mps * MpsToKmhFactor;
    public static double KmhToMps(double kmh) => kmh / MpsToKmhFactor;
    public static double MpsToMph(double mps) => mps * MpsToMphFactor;
    public static double Mps2ToG(double accelMps2) => accelMps2 / StandardGravityMps2;
    public static double DegreesToRadians(double degrees) => degrees * (System.Math.PI / 180.0);
    public static double RadiansToDegrees(double radians) => radians * (180.0 / System.Math.PI);
}
