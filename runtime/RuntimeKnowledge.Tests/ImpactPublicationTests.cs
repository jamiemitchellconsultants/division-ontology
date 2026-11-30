using System.Net.Http.Json;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using RuntimeKnowledge.Impact.Bundle;
using RuntimeKnowledge.Tests.OpenApi;
using Xunit;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

/// <summary>Cited page text reaches signed-in readers only (B28, B29, Q7).</summary>
[Trait("Category", "Database")]
public sealed class ImpactPublicationTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private const string P = "https://example.test/policies/graph#";
    private static readonly string[] PageText =
    [
        "Claims over 500 need a manager's approval.",
        "Managers approve claims in the finance system.",
        "The old ledger still exports claims nightly.",
        "The finance team runs the claims job."
    ];

    [Fact]
    public async Task ApiReleaseRequiresDrainedOldPublishersAndReadyStagedAndReplayedSnapshots()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, None);
        var head = await scenario.Store.ActivateAsync(id, None);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var rebuilt = await replay.RebuildAsync(head, None);
        var oldCandidate = scenario.Bundles.AddCorpusBundle("confluence", ("fixture/policies", "inputs/999/marker.txt"));
        using var started = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var blockedObjects = new GatedBundle(scenario.Bundles, oldCandidate);
        var oldPublisher = Task.Run(async () =>
        {
            await using var manifest = await blockedObjects.OpenAsync("manifests/" + oldCandidate + ".json", started.Token);
            await ImpactProjectionTests.StageLegacyAsync(scenario, oldCandidate);
        }, started.Token);
        try
        {
            await blockedObjects.Entered.Task.WaitAsync(started.Token);
            var inFlight = await Assert.ThrowsAsync<WorkspaceException>(() => replay.VerifyImpactReleaseAsync(
                rebuilt.Generation, head, new OldPublisherDrain(true, oldPublisher.IsCompleted ? 0 : 1, DateTimeOffset.UtcNow), None));
            Assert.Equal("impactPublisherNotDrained", inFlight.Code);
        }
        finally { blockedObjects.Release.TrySetResult(); }
        await oldPublisher;
        var missing = await Assert.ThrowsAsync<WorkspaceException>(() => replay.VerifyImpactReleaseAsync(
            rebuilt.Generation, head, new OldPublisherDrain(true, 0, DateTimeOffset.UtcNow), None));
        Assert.Equal("impactReleaseNotReady", missing.Code);
        Assert.Contains(oldCandidate, missing.Message);
        Assert.Equal(1, await scenario.Store.RepairModelsAsync(None));
        var verified = await replay.VerifyImpactReleaseAsync(rebuilt.Generation, head, new OldPublisherDrain(true, 0, DateTimeOffset.UtcNow), None);
        Assert.Equal(rebuilt.StateDigest, verified.StateDigest);
        Assert.Equal(rebuilt.ImpactDigests, verified.ImpactDigests);
    }

    [Fact]
    public async Task ApiReleaseRefusesAStaleDrainObservationAndAnActivePublisherSession()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, None);
        var head = await scenario.Store.ActivateAsync(id, None);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var rebuilt = await replay.RebuildAsync(head, None);
        var now = DateTimeOffset.UtcNow;
        foreach (var observedAt in new[] { now - OldPublisherDrain.MaximumAge - TimeSpan.FromSeconds(1), now + TimeSpan.FromMinutes(2) })
        {
            var stale = await Assert.ThrowsAsync<WorkspaceException>(() => replay.VerifyImpactReleaseAsync(
                rebuilt.Generation, head, new OldPublisherDrain(true, 0, observedAt), None));
            Assert.Equal("impactPublisherNotDrained", stale.Code);
        }

        var login = $"publisher_probe_{Guid.NewGuid():N}";
        var password = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        await using var admin = await scenario.Db.OpenAsync(None);
        await using (var create = new Npgsql.NpgsqlCommand(
            $"CREATE ROLE {login} LOGIN PASSWORD '{password}'; GRANT workspace_publisher TO {login}; GRANT CONNECT ON DATABASE \"{admin.Database}\" TO {login}", admin))
            await create.ExecuteNonQueryAsync(None);
        try
        {
            var builder = new Npgsql.NpgsqlConnectionStringBuilder(scenario.ConnectionString) { Username = login, Password = password, Pooling = false };
            await using (var publisher = new Npgsql.NpgsqlConnection(builder.ConnectionString))
            {
                await publisher.OpenAsync(None);
                await using var work = await publisher.BeginTransactionAsync(None);
                await using (var touch = new Npgsql.NpgsqlCommand("SELECT 1", publisher, work))
                    await touch.ExecuteScalarAsync(None);
                var active = await Assert.ThrowsAsync<WorkspaceException>(() => replay.VerifyImpactReleaseAsync(
                    rebuilt.Generation, head, new OldPublisherDrain(true, 0, now), None));
                Assert.Equal("impactPublisherNotDrained", active.Code);
                await work.CommitAsync(None);
                var idle = await replay.VerifyImpactReleaseAsync(rebuilt.Generation, head, new OldPublisherDrain(true, 0, now), None);
                Assert.Equal(rebuilt.StateDigest, idle.StateDigest);
            }
        }
        finally
        {
            await using var drop = new Npgsql.NpgsqlCommand(
                $"REVOKE CONNECT ON DATABASE \"{admin.Database}\" FROM {login}; DROP ROLE {login}", admin);
            await drop.ExecuteNonQueryAsync(None);
        }
    }

    [Fact]
    public async Task RepairsALegacyOnlyStagedBundleAndReplaysBothFormats()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateAsync("initial");
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await ImpactProjectionTests.StageLegacyAsync(scenario, id);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        Assert.Null((await DigestsAsync(scenario, live.Generation, id)).Indexed);
        Assert.Equal(1, await scenario.Store.RepairModelsAsync(None));
        Assert.Equal(0, await scenario.Store.RepairModelsAsync(None));
        var digests = await DigestsAsync(scenario, live.Generation, id);
        Assert.NotNull(digests.Indexed);
        Assert.Equal(id, digests.PackageSnapshot);
        var position = await scenario.Store.ActivateAsync(id, None);
        var rebuilt = await replay.RebuildAsync(position, None);
        Assert.Equal(digests, await DigestsAsync(scenario, rebuilt.Generation, id));
        var active = await replay.DescribeCurrentAsync(None);
        Assert.Equal(active.StateDigest, rebuilt.StateDigest);
        Assert.Equal(active.ImpactDigests, rebuilt.ImpactDigests);
        Assert.Equal(new ReplayImpactDigest(id, digests.Legacy, digests.Indexed), Assert.Single(rebuilt.ImpactDigests));
    }

    [Fact]
    public async Task ARepairPinnedBeforeCutoverCannotReadyTheNewGeneration()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateAsync("initial");
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await ImpactProjectionTests.StageLegacyAsync(scenario, id);
        var gate = new GatedBundle(scenario.Bundles, id);
        var publisher = new SnapshotStore(scenario.Db, gate);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var repair = publisher.RepairModelsAsync(deadline.Token);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        try
        {
            Assert.Same(gate.Entered.Task, await Task.WhenAny(gate.Entered.Task, repair).WaitAsync(deadline.Token));
            var live = await replay.DescribeCurrentAsync(None);
            var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
            await replay.SetWritesPausedAsync(true, None);
            await replay.CutoverAsync(rebuilt.Generation, live.ThroughPosition, None);
            await replay.SetWritesPausedAsync(false, None);
            gate.Release.TrySetResult();
            Assert.Equal(0, await repair);
            Assert.Null((await DigestsAsync(scenario, rebuilt.Generation, id)).Indexed);
            var refused = await Assert.ThrowsAsync<WorkspaceException>(() => scenario.Store.ActivateAsync(id, None));
            Assert.Equal("snapshotNotStaged", refused.Code);
            await ImpactProjectionTests.StageLegacyAsync(scenario, id);
            Assert.Equal(1, await publisher.RepairModelsAsync(None));
            Assert.NotNull((await DigestsAsync(scenario, rebuilt.Generation, id)).Indexed);
            await scenario.Store.ActivateAsync(id, None);
        }
        finally
        {
            gate.Release.TrySetResult();
        }
    }

    private static async Task<(string? Indexed, string? Legacy, string? PackageSnapshot)> DigestsAsync(
        Scenario scenario, Guid generation, string snapshot)
    {
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var tx = await connection.BeginTransactionAsync(None);
        var indexed = await ImpactProjectionWriter.ReadDigestAsync(tx, generation, snapshot, None);
        var legacy = await ScalarAsync(tx, """
            SELECT package_sha256 FROM workspace_projection.impact_models WHERE generation = $1 AND snapshot_id = $2
            """, None, generation, snapshot) as string;
        var package = await ImpactModels.ReadPackageAsync(tx, generation, snapshot, None);
        return (indexed, legacy, package is null ? null : ModelPackage.Open(package).Id);
    }

    private sealed class GatedBundle(IBundleObjects inner, string id) : IBundleObjects
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _seen;

        public async Task<Stream> OpenAsync(string key, CancellationToken token)
        {
            if (key == $"manifests/{id}.json" && Interlocked.Exchange(ref _seen, 1) == 0)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(token);
            }
            return await inner.OpenAsync(key, token);
        }

        public Task PutImmutableAsync(string key, Stream content, CancellationToken token) =>
            inner.PutImmutableAsync(key, content, token);
    }

    private static async Task<(ApiFixture Api, string Snapshot)> OpenAsync()
    {
        string? snapshot = null;
        var api = await ApiFixture.OpenAsync("Keycloak", async scenario =>
        {
            snapshot = scenario.Bundles.AddCorpusBundle("confluence");
            await scenario.Store.StageAsync(snapshot, CancellationToken.None);
            await scenario.Store.ActivateAsync(snapshot, CancellationToken.None);
        });
        return (api, snapshot!);
    }

    private static void AssertNoPageText(string body)
    {
        foreach (var line in PageText) Assert.DoesNotContain(line, body);
    }

    [Fact]
    public async Task Unauthenticated_responses_carry_no_cited_text()                       // Q7
    {
        var (api, snapshot) = await OpenAsync();
        await using var _ = api;
        var anonymous = api.CreateClient();
        AssertNoPageText(await anonymous.GetStringAsync("/api/openapi/v1.json"));
        AssertNoPageText(await (await anonymous.PostAsJsonAsync("api/impact/search", new ImpactSearchRequest("expense", null)))
            .Content.ReadAsStringAsync());
        AssertNoPageText(await (await anonymous.PostAsJsonAsync("api/impact/paths",
            new ImpactPathsRequest(snapshot, [new ImpactKey("fixture/policies", P + "ledger")]))).Content.ReadAsStringAsync());
    }

    [Fact]
    public void The_committed_spec_carries_no_cited_text() =>
        AssertNoPageText(OpenApiHost.CommittedSpec().ToJsonString());

    [Fact]
    public async Task A_signed_in_reader_sees_the_lines_of_an_ordinary_document()             // B28, B38
    {
        var (api, snapshot) = await OpenAsync();
        await using var _ = api;
        // ledger exports approval, citing legacy-notes.md. From expense-policy that step is never taken,
        // because approval is already on the path, so the trace starts at the ledger.
        var result = await (await api.ClientWithToken(["ReadKnowledgeGraph"]).PostAsJsonAsync("api/impact/paths",
            new ImpactPathsRequest(snapshot, [new ImpactKey("fixture/policies", P + "ledger")])))
            .Content.ReadFromJsonAsync<ImpactPathsResult>(WorkspaceJson.Options);
        var legacy = result!.Paths.SelectMany(p => p.Steps).SelectMany(s => s.Evidence ?? [])
            .First(e => e.Path == "pages/legacy-notes.md");
        Assert.Null(legacy.Page);
        Assert.Equal(["The old ledger still exports claims nightly."], legacy.Lines);
    }
}
