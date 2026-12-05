using System.Buffers.Text;
using System.Data;
using System.Text.Json;
using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

/// <summary>Saved graph arrangements: journal events carrying the whole arrangement, projected in the same
/// transaction (ADR 0049), with a relationship fingerprint taken at each save (ADR 0050).</summary>
public sealed partial class ArrangementStore(Db db, TimeProvider? clock = null)
{
    public const string Saved = "arrangementSaved";
    public const string Deleted = "arrangementDeleted";
    public const string DefaultMarked = "arrangementDefaultMarked";
    public const string DefaultCleared = "arrangementDefaultCleared";

    // R26: replay re-validates every journalled save against these same rules (RequireRecordable), so once arrangements are
    // released the limits and validators below may only ever be loosened: tightening one would make an accepted journal
    // fail to rebuild. Name uniqueness ignores case through lower(name), which follows the database's LC_CTYPE, so the
    // live and rebuilt databases must share it.
    private const int MaxNameLength = 100;
    private const int MaxPositions = 5000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Test hook, awaited just before commit, to prove a save is atomic.</summary>
    internal Func<Task>? BeforeCommit { get; set; }

    /// <summary>Test hook, awaited after the read before the lock and before the journal head lock is taken.</summary>
    internal Func<Task>? BeforeLock { get; set; }

    /// <summary>Test hook, awaited just after the journal head lock is taken.</summary>
    internal Func<Task>? AfterLock { get; set; }

    /// <summary>Test hook, awaited after an open's read and just before it marks a shared arrangement seen (B29).</summary>
    internal Func<Task>? BeforeSeen { get; set; }

    /// <summary>How many relationship fingerprints this store has computed, for tests.</summary>
    internal int Fingerprints => _fingerprints;
    private int _fingerprints;

