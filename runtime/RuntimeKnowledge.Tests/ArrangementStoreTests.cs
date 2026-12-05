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
    private static readonly Actor Manager = new("https://issuer.test", "manager");
    private static readonly Actor Manager2 = new("https://issuer.test", "manager2");

    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }
        public override DateTimeOffset GetUtcNow() => Now;
    }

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

    private static ArrangementChanges Changes(Scenario scenario, int expectedVersion, PublishedKey focus) =>
        new(expectedVersion, focus, "both", new ArrangementViewport(0, 0, 1), Positions(scenario, 20));

    private static PublishedKey Spoke(int index) => Scenario.TraversalKey($"s{index}");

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
    public async Task A_manager_shares_an_arrangement_under_a_name_unique_among_shared_ones()  // B16, B19
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        var record = (await store.GetAsync(scenario.Actor, false, shared.Id, None))!;
        Assert.Equal("shared", record.Scope);
        Assert.Equal(Manager, record.CreatedBy);
        Assert.False(record.CanChange);
        Assert.True((await store.GetAsync(Manager2, true, shared.Id, None))!.CanChange);

        var taken = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(Manager2, true, Draft(scenario, "team VIEW", "shared"), None));
        Assert.Equal("arrangementNameTaken", taken.Code);
        var refused = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.CreateAsync(scenario.Actor, false, Draft(scenario, "Reader view", "shared"), None));
        Assert.Equal("arrangementNotAllowed", refused.Code);
        // Personal names are another namespace.
        var personal = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Team view"), None);
        Assert.Equal("personal", (await store.GetAsync(scenario.Actor, false, personal.Id, None))!.Scope);
        Assert.Equal(2L, await EventCount(scenario, ArrangementStore.Saved));
    }

    [Fact]
    public async Task Any_manager_saves_renames_and_deletes_a_shared_arrangement_but_not_a_readers_personal_one()  // B17, B19
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        var changes = Changes(scenario, 1, scenario.Hub);
        var reader = await Assert.ThrowsAsync<WorkspaceException>(() => store.SaveAsync(scenario.Actor, false, shared.Id, changes, None));
        Assert.Equal("arrangementNotAllowed", reader.Code);

        await store.SaveAsync(Manager2, true, shared.Id, changes, None);
        Assert.Equal(Manager2, (await store.GetAsync(Manager, true, shared.Id, None))!.LastSavedBy);
        await store.RenameAsync(Manager2, true, shared.Id, 2, "Release view", None);
        var renamed = (await store.GetAsync(Manager, true, shared.Id, None))!;
        Assert.Equal(("Release view", Manager2, Manager), (renamed.Name, renamed.LastSavedBy, renamed.Owner));
        await store.DeleteAsync(Manager2, true, shared.Id, 3, None);
        Assert.Null(await store.GetAsync(Manager, true, shared.Id, None));
        Assert.Equal(Manager2.Subject, await ScalarAsync<string>(scenario,
            "SELECT actor_subject FROM workspace_journal.events WHERE event_type = $1", ArrangementStore.Deleted));

        var personal = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None);
        foreach (var attempt in new Func<Task>[]
                 {
                     () => store.SaveAsync(Manager, true, personal.Id, changes, None),
                     () => store.RenameAsync(Manager, true, personal.Id, 1, "Mine now", None),
                     () => store.DeleteAsync(Manager, true, personal.Id, 1, None)
                 })
            Assert.Equal("arrangementNotAllowed", (await Assert.ThrowsAsync<WorkspaceException>(attempt)).Code);
        Assert.Equal(1, (await store.GetAsync(scenario.Actor, false, personal.Id, None))!.Version);
    }

    [Fact]
    public async Task Marking_another_default_replaces_the_old_one_which_stays_shared()  // B18, R29, R30
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var a = await store.CreateAsync(Manager, true, Draft(scenario, "A", "shared"), None);
        var b = await store.CreateAsync(Manager2, true, Draft(scenario, "B", "shared"), None);
        await store.MarkDefaultAsync(Manager, true, a.Id, 1, None);
        Assert.True((await store.GetAsync(scenario.Actor, false, a.Id, None))!.IsDefault);

        await store.MarkDefaultAsync(Manager2, true, b.Id, 1, None);
        var first = (await store.GetAsync(scenario.Actor, false, a.Id, None))!;
        var second = (await store.GetAsync(scenario.Actor, false, b.Id, None))!;
        Assert.True(second.IsDefault);
        Assert.False(first.IsDefault);
        Assert.Equal("shared", first.Scope);
        Assert.Equal((1, 1), (first.Version, second.Version));
        Assert.Equal(1L, await DefaultCount(scenario));
        // The old default is cleared first. Neither event is an arrangement's revision, so neither takes its version.
        Assert.Equal("arrangementDefaultMarked arrangementDefaultCleared arrangementDefaultMarked", await DefaultEvents(scenario));
        Assert.Equal(0L, await ScalarAsync<long>(scenario,
            "SELECT count(*) FROM workspace_journal.events WHERE event_type LIKE 'arrangementDefault%' AND aggregate_id IS NOT NULL"));
        Assert.Equal($"{{\"focus\": {Json(scenario.Hub)}, \"version\": 1, \"arrangementId\": \"{a.Id:D}\"}}",
            await ScalarAsync<string>(scenario, "SELECT payload::text FROM workspace_journal.events WHERE event_type = $1",
                ArrangementStore.DefaultCleared));

        // Marking the default again changes nothing.
        await store.MarkDefaultAsync(Manager, true, b.Id, 1, None);
        Assert.Equal("arrangementDefaultMarked arrangementDefaultCleared arrangementDefaultMarked", await DefaultEvents(scenario));
    }

    [Fact]
    public async Task Only_a_manager_marks_or_clears_and_only_a_live_shared_arrangement_at_its_version()  // B18, B19
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        var personal = await store.CreateAsync(Manager, true, Draft(scenario, "Mine"), None);
        store.BeforeLock = () => throw new InvalidOperationException("The lock was reached.");
        foreach (var (attempt, code) in new (Func<Task>, string)[]
                 {
                     (() => store.MarkDefaultAsync(scenario.Actor, false, shared.Id, 1, None), "arrangementNotAllowed"),
                     (() => store.MarkDefaultAsync(Manager, true, Guid.NewGuid(), 1, None), "arrangementNotFound"),
                     (() => store.MarkDefaultAsync(Manager, true, shared.Id, 2, None), "versionConflict"),
                     (() => store.MarkDefaultAsync(Manager, true, personal.Id, 1, None), "invalidArrangement"),
                     (() => store.ClearDefaultAsync(scenario.Actor, false, scenario.Hub, shared.Id, None), "arrangementNotAllowed"),
                     (() => store.ClearDefaultAsync(Manager, true, new PublishedKey(" ", "node", "x"), shared.Id, None), "invalidArrangement"),
                     (() => store.ClearDefaultAsync(Manager, true, scenario.Hub, Guid.Empty, None), "invalidArrangement")
                 })
            Assert.Equal(code, (await Assert.ThrowsAsync<WorkspaceException>(attempt)).Code);
        Assert.Equal(0L, await DefaultCount(scenario));

        // Clearing a focus that has no default changes nothing.
        store.BeforeLock = null;
        await store.ClearDefaultAsync(Manager, true, scenario.Hub, shared.Id, None);
        Assert.Equal("", await DefaultEvents(scenario));
    }

    [Fact]
    public async Task Clearing_the_default_leaves_its_focus_without_one()  // B18
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        await store.MarkDefaultAsync(Manager, true, shared.Id, 1, None);
        await store.ClearDefaultAsync(Manager2, true, scenario.Hub, shared.Id, None);
        var record = (await store.GetAsync(Manager, true, shared.Id, None))!;
        Assert.False(record.IsDefault);
        Assert.Equal(("shared", 1), (record.Scope, record.Version));
        Assert.Equal(0L, await DefaultCount(scenario));
        Assert.Equal("arrangementDefaultMarked arrangementDefaultCleared", await DefaultEvents(scenario));
    }

    [Fact]
    public async Task Clearing_names_the_default_it_saw_so_a_newer_default_stays()  // B18, R34
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var a = await store.CreateAsync(Manager, true, Draft(scenario, "A", "shared"), None);
        var b = await store.CreateAsync(Manager2, true, Draft(scenario, "B", "shared"), None);
        await store.MarkDefaultAsync(Manager, true, a.Id, 1, None);
        // Manager 1 still sees A as the default when manager 2 marks B instead.
        await store.MarkDefaultAsync(Manager2, true, b.Id, 1, None);
        var events = await DefaultEvents(scenario);
        var head = await ScalarAsync<long>(scenario, "SELECT max(position) FROM workspace_journal.events");

        await store.ClearDefaultAsync(Manager, true, scenario.Hub, a.Id, None);
        await store.ClearDefaultAsync(Manager, true, scenario.Hub, Guid.NewGuid(), None);
        await store.ClearDefaultAsync(Manager, true, Spoke(0), b.Id, None);

        Assert.True((await store.GetAsync(Manager, true, b.Id, None))!.IsDefault);
        Assert.False((await store.GetAsync(Manager, true, a.Id, None))!.IsDefault);
        Assert.Equal(events, await DefaultEvents(scenario));
        Assert.Equal(head, await ScalarAsync<long>(scenario, "SELECT max(position) FROM workspace_journal.events"));
    }

    [Fact]
    public async Task A_save_that_moves_a_default_to_another_focus_clears_the_old_default_in_the_same_transaction()  // B18
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        await store.MarkDefaultAsync(Manager, true, shared.Id, 1, None);
        // A save that keeps the focus, and a rename, keep the default.
        await store.SaveAsync(Manager, true, shared.Id, Changes(scenario, 1, scenario.Hub), None);
        await store.RenameAsync(Manager, true, shared.Id, 2, "Release view", None);
        Assert.True((await store.GetAsync(Manager, true, shared.Id, None))!.IsDefault);

        store.BeforeCommit = () => throw new InvalidOperationException("interrupted");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.SaveAsync(Manager, true, shared.Id, Changes(scenario, 3, Spoke(0)), None));
        Assert.True((await store.GetAsync(Manager, true, shared.Id, None))!.IsDefault);
        store.BeforeCommit = null;

        var head = await ScalarAsync<long>(scenario, "SELECT max(position) FROM workspace_journal.events");
        var saved = await store.SaveAsync(Manager2, true, shared.Id, Changes(scenario, 3, Spoke(0)), None);
        Assert.Equal(4, saved.Version);
        Assert.False((await store.GetAsync(Manager, true, shared.Id, None))!.IsDefault);
        Assert.Equal(0L, await DefaultCount(scenario));
        Assert.Equal(1L, await EventCount(scenario, ArrangementStore.DefaultCleared));
        Assert.Equal(1L, await ScalarAsync<long>(scenario, """
            SELECT count(*) FROM workspace_journal.events WHERE event_type = $1 AND position > $2 AND position <= $3
            """, ArrangementStore.DefaultCleared, head, saved.Position));
    }

    [Fact]
    public async Task Deleting_or_replacing_a_default_clears_it_in_the_same_transaction()  // B17, R12
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var deleted = await store.CreateAsync(Manager, true, Draft(scenario, "Deleted", "shared"), None);
        var replaced = await store.CreateAsync(Manager, true, Draft(scenario, "Replaced", "shared") with { Focus = Spoke(0) }, None);
        await store.MarkDefaultAsync(Manager, true, deleted.Id, 1, None);
        await store.MarkDefaultAsync(Manager, true, replaced.Id, 1, None);
        Assert.Equal(2L, await DefaultCount(scenario));

        store.BeforeCommit = () => throw new InvalidOperationException("interrupted");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.CreateAsync(Manager, true, Draft(scenario, "Replaced", "shared", replace: true) with { Focus = Spoke(0) }, None));
        Assert.Equal(2L, await DefaultCount(scenario));
        store.BeforeCommit = null;

        await store.DeleteAsync(Manager2, true, deleted.Id, 1, None);
        Assert.Equal(1L, await DefaultCount(scenario));
        var replacement = await store.CreateAsync(Manager2, true,
            Draft(scenario, "Replaced", "shared", replace: true) with { Focus = Spoke(0) }, None);
        Assert.Equal(0L, await DefaultCount(scenario));
        Assert.False((await store.GetAsync(Manager, true, replacement.Id, None))!.IsDefault);
        Assert.Equal(0L, await EventCount(scenario, ArrangementStore.DefaultCleared));
    }

    [Fact]
    public async Task Marking_or_clearing_sets_changed_at_but_not_the_version()  // B18, R29
    {
        await using var scenario = await Scenario.OpenAsync();
        await scenario.ActivateTraversalAsync("arrangement");
        var start = DateTimeOffset.Parse("2026-12-01T00:00:00Z");
        var clock = new SettableClock { Now = start };
        var store = new ArrangementStore(scenario.Db, clock);
        var a = await store.CreateAsync(Manager, true, Draft(scenario, "A", "shared"), None);
        var b = await store.CreateAsync(Manager, true, Draft(scenario, "B", "shared"), None);

        clock.Now = start.AddHours(1);
        await store.MarkDefaultAsync(Manager, true, a.Id, 1, None);
        Assert.Equal((start.AddHours(1), start), (await ChangedAt(scenario, a.Id), await ChangedAt(scenario, b.Id)));
        clock.Now = start.AddHours(2);
        await store.MarkDefaultAsync(Manager, true, b.Id, 1, None);
        Assert.Equal((start.AddHours(2), start.AddHours(2)), (await ChangedAt(scenario, a.Id), await ChangedAt(scenario, b.Id)));
        clock.Now = start.AddHours(3);
        await store.ClearDefaultAsync(Manager, true, scenario.Hub, b.Id, None);
        Assert.Equal((start.AddHours(2), start.AddHours(3)), (await ChangedAt(scenario, a.Id), await ChangedAt(scenario, b.Id)));

        foreach (var id in new[] { a.Id, b.Id })
        {
            var record = (await store.GetAsync(Manager, true, id, None))!;
            Assert.Equal((1, start), (record.Version, record.SavedAt));
        }
    }

    // R32: a clashing name is refused by the read before the lock, so it computes no fingerprint.
    [Fact]
    public async Task A_create_into_a_taken_name_is_refused_before_any_fingerprint_or_lock()
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None);
        Assert.Equal(2, store.Fingerprints);
        store.BeforeLock = () => throw new InvalidOperationException("The lock was reached.");
        foreach (var attempt in new Func<Task>[]
                 {
                     () => store.CreateAsync(scenario.Actor, false, Draft(scenario, " ordering VIEW"), None),
                     () => store.CreateAsync(Manager2, true, Draft(scenario, "TEAM view", "shared"), None)
                 })
            Assert.Equal("arrangementNameTaken", (await Assert.ThrowsAsync<WorkspaceException>(attempt)).Code);
        Assert.Equal(2, store.Fingerprints);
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

    private static string P(string edge) => "p:" + Scenario.TraversalEdgeKey(edge).StorageKey;

    private static string R(Guid id) => "r:" + id.ToString("D");

    [Fact]
    public async Task Incoming_and_both_fingerprints_read_runtime_relationships_and_count_each_once()  // ADR 0050
    {
        var (scenario, _) = await OpenAsync();
        await using var __ = scenario;
        var contributions = new ContributionStore(scenario.Db);
        var meaning = RelationshipMeaning.Published(Scenario.TraversalType);
        var into = (await contributions.ApplyAsync(scenario.Actor, new CreateRelationship(Spoke(7), Spoke(0), meaning), None)).Id;
        var between = (await contributions.ApplyAsync(scenario.Actor, new CreateRelationship(Spoke(0), Spoke(1), meaning), None)).Id;

        // s0 has the hub's edge and s7's runtime relationship coming in; its outgoing s0-s1 and `between` are left out.
        Assert.Equal(Hash([P("hub-s0"), R(into)]), await FingerprintAsync(scenario, [Spoke(0)], "incoming"));
        Assert.Equal(Hash([P("hub-s1"), P("s0-s1"), R(between)]), await FingerprintAsync(scenario, [Spoke(1)], "incoming"));
        // With s0 and s1 held, s0-s1 and `between` join two held keys and each counts once.
        Assert.Equal(Hash([P("hub-s0"), P("hub-s1"), P("s0-s1"), R(into), R(between)]),
            await FingerprintAsync(scenario, [Spoke(0), Spoke(1)], "both"));
    }

    [Fact]
    public async Task A_runtime_self_loop_counts_once_in_every_direction()  // ADR 0050
    {
        var (scenario, _) = await OpenAsync();
        await using var __ = scenario;
        var loop = (await new ContributionStore(scenario.Db).ApplyAsync(scenario.Actor,
            new CreateRelationship(Spoke(9), Spoke(9), RelationshipMeaning.Published(Scenario.TraversalType)), None)).Id;

        Assert.Equal(Hash([R(loop)]), await FingerprintAsync(scenario, [Spoke(9)], "outgoing"));
        Assert.Equal(Hash([P("hub-s9"), R(loop)]), await FingerprintAsync(scenario, [Spoke(9)], "incoming"));
        Assert.Equal(Hash([P("hub-s9"), R(loop)]), await FingerprintAsync(scenario, [Spoke(9)], "both"));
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

    // Task 18: A is the scenario's reader, B another reader, C a reader with no arrangement of their own.
    private static readonly Actor ReaderC = new("https://issuer.test", "third");

    private sealed record Views(ArrangementStore Store, SettableClock Clock, Guid P1, Guid P2, Guid S1, Guid S2);

    // A has personal P1 (hub); B has personal P2 (hub); a manager shares S1 (hub, the default) and S2 (s0), a minute apart.
    private static async Task<Views> ViewsAsync(Scenario scenario)
    {
        var clock = new SettableClock { Now = new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero) };
        var store = new ArrangementStore(scenario.Db, clock);
        var p1 = await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Ordering view"), None);
        clock.Now = clock.Now.AddMinutes(1);
        var p2 = await store.CreateAsync(Other, false, Draft(scenario, "Billing view"), None);
        clock.Now = clock.Now.AddMinutes(1);
        var s1 = await store.CreateAsync(Manager, true, Draft(scenario, "Hub overview", "shared"), None);
        await store.MarkDefaultAsync(Manager, true, s1.Id, 1, None);
        clock.Now = clock.Now.AddMinutes(1);
        var s2 = await store.CreateAsync(Manager, true, Draft(scenario, "Team spokes", "shared") with { Focus = Spoke(0) }, None);
        return new Views(store, clock, p1.Id, p2.Id, s1.Id, s2.Id);
    }

    private static async Task<Guid[]> ListIdsAsync(ArrangementStore store, Actor viewer, string? q = null,
        PublishedKey? focus = null) =>
        (await store.ListAsync(viewer, q, focus, null, 50, None)).Items.Select(item => item.Id).ToArray();

    [Fact]
    public async Task The_list_shows_the_default_then_the_callers_own_then_other_shared_and_never_another_readers_personal()  // B11, R39
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);

        var page = await views.Store.ListAsync(scenario.Actor, null, null, null, 50, None);
        Assert.Equal([views.S1, views.P1, views.S2], page.Items.Select(item => item.Id));
        Assert.Null(page.NextCursor);
        Assert.DoesNotContain(page.Items, item => item.Id == views.P2);

        var s1 = page.Items[0];
        // The reader has never opened S1, so it is new to them (B29).
        Assert.Equal(("Hub overview", "shared", true, false, true), (s1.Name, s1.Scope, s1.IsDefault, s1.Mine, s1.NewOrChanged));
        Assert.Equal((scenario.Hub, "hub", true), (s1.Focus, s1.FocusLabel, s1.FocusAvailable));
        Assert.Equal(Manager, s1.LastSavedBy);
        var p1 = page.Items[1];
        Assert.Equal(("Ordering view", "personal", false, true, false), (p1.Name, p1.Scope, p1.IsDefault, p1.Mine, p1.NewOrChanged));
        Assert.Equal(scenario.Actor, p1.LastSavedBy);
        Assert.Equal(new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero), p1.SavedAt);
        var s2 = page.Items[2];
        Assert.Equal((Spoke(0), "s0", true, false), (s2.Focus, s2.FocusLabel, s2.FocusAvailable, s2.Mine));

        // Another reader's personal arrangement is hidden from everyone, managers included.
        Assert.Equal([views.S1, views.P2, views.S2], await ListIdsAsync(views.Store, Other));
        Assert.Equal([views.S1, views.S2], await ListIdsAsync(views.Store, Manager));
        Assert.Equal([views.S1, views.S2], await ListIdsAsync(views.Store, ReaderC));
    }

    [Fact]
    public async Task Own_arrangements_list_newest_first_and_other_shared_ones_by_name_ignoring_case()  // R39
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        var alpha = await views.Store.CreateAsync(Manager2, true, Draft(scenario, "alpha shared", "shared") with { Focus = Spoke(1) }, None);
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        var p3 = await views.Store.CreateAsync(scenario.Actor, false, Draft(scenario, "Zebra view") with { Focus = Spoke(2) }, None);

        Assert.Equal([views.S1, p3.Id, views.P1, alpha.Id, views.S2], await ListIdsAsync(views.Store, scenario.Actor));
        // A manager's own shared arrangements are theirs: newest first after the default.
        Assert.Equal([views.S1, views.S2, alpha.Id], await ListIdsAsync(views.Store, Manager));
    }

    [Theory]
    [InlineData("team")]
    [InlineData("  TEAM ")]
    [InlineData("s0")]
    public async Task The_query_matches_the_name_or_the_focus_label_ignoring_case(string q)  // B11
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        Assert.Equal([views.S2], await ListIdsAsync(views.Store, scenario.Actor, q));
        Assert.Equal([views.S1, views.P1, views.S2], await ListIdsAsync(views.Store, scenario.Actor, "   "));
    }

    [Fact]
    public async Task The_list_filters_by_focus_and_falls_back_to_the_identifier_for_an_unpublished_focus()  // B11, B28
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        Assert.Equal([views.S1, views.P1], await ListIdsAsync(views.Store, scenario.Actor, focus: scenario.Hub));
        Assert.Empty(await ListIdsAsync(views.Store, scenario.Actor, focus: Spoke(7)));

        var ghost = Scenario.TraversalKey("ghost");
        var draft = Draft(scenario, "Ghost view");
        var saved = await views.Store.CreateAsync(scenario.Actor, false,
            draft with { Focus = ghost, Positions = [.. draft.Positions, new HeldPosition(ghost, -10, 0)] }, None);
        var item = Assert.Single((await views.Store.ListAsync(scenario.Actor, null, ghost, null, 50, None)).Items);
        Assert.Equal((saved.Id, ghost.Identifier, false), (item.Id, item.FocusLabel, item.FocusAvailable));
        Assert.Equal([saved.Id], await ListIdsAsync(views.Store, scenario.Actor, "t#GHOST"));

        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            views.Store.ListAsync(scenario.Actor, null, new PublishedKey(" ", "node", "x"), null, 50, None));
        Assert.Equal("invalidArrangement", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task A_list_limit_outside_1_to_100_is_invalid(int limit)
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            store.ListAsync(scenario.Actor, null, null, null, limit, None));
        Assert.Equal("invalidLimit", error.Code);
    }

    [Fact]
    public async Task The_list_pages_with_a_cursor_in_the_same_order()  // B11
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        var seen = new List<Guid>();
        string? cursor = null;
        do
        {
            var page = await views.Store.ListAsync(scenario.Actor, null, null, cursor, 1, None);
            seen.AddRange(page.Items.Select(item => item.Id));
            Assert.Single(page.Items);
            cursor = page.NextCursor;
        } while (cursor is not null);
        Assert.Equal([views.S1, views.P1, views.S2], seen);

        var twoPages = await views.Store.ListAsync(scenario.Actor, null, null, null, 2, None);
        Assert.Equal([views.S1, views.P1], twoPages.Items.Select(item => item.Id));
        var rest = await views.Store.ListAsync(scenario.Actor, null, null, twoPages.NextCursor, 2, None);
        Assert.Equal([views.S2], rest.Items.Select(item => item.Id));
        Assert.Null(rest.NextCursor);

        foreach (var bad in new[] { "", "not-a-cursor", "eyJ2IjoyfQ", new string('a', 2000) })
            Assert.Equal("invalidCursor", (await Assert.ThrowsAsync<WorkspaceException>(() =>
                views.Store.ListAsync(scenario.Actor, null, null, bad, 1, None))).Code);
    }

    [Fact]
    public async Task Opening_an_entity_chooses_the_callers_newest_personal_view_with_its_first_page()  // B13, B28
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);

        var page = await views.Store.OpenForEntityAsync(scenario.Actor, false, scenario.Hub, None);
        Assert.Equal(views.P1, page.Chosen);
        Assert.Equal([views.S1, views.P1], page.Views!.Select(view => view.Id));
        var direct = (await views.Store.OpenAsync(scenario.Actor, false, views.P1, null, None))!;
        Assert.Equal(direct.SnapshotId, page.SnapshotId);
        Assert.Equal(views.P1, page.Arrangement!.Id);
        Assert.True(page.Arrangement.CanChange);
        Assert.Equal(direct.Entities.Select(entity => entity.Key), page.Entities.Select(entity => entity.Key));
        Assert.Equal(200, page.Entities.Count);
        Assert.Equal(direct.Relationships.Select(step => step.Key), page.Relationships.Select(step => step.Key));
        Assert.Equal(direct.Unavailable, page.Unavailable);
        Assert.Equal(direct.NextCursor, page.NextCursor);
        // Later pages continue through the arrangement's own open.
        var next = (await views.Store.OpenAsync(scenario.Actor, false, views.P1, page.NextCursor, None))!;
        Assert.Equal(200, next.Entities.Count);

        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        var p3 = await views.Store.CreateAsync(scenario.Actor, false, Draft(scenario, "Newer view"), None);
        var later = await views.Store.OpenForEntityAsync(scenario.Actor, false, scenario.Hub, None);
        Assert.Equal(p3.Id, later.Chosen);
        Assert.Equal(p3.Id, later.Arrangement!.Id);
        Assert.Equal([views.S1, p3.Id, views.P1], later.Views!.Select(view => view.Id));

        // Saving over P1 makes it the newest again.
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.SaveAsync(scenario.Actor, false, views.P1, Changes(scenario, 1, scenario.Hub), None);
        Assert.Equal(views.P1, (await views.Store.OpenForEntityAsync(scenario.Actor, false, scenario.Hub, None)).Chosen);
    }

    [Fact]
    public async Task Opening_an_entity_without_a_view_of_ones_own_chooses_the_default_and_otherwise_nothing()  // B13, R39
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);

        var c = await views.Store.OpenForEntityAsync(ReaderC, false, scenario.Hub, None);
        Assert.Equal(views.S1, c.Chosen);
        Assert.Equal(views.S1, c.Arrangement!.Id);
        Assert.False(c.Arrangement.CanChange);
        Assert.Equal(scenario.Hub, c.Entities[0].Key);
        Assert.Equal([views.S1], c.Views!.Select(view => view.Id));

        // A manager's own newer shared view is not chosen over the default: only personal views are.
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        var newer = await views.Store.CreateAsync(Manager, true, Draft(scenario, "Newer shared", "shared"), None);
        var manager = await views.Store.OpenForEntityAsync(Manager, true, scenario.Hub, None);
        Assert.Equal(views.S1, manager.Chosen);
        Assert.True(manager.Arrangement!.CanChange);
        Assert.Equal([views.S1, newer.Id], manager.Views!.Select(view => view.Id));

        var none = await views.Store.OpenForEntityAsync(scenario.Actor, false, Spoke(7), None);
        Assert.Null(none.Chosen);
        Assert.Null(none.Arrangement);
        Assert.Empty(none.Views!);
        Assert.Empty(none.Entities);
        Assert.Empty(none.Relationships);
        Assert.Empty(none.Unavailable);
        Assert.Null(none.NextCursor);
        Assert.Equal(c.SnapshotId, none.SnapshotId);

        // s0 has only the shared, non-default S2: it is a view but not chosen.
        var s0 = await views.Store.OpenForEntityAsync(scenario.Actor, false, Spoke(0), None);
        Assert.Null(s0.Chosen);
        Assert.Equal([views.S2], s0.Views!.Select(view => view.Id));

        var error = await Assert.ThrowsAsync<WorkspaceException>(() =>
            views.Store.OpenForEntityAsync(scenario.Actor, false, new PublishedKey("fixture/T", "node", ""), None));
        Assert.Equal("invalidArrangement", error.Code);
    }

    [Fact]
    public async Task Opening_an_entity_lists_at_most_100_views()  // R41
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var draft = new ArrangementDraft("v", "personal", scenario.Hub, "both", new ArrangementViewport(0, 0, 1),
            Positions(scenario, 2));
        for (var index = 0; index < 101; index++)
            await store.CreateAsync(scenario.Actor, false, draft with { Name = $"View {index:000}" }, None);
        var page = await store.OpenForEntityAsync(scenario.Actor, false, scenario.Hub, None);
        Assert.Equal(100, page.Views!.Count);
        Assert.Equal(page.Views[0].Id, page.Chosen);
        var first = await store.ListAsync(scenario.Actor, null, scenario.Hub, null, 100, None);
        Assert.Equal(page.Views.Select(view => view.Id), first.Items.Select(item => item.Id));
        var rest = await store.ListAsync(scenario.Actor, null, scenario.Hub, first.NextCursor, 100, None);
        Assert.Single(rest.Items);
        Assert.Null(rest.NextCursor);
    }

    // ---- Task 28 (B29): new or changed shared views ----

    private static async Task<(Guid Id, bool NewOrChanged)[]> NewOrChangedAsync(ArrangementStore store, Actor viewer) =>
        (await store.ListAsync(viewer, null, null, null, 50, None)).Items.Select(item => (item.Id, item.NewOrChanged)).ToArray();

    private static Task<long> ViewMarks(Scenario scenario, Actor reader) =>
        ScalarAsync<long>(scenario, """
            SELECT count(*) FROM workspace_state.arrangement_views WHERE reader_issuer = $1 AND reader_subject = $2
            """, reader.Issuer, reader.Subject);

    private static async Task<bool> IsNewAsync(ArrangementStore store, Actor viewer, Guid id) =>
        (await NewOrChangedAsync(store, viewer)).Single(item => item.Id == id).NewOrChanged;

    [Fact]
    public async Task A_shared_view_is_new_or_changed_until_the_reader_opens_it_and_again_once_it_is_saved()  // B29
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);

        // Never opened: every shared view is new to every reader, and a personal one never is.
        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, true)], await NewOrChangedAsync(views.Store, scenario.Actor));
        Assert.Equal([(views.S1, true), (views.P2, false), (views.S2, true)], await NewOrChangedAsync(views.Store, Other));

        // Opening S2's first page marks it for this reader only.
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        Assert.NotNull((await views.Store.OpenAsync(scenario.Actor, false, views.S2, null, None))!.Arrangement);
        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, false)], await NewOrChangedAsync(views.Store, scenario.Actor));
        Assert.Equal([(views.S1, true), (views.P2, false), (views.S2, true)], await NewOrChangedAsync(views.Store, Other));

        // Opening a personal view, even one's own, records nothing.
        await views.Store.OpenAsync(scenario.Actor, false, views.P1, null, None);
        await views.Store.OpenAsync(scenario.Actor, false, views.P2, null, None);
        Assert.Equal(1L, await ViewMarks(scenario, scenario.Actor));

        // A manager saves S2 again: it is changed for the reader until they open it again.
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.SaveAsync(Manager, true, views.S2, Changes(scenario, 1, Spoke(0)), None);
        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, true)], await NewOrChangedAsync(views.Store, scenario.Actor));
        await views.Store.OpenAsync(scenario.Actor, false, views.S2, null, None);
        Assert.Equal([(views.S1, true), (views.P1, false), (views.S2, false)], await NewOrChangedAsync(views.Store, scenario.Actor));
        Assert.Equal(1L, await ViewMarks(scenario, scenario.Actor));

        // The reader's own personal view saved again is still never marked.
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.SaveAsync(scenario.Actor, false, views.P1, Changes(scenario, 1, scenario.Hub), None);
        Assert.False((await NewOrChangedAsync(views.Store, scenario.Actor)).Single(item => item.Id == views.P1).NewOrChanged);
    }

    [Fact]
    public async Task Deleting_or_replacing_a_shared_view_removes_every_readers_marks_of_it()  // B29, #352
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        foreach (var reader in new[] { scenario.Actor, Other })
        {
            await views.Store.OpenAsync(reader, false, views.S1, null, None);
            await views.Store.OpenAsync(reader, false, views.S2, null, None);
            Assert.Equal(2L, await ViewMarks(scenario, reader));
        }

        await views.Store.DeleteAsync(Manager, true, views.S2, 1, None);
        Assert.Equal(1L, await ViewMarks(scenario, scenario.Actor));
        Assert.Equal(1L, await ViewMarks(scenario, Other));

        await views.Store.CreateAsync(Manager, true, Draft(scenario, "Hub overview", "shared", replace: true), None);
        Assert.Equal(0L, await ViewMarks(scenario, scenario.Actor));
        Assert.Equal(0L, await ViewMarks(scenario, Other));
    }

    [Fact]
    public async Task A_view_marked_as_the_default_after_the_reader_opened_it_is_new_or_changed()  // B29
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);

        // C has no view of their own, so opening the hub chooses its default, S1, which the views the open returns
        // already show as seen.
        var hub = await views.Store.OpenForEntityAsync(ReaderC, false, scenario.Hub, None);
        Assert.Equal(views.S1, hub.Chosen);
        Assert.Equal([(views.S1, false)], hub.Views!.Select(view => (view.Id, view.NewOrChanged)));
        await views.Store.OpenAsync(ReaderC, false, views.S2, null, None);
        Assert.Equal([(views.S1, false), (views.S2, false)], await NewOrChangedAsync(views.Store, ReaderC));

        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.MarkDefaultAsync(Manager, true, views.S2, 1, None);
        Assert.Equal([(views.S1, false), (views.S2, true)], await NewOrChangedAsync(views.Store, ReaderC));
        var s0 = await views.Store.OpenForEntityAsync(ReaderC, false, Spoke(0), None);
        Assert.Equal(views.S2, s0.Chosen);
        Assert.Equal([(views.S2, false)], s0.Views!.Select(view => (view.Id, view.NewOrChanged)));
        Assert.Equal([(views.S1, false), (views.S2, false)], await NewOrChangedAsync(views.Store, ReaderC));

        // Opening the hub on the reader's own personal view opens nothing shared, so the default stays new to them.
        var own = await views.Store.OpenForEntityAsync(scenario.Actor, false, scenario.Hub, None);
        Assert.Equal(views.P1, own.Chosen);
        Assert.Equal([(views.S1, true), (views.P1, false)], own.Views!.Select(view => (view.Id, view.NewOrChanged)));
        Assert.Equal([(views.S1, true), (views.S2, true), (views.P1, false)], await NewOrChangedAsync(views.Store, scenario.Actor));
    }

    // R65: a write marks the shared arrangements whose changed_at it moves as seen by the writer, and by no one else.
    [Fact]
    public async Task A_managers_own_writes_are_not_new_to_them_but_are_to_readers_who_saw_the_view_before()  // B29, R65
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        var clock = views.Clock;
        var store = views.Store;

        // Creating S1, marking it the default and creating S2 left both seen by the manager who did it.
        Assert.Equal([(views.S1, false), (views.S2, false)], await NewOrChangedAsync(store, Manager));
        Assert.Equal([(views.S1, true), (views.S2, true)], await NewOrChangedAsync(store, Manager2));
        await store.OpenAsync(ReaderC, false, views.S1, null, None);
        await store.OpenAsync(ReaderC, false, views.S2, null, None);

        // A save.
        clock.Now = clock.Now.AddMinutes(1);
        await store.SaveAsync(Manager2, true, views.S2, Changes(scenario, 1, Spoke(0)), None);
        Assert.False(await IsNewAsync(store, Manager2, views.S2));
        Assert.True(await IsNewAsync(store, Manager, views.S2));
        Assert.True(await IsNewAsync(store, ReaderC, views.S2));
        Assert.True(await IsNewAsync(store, Manager2, views.S1));

        // A rename.
        clock.Now = clock.Now.AddMinutes(1);
        await store.RenameAsync(Manager, true, views.S1, 1, "Hub summary", None);
        Assert.False(await IsNewAsync(store, Manager, views.S1));
        Assert.True(await IsNewAsync(store, ReaderC, views.S1));

        // Save as, then marking it the default in place of S1: both defaults' changed_at move, so both are seen by the
        // manager who marked it, and both are changed for the reader who saw them before.
        clock.Now = clock.Now.AddMinutes(1);
        var s3 = (await store.CreateAsync(Manager2, true, Draft(scenario, "Hub detail", "shared"), None)).Id;
        Assert.False(await IsNewAsync(store, Manager2, s3));
        Assert.True(await IsNewAsync(store, ReaderC, s3));
        foreach (var id in new[] { views.S1, views.S2, s3 }) await store.OpenAsync(ReaderC, false, id, null, None);
        clock.Now = clock.Now.AddMinutes(1);
        await store.MarkDefaultAsync(Manager2, true, s3, 1, None);
        Assert.Equal((false, false), (await IsNewAsync(store, Manager2, views.S1), await IsNewAsync(store, Manager2, s3)));
        Assert.Equal((true, true), (await IsNewAsync(store, ReaderC, views.S1), await IsNewAsync(store, ReaderC, s3)));
        Assert.False(await IsNewAsync(store, ReaderC, views.S2));

        // Clearing the default.
        clock.Now = clock.Now.AddMinutes(1);
        await store.ClearDefaultAsync(Manager, true, scenario.Hub, s3, None);
        Assert.False(await IsNewAsync(store, Manager, s3));
        Assert.True(await IsNewAsync(store, Manager2, s3));

        // A replacing save as: the new arrangement is seen by its saver only.
        clock.Now = clock.Now.AddMinutes(1);
        var s4 = (await store.CreateAsync(Manager, true, Draft(scenario, "team SPOKES", "shared", replace: true) with
        {
            Focus = Spoke(0)
        }, None)).Id;
        Assert.False(await IsNewAsync(store, Manager, s4));
        Assert.True(await IsNewAsync(store, Manager2, s4));
        Assert.True(await IsNewAsync(store, ReaderC, s4));

        // A reader's own personal writes record no mark.
        await store.SaveAsync(scenario.Actor, false, views.P1, Changes(scenario, 1, scenario.Hub), None);
        await store.RenameAsync(scenario.Actor, false, views.P1, 2, "Ordering renamed", None);
        await store.CreateAsync(scenario.Actor, false, Draft(scenario, "Another view"), None);
        Assert.Equal(0L, await ViewMarks(scenario, scenario.Actor));
    }

    // #358: the saver's name is the one the latest save, rename included, was made under. A name the store would not
    // show is dropped rather than refusing the save.
    [Fact]
    public async Task Each_save_records_the_name_of_who_made_it_and_a_rebuild_keeps_it()  // B28
    {
        var (scenario, store) = await OpenAsync();
        await using var _ = scenario;
        var shared = await store.CreateAsync(Manager, true, Draft(scenario, "Team view", "shared"), None, "  Mo Manager ");
        Assert.Equal("Mo Manager", (await store.GetAsync(Manager, true, shared.Id, None))!.LastSavedByName);

        await store.SaveAsync(Manager2, true, shared.Id, Changes(scenario, 1, scenario.Hub), None);
        Assert.Null((await store.GetAsync(Manager, true, shared.Id, None))!.LastSavedByName);

        await store.RenameAsync(Manager2, true, shared.Id, 2, "Release view", None, "Max Manager");
        var personal = await store.CreateAsync(scenario.Actor, false, Draft(scenario), None, "Bad\u0007name");
        Assert.Null((await store.GetAsync(scenario.Actor, false, personal.Id, None))!.LastSavedByName);
        var listed = (await store.ListAsync(scenario.Actor, null, null, null, 50, None)).Items;
        Assert.Equal("Max Manager", listed.Single(item => item.Id == shared.Id).LastSavedByName);

        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
        await replay.SetWritesPausedAsync(true, None);
        await replay.CutoverAsync(rebuilt.Generation, rebuilt.ThroughPosition, None);
        await replay.SetWritesPausedAsync(false, None);
        Assert.Equal("Max Manager", (await store.GetAsync(Manager, true, shared.Id, None))!.LastSavedByName);
        Assert.Null((await store.GetAsync(scenario.Actor, false, personal.Id, None))!.LastSavedByName);
    }

    // R61: the view marks live outside the rebuildable projections and changed_at replays from the events' times, so a
    // rebuild leaves every reader's marks as they were.
    [Fact]
    public async Task A_rebuild_leaves_what_is_new_or_changed_for_each_reader_as_it_was()  // B29, R61
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        await views.Store.OpenAsync(scenario.Actor, false, views.S1, null, None);
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.OpenAsync(Other, false, views.S2, null, None);
        views.Clock.Now = views.Clock.Now.AddMinutes(1);
        await views.Store.MarkDefaultAsync(Manager, true, views.S2, 1, None);
        Actor[] readers = [scenario.Actor, Other, ReaderC];
        var before = new List<(Guid, bool)[]>();
        foreach (var reader in readers) before.Add(await NewOrChangedAsync(views.Store, reader));
        Assert.Equal([(views.S1, false), (views.S2, true), (views.P1, false)], before[0]);
        Assert.Equal([(views.S1, true), (views.S2, true), (views.P2, false)], before[1]);

        var replay = new ReplayStore(scenario.Db, scenario.Bundles);
        var live = await replay.DescribeCurrentAsync(None);
        var rebuilt = await replay.RebuildAsync(live.ThroughPosition, None);
        await replay.SetWritesPausedAsync(true, None);
        await replay.CutoverAsync(rebuilt.Generation, rebuilt.ThroughPosition, None);
        await replay.SetWritesPausedAsync(false, None);
        Assert.NotEqual(live.Generation, (await replay.DescribeCurrentAsync(None)).Generation);

        for (var index = 0; index < readers.Length; index++)
            Assert.Equal(before[index], await NewOrChangedAsync(views.Store, readers[index]));
    }

    // Two opens of one view by one reader can race to mark it. The later mark meets the earlier one's row, which its
    // snapshot cannot see; the view still opens and stays marked.
    [Fact]
    public async Task A_view_opened_twice_at_once_by_one_reader_opens_both_times()  // B29
    {
        var (scenario, _) = await OpenAsync();
        await using var _ = scenario;
        var views = await ViewsAsync(scenario);
        var elsewhere = new ArrangementStore(scenario.Db);
        var raced = 0;
        views.Store.BeforeSeen = async () =>
        {
            if (raced++ == 0) Assert.NotNull(await elsewhere.OpenAsync(scenario.Actor, false, views.S1, null, None));
        };

        Assert.NotNull((await views.Store.OpenAsync(scenario.Actor, false, views.S1, null, None))!.Arrangement);
        Assert.Equal(1, raced);
        Assert.Equal(1L, await ViewMarks(scenario, scenario.Actor));
        Assert.False((await NewOrChangedAsync(views.Store, scenario.Actor)).Single(item => item.Id == views.S1).NewOrChanged);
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

    private static Task<long> DefaultCount(Scenario scenario) =>
        ScalarAsync<long>(scenario, "SELECT count(*) FROM workspace_projection.arrangement_defaults");

    private static Task<string> DefaultEvents(Scenario scenario) =>
        ScalarAsync<string>(scenario, """
            SELECT coalesce(string_agg(event_type, ' ' ORDER BY position), '')
              FROM workspace_journal.events WHERE event_type LIKE 'arrangementDefault%'
            """);

    private static async Task<DateTimeOffset> ChangedAt(Scenario scenario, Guid id) =>
        new(await ScalarAsync<DateTime>(scenario,
            "SELECT changed_at FROM workspace_projection.arrangements WHERE arrangement_id = $1", id));

    private static string Json(PublishedKey key) =>
        $"{{\"kind\": \"{key.Kind}\", \"sourceId\": \"{key.SourceId}\", \"identifier\": \"{key.Identifier}\"}}";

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
