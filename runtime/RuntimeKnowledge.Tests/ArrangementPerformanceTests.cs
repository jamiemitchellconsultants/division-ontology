using System.Diagnostics;
using System.Text.Json;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;
using Xunit.Abstractions;

namespace RuntimeKnowledge.Tests;

[CollectionDefinition("Arrangement performance", DisableParallelization = true)]
public sealed class ArrangementPerformanceCollection;

/// <summary>
/// A database-level stand-in for Q1 (ruling R20): page one of an opened arrangement against the one-hop traversal that
/// automatic placement requests first, on the 450-entity <c>arrangement</c> fixture. Also reports how long a save reads its
/// fingerprint before the journal head lock and then holds the lock, how long the last page takes and how large page one is.
/// </summary>
[Collection("Arrangement performance")]
[Trait("Category", "Performance")]
public sealed class ArrangementPerformanceTests(ITestOutputHelper output)
{
    private const int Samples = 5;
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task Page_one_of_an_arrangement_is_no_more_than_10_percent_slower_than_a_one_hop_traversal()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(scenario.Db);
        // The focus hub at (0, 0), then s0 ... s448 at x = index * 10, as ArrangementOpenTests holds them.
        var positions = Enumerable.Range(0, 450).Select(index =>
            new HeldPosition(index == 0 ? scenario.Hub : Scenario.TraversalKey($"s{index - 1}"), index * 10, 0)).ToArray();
        // Shared, so each timed page one also marks the arrangement seen by the reader (B29).
        ArrangementDraft Draft(int n) => new($"Performance {n}", "shared", scenario.Hub, "outgoing",
            new ArrangementViewport(0, 0, 1), positions);

        // R21, R22: the fingerprint is read before the journal head lock. BeforeLock marks the end of that read,
        // AfterLock the moment the lock is held and BeforeCommit the point just before the commit that releases it, so
        // the lock is held from AfterLock until CreateAsync returns.
        var watch = new Stopwatch();
        double preparedMs = 0, lockedMs = 0, beforeCommitMs = 0;
        store.BeforeLock = () => { preparedMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        store.AfterLock = () => { lockedMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        store.BeforeCommit = () => { beforeCommitMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        var saved = await store.CreateAsync(scenario.Actor, true, Draft(0), None);       // warm-up
        List<double> createMs = [], preLockMs = [], lockHoldMs = [], lockedUntilCommitMs = [];
        for (var n = 1; n <= Samples; n++)
        {
            watch.Restart();
            await store.CreateAsync(scenario.Actor, true, Draft(n), None);
            watch.Stop();
            createMs.Add(watch.Elapsed.TotalMilliseconds);
            preLockMs.Add(preparedMs);
            lockHoldMs.Add(watch.Elapsed.TotalMilliseconds - lockedMs);
            lockedUntilCommitMs.Add(beforeCommitMs - lockedMs);
        }
        store.BeforeLock = null;
        store.AfterLock = null;
        store.BeforeCommit = null;
        Assert.Equal(Samples + 1, store.Fingerprints);

        var traversal = new TraversalRequest(scenario.Hub, "outgoing", MaxDepth: 1);
        var first = await store.OpenAsync(scenario.Actor, false, saved.Id, null, None) ?? throw new InvalidOperationException();
        var second = await store.OpenAsync(scenario.Actor, false, saved.Id, first.NextCursor, None) ?? throw new InvalidOperationException();
        var lastCursor = second.NextCursor ?? throw new InvalidOperationException("The fixture opens in three pages.");
        var automatic = await scenario.Graph.TraverseAsync(traversal, None);                // warm-up
        await store.OpenAsync(scenario.Actor, false, saved.Id, lastCursor, None);

        // Interleaved, so drift in the database's caches affects both sides alike.
        List<double> openMs = [], traverseMs = [], lastPageMs = [];
        for (var sample = 0; sample < Samples; sample++)
        {
            openMs.Add(await TimeAsync(() => store.OpenAsync(scenario.Actor, false, saved.Id, null, None)));
            traverseMs.Add(await TimeAsync(() => scenario.Graph.TraverseAsync(traversal, None)));
            lastPageMs.Add(await TimeAsync(() => store.OpenAsync(scenario.Actor, false, saved.Id, lastCursor, None)));
        }

        var openMedian = Median(openMs);
        var traverseMedian = Median(traverseMs);
        var ratio = openMedian / traverseMedian;
        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local",
            fixture = "arrangement (hub and 449 spokes, 451 relationships, all 450 held)",
            samples = Samples,
            pageOne = new
            {
                medianMs = openMedian, samplesMs = openMs, entities = first.Entities.Count,
                relationships = first.Relationships.Count,
                bytes = JsonSerializer.SerializeToUtf8Bytes(first, WorkspaceJson.Options).Length
            },
            oneHopTraversal = new
            {
                medianMs = traverseMedian, samplesMs = traverseMs, entities = automatic.Entities?.Count,
                paths = automatic.Paths.Count,
                bytes = JsonSerializer.SerializeToUtf8Bytes(automatic, WorkspaceJson.Options).Length
            },
            ratio,
            lastPage = new { medianMs = Median(lastPageMs), samplesMs = lastPageMs },
            save = new
            {
                wholeCreateMedianMs = Median(createMs), wholeCreateSamplesMs = createMs,
                preLockFingerprintMedianMs = Median(preLockMs), preLockFingerprintSamplesMs = preLockMs,
                lockHoldMedianMs = Median(lockHoldMs), lockHoldSamplesMs = lockHoldMs,
                lockedUntilBeforeCommitMedianMs = Median(lockedUntilCommitMs), lockedUntilBeforeCommitSamplesMs = lockedUntilCommitMs
            }
        }, WorkspaceJson.Options));

