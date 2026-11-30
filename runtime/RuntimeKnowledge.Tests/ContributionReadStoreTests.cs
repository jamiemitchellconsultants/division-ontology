using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ContributionReadStoreTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private const int PartBytes = 256 * 1024;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ActivePartsAndCodifyingOwnersMatchTheAuthoritativeRevision(bool legacy)
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateAsync("initial");
        await using var db = await scenario.Db.OpenAsync(None);
        if (legacy)
            await ExecuteAsync(db, "ALTER TABLE workspace_projection.contributions DISABLE TRIGGER project_contribution_reads");

        var writes = new ContributionStore(scenario.Db);
        var note = await writes.ApplyAsync(scenario.Actor,
            new CreateAnnotation(scenario.A, "businessExplanation", new string('é', PartBytes / 2 + 1)), None);
        var relationship = await writes.ApplyAsync(scenario.Actor,
            new CreateRelationship(scenario.A, scenario.B, RelationshipMeaning.Published(Scenario.KeyType)), None);
        await writes.ApplyAsync(scenario.Actor,
            new AssociateCodification(relationship.Id, relationship.Version, scenario.PublishedEdge), None);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(None);

        if (legacy)
        {
            await ExecuteAsync(db, "ALTER TABLE workspace_projection.contributions ENABLE TRIGGER project_contribution_reads");
            await using var backfill = await db.BeginTransactionAsync(None);
            Assert.False(await ContributionReadStore.IsReadyAsync(backfill, live.Generation, None));
            await ScalarAsync(backfill, "SELECT workspace_projection.backfill_contribution_reads($1)", None, live.Generation);
            await ScalarAsync(backfill, "SELECT workspace_projection.backfill_contribution_reads($1)", None, live.Generation);
            await backfill.CommitAsync(None);
        }

        var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
        Assert.Equal(live.StateDigest, rebuilt.StateDigest);
        var noteRecord = (await writes.FindAsync(note.Id, None))!;
        var relationshipRecord = (await writes.FindAsync(relationship.Id, None))!;
        await using (var reads = await db.BeginTransactionAsync(None))
        {
            var digest = await AssertRecordAsync(reads, live.Generation, ContributionCollectionKind.Annotations, scenario.A, noteRecord);
            Assert.Equal(digest, await AssertRecordAsync(reads, rebuilt.Generation, ContributionCollectionKind.Annotations, scenario.A, noteRecord));
            var associationDigest = await AssertRecordAsync(reads, live.Generation, ContributionCollectionKind.Codifications,
                scenario.PublishedEdge, relationshipRecord);
            Assert.Equal(associationDigest, await AssertRecordAsync(reads, rebuilt.Generation, ContributionCollectionKind.Codifications,
                scenario.PublishedEdge, relationshipRecord));
            Assert.True(await ContributionReadStore.IsReadyAsync(reads, live.Generation, None));
            Assert.True(await ContributionReadStore.IsReadyAsync(reads, rebuilt.Generation, None));
        }

        var edit = await writes.ApplyAsync(scenario.Actor, new EditAnnotation(note.Id, note.Version,
            "businessExplanation", "A smaller replacement."), None);
        var revised = (await writes.FindAsync(note.Id, None))!;
        await using (var reads = await db.BeginTransactionAsync(None))
        {
            Assert.Null(await ContributionReadStore.ReadPartAsync(reads, live.Generation, note.Id, note.Version, 0, None));
            await AssertRecordAsync(reads, live.Generation, ContributionCollectionKind.Annotations, scenario.A, revised);
        }
        await writes.ApplyAsync(scenario.Actor, new RemoveContribution(note.Id, edit.Version), None);
        await writes.ApplyAsync(scenario.Actor, new RemoveContribution(relationship.Id, relationshipRecord.Version), None);

        await using var removed = await db.BeginTransactionAsync(None);
        Assert.Null(await ContributionReadStore.ReadPartAsync(removed, live.Generation, note.Id, edit.Version, 0, None));
        Assert.Empty(await ContributionReadStore.ReadDescriptorsAsync(removed, live.Generation,
            ContributionCollectionKind.Annotations, scenario.A, null, None));
        Assert.Empty(await ContributionReadStore.ReadDescriptorsAsync(removed, live.Generation,
            ContributionCollectionKind.Codifications, scenario.PublishedEdge, null, None));
        Assert.True(await ContributionReadStore.IsReadyAsync(removed, live.Generation, None));
    }

    [Fact]
    public async Task AConcurrentEditReplacesWirePartsFromBackfill()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateAsync("initial");
        var writes = new ContributionStore(scenario.Db);
        var note = await writes.ApplyAsync(scenario.Actor, new CreateAnnotation(scenario.A,
            "businessExplanation", "Old text."), None);
        var live = await new ReplayStore(scenario.Db, scenario.Bundles).DescribeCurrentAsync(None);
        await using var db = await scenario.Db.OpenAsync(None);
        await using (var backfill = await db.BeginTransactionAsync(None))
        {
            await ScalarAsync(backfill, "SELECT workspace_projection.backfill_contribution_reads($1)", None, live.Generation);
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var edit = writes.ApplyAsync(scenario.Actor, new EditAnnotation(note.Id, note.Version,
                "businessExplanation", "New text."), deadline.Token);
            await using var check = await scenario.Db.OpenAsync(deadline.Token);
            await using var waiting = new NpgsqlCommand("""
                SELECT EXISTS (SELECT FROM pg_stat_activity
                               WHERE datname = current_database() AND wait_event_type = 'Lock')
                """, check);
            while (await waiting.ExecuteScalarAsync(deadline.Token) is not true)
                await Task.Delay(10, deadline.Token);
            await backfill.CommitAsync(deadline.Token);
            await edit;
        }
        await using var reads = await db.BeginTransactionAsync(None);
        var revised = (await writes.FindAsync(note.Id, None))!;
        Assert.Equal(2, revised.Version);
        await AssertRecordAsync(reads, live.Generation, ContributionCollectionKind.Annotations, scenario.A, revised);
        Assert.Null(await ContributionReadStore.ReadPartAsync(reads, live.Generation, note.Id, note.Version, 0, None));
    }

    [Fact]
    public async Task CodificationReadsIgnoreAProjectionThatNoLongerMatchesTheRelationship()
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateAsync("initial");
        var writes = new ContributionStore(scenario.Db);
        var relationship = await writes.ApplyAsync(scenario.Actor,
            new CreateRelationship(scenario.A, scenario.B, RelationshipMeaning.Published(Scenario.KeyType)), None);
        var associated = await writes.ApplyAsync(scenario.Actor,
            new AssociateCodification(relationship.Id, relationship.Version, scenario.PublishedEdge), None);
        var live = await new ReplayStore(scenario.Db, scenario.Bundles).DescribeCurrentAsync(None);
        await using var db = await scenario.Db.OpenAsync(None);
        await ExecuteAsync(db, "ALTER TABLE workspace_projection.contributions DISABLE TRIGGER project_contribution_reads");
        try
        {
            await ExecuteAsync(db, $"UPDATE workspace_projection.contributions SET revision = revision + 1 WHERE contribution_id = '{relationship.Id}'");
            await using (var stale = await db.BeginTransactionAsync(None))
            {
                Assert.Empty(await ContributionReadStore.ReadDescriptorsAsync(stale, live.Generation,
                    ContributionCollectionKind.Codifications, scenario.PublishedEdge, null, None));
                Assert.False(await ContributionReadStore.IsMemberAsync(stale, live.Generation,
                    ContributionCollectionKind.Codifications, scenario.PublishedEdge, relationship.Id, associated.Version, None));
            }
            await ExecuteAsync(db, $"UPDATE workspace_projection.contributions SET revision = revision - 1, removed = true WHERE contribution_id = '{relationship.Id}'");
            await using var removed = await db.BeginTransactionAsync(None);
            Assert.Empty(await ContributionReadStore.ReadDescriptorsAsync(removed, live.Generation,
                ContributionCollectionKind.Codifications, scenario.PublishedEdge, null, None));
            Assert.False(await ContributionReadStore.IsMemberAsync(removed, live.Generation,
                ContributionCollectionKind.Codifications, scenario.PublishedEdge, relationship.Id, associated.Version, None));
        }
        finally
        {
            await ExecuteAsync(db, "ALTER TABLE workspace_projection.contributions ENABLE TRIGGER project_contribution_reads");
        }
    }

    private static async Task<string> AssertRecordAsync(NpgsqlTransaction tx, Guid generation,
        ContributionCollectionKind kind, PublishedKey owner, RuntimeContribution authoritative)
    {
        var descriptor = Assert.Single(await ContributionReadStore.ReadDescriptorsAsync(tx, generation, kind, owner, null, None));
        Assert.Equal(authoritative.Id, descriptor.Id);
        Assert.Equal(authoritative.Version, descriptor.Revision);
        Assert.Equal(authoritative.Kind, descriptor.Kind);
        Assert.Empty(await ContributionReadStore.ReadDescriptorsAsync(tx, generation, kind, owner, descriptor.Id, None));
        var first = Assert.IsType<ContributionPart>(await ContributionReadStore.ReadPartAsync(tx, generation,
            descriptor.Id, descriptor.Revision, 0, None));
        var parts = new List<ContributionPart> { first };
        for (var ordinal = 1; ordinal < first.PartCount; ordinal++)
            parts.Add(Assert.IsType<ContributionPart>(await ContributionReadStore.ReadPartAsync(tx, generation,
                descriptor.Id, descriptor.Revision, ordinal, None)));
        Assert.Null(await ContributionReadStore.ReadPartAsync(tx, generation, descriptor.Id, descriptor.Revision, parts.Count, None));
        Assert.All(parts.SkipLast(1), part => Assert.Equal(PartBytes, part.Bytes.Length));
        Assert.InRange(parts[^1].Bytes.Length, 1, PartBytes);
        Assert.Equal(Enumerable.Range(0, parts.Count), parts.Select(part => part.Ordinal));
        var wire = parts.SelectMany(part => part.Bytes).ToArray();
        Assert.Equal(descriptor.WireBytes, wire.LongLength);
        Assert.Equal(wire.LongLength, first.TotalBytes);
        Assert.Equal(first.Sha256, Convert.ToHexStringLower(SHA256.HashData(wire)));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(wire), JsonSerializer.SerializeToNode(authoritative, WorkspaceJson.Options)));
        return first.Sha256;
    }

    private static async Task ExecuteAsync(NpgsqlConnection db, string sql)
    {
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync(None);
    }
}
