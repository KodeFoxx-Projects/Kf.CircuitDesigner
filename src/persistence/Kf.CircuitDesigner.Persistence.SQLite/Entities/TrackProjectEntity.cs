namespace Kf.CircuitDesigner.Persistence.SQLite.Entities;

public sealed class TrackProjectEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Revision { get; set; }
    public string DraftJson { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
