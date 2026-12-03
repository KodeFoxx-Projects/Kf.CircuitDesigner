using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared;

namespace Kf.CircuitDesigner.Core.Application.Abstractions;

public interface ITrackCompiler
{
    Result<CompiledTrack> Compile(TrackDraft draft);
}

public interface ITrackProjectStore
{
    Task SaveAsync(TrackDraft draft, CancellationToken cancellationToken = default);
    Task<TrackDraft?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<TrackProjectSummary>> ListAsync(CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

public sealed record TrackProjectSummary(
    Guid Id,
    string Name,
    int Revision,
    DateTimeOffset UpdatedAtUtc);
