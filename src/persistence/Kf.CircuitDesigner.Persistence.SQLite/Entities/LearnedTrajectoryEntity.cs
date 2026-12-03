namespace Kf.CircuitDesigner.Persistence.SQLite.Entities;

public sealed class LearnedTrajectoryEntity
{
    public required string Id { get; set; }
    public required string GeometryHash { get; set; }
    public required string VehicleProfileId { get; set; }
    public required string Circumstance { get; set; }
    public double BestRealizedLapSeconds { get; set; }
    public double CompositeBestLapSeconds { get; set; }
    public int CleanLapsAnalyzed { get; set; }
    public required string PayloadJson { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
