using RuntimeKnowledge.Impact.Bundle;
using RuntimeKnowledge.Impact.Model;
using RuntimeKnowledge.Store;
using RuntimeKnowledge.Tests.Impact;
using Xunit;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ImpactModelStorageTests
{
    [Fact]
    public async Task Staging_a_bundle_with_impact_input_stores_one_verified_model()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");           // copies a corpus manifest and its blobs into MemoryBundles
        await scenario.Store.StageAsync(id, CancellationToken.None);
        await using var connection = await scenario.Db.OpenAsync(CancellationToken.None);
        await using var tx = await connection.BeginTransactionAsync();
        var state = await ReadStateAsync(tx, CancellationToken.None);
        var package = await ImpactModels.ReadPackageAsync(tx, state.Generation, id, CancellationToken.None);
        Assert.NotNull(package);
        var model = ImpactModel.Build(ModelPackage.Open(package!));
        Assert.Equal(["fixture/operations", "fixture/policies"], model.Sources.Select(s => s.Id));
    }

    // What a worker from before this feature leaves: the snapshot staged, with no impact model.
    private static async Task DropModelAsync(Scenario scenario, string id)
    {
        await using var connection = await scenario.Db.OpenAsync(CancellationToken.None);
        await using var delete = new Npgsql.NpgsqlCommand("DELETE FROM workspace_projection.impact_models WHERE snapshot_id = $1", connection);
        delete.Parameters.AddWithValue(id);
        Assert.Equal(1, await delete.ExecuteNonQueryAsync());
    }

    private static async Task<string?> ModelDigestAsync(Scenario scenario, string id)
    {
        await using var connection = await scenario.Db.OpenAsync(CancellationToken.None);
        await using var read = new Npgsql.NpgsqlCommand("SELECT package_sha256 FROM workspace_projection.impact_models WHERE snapshot_id = $1", connection);
        read.Parameters.AddWithValue(id);
        return await read.ExecuteScalarAsync() as string;
    }

    [Fact]
    public async Task A_missing_model_is_repaired_by_staging_again_and_by_activation()          // ADR 0036 (PR #220 review 22)
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, CancellationToken.None);
        var digest = await ModelDigestAsync(scenario, id);

        await DropModelAsync(scenario, id);
        await scenario.Store.StageAsync(id, CancellationToken.None);
        Assert.Equal(digest, await ModelDigestAsync(scenario, id));

        await DropModelAsync(scenario, id);
        await scenario.Store.ActivateAsync(id, CancellationToken.None);
        Assert.Equal(digest, await ModelDigestAsync(scenario, id));

        await DropModelAsync(scenario, id);
        await scenario.Store.ActivateAsync(id, CancellationToken.None);   // already active
        Assert.Equal(digest, await ModelDigestAsync(scenario, id));
    }

    [Fact]
    public async Task A_present_model_is_not_rebuilt_when_staged_again()                        // ADR 0036
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, CancellationToken.None);
        await using (var connection = await scenario.Db.OpenAsync(CancellationToken.None))
        await using (var mark = new Npgsql.NpgsqlCommand("UPDATE workspace_projection.impact_models SET package_sha256 = $1 WHERE snapshot_id = $2", connection))
        {
            mark.Parameters.AddWithValue(new string('0', 64));
            mark.Parameters.AddWithValue(id);
            await mark.ExecuteNonQueryAsync();
        }
        await scenario.Store.StageAsync(id, CancellationToken.None);
        await scenario.Store.ActivateAsync(id, CancellationToken.None);
        Assert.Equal(new string('0', 64), await ModelDigestAsync(scenario, id));
    }

    [Fact]
    public async Task The_repair_pass_restores_every_activated_snapshots_model_and_replay_agrees()   // ADR 0036, amended (re-review 22)
    {
        await using var scenario = await Scenario.OpenAsync();
        var older = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(older, CancellationToken.None);
        await scenario.Store.ActivateAsync(older, CancellationToken.None);
        var newer = scenario.Bundles.AddCorpusBundle("confluence", ("fixture/policies", "inputs/999/marker.txt"));
        await scenario.Store.StageAsync(newer, CancellationToken.None);
        var position = await scenario.Store.ActivateAsync(newer, CancellationToken.None);
        var candidate = scenario.Bundles.AddCorpusBundle("confluence", ("fixture/policies", "inputs/998/marker.txt"));
        await scenario.Store.StageAsync(candidate, CancellationToken.None);
        var digests = (await ModelDigestAsync(scenario, older), await ModelDigestAsync(scenario, newer));

        // An old worker left both activated snapshots, and the unactivated candidate, without models.
        foreach (var id in new[] { older, newer, candidate }) await DropModelAsync(scenario, id);
        Assert.Equal(2, await scenario.Store.RepairModelsAsync(CancellationToken.None));
        Assert.Equal(digests, (await ModelDigestAsync(scenario, older), await ModelDigestAsync(scenario, newer)));
        Assert.Null(await ModelDigestAsync(scenario, candidate));
        Assert.Equal(0, await scenario.Store.RepairModelsAsync(CancellationToken.None));

        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        Assert.Equal((await replay.DescribeCurrentAsync(CancellationToken.None)).StateDigest,
            (await replay.RebuildAsync(position, CancellationToken.None)).StateDigest);
    }

    [Fact]
    public async Task A_repair_waits_for_the_journal_head_and_skips_a_generation_paused_while_it_waited()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, CancellationToken.None);
        await scenario.Store.ActivateAsync(id, CancellationToken.None);
        await DropModelAsync(scenario, id);

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var holder = await scenario.Db.OpenAsync(deadline.Token);
        await using (var pause = await holder.BeginTransactionAsync(deadline.Token))
        {
            await LockHeadAsync(pause, deadline.Token);
            await ExecuteAsync(pause, "UPDATE workspace_projection.state SET writes_paused = true WHERE singleton", deadline.Token);
            var repair = scenario.Store.RepairModelsAsync(deadline.Token);
            await using var check = await scenario.Db.OpenAsync(deadline.Token);
            await using var waiting = new Npgsql.NpgsqlCommand("""
                SELECT EXISTS (SELECT FROM pg_stat_activity
                               WHERE datname = current_database() AND wait_event_type = 'Lock')
                """, check);
            while (await waiting.ExecuteScalarAsync(deadline.Token) is not true)
            {
                Assert.False(repair.IsCompleted, "The repair published without waiting for the journal head.");
                await Task.Delay(10, deadline.Token);
            }
            await pause.CommitAsync(deadline.Token);
            Assert.Equal(0, await repair);
        }
        Assert.Null(await ModelDigestAsync(scenario, id));

        await new ReplayStore(scenario.Db, scenario.Bundles).SetWritesPausedAsync(false, CancellationToken.None);
        Assert.Equal(1, await scenario.Store.RepairModelsAsync(CancellationToken.None));
        Assert.NotNull(await ModelDigestAsync(scenario, id));
    }

    [Fact]
    public async Task A_bundle_without_impact_input_stores_no_model()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddSnapshot("initial");                    // existing helper: no impactInput role
        await scenario.Store.StageAsync(id, CancellationToken.None);
        await using var connection = await scenario.Db.OpenAsync(CancellationToken.None);
        await using var tx = await connection.BeginTransactionAsync();
        var state = await ReadStateAsync(tx, CancellationToken.None);
        Assert.Null(await ImpactModels.ReadPackageAsync(tx, state.Generation, id, CancellationToken.None));
    }

    [Fact]
    public void A_package_round_trips_and_is_deterministic()
    {
        var id = CorpusPaths.FirstManifest("confluence", "search");
        var manifest = File.ReadAllBytes(Path.Combine(CorpusPaths.Objects, "manifests", id + ".json"));
        byte[] Blob(string sha) => File.ReadAllBytes(Path.Combine(CorpusPaths.Objects, "blobs", sha));
        var (first, sha1) = ModelPackage.Create(id, manifest, Blob);
        var (second, sha2) = ModelPackage.Create(id, manifest, Blob);
        Assert.Equal(sha1, sha2);
        Assert.Equal(first, second);
        Assert.Equal(id, ModelPackage.Open(first).Id);
    }
}
