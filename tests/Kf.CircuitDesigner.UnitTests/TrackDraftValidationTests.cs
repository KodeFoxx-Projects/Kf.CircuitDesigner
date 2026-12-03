using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;
using Kf.CircuitDesigner.Services.Geometry;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class TrackDraftValidationTests
{
    [Fact]
    public void ValidateDraft_RejectsFewerThanFourNodes()
    {
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Too Small",
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(50, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(25, 40) }
            ]
        };

        var diagnostics = TrackCompiler.ValidateDraft(draft);
        Assert.Contains(diagnostics, d => d.Code == "too-few-nodes");
    }

    [Fact]
    public void ValidateDraft_AcceptsValidFourNodeLoop()
    {
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Clean Loop",
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(120, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(120, 80) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 80) }
            ]
        };

        var diagnostics = TrackCompiler.ValidateDraft(draft);
        Assert.Empty(diagnostics);
    }
}
