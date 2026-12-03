using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class ReplayTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task EmptyProjectionReplaysLastPublishedProvenanceAndRemovals()
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateAsync("initial");
        var store = new ContributionStore(s.Db);
        var replay = new ReplayStore(s.Db, s.Bundles);
        var edge = await store.ApplyAsync(s.Actor, new CreateRelationship(s.A, s.B,
            RelationshipMeaning.Custom("uses", "Retained edge.")), None);
        var note = await store.ApplyAsync(s.Actor,
            new CreateAnnotation(s.A, "businessExplanation", "Removed later."), None);
        await store.ApplyAsync(s.Actor, new RemoveContribution(note.Id, note.Version), None);
        var updated = await s.ActivateAsync("changed");
        await s.ActivateAsync("missing");

        var original = await replay.DescribeCurrentAsync(None);
        var rebuilt = await replay.RebuildAsync(original.ThroughPosition, None);
        Assert.NotEqual(original.Generation, rebuilt.Generation);
        Assert.Equal(original.StateDigest, rebuilt.StateDigest);
        await replay.SetWritesPausedAsync(true, None);
        await replay.CutoverAsync(rebuilt.Generation, rebuilt.ThroughPosition, None);
        await replay.SetWritesPausedAsync(false, None);

        Assert.Equal(original.StateDigest, (await replay.DescribeCurrentAsync(None)).StateDigest);
        Assert.DoesNotContain(await s.TraverseAsync(s.A), item => item.RuntimeId == edge.Id);
        Assert.Contains(await s.TraverseAsync(s.A, includeUnavailable: true),
            item => item.RuntimeId == edge.Id && item.LastKnownSnapshotId == updated);
        Assert.True((await store.FindAsync(note.Id, None))!.Removed);
        Assert.Equal(2, (await store.HistoryAsync(note.Id, new PageRequest(), None)).Entries.Count);
        await s.ActivateAsync("returned");
        Assert.Contains(await s.TraverseAsync(s.A), item => item.RuntimeId == edge.Id);
    }

    [Fact]
    public async Task MissingBundleCannotReplaceTheLiveProjection()
    {
        await using var s = await Scenario.OpenAsync();
        var id = await s.ActivateAsync("initial");
        s.Bundles.RemoveManifest(id);
        var replay = new ReplayStore(s.Db, s.Bundles);
        var current = await replay.DescribeCurrentAsync(None);
        var error = await Assert.ThrowsAsync<WorkspaceException>(
            () => replay.RebuildAsync(current.ThroughPosition, None));
        Assert.Equal("invalidBundle", error.Code);
        Assert.Equal(current, await replay.DescribeCurrentAsync(None));
    }

    [Theory]
    [InlineData("UPDATE workspace_journal.events SET schema_version = 2 WHERE position = 1")]
    [InlineData("DELETE FROM workspace_journal.events WHERE position = 1")]
    public async Task InvalidJournalFailsReplayWithoutSwitchingSnapshot(string mutation)
    {
        await using var s = await Scenario.OpenAsync();
        var id = await s.ActivateAsync("initial");
        await using var db = await s.Db.OpenAsync(None);
        await using var command = new NpgsqlCommand(mutation, db);
        await command.ExecuteNonQueryAsync();
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => new ReplayStore(s.Db, s.Bundles).RebuildAsync(1, None));
        Assert.Equal("invalidJournal", error.Code);
        Assert.Equal(id, (await s.InventoryAsync()).SnapshotId);
    }

    [Fact]
    public async Task CutoverRequiresWritePauseAndTheSameJournalHead()
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateAsync("initial");
        var replay = new ReplayStore(s.Db, s.Bundles);
        var current = await replay.DescribeCurrentAsync(None);
        var candidate = await replay.RebuildAsync(current.ThroughPosition, None);
        var live = await Assert.ThrowsAsync<WorkspaceException>(
            () => replay.CutoverAsync(candidate.Generation, current.ThroughPosition, None));
        Assert.Equal("writesNotPaused", live.Code);
        await new ContributionStore(s.Db).ApplyAsync(s.Actor,
            new CreateAnnotation(s.A, "businessExplanation", "Saved after rebuild."), None);
        await replay.SetWritesPausedAsync(true, None);
        var stale = await Assert.ThrowsAsync<WorkspaceException>(
            () => replay.CutoverAsync(candidate.Generation, current.ThroughPosition, None));
        Assert.Equal("rebuildStale", stale.Code);
        Assert.Equal(current.Generation, (await replay.DescribeCurrentAsync(None)).Generation);
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task A_rebuild_reproduces_impact_models()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, CancellationToken.None);
        var position = await scenario.Store.ActivateAsync(id, CancellationToken.None);
        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(CancellationToken.None);
        var rebuilt = await replay.RebuildAsync(position, CancellationToken.None);
        Assert.Equal(live.StateDigest, rebuilt.StateDigest);
        await using var connection = await scenario.Db.OpenAsync(CancellationToken.None);
        await using (var tx = await connection.BeginTransactionAsync())
            Assert.NotNull(await ImpactModels.ReadPackageAsync(tx, rebuilt.Generation, id, CancellationToken.None));

        // The state digest covers the stored model, so a changed package changes it.
        await using (var update = new NpgsqlCommand(
            "UPDATE workspace_projection.impact_models SET package_sha256 = $1 WHERE generation = $2", connection))
        {
            update.Parameters.AddWithValue(new string('0', 64));
            update.Parameters.AddWithValue(live.Generation);
            Assert.Equal(1, await update.ExecuteNonQueryAsync());
        }
        Assert.NotEqual(live.StateDigest, (await replay.DescribeCurrentAsync(CancellationToken.None)).StateDigest);
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task A_rebuild_reproduces_arrangements_row_for_row()                    // ADR 0049, Q7
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(s.Db);
        var first = await store.CreateAsync(s.Actor, false, Draft(s, "Ordering view"), None);
        await store.SaveAsync(s.Actor, false, first.Id, new ArrangementChanges(1, s.Hub, "both",
            new ArrangementViewport(-3, 4, 0.5), Positions(s, 20, y: 5)), None);
        await store.RenameAsync(s.Actor, false, first.Id, 2, "Release view", None);
        await store.DeleteAsync(s.Actor, false, first.Id, 3, None);
        var second = await store.CreateAsync(s.Actor, false, Draft(s, "Release view"), None);
        await store.CreateAsync(s.Actor, false, Draft(s, "release VIEW", replace: true), None);
        await store.CreateAsync(s.Actor, true, Draft(s, "Shared view", scope: "shared"), None);
        Assert.Null(await store.GetAsync(s.Actor, false, second.Id, None));

        var replay = new ReplayStore(s.Db, s.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
        Assert.Equal(live.StateDigest, rebuilt.StateDigest);
        var liveRows = await ArrangementRows(s, live.Generation);
        Assert.Equal(4, liveRows.Count);
        Assert.Equal(liveRows, await ArrangementRows(s, rebuilt.Generation));

        // The digest covers the arrangement and default projections.
        await Execute(s, "UPDATE workspace_projection.arrangements SET zoom = 3 WHERE generation = $1 AND NOT deleted AND scope = 'shared'",
            live.Generation);
        var changed = await replay.DescribeCurrentAsync(None);
        Assert.NotEqual(live.StateDigest, changed.StateDigest);
        await Execute(s, "INSERT INTO workspace_projection.arrangement_defaults VALUES ($1, 'focus', $2)", live.Generation, first.Id);
        Assert.NotEqual(changed.StateDigest, (await replay.DescribeCurrentAsync(None)).StateDigest);
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task A_held_key_with_quotes_and_backslashes_still_digests_and_rebuilds()  // Q7, R15
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(s.Db);
        // Any reader can hold such a key; the digest must not depend on its text being valid bytea input. A control
        // character such as a newline is refused when the arrangement is saved, so the key has only escapes in text.
        var awkward = new PublishedKey("fixture/T", "node", "https://fixture.test/t#a\"b\\nc\\d\\\\x41\\u0000");
        var draft = Draft(s, "Awkward keys") with { Positions = [.. Positions(s, 3), new HeldPosition(awkward, 99, -1)] };
        var saved = await store.CreateAsync(s.Actor, false, draft, None);
        Assert.Contains(awkward, (await store.GetAsync(s.Actor, false, saved.Id, None))!.Positions.Select(p => p.Key));

        var replay = new ReplayStore(s.Db, s.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
        Assert.Equal(live.StateDigest, rebuilt.StateDigest);
        Assert.Equal(await ArrangementRows(s, live.Generation), await ArrangementRows(s, rebuilt.Generation));
    }

    [Theory]
    [Trait("Category", "Database")]
    [InlineData("unknownDelete")]
    [InlineData("renameIntoTakenName")]
    [InlineData("fingerprintNotHex")]
    [InlineData("zoomNotPositive")]
    [InlineData("payloadNotAnArrangement")]
    [InlineData("defaultMarked")]
    [InlineData("ownerFlipped")]
    [InlineData("scopeFlipped")]
    public async Task A_journal_with_an_impossible_arrangement_event_fails_the_rebuild(string mutation)  // ADR 0049, R25
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(s.Db);
        await store.CreateAsync(s.Actor, false, Draft(s, "One"), None);
        var two = await store.CreateAsync(s.Actor, false, Draft(s, "Two"), None);
        // Each mutation appends one event after a valid save of "Two", copying its journal row.
        var payload = mutation switch
        {
            "unknownDelete" => "jsonb_build_object('arrangementId', $2::uuid, 'version', 2)",
            "renameIntoTakenName" => "jsonb_set(jsonb_set(payload, '{name}', '\"ONE\"'), '{version}', '2')",
            "fingerprintNotHex" => "jsonb_set(jsonb_set(payload, '{fingerprint}', '\"not hex\"'), '{version}', '2')",
            "zoomNotPositive" => "jsonb_set(jsonb_set(payload, '{viewport,zoom}', '0'), '{version}', '2')",
            "payloadNotAnArrangement" => "jsonb_build_object('arrangementId', 'not an id', 'version', 2)",
            // A later save may not move the arrangement to another owner or scope (R25).
            "ownerFlipped" => "jsonb_set(jsonb_set(payload, '{owner,subject}', '\"someone-else\"'), '{version}', '2')",
            "scopeFlipped" => "jsonb_set(jsonb_set(payload, '{scope}', '\"shared\"'), '{version}', '2')",
            _ => "jsonb_build_object('focusKey', 'x', 'arrangementId', $2::uuid)"
        };
        var type = mutation switch
        {
            "unknownDelete" => ArrangementStore.Deleted,
            "defaultMarked" => ArrangementStore.DefaultMarked,
            _ => ArrangementStore.Saved
        };
        var aggregate = mutation == "unknownDelete" ? Guid.NewGuid() : two.Id;
        await Execute(s, $"""
            INSERT INTO workspace_journal.events
                (position, event_id, event_type, schema_version, actor_issuer, actor_subject, occurred_at, snapshot_id,
                 aggregate_id, aggregate_revision, payload)
            SELECT workspace_journal.next_position(), gen_random_uuid(), $1, 1, actor_issuer, actor_subject,
                   occurred_at, snapshot_id, $2, 2, {payload}
              FROM workspace_journal.events WHERE aggregate_id = $3 AND aggregate_revision = 1
            """, type, aggregate, two.Id);

        var replay = new ReplayStore(s.Db, s.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => replay.RebuildAsync(live.ThroughPosition, None));
        Assert.Equal("invalidJournal", error.Code);
        Assert.Equal(live, await replay.DescribeCurrentAsync(None));
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task The_digest_covers_every_arrangement_column_but_the_generation()  // R25
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(s.Db);
        var saved = await store.CreateAsync(s.Actor, false, Draft(s, "Ordering view by warehouse"), None);
        var replay = new ReplayStore(s.Db, s.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        Assert.Equal(live.StateDigest, (await replay.RebuildAsync(live.ThroughPosition, None)).StateDigest);

        // Each change to a column the old digest left out, or could not tell apart, changes the digest.
        var digest = (await replay.DescribeCurrentAsync(None)).StateDigest;
        foreach (var change in new[]
                 {
                     "owner_subject = 'someone-else'", "owner_issuer = 'https://elsewhere.test'",
                     "created_by_subject = 'someone-else'", "saved_by_issuer = 'https://elsewhere.test'",
                     "saved_at = saved_at + interval '1 second'", "changed_at = changed_at + interval '1 second'",
                     "snapshot_id = repeat('0', 64)", "name = 'Ordering view', focus_key = focus_key || ' by warehouse'"
                 })
        {
            var current = await replay.DescribeCurrentAsync(None);
            await Execute(s, $"UPDATE workspace_projection.arrangements SET {change} WHERE generation = $1 AND arrangement_id = $2",
                current.Generation, saved.Id);
            var next = (await replay.DescribeCurrentAsync(None)).StateDigest;
            Assert.True(digest != next, $"The digest did not change with {change}");
            digest = next;
        }
    }

    private static IReadOnlyList<HeldPosition> Positions(Scenario scenario, int count, double y = 0) =>
        Enumerable.Range(0, count).Select(index =>
            new HeldPosition(index == 0 ? scenario.Hub : Scenario.TraversalKey($"s{index - 1}"), index * 10, y)).ToArray();

    private static ArrangementDraft Draft(Scenario scenario, string name, string scope = "personal", bool replace = false) =>
        new(name, scope, scenario.Hub, "outgoing", new ArrangementViewport(10, 20, 1.25), Positions(scenario, 450), replace);

    private static async Task<List<string>> ArrangementRows(Scenario scenario, Guid generation)
    {
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var command = new NpgsqlCommand("""
            SELECT (to_jsonb(a) - 'generation')::text FROM workspace_projection.arrangements a
             WHERE generation = $1 ORDER BY arrangement_id
            """, connection);
        command.Parameters.AddWithValue(generation);
        await using var rows = await command.ExecuteReaderAsync(None);
        var result = new List<string>();
        while (await rows.ReadAsync(None)) result.Add(rows.GetString(0));
        return result;
    }

    private static async Task Execute(Scenario scenario, string sql, params object[] values)
    {
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        Assert.Equal(1, await command.ExecuteNonQueryAsync(None));
    }

    [Fact]
    [Trait("Category", "Database")]
    public async Task A_staged_candidate_that_was_never_activated_does_not_block_cutover()
    {
        await using var scenario = await Scenario.OpenAsync();
        var id = scenario.Bundles.AddCorpusBundle("confluence");
        await scenario.Store.StageAsync(id, CancellationToken.None);
        var position = await scenario.Store.ActivateAsync(id, CancellationToken.None);
        var candidate = scenario.Bundles.AddCorpusBundle("confluence", ("fixture/policies", "inputs/999/marker.txt"));
        await scenario.Store.StageAsync(candidate, CancellationToken.None);

        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(CancellationToken.None);
        var rebuilt = await replay.RebuildAsync(position, CancellationToken.None);
        Assert.Equal(live.StateDigest, rebuilt.StateDigest);
    }
}
