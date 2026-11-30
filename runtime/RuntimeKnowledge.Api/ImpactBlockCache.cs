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
    private int _peakBytes;

    public int CapacityBytes { get; } = capacityBytes > 0
        ? capacityBytes : throw new ArgumentOutOfRangeException(nameof(capacityBytes));
    public int PeakBytes { get { lock (_gate) return _peakBytes; } }
    public int LiveLeaseAndFillBytes { get { lock (_gate) return _bytes; } }

    public async ValueTask<IImpactBlockLease> AcquireAsync(ImpactBlockKey key, int expectedBytes,
        Func<CancellationToken, ValueTask<byte[]>> fill, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(expectedBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(expectedBytes, Math.Min(CapacityBytes, ImpactReaderLimits.BlockBytes));
        while (true)
        {
            var (entry, owner) = await ReserveAsync(key, expectedBytes, token);
            try
            {
                // The fill borrows the owning request's pinned connection until it exits.
                if (owner) await FillAsync(entry, fill, token);
                await entry.Ready.Task.WaitAsync(owner ? CancellationToken.None : token);
                return new Lease(this, entry);
            }
            catch (Exception error) when (!owner && !token.IsCancellationRequested && error is not InvalidDataException)
            {
                // A surviving waiter can fill from its own pinned connection; a length mismatch is deterministic.
                Release(entry);
            }
            catch
            {
                Release(entry);
                throw;
            }
        }
    }

    private async ValueTask<(Entry Entry, bool Owner)> ReserveAsync(ImpactBlockKey key, int bytes, CancellationToken token)
    {
        while (true)
        {
            token.ThrowIfCancellationRequested();
            Task wait;
            lock (_gate)
            {
                if (_entries.TryGetValue(key, out var entry))
                {
                    if (entry.Bytes != bytes) throw new InvalidDataException("Impact block length changed.");
                    if (entry.Unused is { } unused)
                    {
                        _unused.Remove(unused);
                        entry.Unused = null;
                    }
                    entry.Users++;
                    return (entry, false);
                }
                while (bytes > CapacityBytes - _bytes && _unused.First is { } evicted)
                    Retire(evicted.Value);
                if (bytes <= CapacityBytes - _bytes)
                {
                    entry = new Entry(key, bytes);
                    _entries.Add(key, entry);
                    _bytes += bytes;
                    _peakBytes = Math.Max(_bytes, _peakBytes);
                    return (entry, true);
                }
                wait = _changed.Task;
            }
            await wait.WaitAsync(token);
        }
    }

    private async Task FillAsync(Entry entry, Func<CancellationToken, ValueTask<byte[]>> fill, CancellationToken token)
    {
        try
        {
            var bytes = await fill(token);
            token.ThrowIfCancellationRequested();
            if (bytes.Length != entry.Bytes) throw new InvalidDataException("Impact block length differs from its descriptor.");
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
