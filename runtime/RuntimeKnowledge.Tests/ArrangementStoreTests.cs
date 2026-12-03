using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;

namespace RuntimeKnowledge.Tests;

[Trait("Category", "Database")]
public sealed class ArrangementStoreTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private static readonly Actor Other = new("https://issuer.test", "other");

    private static async Task<(Scenario Scenario, ArrangementStore Store)> OpenAsync()
    {
        var scenario = await Scenario.OpenAsync();
        await scenario.ActivateTraversalAsync("arrangement");
        return (scenario, new ArrangementStore(scenario.Db));
    }

    // The focus hub at (0, 0), then s0, s1, ... at x = index * 10.
    private static IReadOnlyList<HeldPosition> Positions(Scenario scenario, int count, double y = 0) =>
        Enumerable.Range(0, count).Select(index =>
            new HeldPosition(index == 0 ? scenario.Hub : Scenario.TraversalKey($"s{index - 1}"), index * 10, y)).ToArray();

    private static ArrangementDraft Draft(Scenario scenario, string name = "Ordering view", string scope = "personal",
        bool replace = false, string direction = "outgoing", double zoom = 1.25) =>
        new(name, scope, scenario.Hub, direction, new ArrangementViewport(10, 20, zoom), Positions(scenario, 450), replace);

    [Fact]
    public async Task Create_appends_one_event_and_returns_every_position()           // B8
    {
        await using var scenario = await Scenario.OpenAsync();
        var snapshot = await scenario.ActivateTraversalAsync("arrangement");
        var store = new ArrangementStore(scenario.Db);
        var draft = new ArrangementDraft("  Ordering view ", "personal", scenario.Hub, "outgoing",
            new ArrangementViewport(10, 20, 1.25), Positions(scenario, 450));
        var saved = await store.CreateAsync(scenario.Actor, canManage: false, draft, None);
        var record = await store.GetAsync(scenario.Actor, false, saved.Id, None);
        Assert.Equal(1, saved.Version);
        Assert.Equal(1, record!.Version);
        Assert.Equal("Ordering view", record.Name);
        Assert.Equal("personal", record.Scope);
        Assert.Equal(scenario.Actor, record.Owner);
        Assert.Equal(scenario.Actor, record.CreatedBy);
        Assert.Equal(scenario.Actor, record.LastSavedBy);
        Assert.Equal(scenario.Hub, record.Focus);
        Assert.Equal("outgoing", record.Direction);
        Assert.Equal(450, record.Positions.Count);
        Assert.Equal(draft.Positions, record.Positions);
        Assert.Equal(new ArrangementViewport(10, 20, 1.25), record.Viewport);
        Assert.Equal(snapshot, record.SnapshotId);
        Assert.False(record.IsDefault);
        Assert.Matches("^[0-9a-f]{64}$", await FingerprintColumn(scenario, saved.Id));
        Assert.Equal(1L, await EventCount(scenario, ArrangementStore.Saved));
        Assert.Equal(saved.Position, await ScalarAsync<long>(scenario,
            "SELECT position FROM workspace_journal.events WHERE aggregate_id = $1 AND aggregate_revision = 1", saved.Id));
        Assert.True(record.CanChange);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task An_empty_name_is_invalid(string? name)                           // B8
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, name!), None));
        Assert.Equal("invalidArrangement", error.Code);
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task A_name_of_101_characters_is_invalid_but_100_after_trimming_is_kept()  // B8
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, new string('n', 101)), None));
        Assert.Equal("invalidArrangement", error.Code);
        var saved = await store.CreateAsync(scenario.Actor, false, Draft(scenario, " " + new string('n', 100) + " "), None);
        Assert.Equal(new string('n', 100), (await store.GetAsync(scenario.Actor, false, saved.Id, None))!.Name);
    }

    // Postgres refuses NUL in text and jsonb, so a control character must be refused as invalid, not reach the database.
    [Theory]
    [InlineData("Ordering\0view")]
    [InlineData("Ordering\u0001view")]
    [InlineData("Ordering\tview")]
    [InlineData("Ordering\nview")]
    [InlineData("Ordering\u001fview")]
    public async Task A_name_with_a_control_character_is_invalid(string name)
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, name), None));
        Assert.Equal("invalidArrangement", error.Code);
        var saved = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var rename = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(scenario.Actor, false, saved.Id, 1, name, None));
        Assert.Equal("invalidArrangement", rename.Code);
        Assert.Equal(1L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Theory]
    [InlineData("fixture\0source", "node", "x")]
    [InlineData("fixture/source", "no\u0002de", "x")]
    [InlineData("fixture/source", "node", "https://example.test/x\0")]
    [InlineData("fixture/source", "node", "https://example.test/\nx")]
    public async Task A_key_with_a_control_character_is_invalid(string source, string kind, string identifier)
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var good = Draft(scenario);
        var bad = new PublishedKey(source, kind, identifier);
        foreach (var draft in new[]
                 {
                     good with { Positions = [.. good.Positions, new HeldPosition(bad, 1, 1)] },
                     good with { Focus = bad, Positions = [.. good.Positions, new HeldPosition(bad, 1, 1)] }
                 })
        {
            var error = await Assert.ThrowsAsync<WorkspaceException>(() => store.CreateAsync(scenario.Actor, false, draft, None));
            Assert.Equal("invalidArrangement", error.Code);
        }
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Theory]
    [InlineData("sideways", 1.0)]
    [InlineData("outgoing", 0.0)]
    [InlineData("outgoing", -1.0)]
    [InlineData("outgoing", double.NaN)]
    public async Task An_unknown_direction_or_a_zoom_that_is_not_positive_is_invalid(string direction, double zoom)
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, direction: direction, zoom: zoom), None));
        Assert.Equal("invalidArrangement", error.Code);
    }

    [Fact]
    public async Task Positions_must_hold_the_focus_once_each_with_finite_coordinates()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var good = Draft(scenario);
        foreach (var bad in new[]
                 {
                     good with { Positions = good.Positions.Skip(1).ToArray() },
                     good with { Positions = [.. good.Positions, good.Positions[3]] },
                     good with { Positions = [.. good.Positions.Take(10), new HeldPosition(Scenario.TraversalKey("x"), double.PositiveInfinity, 0)] },
                     good with { Positions = [] },
                     good with { Scope = "public" }
                 })
        {
            var error = await Assert.ThrowsAsync<WorkspaceException>(() => store.CreateAsync(scenario.Actor, false, bad, None));
            Assert.Equal("invalidArrangement", error.Code);
        }
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task A_duplicate_personal_name_ignoring_case_is_taken_but_another_owner_may_use_it()  // B8
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, " ORDERING VIEW"), None));
        Assert.Equal("arrangementNameTaken", error.Code);
        var others = await store.CreateAsync(Other, false, Draft(scenario, "ordering view"), None);
        Assert.Equal(Other, (await store.GetAsync(Other, false, others.Id, None))!.Owner);
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task Replacing_a_same_named_arrangement_deletes_it_and_saves_the_new_one()  // B8
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var first = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        var second = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "ordering VIEW", replace: true), None);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Null(await store.GetAsync(scenario.Actor, false, first.Id, None));
        Assert.Equal("ordering VIEW", (await store.GetAsync(scenario.Actor, false, second.Id, None))!.Name);
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
        Assert.Equal(1L, await EventCount(scenario, ArrangementStore.Deleted));
        Assert.Equal(2, await ScalarAsync<int>(scenario,
            "SELECT aggregate_revision FROM workspace_journal.events WHERE event_type = 'arrangementDeleted' AND aggregate_id = $1", first.Id));
    }

    [Fact]
    public async Task A_replacement_that_fails_before_commit_keeps_the_old_arrangement()   // B8
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var first = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        store.BeforeCommit = () => throw new InvalidOperationException("interrupted");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view", replace: true), None));
        Assert.NotNull(await store.GetAsync(scenario.Actor, false, first.Id, None));
        Assert.Equal(1L, await ScalarAsync<long>(scenario, "SELECT count(*) FROM workspace_journal.events WHERE event_type LIKE 'arrangement%'"));
        Assert.Equal(1L, await ScalarAsync<long>(scenario, "SELECT count(*) FROM workspace_projection.arrangements"));
    }

    [Fact]
    public async Task A_shared_arrangement_without_manage_is_not_allowed()              // B16
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, scope: "shared"), None));
        Assert.Equal("arrangementNotAllowed", error.Code);
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.Saved));
        var shared = await store.CreateAsync(scenario.Actor, true, Draft(scenario, scope: "shared"), None);
        Assert.Equal("shared", (await store.GetAsync(Other, false, shared.Id, None))!.Scope);
    }

    [Fact]
    public async Task Saving_the_expected_version_bumps_it_and_replaces_the_positions()  // B9
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var moved = Positions(scenario, 20, y: 5);
        var saved = await store.SaveAsync(scenario.Actor, false, created.Id,
            new ArrangementChanges(1, scenario.Hub, "both", new ArrangementViewport(-3, 4, 0.5), moved), None);
        Assert.Equal(created.Id, saved.Id);
        Assert.Equal(2, saved.Version);
        var record = (await store.GetAsync(scenario.Actor, false, created.Id, None))!;
        Assert.Equal(2, record.Version);
        Assert.Equal(moved, record.Positions);
        Assert.Equal("both", record.Direction);
        Assert.Equal(new ArrangementViewport(-3, 4, 0.5), record.Viewport);
        Assert.Equal("Ordering view", record.Name);
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task A_stale_version_is_a_conflict_and_changes_nothing()                // B9, B20
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var first = Positions(scenario, 20, y: 5);
        await store.SaveAsync(scenario.Actor, false, created.Id,
            new ArrangementChanges(1, scenario.Hub, "outgoing", new ArrangementViewport(0, 0, 1), first), None);
        var before = await FingerprintColumn(scenario, created.Id);
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => store.SaveAsync(scenario.Actor, false, created.Id,
            new ArrangementChanges(1, scenario.Hub, "incoming", new ArrangementViewport(9, 9, 2), Positions(scenario, 3, y: 7)), None));
        Assert.Equal("versionConflict", error.Code);
        var record = (await store.GetAsync(scenario.Actor, false, created.Id, None))!;
        Assert.Equal(2, record.Version);
        Assert.Equal(first, record.Positions);
        Assert.Equal("outgoing", record.Direction);
        Assert.Equal(new ArrangementViewport(0, 0, 1), record.Viewport);
        Assert.Equal(before, await FingerprintColumn(scenario, created.Id));
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task Another_reader_cannot_save_a_personal_arrangement()                // B10
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => store.SaveAsync(Other, true, created.Id,
            new ArrangementChanges(1, scenario.Hub, "outgoing", new ArrangementViewport(0, 0, 1), Positions(scenario, 3)), None));
        Assert.Equal("arrangementNotAllowed", error.Code);
        Assert.Equal(1, (await store.GetAsync(scenario.Actor, false, created.Id, None))!.Version);
        var missing = await Assert.ThrowsAsync<WorkspaceException>(() => store.SaveAsync(scenario.Actor, false, Guid.NewGuid(),
            new ArrangementChanges(1, scenario.Hub, "outgoing", new ArrangementViewport(0, 0, 1), Positions(scenario, 3)), None));
        Assert.Equal("arrangementNotFound", missing.Code);
    }

    [Fact]
    public async Task Any_reader_can_read_a_personal_arrangement_without_changing_it()   // B10, B12
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var record = await store.GetAsync(Other, true, created.Id, None);
        Assert.NotNull(record);
        Assert.Equal(scenario.Actor, record.Owner);
        Assert.Equal(450, record.Positions.Count);
        Assert.False(record.CanChange);
        Assert.Null(await store.GetAsync(Other, false, Guid.NewGuid(), None));
    }

    [Fact]
    public async Task Renaming_keeps_the_id_and_the_content_and_takes_the_version_to_2()  // B10
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var before = (await store.GetAsync(scenario.Actor, false, created.Id, None))!;
        var fingerprint = await FingerprintColumn(scenario, created.Id);
        var renamed = await store.RenameAsync(scenario.Actor, false, created.Id, 1, "  Release view ", None);
        Assert.Equal(created.Id, renamed.Id);
        Assert.Equal(2, renamed.Version);
        var after = (await store.GetAsync(scenario.Actor, false, created.Id, None))!;
        Assert.Equal("Release view", after.Name);
        Assert.Equal(2, after.Version);
        Assert.Equal(before.Positions, after.Positions);
        Assert.Equal(before.Viewport, after.Viewport);
        Assert.Equal(before.Focus, after.Focus);
        Assert.Equal(before.Direction, after.Direction);
        Assert.Equal(before.Scope, after.Scope);
        Assert.Equal(before.Owner, after.Owner);
        Assert.Equal(fingerprint, await FingerprintColumn(scenario, created.Id));
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
        Assert.Equal(renamed.Position, await ScalarAsync<long>(scenario,
            "SELECT position FROM workspace_journal.events WHERE aggregate_id = $1 AND aggregate_revision = 2", created.Id));
        var stale = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(scenario.Actor, false, created.Id, 1, "Stale name", None));
        Assert.Equal("versionConflict", stale.Code);
    }

    [Fact]
    public async Task Renaming_into_a_taken_name_is_refused_but_the_same_name_in_another_case_is_kept()  // B10
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var one = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "One"), None);
        var two = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Two"), None);
        var taken = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(scenario.Actor, false, two.Id, 1, " ONE ", None));
        Assert.Equal("arrangementNameTaken", taken.Code);
        Assert.Equal("Two", (await store.GetAsync(scenario.Actor, false, two.Id, None))!.Name);
        await store.RenameAsync(scenario.Actor, false, one.Id, 1, "ONE", None);
        Assert.Equal("ONE", (await store.GetAsync(scenario.Actor, false, one.Id, None))!.Name);
        var invalid = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(scenario.Actor, false, two.Id, 1, new string('n', 101), None));
        Assert.Equal("invalidArrangement", invalid.Code);
        var notAllowed = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(Other, true, two.Id, 1, "Mine now", None));
        Assert.Equal("arrangementNotAllowed", notAllowed.Code);
        var missing = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.RenameAsync(scenario.Actor, false, Guid.NewGuid(), 1, "Nowhere", None));
        Assert.Equal("arrangementNotFound", missing.Code);
        Assert.Equal(3L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task Deleting_hides_the_arrangement_and_frees_its_name()                 // B10
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        var stale = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.DeleteAsync(scenario.Actor, false, created.Id, 2, None));
        Assert.Equal("versionConflict", stale.Code);
        await store.DeleteAsync(scenario.Actor, false, created.Id, 1, None);
        Assert.Null(await store.GetAsync(scenario.Actor, false, created.Id, None));
        Assert.Equal(1L, await EventCount(scenario, ArrangementStore.Deleted));
        Assert.Equal($"{{\"version\": 2, \"arrangementId\": \"{created.Id:D}\"}}", await ScalarAsync<string>(scenario,
            "SELECT payload::text FROM workspace_journal.events WHERE event_type = 'arrangementDeleted'"));
        Assert.Equal(2, await ScalarAsync<int>(scenario,
            "SELECT version FROM workspace_projection.arrangements WHERE arrangement_id = $1 AND deleted", created.Id));
        var again = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "ordering view"), None);
        Assert.NotEqual(created.Id, again.Id);
        var gone = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.DeleteAsync(scenario.Actor, false, created.Id, 2, None));
        Assert.Equal("arrangementNotFound", gone.Code);
    }

    [Fact]
    public async Task Another_reader_cannot_delete_a_personal_arrangement()               // B10
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => store.DeleteAsync(Other, true, created.Id, 1, None));
        Assert.Equal("arrangementNotAllowed", error.Code);
        Assert.NotNull(await store.GetAsync(scenario.Actor, false, created.Id, None));
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.Deleted));
        var shared = await store.CreateAsync(scenario.Actor, true, Draft(scenario, scope: "shared"), None);
        var unmanaged = await Assert.ThrowsAsync<WorkspaceException>(() => store.DeleteAsync(scenario.Actor, false, shared.Id, 1, None));
        Assert.Equal("arrangementNotAllowed", unmanaged.Code);
        await store.DeleteAsync(Other, true, shared.Id, 1, None);
        Assert.Null(await store.GetAsync(Other, true, shared.Id, None));
    }

    [Fact]
    public async Task Deleting_or_replacing_an_arrangement_removes_its_default_in_the_same_transaction()  // R12
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var deleted = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Deleted"), None);
        var replaced = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Replaced"), None);
        await MarkDefaultByHand(scenario, "focus-a", deleted.Id);
        await MarkDefaultByHand(scenario, "focus-b", replaced.Id);
        Assert.True((await store.GetAsync(scenario.Actor, false, deleted.Id, None))!.IsDefault);

        store.BeforeCommit = () => throw new InvalidOperationException("interrupted");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, "Replaced", replace: true), None));
        Assert.Equal(2L, await DefaultCount(scenario));
        store.BeforeCommit = null;

        await store.DeleteAsync(scenario.Actor, false, deleted.Id, 1, None);
        Assert.Equal(1L, await DefaultCount(scenario));
        await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Replaced", replace: true), None);
        Assert.Equal(0L, await DefaultCount(scenario));
    }

    // R21, R22: the fingerprint is read before the journal head lock, after the cheap refusals.
    [Fact]
    public async Task A_refused_change_is_refused_before_any_fingerprint_or_lock()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        Assert.Equal(1, store.Fingerprints);
        store.BeforeLock = () => throw new InvalidOperationException("The lock was reached.");
        var changes = new ArrangementChanges(1, scenario.Hub, "both", new ArrangementViewport(0, 0, 1), Positions(scenario, 450));

        foreach (var (attempt, code) in new (Func<Task>, string)[]
                 {
                     (() => store.SaveAsync(scenario.Actor, false, created.Id, changes with { ExpectedVersion = 2 }, None), "versionConflict"),
                     (() => store.SaveAsync(Other, false, created.Id, changes, None), "arrangementNotAllowed"),
                     (() => store.SaveAsync(scenario.Actor, false, Guid.NewGuid(), changes, None), "arrangementNotFound"),
                     (() => store.RenameAsync(scenario.Actor, false, created.Id, 2, "New name", None), "versionConflict"),
                     (() => store.RenameAsync(Other, false, created.Id, 1, "New name", None), "arrangementNotAllowed"),
                     (() => store.DeleteAsync(scenario.Actor, false, created.Id, 2, None), "versionConflict"),
                     (() => store.DeleteAsync(Other, false, Guid.NewGuid(), 1, None), "arrangementNotFound")
                 })
            Assert.Equal(code, (await Assert.ThrowsAsync<WorkspaceException>(attempt)).Code);
        Assert.Equal(1, store.Fingerprints);

        // A rename keeps the stored fingerprint, so it computes none.
        store.BeforeLock = null;
        await store.RenameAsync(scenario.Actor, false, created.Id, 1, "New name", None);
        Assert.Equal(1, store.Fingerprints);
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task A_snapshot_activated_between_the_read_and_the_lock_is_the_one_recorded_and_fingerprinted()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var before = await FingerprintAsync(scenario, Keys(Positions(scenario, 450)), "outgoing");
        string? shrunk = null;
        store.BeforeLock = async () =>
        {
            store.BeforeLock = null;
            shrunk = await scenario.ActivateTraversalAsync("arrangement-shrunk");
        };

        var saved = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);

        var after = await FingerprintAsync(scenario, Keys(Positions(scenario, 450)), "outgoing");
        Assert.NotEqual(before, after);
        Assert.Equal(after, await FingerprintColumn(scenario, saved.Id));
        Assert.Equal(shrunk, (await store.GetAsync(scenario.Actor, false, saved.Id, None))!.SnapshotId);
        Assert.Equal(shrunk, await ScalarAsync<string>(scenario,
            "SELECT snapshot_id FROM workspace_journal.events WHERE aggregate_id = $1 AND aggregate_revision = 1", saved.Id));
        Assert.Equal(2, store.Fingerprints);
    }

    [Fact]
    public async Task A_runtime_relationship_added_between_the_read_and_the_lock_is_fingerprinted()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var created = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        store.BeforeLock = async () =>
        {
            store.BeforeLock = null;
            await new ContributionStore(scenario.Db).ApplyAsync(scenario.Actor,
                new CreateRelationship(scenario.Hub, Scenario.TraversalKey("s0"), RelationshipMeaning.Published(Scenario.TraversalType)), None);
        };

        await store.SaveAsync(scenario.Actor, false, created.Id,
            new ArrangementChanges(1, scenario.Hub, "outgoing", new ArrangementViewport(0, 0, 1), Positions(scenario, 450)), None);

        Assert.Equal(await FingerprintAsync(scenario, Keys(Positions(scenario, 450)), "outgoing"),
            await FingerprintColumn(scenario, created.Id));
        Assert.NotEqual(await FingerprintColumn(scenario, created.Id), await ScalarAsync<string>(scenario,
            "SELECT payload->>'fingerprint' FROM workspace_journal.events WHERE aggregate_id = $1 AND aggregate_revision = 1", created.Id));
        Assert.Equal(3, store.Fingerprints);
    }

    [Fact]
    public async Task Only_arrangement_events_between_the_read_and_the_lock_keep_the_fingerprint_read_before_it()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        store.BeforeLock = async () =>
        {
            store.BeforeLock = null;
            await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Another view"), None);
        };

        var saved = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);

        // One fingerprint for each create, and none again under the lock.
        Assert.Equal(2, store.Fingerprints);
        Assert.Equal(await FingerprintAsync(scenario, Keys(Positions(scenario, 450)), "outgoing"), await FingerprintColumn(scenario, saved.Id));
    }

    private static IReadOnlyCollection<PublishedKey> Keys(IReadOnlyList<HeldPosition> positions) =>
        positions.Select(position => position.Key).ToArray();

    [Fact]
    public async Task The_outgoing_fingerprint_covers_only_relationships_leaving_held_keys()  // ADR 0050
    {
        var (scenario, _) = await OpenAsync();
        await using var __ = scenario;
        var leaving = Enumerable.Range(0, 449).Select(i => "p:" + Scenario.TraversalEdgeKey($"hub-s{i}").StorageKey);
        Assert.Equal(Hash(leaving), await FingerprintAsync(scenario, [scenario.Hub], "outgoing"));
        Assert.Equal(Hash(["p:" + Scenario.TraversalEdgeKey("s0-s1").StorageKey]),
            await FingerprintAsync(scenario, [Scenario.TraversalKey("s0")], "outgoing"));
        Assert.Equal(Hash(["p:" + Scenario.TraversalEdgeKey("hub-s1").StorageKey, "p:" + Scenario.TraversalEdgeKey("s0-s1").StorageKey]),
            await FingerprintAsync(scenario, [Scenario.TraversalKey("s1")], "incoming"));
        // s0-s1 touches both held keys and counts once.
        Assert.Equal(Hash(["p:" + Scenario.TraversalEdgeKey("hub-s0").StorageKey, "p:" + Scenario.TraversalEdgeKey("hub-s1").StorageKey,
                "p:" + Scenario.TraversalEdgeKey("s0-s1").StorageKey]),
            await FingerprintAsync(scenario, [Scenario.TraversalKey("s0"), Scenario.TraversalKey("s1")], "both"));
    }

    [Fact]
    public async Task A_runtime_relationship_changes_the_fingerprint_but_an_annotation_does_not()  // ADR 0050
    {
        var (scenario, _) = await OpenAsync();
        await using var __ = scenario;
        var contributions = new ContributionStore(scenario.Db);
        var before = await FingerprintAsync(scenario, [scenario.Hub], "outgoing");
        await contributions.ApplyAsync(scenario.Actor, new CreateAnnotation(scenario.Hub, "businessExplanation", "Hub notes."), None);
        Assert.Equal(before, await FingerprintAsync(scenario, [scenario.Hub], "outgoing"));
        var relationship = await contributions.ApplyAsync(scenario.Actor,
            new CreateRelationship(scenario.Hub, Scenario.TraversalKey("s0"), RelationshipMeaning.Published(Scenario.TraversalType)), None);
        var after = await FingerprintAsync(scenario, [scenario.Hub], "outgoing");
        Assert.NotEqual(before, after);
        var expected = Enumerable.Range(0, 449).Select(i => "p:" + Scenario.TraversalEdgeKey($"hub-s{i}").StorageKey)
            .Append("r:" + relationship.Id.ToString("D"));
        Assert.Equal(Hash(expected), after);
    }

    [Fact]
    public async Task A_runtime_relationship_with_an_unavailable_endpoint_is_left_out()   // ADR 0050, default unavailable-endpoint rule
    {
        var (scenario, _) = await OpenAsync();
        await using var __ = scenario;
        await new ContributionStore(scenario.Db).ApplyAsync(scenario.Actor,
            new CreateRelationship(scenario.Hub, Scenario.TraversalKey("s5"), RelationshipMeaning.Published(Scenario.TraversalType)), None);
        await scenario.ActivateTraversalAsync("arrangement-shrunk");
        var leaving = Enumerable.Range(0, 449).Where(i => i != 5).Select(i => "p:" + Scenario.TraversalEdgeKey($"hub-s{i}").StorageKey);
        Assert.Equal(Hash(leaving), await FingerprintAsync(scenario, [scenario.Hub], "outgoing"));
    }

    [Fact]
    public async Task Saving_an_arrangement_leaves_contribution_history_readable()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        await new ContributionStore(scenario.Db).ApplyAsync(scenario.Actor, new CreateAnnotation(scenario.Hub, "businessExplanation", "Hub notes."), None);
        await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        var history = await new ContributionStore(scenario.Db).HistoryAsync(null, new PageRequest(), None);
        Assert.Single(history.Entries);
    }

    [Fact]
    public async Task The_arrangement_tables_grant_the_workspace_roles_their_privileges()
    {
        await using var scenario = await Scenario.OpenAsync();
        // Arrangements are only ever marked deleted; a default row is removed when it is cleared or its arrangement deleted.
        foreach (var role in new[] { "workspace_api", "workspace_publisher" })
            foreach (var (table, deletes) in new[] { ("workspace_projection.arrangements", false), ("workspace_projection.arrangement_defaults", true) })
                foreach (var privilege in new[] { "SELECT", "INSERT", "UPDATE", "DELETE" })
                    Assert.Equal(privilege != "DELETE" || deletes, await ScalarAsync<bool>(scenario,
                        $"SELECT has_table_privilege('{role}', '{table}', '{privilege}')"));
        foreach (var privilege in new[] { "SELECT", "INSERT", "UPDATE", "DELETE" })
            Assert.True(await ScalarAsync<bool>(scenario,
                $"SELECT has_table_privilege('workspace_api', 'workspace_state.arrangement_views', '{privilege}')"));
        Assert.True(await ScalarAsync<bool>(scenario, "SELECT has_schema_privilege('workspace_api', 'workspace_state', 'USAGE')"));
    }

    private static string Hash(IEnumerable<string> identities) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',
            identities.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)))));

    private static async Task<string> FingerprintAsync(Scenario scenario, IReadOnlyCollection<PublishedKey> keys, string direction)
    {
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var tx = await connection.BeginTransactionAsync(None);
        var state = await WorkspaceSql.ReadStateAsync(tx, None);
        return await ArrangementGraph.FingerprintAsync(tx, state, keys, direction, None);
    }

    private static Task<string> FingerprintColumn(Scenario scenario, Guid id) =>
        ScalarAsync<string>(scenario, "SELECT fingerprint FROM workspace_projection.arrangements WHERE arrangement_id = $1", id);

    // Task 15 adds the default events; until then a default row is planted directly in the live generation.
    private static Task<int> MarkDefaultByHand(Scenario scenario, string focusKey, Guid id) =>
        ScalarAsync<int>(scenario, """
            WITH added AS (
                INSERT INTO workspace_projection.arrangement_defaults (generation, focus_key, arrangement_id)
                SELECT generation, $1, $2 FROM workspace_projection.state WHERE singleton RETURNING 1)
            SELECT count(*)::int FROM added
            """, focusKey, id);

    private static Task<long> DefaultCount(Scenario scenario) =>
        ScalarAsync<long>(scenario, "SELECT count(*) FROM workspace_projection.arrangement_defaults");

    private static Task<long> EventCount(Scenario scenario, string type) =>
        ScalarAsync<long>(scenario, "SELECT count(*) FROM workspace_journal.events WHERE event_type = $1", type);

    private static async Task<T> ScalarAsync<T>(Scenario scenario, string sql, params object[] values)
    {
        await using var connection = await scenario.Db.OpenAsync(None);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values) command.Parameters.AddWithValue(value);
        return (T)(await command.ExecuteScalarAsync(None))!;
    }
}
