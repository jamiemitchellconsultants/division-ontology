using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Store;
using RuntimeKnowledge.Tests.Impact;
using Xunit;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ImpactProjectionTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Theory]
    [InlineData("confluence")]
    [InlineData("meaning")]
    [InlineData("paging")]
    [InlineData("pilot")]
    [InlineData("walkthrough")]
    public async Task ExistingCorpusBundlesPrepareDeterministically(string scenario)
    {
        var objects = new MemoryBundles();
        var id = objects.AddCorpusBundle(scenario);
        var writer = new ImpactProjectionWriter(objects);
        await using var first = Assert.IsType<PreparedImpactProjection>(await writer.PrepareAsync(id, None));
        await using var second = Assert.IsType<PreparedImpactProjection>(await writer.PrepareAsync(id, None));
        Assert.Equal(first.Digest, second.Digest);
    }

    [Fact]
    public async Task ProjectionPreservesOriginalOrderAndIndependentTermMembership()
    {
        await using var scenario = await Scenario.OpenAsync();
        var fixture = Fixture(scenario.Bundles);
        await StageLegacyAsync(scenario, fixture.Snapshot);
        var writer = new ImpactProjectionWriter(scenario.Bundles);
        var first = Assert.IsType<PreparedImpactProjection>(await writer.PrepareAsync(fixture.Snapshot, None));
        var spool = first.SpoolPath;
        await using (first)
        {
            await using var second = Assert.IsType<PreparedImpactProjection>(await writer.PrepareAsync(fixture.Snapshot, None));
            Assert.Equal(first.Digest, second.Digest);
            Assert.Equal(fixture.Revisions, first.SourceRevisions);
            await using var connection = await scenario.Db.OpenAsync(None);
            await using var tx = await connection.BeginTransactionAsync(None);
            var state = await ReadStateAsync(tx, None);
            Assert.True(await writer.PublishAsync(tx, state.Generation, first, None));
            Assert.False(await writer.PublishAsync(tx, state.Generation, second, None));
            Assert.True((long)(await ScalarAsync(tx, """
                SELECT count(*) FROM workspace_projection.impact_projection_rows
                WHERE generation = $1 AND snapshot_id = $2 AND kind = 'lead-node-text'
                """, None, state.Generation, fixture.Snapshot))! > 1L);
            var ready = await ImpactProjectionWriter.ReadDigestAsync(tx, state.Generation, fixture.Snapshot, None);
            Assert.Equal(first.Digest, ready);
            Assert.Equal(514L, await ScalarAsync(tx, """
                SELECT count(*) FROM workspace_projection.impact_projection_rows
                WHERE generation = $1 AND snapshot_id = $2 AND kind = 'term'
                """, None, state.Generation, fixture.Snapshot));
            Assert.Equal(1L, await ScalarAsync(tx, """
                SELECT count(*) FROM workspace_projection.impact_projection_rows
                WHERE generation = $1 AND snapshot_id = $2 AND kind = 'link'
                """, None, state.Generation, fixture.Snapshot));
            Assert.Equal(fixture.Nodes, await ReadKeysAsync(tx, state.Generation, fixture.Snapshot, "node", "ordinal"));
            Assert.Equal(fixture.Nodes.Order(StringComparer.Ordinal),
                await ReadKeysAsync(tx, state.Generation, fixture.Snapshot, "node", "key_order"));
            Assert.Equal(fixture.Assertions, await ReadKeysAsync(tx, state.Generation, fixture.Snapshot, "assertion", "ordinal"));
            await using (var blocks = Command(tx, """
                SELECT octet_length(content)
                FROM workspace_projection.impact_projection_blocks
                WHERE generation = $1 AND snapshot_id = $2 ORDER BY ordinal
                """, state.Generation, fixture.Snapshot))
            await using (var rows = await blocks.ExecuteReaderAsync(None))
            {
                var sizes = new List<int>();
                while (await rows.ReadAsync(None)) sizes.Add(rows.GetInt32(0));
                Assert.Equal([256 * 1024, 256 * 1024, 1], sizes);
            }
            await tx.CommitAsync(None);

            await using var api = await connection.BeginTransactionAsync(None);
            await ExecuteAsync(api, "SET LOCAL ROLE workspace_api", None);
            Assert.Equal(first.Digest, await ImpactProjectionWriter.ReadDigestAsync(api, state.Generation, fixture.Snapshot, None));
            var denied = await Assert.ThrowsAsync<PostgresException>(() =>
                ExecuteAsync(api, "DELETE FROM workspace_projection.impact_projection_blocks", None));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
        Assert.False(Directory.Exists(spool));
    }

    [Fact]
    public async Task MissingAndCorruptInputsAndInterruptedPublishDoNotBecomeReady()
    {
        await using var scenario = await Scenario.OpenAsync();
        var legacy = scenario.Bundles.AddSnapshot("initial");
        var corrupt = Fixture(scenario.Bundles, corrupt: true);
        var fixture = Fixture(scenario.Bundles);
        var writer = new ImpactProjectionWriter(scenario.Bundles);
        Assert.Null(await writer.PrepareAsync(legacy, None));
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => writer.PrepareAsync(corrupt.Snapshot, None));
        Assert.Equal("invalidBundle", error.Code);
        await StageLegacyAsync(scenario, fixture.Snapshot);
        await using var prepared = Assert.IsType<PreparedImpactProjection>(await writer.PrepareAsync(fixture.Snapshot, None));
        await using var connection = await scenario.Db.OpenAsync(None);
        await using (var interrupted = await connection.BeginTransactionAsync(None))
        {
            var state = await ReadStateAsync(interrupted, None);
            await ExecuteAsync(interrupted, """
                CREATE FUNCTION workspace_projection.reject_test_readiness() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION 'fixture rejects readiness';
                END;
                $$;
                CREATE TRIGGER reject_test_readiness BEFORE INSERT
                ON workspace_projection.impact_projection_ready FOR EACH ROW
                EXECUTE FUNCTION workspace_projection.reject_test_readiness()
                """, None);
            var refused = await Assert.ThrowsAsync<PostgresException>(() =>
                writer.PublishAsync(interrupted, state.Generation, prepared, None));
            Assert.Contains("fixture rejects readiness", refused.MessageText);
        }
        await using var check = await connection.BeginTransactionAsync(None);
        var live = await ReadStateAsync(check, None);
        foreach (var snapshot in new[] { legacy, corrupt.Snapshot, fixture.Snapshot })
            Assert.Null(await ImpactProjectionWriter.ReadDigestAsync(check, live.Generation, snapshot, None));
        Assert.Equal(0L, await ScalarAsync(check, "SELECT count(*) FROM workspace_projection.impact_projection_rows", None));
        Assert.Equal(0L, await ScalarAsync(check, "SELECT count(*) FROM workspace_projection.impact_projection_blocks", None));
        Assert.True(await writer.PublishAsync(check, live.Generation, prepared, None));
        await check.CommitAsync(None);
    }

    internal static async Task StageLegacyAsync(Scenario scenario, string id)
    {
        var bundle = await new BundleReader(scenario.Bundles).ReadAsync(id, None);
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var tx = await connection.BeginTransactionAsync(None);
        await SnapshotStore.StageProjectionAsync(tx, await ReadStateAsync(tx, None), bundle, None);
        await tx.CommitAsync(None);
    }

    private static async Task<string[]> ReadKeysAsync(NpgsqlTransaction tx, Guid generation, string snapshot, string kind, string order)
    {
        var orderBy = order == "ordinal" ? "ordinal" : "key_order, ordinal";
        await using var command = Command(tx, """
            SELECT item_key FROM workspace_projection.impact_projection_rows
            WHERE generation = $1 AND snapshot_id = $2 AND kind = $3
            ORDER BY
            """ + " " + orderBy, generation, snapshot, kind);
        await using var rows = await command.ExecuteReaderAsync(None);
        var keys = new List<string>();
        while (await rows.ReadAsync(None)) keys.Add(rows.GetString(0));
        return keys.ToArray();
    }

    private static (string Snapshot, SourceRevision[] Revisions, string[] Nodes, string[] Assertions) Fixture(
        MemoryBundles bundles, bool corrupt = false)
    {
        var (bytes, original) = LargeModel.Bundle(512, 5);
        var manifest = JsonSerializer.Deserialize<BundleManifest>(bytes, WorkspaceJson.Options)!;
        var blobs = new Dictionary<string, byte[]>(original);
        var files = manifest.Files.ToList();
        var inputIndex = files.FindIndex(file => file.Role == "impactInput");
        var evidenceIndex = files.FindIndex(file => file.Role == "graphEvidence");
        var input = JsonNode.Parse(blobs[files[inputIndex].Sha256])!.AsObject();
        var graph = input["sources"]![0]!["graph"]!;
        var nodes = graph["nodes"]!.AsArray();
        foreach (var suffix in new[] { "\uE000", "\U00010000" })
            nodes.Add(new JsonObject
            {
                ["iri"] = LargeModel.Base + suffix,
                ["label"] = suffix == "\uE000" ? new string('z', 1024 * 1024) : "Unicode fixture",
                ["kind"] = "concept"
            });
        const string term = "https://example.test/term#shared";
        foreach (var node in nodes) node!["denotes"] = term;
        input["reviewedLinks"]!.AsArray().Add(new JsonObject
        {
            ["source"] = LargeModel.SourceId, ["local"] = term, ["shared"] = term, ["relation"] = "exact"
        });
        var evidence = Encoding.UTF8.GetBytes(new string(corrupt ? 'b' : 'a', 512 * 1024) + "\n");
        graph["evidence"]![0]!["blobId"] = GitBlob.Sha1Hex(evidence);
        var random = new Random(42);
        var iriBytes = new byte[4 * 1024];
        random.NextBytes(iriBytes);
        var longEvidence = graph["evidence"]![0]!.DeepClone().AsObject();
        longEvidence["iri"] = "https://example.test/evidence/" + Convert.ToHexStringLower(iriBytes);
        graph["evidence"]!.AsArray().Add(longEvidence);
        Replace(evidenceIndex, evidence);
        Replace(inputIndex, JsonSerializer.SerializeToUtf8Bytes(input));
        if (corrupt) blobs[files[evidenceIndex].Sha256] = evidence[..^1];
        var snapshot = bundles.Add(JsonSerializer.SerializeToUtf8Bytes(manifest with { Files = files }, WorkspaceJson.Options), blobs);
        return (snapshot, manifest.Sources.ToArray(), nodes.Select(node => (string)node!["iri"]!).ToArray(),
            graph["assertions"]!.AsArray().Select(assertion => (string)assertion!["iri"]!).ToArray());

        void Replace(int index, byte[] content)
        {
            var digest = Convert.ToHexStringLower(SHA256.HashData(content));
            files[index] = files[index] with { Sha256 = digest, Bytes = content.LongLength };
            blobs[digest] = content;
        }
    }
}
