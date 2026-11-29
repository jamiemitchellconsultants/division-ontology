using RuntimeKnowledge.Impact.Model;
using RuntimeKnowledge.Store;

namespace RuntimeKnowledge.Api;

/// <summary>Charges each retained, leased, or in-flight immutable block once against the shared byte budget.</summary>
public sealed class ImpactBlockCache(int capacityBytes = ImpactBlockCache.DefaultCapacityBytes) : IImpactBlockLeaseProvider
{
    public const int DefaultCapacityBytes = 64 * 1024 * 1024;
    private readonly object _gate = new();
    private readonly Dictionary<ImpactBlockKey, Entry> _entries = [];
    private readonly LinkedList<Entry> _unused = new();
    private TaskCompletionSource _changed = NewSignal();
    private int _bytes;

    public int CapacityBytes { get; } = capacityBytes > 0
        ? capacityBytes : throw new ArgumentOutOfRangeException(nameof(capacityBytes));
    public int LiveLeaseAndFillBytes { get { lock (_gate) return _bytes; } }

    public async ValueTask<IImpactBlockLease> AcquireAsync(ImpactBlockKey key, int expectedBytes,
        Func<CancellationToken, ValueTask<byte[]>> fill, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(expectedBytes, Math.Min(CapacityBytes, ImpactReaderLimits.BlockBytes));
        Entry? entry = null;
        var owner = false;
        while (entry is null)
        {
            token.ThrowIfCancellationRequested();
            Task wait;
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out entry))
                {
                    if (entry.Bytes != expectedBytes) throw new InvalidDataException("Impact block length changed.");
                    if (entry.Unused is { } unused)
                    {
                        _unused.Remove(unused);
                        entry.Unused = null;
                    }
                    entry.Users++;
                    break;
                }
                while (expectedBytes > CapacityBytes - _bytes && _unused.First is { } evicted)
                    Retire(evicted.Value);
                if (expectedBytes <= CapacityBytes - _bytes)
                {
                    entry = new Entry(key, expectedBytes);
                    _entries.Add(key, entry);
                    _bytes += expectedBytes;
                    owner = true;
                    break;
                }
                wait = _changed.Task;
            }
            await wait.WaitAsync(token);
        }

        try
        {
            // The owner awaits the fill even on cancellation because the fill uses its pinned connection.
            // Joining requests can cancel their own waits without closing that connection.
            if (owner)
            {
                try
                {
                    var bytes = await fill(token);
                    token.ThrowIfCancellationRequested();
                    if (bytes.Length != expectedBytes) throw new InvalidDataException("Impact block length differs from its descriptor.");
                    entry.Ready.SetResult(bytes);
                }
                catch (Exception error)
                {
                    lock (_gate)
                    {
                        Retire(entry);
                        ReleaseBytes(entry);
                        if (error is OperationCanceledException cancelled)
                            entry.Ready.SetCanceled(cancelled.CancellationToken);
                        else
                            entry.Ready.SetException(error);
                    }
                }
            }
            await entry.Ready.Task.WaitAsync(owner ? CancellationToken.None : token);
            return new Lease(this, entry);
        }
        catch
        {
            Release(entry);
            throw;
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            foreach (var entry in _entries.Values.ToArray())
                Retire(entry);
        }
    }

    private void Release(Entry entry)
    {
        lock (_gate)
        {
            if (--entry.Users != 0) return;
            if (entry.Retired) ReleaseBytes(entry);
            else entry.Unused = _unused.AddLast(entry);
            Changed();
        }
    }

    private void Retire(Entry entry)
    {
        if (entry.Retired) return;
        _entries.Remove(entry.Key);
        entry.Retired = true;
        if (entry.Unused is { } unused)
        {
            _unused.Remove(unused);
            entry.Unused = null;
        }
        if (entry.Users == 0) ReleaseBytes(entry);
    }

    private void ReleaseBytes(Entry entry)
    {
        if (!entry.Charged) return;
        entry.Charged = false;
        _bytes -= entry.Bytes;
        Changed();
    }

    private void Changed()
    {
        _changed.TrySetResult();
        _changed = NewSignal();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Entry(ImpactBlockKey key, int bytes)
    {
        public ImpactBlockKey Key { get; } = key;
        public int Bytes { get; } = bytes;
        public TaskCompletionSource<byte[]> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Users { get; set; } = 1;
        public bool Retired { get; set; }
        public bool Charged { get; set; } = true;
        public LinkedListNode<Entry>? Unused { get; set; }
    }

    private sealed class Lease(ImpactBlockCache owner, Entry entry) : IImpactBlockLease
    {
        private Entry? _entry = entry;
        public ReadOnlyMemory<byte> Content => (_entry ?? throw new ObjectDisposedException(nameof(Lease)))
            .Ready.Task.GetAwaiter().GetResult();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _entry, null) is { } active)
                owner.Release(active);
        }
    }
}
