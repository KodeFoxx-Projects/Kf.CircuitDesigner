namespace Kf.CircuitDesigner.Core.Domain.Vehicles;

/// <summary>
/// Immutable physical vehicle specification in SI units. Values are calibrated estimates per motorsport class.
/// </summary>
public sealed record VehicleProfile
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string AssetId { get; init; }

    public required double MassKg { get; init; }
    public required double WheelbaseMeters { get; init; }
    public required double FrontAxleDistanceMeters { get; init; }
    public required double RearAxleDistanceMeters { get; init; }
    public required double CgHeightMeters { get; init; }
    public required double YawInertiaKgM2 { get; init; }
    public required double BodyWidthMeters { get; init; }
    public required double BodyLengthMeters { get; init; }

    public required double PeakDryMu { get; init; }
    public required double DragAreaCdA { get; init; }
    public required double DownforceAreaClA { get; init; }
    public required double MaxEnginePowerWatts { get; init; }
    public required double MaxDriveForceNewtons { get; init; }
    public required double MaxBrakeForceNewtons { get; init; }
    public required double BrakeBiasFront { get; init; }

    public required double IdleRpm { get; init; }
    public required double RedlineRpm { get; init; }
    public required double[] GearRatios { get; init; }
    public required double FinalDriveRatio { get; init; }
    public required double WheelRadiusMeters { get; init; }
}
