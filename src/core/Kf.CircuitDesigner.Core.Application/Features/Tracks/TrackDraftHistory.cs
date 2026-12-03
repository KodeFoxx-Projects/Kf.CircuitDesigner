using System.Text.Json;
using Kf.CircuitDesigner.Core.Domain.Tracks;

namespace Kf.CircuitDesigner.Core.Application.Features.Tracks;

/// <summary>
/// Bounded snapshot-based undo/redo history for TrackDraft editing transactions.
/// </summary>
public sealed class TrackDraftHistory
{
    private const int MaxEntries = 64;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly List<string> _undoStack = [];
    private readonly List<string> _redoStack = [];

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
    }

    public void PushSnapshot(TrackDraft draftBeforeChange)
    {
        _undoStack.Add(Serialize(draftBeforeChange));
        if (_undoStack.Count > MaxEntries)
        {
            _undoStack.RemoveAt(0);
        }

        _redoStack.Clear();
    }

    public TrackDraft? Undo(TrackDraft current)
    {
        if (_undoStack.Count == 0) return null;

        _redoStack.Add(Serialize(current));
        var previousJson = _undoStack[^1];
        _undoStack.RemoveAt(_undoStack.Count - 1);
        return Deserialize(previousJson);
    }

    public TrackDraft? Redo(TrackDraft current)
    {
        if (_redoStack.Count == 0) return null;

        _undoStack.Add(Serialize(current));
        var nextJson = _redoStack[^1];
        _redoStack.RemoveAt(_redoStack.Count - 1);
        return Deserialize(nextJson);
    }

    public static TrackDraft DeepClone(TrackDraft draft) => Deserialize(Serialize(draft));

    private static string Serialize(TrackDraft draft) => JsonSerializer.Serialize(draft, JsonOptions);

    private static TrackDraft Deserialize(string json) =>
        JsonSerializer.Deserialize<TrackDraft>(json, JsonOptions)
        ?? throw new InvalidOperationException("Failed to deserialize TrackDraft snapshot.");
}
