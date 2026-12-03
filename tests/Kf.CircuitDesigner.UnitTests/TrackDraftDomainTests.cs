using Kf.CircuitDesigner.Core.Application.Features.Tracks;
using Kf.CircuitDesigner.Core.Domain.Tracks;
using Kf.CircuitDesigner.Core.Shared.Math;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class TrackDraftDomainTests
{
    [Fact]
    public void RemoveNode_EnforcesMinimumFourNodesInvariant()
    {
        var draft = new TrackDraft
        {
            Id = Guid.NewGuid(),
            Name = "Min Loop",
            Nodes =
            [
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, 0) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(100, 100) },
                new TrackControlNode { Id = Guid.NewGuid(), PositionMeters = new Vec2(0, 100) }
            ]
        };

        var result = draft.RemoveNode(draft.Nodes[0].Id);
        Assert.True(result.IsFailure);
        Assert.Equal("min-nodes", result.ErrorCode);
        Assert.Equal(4, draft.Nodes.Count);
    }

    [Fact]
    public void SetNodeGeometry_ClampsWidthAndBankingToPhysicalBounds()
    {
        var draft = StarterCircuitFactory.CreateBlankLoop();
        var nodeId = draft.Nodes[0].Id;

        var res = draft.SetNodeGeometry(nodeId, roadWidthMeters: 99.0, crossfallDegrees: -60.0);
        Assert.True(res.IsSuccess);
        Assert.Equal(TrackDraft.MaxRoadWidthMeters, res.Value!.RoadWidthMeters);
        Assert.Equal(-TrackDraft.MaxAbsCrossfallDegrees, res.Value.CrossfallDegrees);
    }

    [Fact]
    public void UndoRedoHistory_RestoresExactDraftSnapshots()
    {
        var history = new TrackDraftHistory();
        var draft = StarterCircuitFactory.CreateBlankLoop("Original");
        var nodeId = draft.Nodes[0].Id;
        var originalPos = draft.Nodes[0].PositionMeters;

        history.PushSnapshot(draft);
        draft.MoveNode(nodeId, new Vec2(999, -500));

        var undone = history.Undo(draft);
        Assert.NotNull(undone);
        Assert.Equal(originalPos, undone.Nodes[0].PositionMeters);

        var redone = history.Redo(undone);
        Assert.NotNull(redone);
        Assert.Equal(new Vec2(999, -500), redone.Nodes[0].PositionMeters);
    }
}