    /// <param name="actorName">The display name on the actor's token, if any. One the store would not show is dropped.</param>
    public async Task<ArrangementSaved> CreateAsync(Actor actor, bool canManage, ArrangementDraft draft, CancellationToken token,
        string? actorName = null)
    {
        RequireActor(actor);
        if (draft is null) throw Invalid("Supply the arrangement to save.");
        var name = ValidName(draft.Name);
        if (draft.Scope is not ("personal" or "shared"))
            throw Invalid("An arrangement's scope is personal or shared.");
        ValidContent(draft.Focus, draft.Direction, draft.Viewport, draft.Positions);
        if (draft.Scope == "shared" && !canManage)
            throw NotAllowed("Only a knowledge graph manager can save a shared arrangement.");
        // R32: a clashing name is refused before the lock and the fingerprint; the check under the lock stands.
        var prepared = await PrepareAsync(async (tx, state) =>
        {
            if (!draft.ReplaceExisting &&
                await SameNameAsync(tx, state, draft.Scope, actor, name, forUpdate: false, token) is not null)
                throw CreateNameTaken();
        }, draft.Positions, draft.Direction, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        var head = await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var now = Now();

        if (await SameNameAsync(tx, state, draft.Scope, actor, name, forUpdate: true, token) is { } existing)
        {
            if (!draft.ReplaceExisting) throw CreateNameTaken();
            // Same scope and namespace, so the caller may change it: their own personal one, or a shared one they manage.
            var deleted = new ArrangementDeletedEvent(existing.Id, existing.Version + 1);
            await AppendAsync(tx, Deleted, snapshot, existing.Id, deleted.Version, actor, now, deleted, token);
            await ApplyDeletedAsync(tx, state, deleted.ArrangementId, deleted.Version, now, token);
            await ForgetSeenAsync(tx, deleted.ArrangementId, token);
        }

        var id = Guid.NewGuid();
        var fingerprint = await FingerprintUnderLockAsync(tx, prepared, state, head, draft.Positions, draft.Direction, token);
        var payload = new ArrangementEvent(id, 1, name, draft.Scope, actor, draft.Focus, draft.Direction, draft.Viewport,
            draft.Positions, fingerprint, SaverName(actorName));
        var position = await AppendAsync(tx, Saved, snapshot, id, 1, actor, now, payload, token);
        await ApplySavedAsync(tx, state, id, 1, actor, now, snapshot, payload, token);
        await RecordSeenAsync(tx, state, actor, id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
        return new ArrangementSaved(id, 1, position);
    }

    public async Task<ArrangementSaved> SaveAsync(Actor actor, bool canManage, Guid id, ArrangementChanges changes,
        CancellationToken token, string? actorName = null)
    {
        RequireActor(actor);
        if (changes is null) throw Invalid("Supply the arrangement to save.");
        ValidContent(changes.Focus, changes.Direction, changes.Viewport, changes.Positions);
        var prepared = await PrepareAsync((tx, state) =>
            ReadChangeableAsync(tx, state, actor, canManage, id, changes.ExpectedVersion, forUpdate: false, token),
            changes.Positions, changes.Direction, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        var head = await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var current = await ReadChangeableAsync(tx, state, actor, canManage, id, changes.ExpectedVersion, forUpdate: true, token);

        var version = current.Version + 1;
        var now = Now();
        // B18: an arrangement is the default only for its own focus, so a save that moves it clears that default first.
        if (changes.Focus != current.Focus && await ReadDefaultAsync(tx, state, current.Focus, token) is { } old &&
            old.Id == id)
            await AppendClearedAsync(tx, state, snapshot, actor, now, new ArrangementDefaultEvent(id, current.Version, current.Focus), token);
        var fingerprint = await FingerprintUnderLockAsync(tx, prepared, state, head, changes.Positions, changes.Direction, token);
        var payload = new ArrangementEvent(id, version, current.Name, current.Scope, current.Owner, changes.Focus,
            changes.Direction, changes.Viewport, changes.Positions, fingerprint, SaverName(actorName));
        var position = await AppendAsync(tx, Saved, snapshot, id, version, actor, now, payload, token);
        await ApplySavedAsync(tx, state, id, version, actor, now, snapshot, payload, token);
        await RecordSeenAsync(tx, state, actor, id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
        return new ArrangementSaved(id, version, position);
    }

    /// <summary>Renames an arrangement by re-recording its stored content under the new name (B10). The positions,
    /// viewport and relationship fingerprint are those of the last save.</summary>
    public async Task<ArrangementSaved> RenameAsync(Actor actor, bool canManage, Guid id, int expectedVersion, string name,
        CancellationToken token, string? actorName = null)
    {
        RequireActor(actor);
        var newName = ValidName(name);
        await PrepareAsync((tx, state) =>
            ReadChangeableAsync(tx, state, actor, canManage, id, expectedVersion, forUpdate: false, token), null, null, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var current = await ReadChangeableAsync(tx, state, actor, canManage, id, expectedVersion, forUpdate: true, token);
        if (await SameNameAsync(tx, state, current.Scope, current.Owner, newName, forUpdate: true, token) is { } existing &&
            existing.Id != id)
            throw new WorkspaceException("arrangementNameTaken", "An arrangement with that name already exists. Choose another name.");

        var version = current.Version + 1;
        var now = Now();
        var payload = new ArrangementEvent(id, version, newName, current.Scope, current.Owner, current.Focus,
            current.Direction, current.Viewport, current.Positions, current.Fingerprint, SaverName(actorName));
        var position = await AppendAsync(tx, Saved, snapshot, id, version, actor, now, payload, token);
        await ApplySavedAsync(tx, state, id, version, actor, now, snapshot, payload, token);
        await RecordSeenAsync(tx, state, actor, id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
        return new ArrangementSaved(id, version, position);
    }

    /// <summary>Deletes an arrangement (B10): it is hidden everywhere, its name is freed and any default it was
    /// for is cleared, while the journal keeps its earlier events (ADR 0049).</summary>
    public async Task DeleteAsync(Actor actor, bool canManage, Guid id, int expectedVersion, CancellationToken token)
    {
        RequireActor(actor);
        await PrepareAsync((tx, state) =>
            ReadChangeableAsync(tx, state, actor, canManage, id, expectedVersion, forUpdate: false, token), null, null, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var current = await ReadChangeableAsync(tx, state, actor, canManage, id, expectedVersion, forUpdate: true, token);

        var payload = new ArrangementDeletedEvent(id, current.Version + 1);
        var now = Now();
        await AppendAsync(tx, Deleted, snapshot, id, payload.Version, actor, now, payload, token);
        await ApplyDeletedAsync(tx, state, id, payload.Version, now, token);
        await ForgetSeenAsync(tx, id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
    }

    /// <summary>Marks a shared arrangement as the default for its focus entity (B18), clearing any other default for it
    /// first. Neither event is a revision of the arrangement, so its version is unchanged (R29); marking the default
    /// again changes nothing (R30).</summary>
    public async Task MarkDefaultAsync(Actor actor, bool canManage, Guid id, int expectedVersion, CancellationToken token)
    {
        RequireActor(actor);
        RequireManage(canManage);
        await PrepareAsync((tx, state) => ReadMarkableAsync(tx, state, id, expectedVersion, forUpdate: false, token),
            null, null, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var current = await ReadMarkableAsync(tx, state, id, expectedVersion, forUpdate: true, token);

        var existing = await ReadDefaultAsync(tx, state, current.Focus, token);
        if (existing?.Id == id) return;
        var now = Now();
        if (existing is { } old)
            await AppendClearedAsync(tx, state, snapshot, actor, now, new ArrangementDefaultEvent(old.Id, old.Version, current.Focus), token);
        var marked = new ArrangementDefaultEvent(id, current.Version, current.Focus);
        await AppendAsync(tx, DefaultMarked, snapshot, null, null, actor, now, marked, token);
        await ApplyDefaultMarkedAsync(tx, state, marked, now, token);
        // Clearing the old default moved its changed_at too, so the manager has seen both (R65).
        if (existing is { } replaced) await RecordSeenAsync(tx, state, actor, replaced.Id, token);
        await RecordSeenAsync(tx, state, actor, id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
    }

    /// <summary>Leaves an entity with no default arrangement (B18), when its default is still
    /// <paramref name="arrangementId"/>, the one the caller saw as the default. Marking does not change an arrangement's
    /// version, so this is what keeps a manager from clearing a default another manager marked since (R34). Clearing a
    /// focus that has no default, or whose default is another arrangement, changes nothing (R30).</summary>
    public async Task ClearDefaultAsync(Actor actor, bool canManage, PublishedKey focus, Guid arrangementId,
        CancellationToken token)
    {
        RequireActor(actor);
        RequireManage(canManage);
        if (!ValidKey(focus)) throw Invalid("Choose the entity whose default arrangement to clear.");
        if (arrangementId == Guid.Empty) throw Invalid("Choose the default arrangement to clear.");
        await PrepareAsync(null, null, null, token);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        if (await ReadDefaultAsync(tx, state, focus, token) is not { } current || current.Id != arrangementId) return;
        await AppendClearedAsync(tx, state, snapshot, actor, Now(), new ArrangementDefaultEvent(current.Id, current.Version, focus), token);
        await RecordSeenAsync(tx, state, actor, current.Id, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
    }

    /// <summary>What the read before the lock saw: the projection state, the journal head and, for a save, the fingerprint.</summary>
    private sealed record Prepared(ProjectionState State, long Head, string? Fingerprint);

    /// <summary>
    /// R21, R22: the read before the journal head lock. In one repeatable-read snapshot it refuses a request that paused
    /// writes, a missing snapshot or <paramref name="refuse"/> would refuse (existence, permission and version), and only
    /// then computes the save's relationship fingerprint, so that expensive read neither holds the global lock nor runs for
    /// a refused request. The lock's transaction checks everything again and recomputes the fingerprint if anything it
    /// reads may have changed since (<see cref="FingerprintUnderLockAsync"/>).
    /// </summary>
    private async Task<Prepared> PrepareAsync(Func<NpgsqlTransaction, ProjectionState, Task>? refuse,
        IReadOnlyList<HeldPosition>? positions, string? direction, CancellationToken token)
    {
        Prepared prepared;
        await using (var connection = await db.OpenAsync(token))
        await using (var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token))
        {
            // The first statement fixes the snapshot, so the head, the state and the graph are read as of one moment.
            var head = (long)(await ScalarAsync(tx, "SELECT position FROM workspace_journal.head WHERE singleton", token) ??
                throw new InvalidOperationException("Workspace journal head is missing."));
            var state = await ReadWritableAsync(tx, token);
            state.RequireSnapshot();
            if (refuse is not null) await refuse(tx, state);
            var fingerprint = positions is null ? null : await FingerprintAsync(tx, state, positions, direction!, token);
            await tx.CommitAsync(token);
            prepared = new Prepared(state, head, fingerprint);
        }
        if (BeforeLock is { } hook) await hook();
        return prepared;
    }

    private async Task<long> LockAsync(NpgsqlTransaction tx, CancellationToken token)
    {
        var head = await LockHeadAsync(tx, token);
        if (AfterLock is { } hook) await hook();
        return head;
    }

    /// <summary>
    /// The fingerprint the save records, under the lock. The one read before the lock stands when the projection state is
    /// the same (generation, active snapshot and activation position) and the journal has gained no event but arrangement
    /// events since, as those cannot change a relationship. Otherwise, which is rare, it is computed again here, under the
    /// snapshot the event records.
    /// </summary>
    private async Task<string> FingerprintUnderLockAsync(NpgsqlTransaction tx, Prepared prepared, ProjectionState state,
        long head, IReadOnlyList<HeldPosition> positions, string direction, CancellationToken token)
    {
        if (prepared.Fingerprint is { } fingerprint && prepared.State == state &&
            (prepared.Head == head || await ScalarAsync(tx, """
                SELECT NOT EXISTS (
                    SELECT FROM workspace_journal.events
                     WHERE position > $1 AND event_type NOT IN ($2, $3, $4, $5))
                """, token, prepared.Head, Saved, Deleted, DefaultMarked, DefaultCleared) is true))
            return fingerprint;
        return await FingerprintAsync(tx, state, positions, direction, token);
    }

    private async Task<string> FingerprintAsync(NpgsqlTransaction tx, ProjectionState state,
        IReadOnlyList<HeldPosition> positions, string direction, CancellationToken token)
    {
        Interlocked.Increment(ref _fingerprints);
        return await ArrangementGraph.FingerprintAsync(tx, state, Keys(positions), direction, token);
    }

    /// <summary>Any signed-in reader may read an arrangement by its id (B12). Null when it is unknown or deleted.</summary>
    public async Task<ArrangementRecord?> GetAsync(Actor viewer, bool canManage, Guid id, CancellationToken token)
    {
        RequireActor(viewer);
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        var row = await ReadAsync(tx, state, id, forUpdate: false, token);
        return row is null ? null : await RecordAsync(tx, state, id, row, viewer, canManage, token);
    }

    /// <summary>
    /// Opens an arrangement as a paged saved subgraph (ADR 0050, B14). Without a cursor it returns the first page,
    /// which carries the arrangement and starts with its focus; each page's <c>NextCursor</c> asks for the next.
    /// Null when the arrangement is unknown or deleted. A cursor issued before a new activation or a later version of
    /// the arrangement is refused with <c>staleCursor</c>, and one that is not this store's with <c>invalidCursor</c>.
    /// The first page of a shared arrangement marks it seen by the viewer (B29).
    /// </summary>
    public async Task<ArrangementOpenPage?> OpenAsync(Actor viewer, bool canManage, Guid id, string? cursor,
        CancellationToken token)
    {
        RequireActor(viewer);
        var resume = cursor is null ? null : OpenCursor.Decode(cursor);
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var row = await ReadAsync(tx, state, id, forUpdate: false, token);
        if (row is null) return null;

        var ordered = ArrangementGraph.Order(row.Positions, row.Focus);
        var page = 0;
        if (resume is not null)
        {
            if (resume.Id != id) throw OpenCursor.Invalid();
            if (resume.Snapshot != snapshot || resume.Version != row.Version)
                throw new WorkspaceException("staleCursor",
                    "The published snapshot or the arrangement has changed since this cursor was issued. Open the arrangement again.");
            if (resume.Page < 1 || resume.Page >= PageCount(ordered)) throw OpenCursor.Invalid();
            // The earlier pages hold resume.Page * PageSize keys, so no more than that can be unavailable.
            if (resume.Gone > resume.Page * ArrangementGraph.PageSize) throw OpenCursor.Invalid();
            page = resume.Page;
        }
        var opened = await PageAsync(tx, state, id, row, ordered, page, resume?.Gone ?? 0, viewer, canManage, token);
        if (page == 0)
        {
            await MarkOpenedSeenAsync(tx, state, viewer, id, row, token);
            await tx.CommitAsync(token);
        }
        return opened;
    }

    /// <summary>
    /// B29: opening a shared arrangement's first page marks it seen by the reader, in the open's own repeatable-read
    /// transaction, which the caller then commits for this one write. The mark records the <c>changed_at</c> this read
    /// saw, not the clock, so a change committed after the read but stamped before it still shows as new or changed. A
    /// personal arrangement is never marked. Another open of the same arrangement by the same reader that commits after
    /// this read began makes this write a serialization failure; that open has already marked it, so this one leaves it
    /// and still opens. Any other failure fails the open.
    /// </summary>
    private async Task MarkOpenedSeenAsync(NpgsqlTransaction tx, ProjectionState state, Actor viewer, Guid id,
        StoredArrangement row, CancellationToken token)
    {
        if (row.Scope != "shared") return;
        if (BeforeSeen is { } hook) await hook();
        await tx.SaveAsync("seen", token);
        try
        {
            await RecordSeenAsync(tx, state, viewer, id, token);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.SerializationFailure)
        {
            await tx.RollbackAsync("seen", token);
        }
    }

    /// <summary>Marks a live shared arrangement seen by <paramref name="reader"/> at the <c>changed_at</c> this
    /// transaction sees; a personal or deleted one is left unmarked. An open calls it for what it opened (B29), and each
    /// live write for every arrangement whose <c>changed_at</c> it moved, for the writer only, in the write's own
    /// transaction (R65). Replay never calls it: the marks are not journalled.</summary>
    private static Task<int> RecordSeenAsync(NpgsqlTransaction tx, ProjectionState state, Actor reader, Guid id,
        CancellationToken token) =>
        ExecuteAsync(tx, """
            INSERT INTO workspace_state.arrangement_views (reader_issuer, reader_subject, arrangement_id, seen_at)
            SELECT $2, $3, arrangement_id, changed_at
              FROM workspace_projection.arrangements
             WHERE generation = $1 AND arrangement_id = $4 AND scope = 'shared' AND NOT deleted
            ON CONFLICT (reader_issuer, reader_subject, arrangement_id) DO UPDATE SET seen_at = EXCLUDED.seen_at
            """, token, state.Generation, reader.Issuer, reader.Subject, id);

    /// <summary>Removes every reader's mark of an arrangement a live write deletes, so the table does not keep rows for
    /// arrangements that can never be listed again (#352). Replay never calls it, as for <see cref="RecordSeenAsync"/>.</summary>
    private static Task<int> ForgetSeenAsync(NpgsqlTransaction tx, Guid id, CancellationToken token) =>
        ExecuteAsync(tx, "DELETE FROM workspace_state.arrangement_views WHERE arrangement_id = $1", token, id);

    /// <summary>Page <paramref name="page"/> of a live arrangement opened in <paramref name="ordered"/> order, after
    /// earlier pages with <paramref name="gone"/> unavailable keys. Only the first page carries the arrangement;
    /// <c>NextCursor</c> asks for the next page, if there is one, and carries the running count. The last page reports
    /// the change since the save (B30): with every held key available it recomputes the relationship fingerprint in the
    /// arrangement's direction and compares it with the saved one. An unavailable focus ends the open on page one (B24).</summary>
    private async Task<ArrangementOpenPage> PageAsync(NpgsqlTransaction tx, ProjectionState state, Guid id,
        StoredArrangement row, IReadOnlyList<PublishedKey> ordered, int page, int gone, Actor viewer, bool canManage,
        CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var slice = await ArrangementGraph.SliceAsync(tx, state, ordered, page, token);
        var record = page == 0 ? await RecordAsync(tx, state, id, row, viewer, canManage, token) : null;
        if (slice.FocusUnavailable)
            return new ArrangementOpenPage(snapshot, record, [], [], slice.Unavailable, null,
                Change: new ArrangementChange(true, slice.Unavailable.Count), FocusUnavailable: true);

        gone += slice.Unavailable.Count;
        if (page + 1 < PageCount(ordered))
            return new ArrangementOpenPage(snapshot, record, slice.Entities, slice.Relationships, slice.Unavailable,
                OpenCursor.Encode(new OpenCursor(1, id, row.Version, page + 1, snapshot, gone)));

        // Every save records a fingerprint (the column is NOT NULL), so there is always one to compare with.
        var changed = gone > 0 || await FingerprintAsync(tx, state, row.Positions, row.Direction, token) != row.Fingerprint;
        return new ArrangementOpenPage(snapshot, record, slice.Entities, slice.Relationships, slice.Unavailable, null,
            Change: new ArrangementChange(changed, gone));
    }

    private static int PageCount(IReadOnlyList<PublishedKey> ordered) =>
        (ordered.Count + ArrangementGraph.PageSize - 1) / ArrangementGraph.PageSize;

    private static async Task<ArrangementRecord> RecordAsync(NpgsqlTransaction tx, ProjectionState state, Guid id,
        StoredArrangement row, Actor viewer, bool canManage, CancellationToken token)
    {
        var isDefault = await ScalarAsync(tx, """
            SELECT EXISTS (SELECT FROM workspace_projection.arrangement_defaults WHERE generation = $1 AND arrangement_id = $2)
            """, token, state.Generation, id) is true;
        return new ArrangementRecord(id, row.Version, row.Name, row.Scope, row.Owner, row.Focus, row.Direction, row.Viewport,
            row.Positions, row.SnapshotId, row.CreatedBy, row.SavedBy, row.SavedAt, isDefault, CanChange(row, viewer, canManage),
            row.SavedByName);
    }

    /// <summary>Projects a recorded arrangement event during replay, from its journal row and payload alone. Anything the
    /// live store could not have written, including a broken projection rule, is an invalid journal.</summary>
    /// <remarks>A save or deletion is a revision of its arrangement, so its record carries the aggregate. A default event
    /// carries none (R29) and names the arrangement in its payload.</remarks>
    internal static async Task ApplyRecordedAsync(NpgsqlTransaction tx, ProjectionState state, string type, Guid? aggregate,
        int? revision, Actor actor, DateTimeOffset at, string snapshotId, string payload, CancellationToken token)
    {
        try
        {
            switch (type)
            {
                case Saved or Deleted when aggregate is null || revision is null:
                    throw InvalidJournal("Arrangement event lacks its aggregate.");
                case Saved:
                    var saved = ReadPayload<ArrangementEvent>(payload);
                    RequireIdentity(saved.ArrangementId, saved.Version, aggregate.Value, revision.Value);
                    RequireRecordable(saved);
                    await ApplySavedAsync(tx, state, aggregate.Value, revision.Value, actor, at, snapshotId, saved, token);
                    return;
                case Deleted:
                    var deleted = ReadPayload<ArrangementDeletedEvent>(payload);
                    RequireIdentity(deleted.ArrangementId, deleted.Version, aggregate.Value, revision.Value);
                    await ApplyDeletedAsync(tx, state, aggregate.Value, revision.Value, at, token);
                    return;
                case DefaultMarked or DefaultCleared when aggregate is not null || revision is not null:
                    throw InvalidJournal("Arrangement default event carries an aggregate.");
                case DefaultMarked or DefaultCleared:
                    var change = ReadPayload<ArrangementDefaultEvent>(payload);
                    if (!ValidKey(change.Focus)) throw InvalidJournal("Arrangement default event lacks its focus.");
                    await (type == DefaultMarked
                        ? ApplyDefaultMarkedAsync(tx, state, change, at, token)
                        : ApplyDefaultClearedAsync(tx, state, change, at, token));
                    return;
                default:
                    throw InvalidJournal($"Unknown arrangement event {type}.");
            }
        }
        catch (PostgresException error) when (error.SqlState.StartsWith("22", StringComparison.Ordinal) ||
                                               error.SqlState.StartsWith("23", StringComparison.Ordinal))
        {
            throw InvalidJournal($"Arrangement event {type} breaks a projection rule ({error.SqlState}).");
        }
    }

    private static async Task ApplySavedAsync(NpgsqlTransaction tx, ProjectionState state, Guid id, int version,
        Actor actor, DateTimeOffset at, string snapshotId, ArrangementEvent payload, CancellationToken token)
    {
        RequireIdentity(payload.ArrangementId, payload.Version, id, version);
        if (payload is not { Name: { } name, Scope: { } scope, Owner: { } owner, Focus: { } focus, Direction: { } direction,
                Viewport: { } viewport, Positions: { } positions, Fingerprint: { } fingerprint })
            throw InvalidJournal("Arrangement save lacks its content.");

        var positionsJson = Json(positions);
        if (version == 1)
        {
            if (await ExecuteAsync(tx, """
                    INSERT INTO workspace_projection.arrangements
                        (generation, arrangement_id, version, name, scope, owner_issuer, owner_subject, focus_key, direction,
                         centre_x, centre_y, zoom, positions, snapshot_id, fingerprint, created_by_issuer, created_by_subject,
                         saved_by_issuer, saved_by_subject, saved_by_name, saved_at, changed_at)
                    VALUES ($1, $2, 1, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12::jsonb, $13, $14, $15, $16, $15, $16, $18, $17, $17)
                    ON CONFLICT DO NOTHING
                    """, token, state.Generation, id, name, scope, owner.Issuer, owner.Subject, focus.StorageKey, direction,
                    viewport.CentreX, viewport.CentreY, viewport.Zoom, positionsJson, snapshotId, fingerprint,
                    actor.Issuer, actor.Subject, at, payload.SavedByName) != 1)
                throw InvalidJournal("Arrangement creation repeats an id or a live name.");
            return;
        }
        if (await ExecuteAsync(tx, """
                UPDATE workspace_projection.arrangements
                   SET version = $3, name = $4, focus_key = $8,
                       direction = $9, centre_x = $10, centre_y = $11, zoom = $12, positions = $13::jsonb, snapshot_id = $14,
                       fingerprint = $15, saved_by_issuer = $16, saved_by_subject = $17, saved_at = $18, changed_at = $18,
                       saved_by_name = $19
                 WHERE generation = $1 AND arrangement_id = $2 AND version = $3 - 1 AND NOT deleted
                   AND scope = $5 AND owner_issuer = $6 AND owner_subject = $7
                """, token, state.Generation, id, version, name, scope, owner.Issuer, owner.Subject, focus.StorageKey, direction,
                viewport.CentreX, viewport.CentreY, viewport.Zoom, positionsJson, snapshotId, fingerprint,
                actor.Issuer, actor.Subject, at, payload.SavedByName) != 1)
            // R25: a later save keeps the arrangement's scope and owner; only the first save sets them.
            throw InvalidJournal("Arrangement save does not follow a live arrangement's previous version with the same scope and owner.");
        if (await ScalarAsync(tx, """
                SELECT EXISTS (SELECT FROM workspace_projection.arrangement_defaults
                                WHERE generation = $1 AND arrangement_id = $2 AND focus_key <> $3)
                """, token, state.Generation, id, focus.StorageKey) is true)
            throw InvalidJournal("Arrangement save moves a default arrangement to another focus without clearing the default.");
    }

    // A deleted arrangement keeps its row, marked deleted, and loses any default it was for (R12).
    private static async Task ApplyDeletedAsync(NpgsqlTransaction tx, ProjectionState state, Guid id, int version,
        DateTimeOffset at, CancellationToken token)
    {
        if (await ExecuteAsync(tx, """
                UPDATE workspace_projection.arrangements
                   SET version = $3, deleted = true, changed_at = $4
                 WHERE generation = $1 AND arrangement_id = $2 AND version = $3 - 1 AND NOT deleted
                """, token, state.Generation, id, version, at) != 1)
            throw InvalidJournal("Arrangement deletion does not follow a live arrangement's previous version.");
        await ExecuteAsync(tx, """
            DELETE FROM workspace_projection.arrangement_defaults WHERE generation = $1 AND arrangement_id = $2
            """, token, state.Generation, id);
    }

    // R29: a default is marked only on a live shared arrangement, at its current version and focus, for a focus that has
    // no default. Marking touches changed_at and leaves the version alone.
    private static async Task ApplyDefaultMarkedAsync(NpgsqlTransaction tx, ProjectionState state,
        ArrangementDefaultEvent change, DateTimeOffset at, CancellationToken token)
    {
        if (await TouchAsync(tx, state, change, at, "scope = 'shared'", token) != 1)
            throw InvalidJournal("Arrangement default marks no live shared arrangement at that version and focus.");
        if (await ExecuteAsync(tx, """
                INSERT INTO workspace_projection.arrangement_defaults (generation, focus_key, arrangement_id)
                VALUES ($1, $2, $3)
                ON CONFLICT DO NOTHING
                """, token, state.Generation, change.Focus.StorageKey, change.ArrangementId) != 1)
            throw InvalidJournal("Arrangement default marks a focus that already has a default.");
    }

    // R29: only the focus's current default is cleared, at its arrangement's current version.
    private static async Task ApplyDefaultClearedAsync(NpgsqlTransaction tx, ProjectionState state,
        ArrangementDefaultEvent change, DateTimeOffset at, CancellationToken token)
    {
        if (await ExecuteAsync(tx, """
                DELETE FROM workspace_projection.arrangement_defaults
                 WHERE generation = $1 AND focus_key = $2 AND arrangement_id = $3
                """, token, state.Generation, change.Focus.StorageKey, change.ArrangementId) != 1 ||
            await TouchAsync(tx, state, change, at, "true", token) != 1)
            throw InvalidJournal("Arrangement default clears an arrangement that is not its focus's default at that version.");
    }

    private static Task<int> TouchAsync(NpgsqlTransaction tx, ProjectionState state, ArrangementDefaultEvent change,
        DateTimeOffset at, string condition, CancellationToken token) =>
        ExecuteAsync(tx, $"""
            UPDATE workspace_projection.arrangements SET changed_at = $5
             WHERE generation = $1 AND arrangement_id = $2 AND version = $3 AND focus_key = $4 AND NOT deleted
               AND {condition}
            """, token, state.Generation, change.ArrangementId, change.Version, change.Focus.StorageKey, at);

    private static async Task AppendClearedAsync(NpgsqlTransaction tx, ProjectionState state, string snapshot, Actor actor,
        DateTimeOffset at, ArrangementDefaultEvent change, CancellationToken token)
    {
        await AppendAsync(tx, DefaultCleared, snapshot, null, null, actor, at, change, token);
        await ApplyDefaultClearedAsync(tx, state, change, at, token);
    }

    /// <summary>The focus's default arrangement and its version, if it has one.</summary>
    private static async Task<(Guid Id, int Version)?> ReadDefaultAsync(NpgsqlTransaction tx, ProjectionState state,
        PublishedKey focus, CancellationToken token)
    {
        await using var command = Command(tx, """
            SELECT d.arrangement_id, a.version
              FROM workspace_projection.arrangement_defaults d
              JOIN workspace_projection.arrangements a ON a.generation = d.generation AND a.arrangement_id = d.arrangement_id
             WHERE d.generation = $1 AND d.focus_key = $2
            """, state.Generation, focus.StorageKey);
        await using var row = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, token);
        return await row.ReadAsync(token) ? (row.GetGuid(0), row.GetInt32(1)) : null;
    }

    private static void RequireIdentity(Guid payloadId, int payloadVersion, Guid id, int version)
    {
        if (payloadId != id || payloadVersion != version)
            throw InvalidJournal("Arrangement event payload differs from its record.");
    }

    // A replayed save must hold content the live store would have accepted.
    private static void RequireRecordable(ArrangementEvent payload)
    {
        try
        {
            if (ValidName(payload.Name) != payload.Name || payload.Scope is not ("personal" or "shared"))
                throw InvalidJournal("Arrangement save has a name or scope the store would refuse.");
            ValidContent(payload.Focus, payload.Direction, payload.Viewport, payload.Positions);
            if (payload.SavedByName is { } saverName && SaverName(saverName) != saverName)
                throw InvalidJournal("Arrangement save has a saver name the store would not record.");
        }
        catch (WorkspaceException error) when (error.Code == "invalidArrangement")
        {
            throw InvalidJournal($"Arrangement save holds content the store would refuse: {error.Message}");
        }
    }

    private static T ReadPayload<T>(string payload) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, WorkspaceJson.Options) ??
                throw InvalidJournal("Arrangement event payload is missing.");
        }
        catch (JsonException)
        {
            throw InvalidJournal("Arrangement event payload is malformed.");
        }
    }

    /// <summary>Reads a live arrangement for a change, refusing a missing one, a caller who may not change it, and a
    /// stale version, in that order.</summary>
    private static async Task<StoredArrangement> ReadChangeableAsync(NpgsqlTransaction tx, ProjectionState state, Actor actor,
        bool canManage, Guid id, int expectedVersion, bool forUpdate, CancellationToken token)
    {
        var current = await ReadAsync(tx, state, id, forUpdate, token) ??
            throw new WorkspaceException("arrangementNotFound", "The arrangement was not found.");
        if (!CanChange(current, actor, canManage))
            throw NotAllowed("Only the owner can change a personal arrangement, and only a manager can change a shared one.");
        if (current.Version != expectedVersion)
            throw new WorkspaceException("versionConflict", "The arrangement was saved since you opened it. Reload it before saving.");
        return current;
    }

    /// <summary>Reads a live arrangement to mark as a default, refusing a missing one, a stale version and a personal
    /// one, in that order. The caller has already checked that the actor manages the graph.</summary>
    private static async Task<StoredArrangement> ReadMarkableAsync(NpgsqlTransaction tx, ProjectionState state, Guid id,
        int expectedVersion, bool forUpdate, CancellationToken token)
    {
        var current = await ReadAsync(tx, state, id, forUpdate, token) ??
            throw new WorkspaceException("arrangementNotFound", "The arrangement was not found.");
        if (current.Version != expectedVersion)
            throw new WorkspaceException("versionConflict", "The arrangement was saved since you opened it. Reload it before marking it.");
        if (current.Scope != "shared")
            throw Invalid("Only a shared arrangement can be the default for an entity.");
        return current;
    }

    private sealed record StoredArrangement(int Version, string Name, string Scope, Actor Owner, PublishedKey Focus,
        string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, string SnapshotId,
        Actor CreatedBy, Actor SavedBy, DateTimeOffset SavedAt, string Fingerprint, string? SavedByName);

    private static async Task<StoredArrangement?> ReadAsync(NpgsqlTransaction tx, ProjectionState state, Guid id,
        bool forUpdate, CancellationToken token)
    {
        await using var command = Command(tx, $"""
            SELECT version, name, scope, owner_issuer, owner_subject, focus_key, direction, centre_x, centre_y, zoom,
                   positions::text, snapshot_id, created_by_issuer, created_by_subject, saved_by_issuer, saved_by_subject, saved_at,
                   fingerprint, saved_by_name
              FROM workspace_projection.arrangements
             WHERE generation = $1 AND arrangement_id = $2 AND NOT deleted{(forUpdate ? " FOR UPDATE" : "")}
            """, state.Generation, id);
        await using var row = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, token);
        if (!await row.ReadAsync(token)) return null;
        return new StoredArrangement(row.GetInt32(0), row.GetString(1), row.GetString(2),
            new Actor(row.GetString(3), row.GetString(4)), KeyFromStorage(row.GetString(5)), row.GetString(6),
            new ArrangementViewport(row.GetDouble(7), row.GetDouble(8), row.GetDouble(9)),
            ReadJson<HeldPosition[]>(row.GetString(10)), row.GetString(11),
            new Actor(row.GetString(12), row.GetString(13)), new Actor(row.GetString(14), row.GetString(15)),
            row.GetFieldValue<DateTimeOffset>(16), row.GetString(17), row.IsDBNull(18) ? null : row.GetString(18));
    }

    // The same predicate as the partial unique indexes: one owner's personal names, or all shared names, ignoring case.
    private static async Task<(Guid Id, int Version)?> SameNameAsync(NpgsqlTransaction tx, ProjectionState state, string scope,
        Actor owner, string name, bool forUpdate, CancellationToken token)
    {
        await using var command = Command(tx, $"""
            SELECT arrangement_id, version FROM workspace_projection.arrangements
             WHERE generation = $1 AND scope = $2 AND NOT deleted AND lower(name) = lower($3)
               AND ($2 = 'shared' OR (owner_issuer = $4 AND owner_subject = $5)){(forUpdate ? " FOR UPDATE" : "")}
            """, state.Generation, scope, name, owner.Issuer, owner.Subject);
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token) ? (row.GetGuid(0), row.GetInt32(1)) : null;
    }

    private static bool CanChange(StoredArrangement arrangement, Actor actor, bool canManage) =>
        arrangement.Scope == "shared" ? canManage : arrangement.Owner == actor;

    private static IReadOnlyCollection<PublishedKey> Keys(IReadOnlyList<HeldPosition> positions) =>
        positions.Select(position => position.Key).ToArray();

    private static string ValidName(string? name)
    {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is < 1 or > MaxNameLength)
            throw Invalid($"Name the arrangement with 1 to {MaxNameLength} characters.");
        // Postgres cannot store NUL in text, and no other C0 control character belongs in a name either.
        if (HasControl(trimmed))
            throw Invalid("An arrangement's name cannot contain control characters.");
        return trimmed;
    }

    // Like R26's limits, these may only ever be loosened once released: replay re-checks recorded names against them.
    private const int MaxSaverNameLength = 200;

    private static string? SaverName(string? name)
    {
        var trimmed = name?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxSaverNameLength || HasControl(trimmed) ? null : trimmed;
    }

    private static bool HasControl(string value) => value.AsSpan().ContainsAnyInRange('\u0000', '\u001f');

    private static void ValidContent(PublishedKey? focus, string? direction, ArrangementViewport? viewport,
        IReadOnlyList<HeldPosition>? positions)
    {
        if (direction is not ("both" or "incoming" or "outgoing"))
            throw Invalid("An arrangement's direction is both, incoming or outgoing.");
        if (viewport is null || !double.IsFinite(viewport.CentreX) || !double.IsFinite(viewport.CentreY) ||
            !double.IsFinite(viewport.Zoom) || viewport.Zoom <= 0)
            throw Invalid("The viewport needs a finite centre point and a zoom greater than zero.");
        if (!ValidKey(focus))
            throw Invalid("Choose the arrangement's focus entity.");
        if (positions is not { Count: > 0 and <= MaxPositions })
            throw Invalid($"An arrangement holds from 1 to {MaxPositions} positions.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var position in positions)
        {
            if (position is null || !ValidKey(position.Key) || !double.IsFinite(position.X) || !double.IsFinite(position.Y))
                throw Invalid("Each held position needs a published entity and finite coordinates.");
            if (!keys.Add(position.Key.StorageKey))
                throw Invalid("Each entity is held at one position.");
        }
        if (!keys.Contains(focus!.StorageKey))
            throw Invalid("The arrangement's focus must be one of its held positions.");
    }

    // A key is stored in text and jsonb, which refuse NUL, so a key with any C0 control character is refused here.
    private static bool ValidKey(PublishedKey? key) =>
        key is not null && !string.IsNullOrWhiteSpace(key.SourceId) && !string.IsNullOrWhiteSpace(key.Kind) &&
        !string.IsNullOrWhiteSpace(key.Identifier) && !HasControl(key.SourceId) && !HasControl(key.Kind) &&
        !HasControl(key.Identifier);

    private static PublishedKey KeyFromStorage(string storage)
    {
        var parts = JsonSerializer.Deserialize<string[]>(storage, WorkspaceJson.Options);
        return parts is { Length: 3 } ? new PublishedKey(parts[0], parts[1], parts[2])
            : throw new InvalidOperationException("Stored arrangement focus key is malformed.");
    }

    private static async Task<ProjectionState> ReadWritableAsync(NpgsqlTransaction tx, CancellationToken token)
    {
        var state = await ReadStateAsync(tx, token);
        if (state.WritesPaused) throw new WorkspaceException("writesPaused", "Workspace writes are paused for rebuild.");
        return state;
    }

    // The journal stores microseconds; truncating here keeps live rows equal to replayed ones.
    private DateTimeOffset Now()
    {
        var now = _clock.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    private static void RequireActor(Actor actor)
    {
        if (string.IsNullOrWhiteSpace(actor?.Issuer) || string.IsNullOrWhiteSpace(actor.Subject))
            throw new WorkspaceException("actorRequired", "A verified acting identity is required.");
    }

    private static WorkspaceException Invalid(string message) => new("invalidArrangement", message);

    private static WorkspaceException NotAllowed(string message) => new("arrangementNotAllowed", message);

    private static void RequireManage(bool canManage)
    {
        if (!canManage) throw NotAllowed("Only a knowledge graph manager can mark or clear a default arrangement.");
    }

    private static WorkspaceException CreateNameTaken() =>
        new("arrangementNameTaken", "An arrangement with that name already exists. Choose another name or replace it.");

    private static WorkspaceException InvalidJournal(string message) => new("invalidJournal", message);
}

/// <summary>The payload of <c>arrangementSaved</c>: the whole arrangement.</summary>
internal sealed record ArrangementEvent(Guid ArrangementId, int Version, string? Name, string? Scope, Actor? Owner,
    PublishedKey? Focus, string? Direction, ArrangementViewport? Viewport, IReadOnlyList<HeldPosition>? Positions,
    string? Fingerprint, string? SavedByName = null);

/// <summary>The payload of <c>arrangementDeleted</c>: only the id and the version the deletion takes it to.</summary>
internal sealed record ArrangementDeletedEvent(Guid ArrangementId, int Version);

/// <summary>The payload of <c>arrangementDefaultMarked</c> and <c>arrangementDefaultCleared</c>: the arrangement, its
/// current version, which neither event changes, and the focus entity it is or was the default for (R29).</summary>
internal sealed record ArrangementDefaultEvent(Guid ArrangementId, int Version, PublishedKey Focus);

/// <summary>An open cursor, carried as base64url JSON <c>{ v: 1, id, version, page, snapshot, gone }</c>: the arrangement
/// and the version it was opened at, the index of the page it asks for, the active snapshot it was issued under, and how
/// many held keys the earlier pages found unavailable.</summary>
internal sealed record OpenCursor(int V, Guid Id, int Version, int Page, string Snapshot, int Gone)
{
    private const int MaxChars = 512;
    private static readonly string[] Fields = ["v", "id", "version", "page", "snapshot", "gone"];

    public static string Encode(OpenCursor cursor) =>
        Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(cursor, WorkspaceJson.Options));

    public static OpenCursor Decode(string cursor)
    {
        if (string.IsNullOrEmpty(cursor) || cursor.Length > MaxChars) throw Invalid();
        try
        {
            using var json = JsonDocument.Parse(Base64Url.DecodeFromChars(cursor));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != Fields.Length ||
                Fields.Any(field => !root.TryGetProperty(field, out _)))
                throw Invalid();
            var v = root.GetProperty("v");
            var id = root.GetProperty("id");
            var version = root.GetProperty("version");
            var page = root.GetProperty("page");
            var snapshot = root.GetProperty("snapshot");
            var gone = root.GetProperty("gone");
            if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out var schema) || schema != 1 ||
                id.ValueKind != JsonValueKind.String || !id.TryGetGuid(out var arrangement) ||
                version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var at) ||
                page.ValueKind != JsonValueKind.Number || !page.TryGetInt32(out var index) ||
                snapshot.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(snapshot.GetString()) ||
                gone.ValueKind != JsonValueKind.Number || !gone.TryGetInt32(out var unavailable) || unavailable < 0)
                throw Invalid();
            return new OpenCursor(schema, arrangement, at, index, snapshot.GetString()!, unavailable);
        }
        // A lone escaped surrogate (for example "\ud800") parses, but reading it as text throws InvalidOperationException.
        catch (Exception error) when (error is FormatException or JsonException or InvalidOperationException)
        {
            throw Invalid();
        }
    }

    public static WorkspaceException Invalid() =>
        new("invalidCursor", "The arrangement cursor is not valid. Open the arrangement again from its first page.");
}
