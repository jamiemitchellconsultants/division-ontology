using System.Text.Json;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using RuntimeKnowledge.Worker;
using Xunit;
using Xunit.Abstractions;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

public sealed class SearchTests(ITestOutputHelper output)
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly EmbeddingProfile Profile = new("fixture", "fixture-model", "v1", 3, "knowledge-v1");
    private const string PinnedQuery = "pinned search";
    private const string NoMatchQuery = "pinned no match";
    private const string TiedAnnotation = "Tie on current annotation";
    private const string CutoffAnnotation = "At the exact cutoff";
    private const string StaleAnnotation = "Higher score on the stale revision";
    private const double Cutoff = 0;

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    public async Task RankingPreservesExactEligibilityAndLimitsBeforeLoadingPayloads(int limit)
    {
        await using var scenario = await Scenario.OpenAsync();
        var (snapshot, staleId, expected) = await SeedPinnedSearchAsync(scenario);
        var search = new SearchStore(scenario.Db, new FixtureEmbedding(PinnedVectors), Cutoff);
        var actual = await search.SearchAsync(PinnedQuery, limit, None);
        Assert.Equal(Json(expected with { Hits = expected.Hits.Take(limit).ToArray() }), Json(actual));
        Assert.DoesNotContain(actual.Hits, hit => hit.AnnotationId == staleId);
        Assert.Equal(Json(new SearchResult(snapshot, [], true)), Json(await search.SearchAsync(NoMatchQuery, limit, None)));

        await using var connection = await scenario.Db.OpenAsync(None);
        await using var tx = await connection.BeginTransactionAsync(None);
        var state = await ReadStateAsync(tx, None);
        var explain = await ScalarAsync(tx, "EXPLAIN (VERBOSE, FORMAT JSON) " + SearchStore.RankedHitsSql, None,
            state.Generation, snapshot, Profile.Id, IndexRepository.VectorText(PinnedVectors(PinnedQuery)), Cutoff, limit);
        using var plan = JsonDocument.Parse(Assert.IsType<string>(explain));
        var root = plan.RootElement[0].GetProperty("Plan");
        var rankLimit = Assert.Single(PlanNodes(root).Where(node => node.GetProperty("Node Type").GetString() == "Limit"));
        // PostgreSQL can list every heap column on an unprojected base-table scan.
        var rankingOutput = PlanNodes(rankLimit).Where(node => !node.TryGetProperty("Relation Name", out _))
            .SelectMany(OutputColumns).ToArray();
        var payloadOutput = PlanNodes(root).SelectMany(OutputColumns).Where(IsPayloadColumn).Distinct().ToArray();
        output.WriteLine("Limit {0} ranking outputs: {1}", limit, string.Join(", ", rankingOutput.Distinct()));
        output.WriteLine("Limit {0} payload outputs: {1}", limit, string.Join(", ", payloadOutput));
        Assert.DoesNotContain(rankingOutput, IsPayloadColumn);
        Assert.NotEmpty(payloadOutput);
    }

    private static async Task<(string Snapshot, Guid StaleId, SearchResult Expected)> SeedPinnedSearchAsync(Scenario s)
    {
        var repository = new IndexRepository(s.Db);
        var worker = new IndexCommand(repository, new FixtureEmbedding(PinnedVectors), Profile);
        var snapshot = await StageAndActivateAsync(s, repository, worker);
        var inactive = s.Bundles.AddSnapshot("changed");
        await s.Store.StageAsync(inactive, None);
        var writes = new ContributionStore(s.Db);
        var tie = await writes.ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", TiedAnnotation), None);
        var atCutoff = await writes.ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", CutoffAnnotation), None);
        var stale = await writes.ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", StaleAnnotation), None);
        await writes.ApplyAsync(s.Actor, new CreateAnnotation(s.A, "businessExplanation", "Just below the cutoff"), None);
        await worker.RunBatchAsync(100, None);
        await writes.ApplyAsync(s.Actor, new EditAnnotation(stale.Id, stale.Version,
            "businessExplanation", "New revision is awaiting its embedding"), None);
        await repository.EnqueueAsync(None);

        await using var connection = await s.Db.OpenAsync(None);
        await using var tx = await connection.BeginTransactionAsync(None);
        var state = await ReadStateAsync(tx, None);
        Assert.Equal(1, await ExecuteAsync(tx, """
            UPDATE workspace_projection.embedding_jobs SET embedding = '[1,0,0]'::vector
            WHERE generation = $1 AND profile_id = $2 AND scope = $3 AND record_key = $4
            """, None, state.Generation, Profile.Id, inactive, s.A.StorageKey));
        await tx.CommitAsync(None);

        var provenance = new Provenance(s.A, new string('a', 40), snapshot, null, []);
        const double tiedScore = 0.7071067811865475;
        var expected = new SearchResult(snapshot, [
            new(s.A, null, "Order\nCustomer order.", tiedScore, provenance, null),
            new(s.A, tie.Id, TiedAnnotation, tiedScore, provenance, await writes.FindAsync(tie.Id, None)),
            new(s.A, atCutoff.Id, CutoffAnnotation, 0, provenance, await writes.FindAsync(atCutoff.Id, None))
        ], true);
        return (snapshot, stale.Id, expected);
    }

    private static float[] PinnedVectors(string input) => input switch
    {
        PinnedQuery or StaleAnnotation => [1, 0, 0],
        NoMatchQuery => [-1, -1, 0],
        "Order\nCustomer order." or TiedAnnotation => [1, 1, 0],
        CutoffAnnotation => [0, 1, 0],
        "Just below the cutoff" => [-0.0001f, 1, 0],
        _ => [-1, 2, 0]
    };

    private static IEnumerable<JsonElement> PlanNodes(JsonElement node)
    {
        yield return node;
        if (node.TryGetProperty("Plans", out var children))
            foreach (var child in children.EnumerateArray())
            foreach (var nested in PlanNodes(child))
                yield return nested;
    }

    private static IEnumerable<string> OutputColumns(JsonElement node) =>
        node.TryGetProperty("Output", out var columns)
            ? columns.EnumerateArray().Select(column => column.GetString()!)
            : [];

    private static bool IsPayloadColumn(string column) =>
        column.Contains(".body", StringComparison.Ordinal) ||
        column.Contains("input_text", StringComparison.Ordinal);

    [Fact]
    public async Task SemanticSearchFollowsCurrentAnnotationVersionAndAvailability()
    {
        await using var s = await Scenario.OpenAsync();
        var embeddings = new FixtureEmbedding();
        var repository = new IndexRepository(s.Db);
        var worker = new IndexCommand(repository, embeddings, Profile);
        var search = new SearchStore(s.Db, embeddings, 0.8);
        var writes = new ContributionStore(s.Db);
        await StageAndActivateAsync(s, repository, worker);
        var note = await writes.ApplyAsync(s.Actor,
            new CreateAnnotation(s.A, "businessExplanation", "Reconciliation closes invoices."), None);
        Assert.True((await search.SearchAsync("reconcile unpaid invoices", 10, None)).IndexPending);
        await worker.RunBatchAsync(100, None);
        var result = await search.SearchAsync("reconcile unpaid invoices", 10, None);
        var hit = Assert.Single(result.Hits);
        Assert.Equal(note.Id, hit.AnnotationId);
        Assert.Equal(s.A, hit.EntityKey);
        Assert.Equal("Reconciliation closes invoices.", hit.MatchedText);
        Assert.False(result.IndexPending);

        var edited = await writes.ApplyAsync(s.Actor,
            new EditAnnotation(note.Id, note.Version, "businessExplanation", "Archive a delivery note."), None);
        Assert.Empty((await search.SearchAsync("reconcile unpaid invoices", 10, None)).Hits);
        await worker.RunBatchAsync(100, None);
        Assert.Equal(note.Id, Assert.Single((await search.SearchAsync("archive a delivery note", 10, None)).Hits).AnnotationId);
        await writes.ApplyAsync(s.Actor, new RemoveContribution(note.Id, edited.Version), None);
        Assert.Empty((await search.SearchAsync("archive a delivery note", 10, None)).Hits);
    }

    [Fact]
    public async Task InFlightOldJobCannotPublishAndOutageLeavesGraphReadable()
    {
        await using var s = await Scenario.OpenAsync();
        var embeddings = new FixtureEmbedding();
        var repo = new IndexRepository(s.Db);
        var worker = new IndexCommand(repo, embeddings, Profile);
        var writes = new ContributionStore(s.Db);
        await StageAndActivateAsync(s, repo, worker);
        var note = await writes.ApplyAsync(s.Actor,
            new CreateAnnotation(s.A, "businessExplanation", "Reconciliation closes invoices."), None);
        await repo.EnqueueAsync(None);
        var old = Assert.Single(await repo.ClaimAsync(10, None));
        await writes.ApplyAsync(s.Actor,
            new EditAnnotation(note.Id, note.Version, "businessExplanation", "Archive a delivery note."), None);
        Assert.False(await repo.CompleteAsync(old, [1, 0, 0], None));

        embeddings.Unavailable = true;
        var failure = await Assert.ThrowsAsync<WorkspaceException>(() =>
            new SearchStore(s.Db, embeddings, 0.8).SearchAsync("reconcile", 10, None));
        Assert.Equal("searchUnavailable", failure.Code);
        Assert.NotEmpty(await s.TraverseAsync(s.A));
        Assert.NotNull(await writes.FindAsync(note.Id, None));
    }

    [Fact]
    public async Task BaselineAndProfileActivateOnlyWhenTheIndexIsReady()
    {
        await using var s = await Scenario.OpenAsync();
        var embeddings = new FixtureEmbedding();
        var repo = new IndexRepository(s.Db);
        var worker = new IndexCommand(repo, embeddings, Profile);
        var baseline = await StageAndActivateAsync(s, repo, worker);
        var replacement = Profile with { Revision = "v2", Dimensions = 4 };
        await repo.SelectAsync(replacement, None);
        Assert.False(await repo.PromoteIfReadyAsync(None));
        Assert.Equal(Profile, await repo.ReadActiveProfileAsync(None));
        await new IndexCommand(repo, embeddings, replacement).RunBatchAsync(100, None);
        Assert.Equal(replacement, await repo.ReadActiveProfileAsync(None));
        Assert.Equal(baseline, (await s.InventoryAsync()).SnapshotId);
    }

    private static async Task<string> StageAndActivateAsync(Scenario s, IndexRepository repo, IndexCommand worker)
    {
        await repo.SelectAsync(Profile, None);
        var id = s.Bundles.AddSnapshot("initial");
        await s.Store.StageAsync(id, None);
        var blocked = await Assert.ThrowsAsync<WorkspaceException>(() => s.Store.ActivateAsync(id, None));
        Assert.Equal("snapshotIndexPending", blocked.Code);
        await worker.RunBatchAsync(100, None);
        await s.Store.ActivateAsync(id, None);
        return id;
    }

    private sealed class FixtureEmbedding(Func<string, float[]>? pinnedVectors = null) : IEmbeddingProvider
    {
        public bool Unavailable { get; set; }

        public Task<float[]> EmbedAsync(EmbeddingProfile profile, string input, EmbeddingPurpose purpose,
            CancellationToken token)
        {
            if (Unavailable) throw new HttpRequestException("Fixture provider is unavailable.");
            if (pinnedVectors is not null) return Task.FromResult(pinnedVectors(input));
            var values = new float[profile.Dimensions];
            var index = input.Contains("reconcil", StringComparison.OrdinalIgnoreCase) ? 0 :
                input.Contains("archive", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
            values[index] = 1;
            return Task.FromResult(values);
        }
    }
}
