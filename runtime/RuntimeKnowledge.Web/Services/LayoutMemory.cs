using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Web.Services;

/// <summary>A position a reader has moved an entity to, in graph coordinates.</summary>
public sealed record HeldPoint(double X, double Y);

/// <summary>
/// Holds the positions a reader has moved ("held" entities) for the life of one explorer page.
/// Created with <c>new</c> by the page; deliberately not registered in dependency injection.
/// </summary>
public sealed class LayoutMemory
{
    private Dictionary<PublishedKey, HeldPoint> _held = new();
    private Dictionary<PublishedKey, HeldPoint>? _undo;

    public IReadOnlyDictionary<PublishedKey, HeldPoint> Held => _held;
    public long Revision { get; private set; }
    public bool CanUndoReset => _undo is not null;
    public event Action? Changed;

    public void Hold(IEnumerable<(PublishedKey Key, HeldPoint Point)> moves)
    {
        foreach (var (key, point) in moves) _held[key] = point;
        Notify();
    }

    public void Replace(IEnumerable<(PublishedKey Key, HeldPoint Point)> positions)
    {
        var next = new Dictionary<PublishedKey, HeldPoint>();
        foreach (var (key, point) in positions) next[key] = point;
        _held = next;
        // The snapshot belongs to the map it was taken from, so a replaced map leaves nothing meaningful to undo.
        _undo = null;
        Notify();
    }

    /// <summary>Empties the held positions, keeping a snapshot for <see cref="UndoReset"/>. A pending snapshot is kept, not replaced.</summary>
    public void Reset()
    {
        _undo ??= new Dictionary<PublishedKey, HeldPoint>(_held);
        _held = new Dictionary<PublishedKey, HeldPoint>();
        Notify();
    }

    public void UndoReset()
    {
        if (_undo is null) return;
        _held = _undo;
        _undo = null;
        Notify();
    }

    public void ForgetUndo() => _undo = null;

    private void Notify()
    {
        Revision++;
        Changed?.Invoke();
    }
}