        // A proxy only: the live harness's browser-to-first-view comparison (Q1) is the authority at acceptance.
        Assert.True(ratio <= 1.10,
            $"Page one median {openMedian:F1} ms is {ratio:F2} times the one-hop traversal median {traverseMedian:F1} ms, over 1.10");
    }

    // R23: an arrangement of 200 or fewer held entities opens in one page, so page one is also the last page and recomputes
    // the relationship fingerprint (B30). It is held to the same Q1 proxy.
    [Fact]
    public async Task A_one_page_arrangement_with_its_fingerprint_is_no_more_than_10_percent_slower_than_a_one_hop_traversal()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(scenario.Db);
        var positions = Enumerable.Range(0, ArrangementPageSize).Select(index =>
            new HeldPosition(index == 0 ? scenario.Hub : Scenario.TraversalKey($"s{index - 1}"), index * 10, 0)).ToArray();
        // Shared, so each timed open also marks the arrangement seen by the reader (B29).
        var saved = await store.CreateAsync(scenario.Actor, true, new ArrangementDraft("One page", "shared", scenario.Hub,
            "outgoing", new ArrangementViewport(0, 0, 1), positions), None);

        var traversal = new TraversalRequest(scenario.Hub, "outgoing", MaxDepth: 1);
        var page = await store.OpenAsync(scenario.Actor, false, saved.Id, null, None) ?? throw new InvalidOperationException();
        Assert.Null(page.NextCursor);
        Assert.Equal(new ArrangementChange(false, 0), page.Change);
        var automatic = await scenario.Graph.TraverseAsync(traversal, None);                // warm-up

        List<double> openMs = [], traverseMs = [];
        for (var sample = 0; sample < Samples; sample++)
        {
            openMs.Add(await TimeAsync(() => store.OpenAsync(scenario.Actor, false, saved.Id, null, None)));
            traverseMs.Add(await TimeAsync(() => scenario.Graph.TraverseAsync(traversal, None)));
        }
        Assert.Equal(1 + 1 + Samples, store.Fingerprints);   // the save's, the warm-up's and each sample's

        var openMedian = Median(openMs);
        var traverseMedian = Median(traverseMs);
        var ratio = openMedian / traverseMedian;
        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local",
            fixture = $"arrangement (hub and 449 spokes), the hub and {ArrangementPageSize - 1} spokes held",
            samples = Samples,
            onlyPage = new
            {
                medianMs = openMedian, samplesMs = openMs, entities = page.Entities.Count,
                relationships = page.Relationships.Count,
                bytes = JsonSerializer.SerializeToUtf8Bytes(page, WorkspaceJson.Options).Length
            },
            oneHopTraversal = new
            {
                medianMs = traverseMedian, samplesMs = traverseMs, entities = automatic.Entities?.Count,
                paths = automatic.Paths.Count
            },
            ratio
        }, WorkspaceJson.Options));

        Assert.True(ratio <= 1.10,
            $"The only page's median {openMedian:F1} ms is {ratio:F2} times the one-hop traversal median {traverseMedian:F1} ms, over 1.10");
    }

    // R55: at the 5000 held-entity cap, on the "wide" fixture (6041 entities, a hub with 40 mids of 150 leaves each), a
    // save and the last open page, each of which computes the relationship fingerprint, take no more than 10 s in every
    // direction. Before R55, one 200-key chunk of the undirected fingerprint query ran past the 30 s command timeout.
    [Theory]
    [InlineData("both")]
    [InlineData("outgoing")]
    [InlineData("incoming")]
    public async Task A_save_and_the_last_page_at_the_5000_entity_cap_take_no_more_than_10_seconds(string direction)
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateTraversalAsync("wide");
        var store = new ArrangementStore(scenario.Db);
        var keys = new[] { scenario.Hub }
            .Concat(Enumerable.Range(0, 40).SelectMany(m => new[] { Scenario.TraversalKey($"mid{m:00}") }
                .Concat(Enumerable.Range(0, 150).Select(l => Scenario.TraversalKey($"mid{m:00}-leaf{l:000}")))))
            .Take(5000).ToArray();
        var positions = keys.Select((key, index) => new HeldPosition(key, index % 100 * 10, index / 100 * 10)).ToArray();

        var watch = new Stopwatch();
        double preparedMs = 0;
        store.BeforeLock = () => { preparedMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        List<double> createMs = [], preLockMs = [];
        Guid id = default;
        for (var n = 0; n <= Samples; n++)
        {
            watch.Restart();
            var saved = await store.CreateAsync(scenario.Actor, false, new ArrangementDraft($"Cap {n}", "personal",
                scenario.Hub, direction, new ArrangementViewport(0, 0, 1), positions), None);
            watch.Stop();
            if (n == 0) { id = saved.Id; continue; }                                       // warm-up
            createMs.Add(watch.Elapsed.TotalMilliseconds);
            preLockMs.Add(preparedMs);
        }
        store.BeforeLock = null;

        var cursors = new List<string?> { null };
        ArrangementOpenPage page;
        do
        {
            page = await store.OpenAsync(scenario.Actor, false, id, cursors[^1], None) ?? throw new InvalidOperationException();
            if (page.NextCursor is not null) cursors.Add(page.NextCursor);
        } while (page.NextCursor is not null);
        Assert.Equal(new ArrangementChange(false, 0), page.Change);
        var lastCursor = cursors[^1];

        List<double> lastPageMs = [];
        for (var sample = 0; sample < Samples; sample++)
            lastPageMs.Add(await TimeAsync(() => store.OpenAsync(scenario.Actor, false, id, lastCursor, None)));

        output.WriteLine(JsonSerializer.Serialize(new
        {
            environment = "local",
            fixture = $"wide (hub, 40 mids of 150 leaves), 5000 held, direction {direction}",
            samples = Samples,
            pages = cursors.Count,
            save = new
            {
                wholeCreateMedianMs = Median(createMs), wholeCreateSamplesMs = createMs,
                preLockFingerprintMedianMs = Median(preLockMs), preLockFingerprintSamplesMs = preLockMs
            },
            lastPage = new { medianMs = Median(lastPageMs), samplesMs = lastPageMs }
        }, WorkspaceJson.Options));

        Assert.True(Median(createMs) <= 10_000, $"A save at the cap took a median {Median(createMs):F0} ms, over 10 s");
        Assert.True(Median(lastPageMs) <= 10_000, $"The last page at the cap took a median {Median(lastPageMs):F0} ms, over 10 s");
    }

    private const int ArrangementPageSize = 200;

    private static async Task<double> TimeAsync<T>(Func<Task<T>> action)
    {
        var watch = Stopwatch.StartNew();
        await action();
        watch.Stop();
        return watch.Elapsed.TotalMilliseconds;
    }

    private static double Median(List<double> samples)
    {
        var sorted = samples.Order().ToArray();
        return sorted.Length % 2 == 1 ? sorted[sorted.Length / 2] : (sorted[sorted.Length / 2 - 1] + sorted[sorted.Length / 2]) / 2;
    }
}
