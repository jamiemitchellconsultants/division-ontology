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
        ArrangementDraft Draft(int n) => new($"Performance {n}", "personal", scenario.Hub, "outgoing",
            new ArrangementViewport(0, 0, 1), positions);

        // R21, R22: the fingerprint is read before the journal head lock. BeforeLock marks the end of that read,
        // AfterLock the moment the lock is held and BeforeCommit the point just before the commit that releases it, so
        // the lock is held from AfterLock until CreateAsync returns.
        var watch = new Stopwatch();
        double preparedMs = 0, lockedMs = 0, beforeCommitMs = 0;
        store.BeforeLock = () => { preparedMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        store.AfterLock = () => { lockedMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        store.BeforeCommit = () => { beforeCommitMs = watch.Elapsed.TotalMilliseconds; return Task.CompletedTask; };
        var saved = await store.CreateAsync(scenario.Actor, false, Draft(0), None);       // warm-up
        List<double> createMs = [], preLockMs = [], lockHoldMs = [], lockedUntilCommitMs = [];
        for (var n = 1; n <= Samples; n++)
        {
            watch.Restart();
            await store.CreateAsync(scenario.Actor, false, Draft(n), None);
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
