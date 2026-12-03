namespace Kf.CircuitDesigner.Persistence.SQLite.Entities;

public sealed class SessionLogEntity
{
    public Guid Id { get; set; }
    public Guid TrackDraftId { get; set; }
    public string TrackName { get; set; } = string.Empty;
    public string VehicleProfileId { get; set; } = string.Empty;
    public string ProgramMode { get; set; } = string.Empty;
    public double BestLapSeconds { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public DateTimeOffset StartedAtUtc { get; set; }
}
