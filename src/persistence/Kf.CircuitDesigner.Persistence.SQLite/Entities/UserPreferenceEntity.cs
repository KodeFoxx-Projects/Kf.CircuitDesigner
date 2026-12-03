namespace Kf.CircuitDesigner.Persistence.SQLite.Entities;

public sealed class UserPreferenceEntity
{
    public string Key { get; set; } = string.Empty;
    public string PayloadJson { get; set; } = string.Empty;
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
