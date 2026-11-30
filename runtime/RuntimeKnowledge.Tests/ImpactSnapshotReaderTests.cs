using System.Text.Json.Nodes;
using RuntimeKnowledge.Api;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact.Bundle;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using RuntimeKnowledge.Store;
using Xunit;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

public sealed class ImpactSnapshotReaderTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    [Trait("Category", "Database")]
    public async Task ReaderKeepsItsPinAcrossActivationAndMatchesOfflineOrder()
    {
        await using var scenario = await Scenario.OpenAsync();
        var first = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(first, None);
        await scenario.Store.ActivateAsync(first, None);
        var open = new ImpactSnapshotReader(scenario.Db, new ImpactBlockCache());
        await using var older = await open.OpenAsync(first, None);

        const string path = "inputs/999/marker.txt";
        var second = scenario.Bundles.AddCorpusBundle("confluence", ("fixture/policies", path));
        await scenario.Store.StageAsync(second, None);
        await scenario.Store.ActivateAsync(second, None);
        await using var fresh = await open.OpenAsync(null, None);
        Assert.Equal(first, older.Identity.SnapshotId);
        Assert.Equal(second, fresh.Identity.SnapshotId);
        Assert.Equal("snapshotChanged",
            (await Assert.ThrowsAsync<WorkspaceException>(() => open.OpenAsync(first, None))).Code);
        var marker = new ImpactRowQuery("inspectedSource", "fixture/policies", path);
        Assert.Empty((await older.ReadWindowAsync(marker, null, None)).Rows);
        Assert.Single((await fresh.ReadWindowAsync(marker, null, None)).Rows);

        var package = await ImpactReads.PackageAsync(scenario.Db, older.Identity.Generation, first, None);
        var fixture = ImpactModel.Build(ModelPackage.Open(package!));
        await using var offline = fixture.OpenReader();
        var search = await Candidates.FindPageAsync(older, "expense", null, null, 100, None);
        Assert.Equal(EcmaJson.File(Candidates.Find(fixture, "expense")), EcmaJson.File(search.Result));
        var starts = new[] { ("fixture/policies", "https://example.test/policies/graph#expense-policy") };
        Assert.Equal(EcmaJson.File(Paths.Read(fixture, starts)), EcmaJson.File(await Paths.TraceAsync(older, starts, 4, None)));
        foreach (var query in new[]
        {
            new ImpactRowQuery("source"), new ImpactRowQuery("node", Order: ImpactRowOrder.Key),
            new ImpactRowQuery("assertion", Order: ImpactRowOrder.Forward),
            new ImpactRowQuery("assertion", Order: ImpactRowOrder.Reverse), new ImpactRowQuery("citation"),
            new ImpactRowQuery("mapping"), new ImpactRowQuery("coverage"), new ImpactRowQuery("graphEvidence")
        })
        {
            var expected = await ReadKeysAsync(offline, query);
            Assert.Equal(expected, await ReadKeysAsync(older, query));
        }

        var descriptor = Assert.Single((await fresh.ReadWindowAsync(marker, null, None)).Rows);
        var file = JsonNode.Parse(descriptor.Body!)!;
        using var block = await fresh.ReadBlockAsync(file["sha256"]!.GetValue<string>(), file["bytes"]!.GetValue<long>(), 0, None);
        Assert.InRange(block.DecodedBytes, 1, ImpactReaderLimits.BlockBytes);

        static async Task<(string, string, string?, string?)[]> ReadKeysAsync(IImpactSnapshotReader reader, ImpactRowQuery query)
        {
            List<(string, string, string?, string?)> keys = [];
            ImpactRowCursor? after = null;
            do
            {
                var window = await reader.ReadWindowAsync(query, after, None);
                Assert.InRange(window.DecodedBytes, 0, ImpactReaderLimits.WindowBytes);
                keys.AddRange(window.Rows.Select(row => (row.SourceId, row.ItemKey, row.From, row.To)));
                after = window.Next;
            } while (after is not null);
            return keys.ToArray();
        }
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task OversizedRowsAreStreamedAndWindowsStillAdvance()
    {
        await using var scenario = await Scenario.OpenAsync();
        var snapshot = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(snapshot, None);
        await scenario.Store.ActivateAsync(snapshot, None);
        var size = ImpactReaderLimits.WindowBytes + 4999;
        await using (var connection = await scenario.Db.OpenAsync(None))
        await using (var tx = await connection.BeginTransactionAsync(None))
        {
            await ExecuteAsync(tx, """
                UPDATE workspace_projection.impact_projection_rows SET body = repeat('x', $1)
                WHERE ordinal = (SELECT min(ordinal) FROM workspace_projection.impact_projection_rows WHERE kind = 'node')
                  AND kind = 'node' AND snapshot_id = $2
                """, None, size, snapshot);
            await tx.CommitAsync(None);
        }
        await using var reader = await new ImpactSnapshotReader(scenario.Db).OpenAsync(snapshot, None);
        Assert.Equal(16 * 1024 * 1024, ImpactReaderLimits.RequestBufferBytes);
        var query = new ImpactRowQuery("node");
        var first = await reader.ReadWindowAsync(query, null, None);
        var large = Assert.Single(first.Rows);
        Assert.Null(large.Body);
        Assert.InRange(first.DecodedBytes, 0, ImpactReaderLimits.WindowBytes);
        Assert.NotNull(first.Next);
        var streamedSize = await reader.ReadLargeRowAsync(large.Ordinal, async (text, token) =>
        {
            var buffer = new char[8192];
            var count = 0;
            while (await text.ReadAsync(buffer, token) is var read && read > 0)
            {
                Assert.True(buffer.AsSpan(0, read).IndexOfAnyExcept('x') < 0);
                count += read;
            }
            return count;
        }, None);
        Assert.Equal(size, streamedSize);
        var next = await reader.ReadWindowAsync(query, first.Next, None);
        Assert.All(next.Rows, row => Assert.True(row.Ordinal > large.Ordinal));
        Assert.InRange(next.DecodedBytes, 1, ImpactReaderLimits.WindowBytes);
    }

    [Fact]
    public async Task CacheCoalescesRetriesAndDoesNotReclaimLeasedBytes()
    {
        Assert.Equal(64 * 1024 * 1024, ImpactBlockCache.DefaultCapacityBytes);
        var cache = new ImpactBlockCache(4);
        var identity = new ImpactSnapshotIdentity(Guid.NewGuid(), "old", 2);
        var oldKey = new ImpactBlockKey(identity, "same", 0);
        var newKey = oldKey with { Identity = identity with { SnapshotId = "new" } };
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fillCount = 0;
        var load = cache.AcquireAsync(oldKey, 4, Fill, None).AsTask();
        var join = cache.AcquireAsync(oldKey, 4, Fill, None).AsTask();
        using var cancelledJoin = new CancellationTokenSource();
        var joinToCancel = cache.AcquireAsync(oldKey, 4, Fill, cancelledJoin.Token).AsTask();
        cancelledJoin.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => joinToCancel);
        gate.SetResult();
        using var lease = await load;
        using var other = await join;
        Assert.Equal(1, fillCount);
        Assert.Equal(new byte[] { 1, 0, 0, 0 }, lease.Content.ToArray());

        cache.Clear();
        Assert.Equal(4, cache.LiveLeaseAndFillBytes);
        var next = cache.AcquireAsync(newKey, 4, Fill, None).AsTask();
        Assert.False(next.IsCompleted);
        lease.Dispose();
        Assert.False(next.IsCompleted);
        other.Dispose();
        using (var current = await next.WaitAsync(TimeSpan.FromSeconds(5)))
            Assert.Equal(4, current.DecodedBytes);
        Assert.Equal(2, fillCount);
        Assert.InRange(cache.LiveLeaseAndFillBytes, 0, cache.CapacityBytes);
        cache.Clear();
        Assert.Equal(0, cache.LiveLeaseAndFillBytes);

        await Assert.ThrowsAsync<IOException>(() =>
            cache.AcquireAsync(oldKey, 4, _ => ValueTask.FromException<byte[]>(new IOException()), None).AsTask());
        Assert.Equal(0, cache.LiveLeaseAndFillBytes);
        using var recovered = await cache.AcquireAsync(oldKey, 4, Fill, None);
        Assert.Equal(3, fillCount);

        async ValueTask<byte[]> Fill(CancellationToken token)
        {
            Interlocked.Increment(ref fillCount);
            await gate.Task.WaitAsync(token);
            return [1, 0, 0, 0];
        }
    }

    [Fact]
    public async Task AWaitingReaderSurvivesCancellationOfTheRequestThatOwnedTheFill()
    {
        var cache = new ImpactBlockCache(1);
        var key = new ImpactBlockKey(new ImpactSnapshotIdentity(Guid.NewGuid(), "snapshot", 2), "object", 0);
        using var cancelOwner = new CancellationTokenSource();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.AcquireAsync(key, 1, async token =>
        {
            ready.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return [1];
        }, cancelOwner.Token).AsTask();
        await ready.Task;
        var waiting = cache.AcquireAsync(key, 1, _ => ValueTask.FromResult<byte[]>([2]), None).AsTask();
        cancelOwner.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        using var block = await waiting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(new byte[] { 2 }, block.Content.ToArray());
        Assert.Equal(1, cache.LiveLeaseAndFillBytes);
    }

    [Fact]
    public async Task AWaitingReaderRetriesAfterTheOwnerFillFailsButSurfacesALengthMismatch()
    {
        var cache = new ImpactBlockCache(1);
        var key = new ImpactBlockKey(new ImpactSnapshotIdentity(Guid.NewGuid(), "snapshot", 2), "object", 0);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.AcquireAsync(key, 1, async _ =>
        {
            ready.SetResult();
            await fail.Task;
            throw new IOException("Connection reset.");
        }, None).AsTask();
        await ready.Task;
        var waiting = cache.AcquireAsync(key, 1, _ => ValueTask.FromResult<byte[]>([2]), None).AsTask();
        fail.SetResult();
        await Assert.ThrowsAsync<IOException>(() => first);
        using (var block = await waiting.WaitAsync(TimeSpan.FromSeconds(5)))
            Assert.Equal(new byte[] { 2 }, block.Content.ToArray());
        cache.Clear();

        var other = new ImpactBlockKey(key.Identity, "object", 1);
        ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wrongLength = cache.AcquireAsync(other, 1, async _ =>
        {
            ready.SetResult();
            await fail.Task;
            return [1, 2];
        }, None).AsTask();
        await ready.Task;
        var retried = false;
        var joined = cache.AcquireAsync(other, 1, _ => { retried = true; return ValueTask.FromResult<byte[]>([3]); }, None).AsTask();
        fail.SetResult();
        await Assert.ThrowsAsync<InvalidDataException>(() => wrongLength);
        await Assert.ThrowsAsync<InvalidDataException>(() => joined.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.False(retried);
        Assert.Equal(0, cache.LiveLeaseAndFillBytes);
    }

    [Fact]
    public async Task CancelledLoaderReleasesReservationAndAllowsRetry()
    {
        var cache = new ImpactBlockCache(1);
        var key = new ImpactBlockKey(new ImpactSnapshotIdentity(Guid.NewGuid(), "id", 2), "object", 0);
        using var cancellation = new CancellationTokenSource();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.AcquireAsync(key, 1, Fill, cancellation.Token).AsTask());
        Assert.False(entered.Task.IsCompleted);
        using var inFlight = new CancellationTokenSource();
        var load = cache.AcquireAsync(key, 1, Fill, inFlight.Token).AsTask();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, cache.LiveLeaseAndFillBytes);
        inFlight.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => load);
        Assert.Equal(0, cache.LiveLeaseAndFillBytes);
        using var recovered = await cache.AcquireAsync(key, 1, _ => ValueTask.FromResult<byte[]>([7]), None);
        Assert.Equal(new byte[] { 7 }, recovered.Content.ToArray());

        async ValueTask<byte[]> Fill(CancellationToken token)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            return [];
        }
    }
}
