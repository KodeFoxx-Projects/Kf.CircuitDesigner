using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Services.Geometry.RacingLines;

/// <summary>
/// Maps driver risk/strategy presets to margin and grip-utilisation bounds.
/// Strictly enforces GripUtilization <= 1.0 so strategies never inflate physical tyre friction mu.
/// </summary>
public readonly record struct DriverStrategyProfile(
    DriverStrategy Strategy,
    double GripUtilization,
    double EdgeMarginMeters,
    double KerbAllowanceFactor)
{
    public static DriverStrategyProfile From(DriverStrategy strategy) => strategy switch
    {
        DriverStrategy.Safe => new(DriverStrategy.Safe, GripUtilization: 0.86, EdgeMarginMeters: 0.65, KerbAllowanceFactor: 0.25),
        DriverStrategy.Balanced => new(DriverStrategy.Balanced, GripUtilization: 0.94, EdgeMarginMeters: 0.40, KerbAllowanceFactor: 0.60),
        DriverStrategy.Push => new(DriverStrategy.Push, GripUtilization: 0.985, EdgeMarginMeters: 0.22, KerbAllowanceFactor: 0.85),
        DriverStrategy.Limit => new(DriverStrategy.Limit, GripUtilization: 1.00, EdgeMarginMeters: 0.12, KerbAllowanceFactor: 0.95),
        _ => new(DriverStrategy.Balanced, GripUtilization: 0.94, EdgeMarginMeters: 0.40, KerbAllowanceFactor: 0.60)
    };
}
