using System.Data;
using System.Text.Json;
using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

/// <summary>Saved graph arrangements: journal events carrying the whole arrangement, projected in the same
/// transaction (ADR 0049), with a relationship fingerprint taken at each save (ADR 0050).</summary>
public sealed class ArrangementStore(Db db, TimeProvider? clock = null)
{
    public const string Saved = "arrangementSaved";
    public const string Deleted = "arrangementDeleted";
    public const string DefaultMarked = "arrangementDefaultMarked";
    public const string DefaultCleared = "arrangementDefaultCleared";

    private const int MaxNameLength = 100;
    private const int MaxPositions = 5000;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Test hook, awaited just before commit, to prove a save is atomic.</summary>
    internal Func<Task>? BeforeCommit { get; set; }

    public async Task<ArrangementSaved> CreateAsync(Actor actor, bool canManage, ArrangementDraft draft, CancellationToken token)
    {
        RequireActor(actor);
        if (draft is null) throw Invalid("Supply the arrangement to save.");
        var name = ValidName(draft.Name);
        if (draft.Scope is not ("personal" or "shared"))
            throw Invalid("An arrangement's scope is personal or shared.");
        ValidContent(draft.Focus, draft.Direction, draft.Viewport, draft.Positions);
        if (draft.Scope == "shared" && !canManage)
            throw NotAllowed("Only a knowledge graph manager can save a shared arrangement.");

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockHeadAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var now = Now();

        if (await SameNameAsync(tx, state, draft.Scope, actor, name, token) is { } existing)
        {
            if (!draft.ReplaceExisting)
                throw new WorkspaceException("arrangementNameTaken", "An arrangement with that name already exists. Choose another name or replace it.");
            // Same scope and namespace, so the caller may change it: their own personal one, or a shared one they manage.
            var deleted = new ArrangementEvent(existing.Id, existing.Version + 1, null, null, null, null, null, null, null, null);
            await AppendAsync(tx, Deleted, snapshot, existing.Id, deleted.Version, actor, now, deleted, token);
            await ApplyRecordedAsync(tx, state, Deleted, existing.Id, deleted.Version, actor, now, snapshot, deleted, token);
        }

        var id = Guid.NewGuid();
        var fingerprint = await ArrangementGraph.FingerprintAsync(tx, state, Keys(draft.Positions), draft.Direction, token);
        var payload = new ArrangementEvent(id, 1, name, draft.Scope, actor, draft.Focus, draft.Direction, draft.Viewport,
            draft.Positions, fingerprint);
        var position = await AppendAsync(tx, Saved, snapshot, id, 1, actor, now, payload, token);
        await ApplyRecordedAsync(tx, state, Saved, id, 1, actor, now, snapshot, payload, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
        return new ArrangementSaved(id, 1, position);
    }

    public async Task<ArrangementSaved> SaveAsync(Actor actor, bool canManage, Guid id, ArrangementChanges changes,
        CancellationToken token)
    {
        RequireActor(actor);
        if (changes is null) throw Invalid("Supply the arrangement to save.");
        ValidContent(changes.Focus, changes.Direction, changes.Viewport, changes.Positions);

        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockHeadAsync(tx, token);
        var state = await ReadWritableAsync(tx, token);
        var snapshot = state.RequireSnapshot();
        var current = await ReadAsync(tx, state, id, forUpdate: true, token) ??
            throw new WorkspaceException("arrangementNotFound", "The arrangement was not found.");
        if (!CanChange(current, actor, canManage))
            throw NotAllowed("Only the owner can save a personal arrangement, and only a manager can save a shared one.");
        if (current.Version != changes.ExpectedVersion)
            throw new WorkspaceException("versionConflict", "The arrangement was saved since you opened it. Reload it before saving.");

        var version = current.Version + 1;
        var now = Now();
        var fingerprint = await ArrangementGraph.FingerprintAsync(tx, state, Keys(changes.Positions), changes.Direction, token);
        var payload = new ArrangementEvent(id, version, current.Name, current.Scope, current.Owner, changes.Focus,
            changes.Direction, changes.Viewport, changes.Positions, fingerprint);
        var position = await AppendAsync(tx, Saved, snapshot, id, version, actor, now, payload, token);
        await ApplyRecordedAsync(tx, state, Saved, id, version, actor, now, snapshot, payload, token);
        if (BeforeCommit is { } hook) await hook();
        await tx.CommitAsync(token);
        return new ArrangementSaved(id, version, position);
    }

    /// <summary>Any signed-in reader may read an arrangement by its id (B12). Null when it is unknown or deleted.</summary>
    public async Task<ArrangementRecord?> GetAsync(Actor viewer, bool canManage, Guid id, CancellationToken token)
    {
        RequireActor(viewer);
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        var row = await ReadAsync(tx, state, id, forUpdate: false, token);
        if (row is null) return null;
        var isDefault = await ScalarAsync(tx, """
            SELECT EXISTS (SELECT FROM workspace_projection.arrangement_defaults WHERE generation = $1 AND arrangement_id = $2)
            """, token, state.Generation, id) is true;
        return new ArrangementRecord(id, row.Version, row.Name, row.Scope, row.Owner, row.Focus, row.Direction, row.Viewport,
            row.Positions, row.SnapshotId, row.CreatedBy, row.SavedBy, row.SavedAt, isDefault, CanChange(row, viewer, canManage));
    }

    /// <summary>Projects a recorded arrangement event, live or during replay, from its payload alone.</summary>
    internal static async Task ApplyRecordedAsync(NpgsqlTransaction tx, ProjectionState state, string type, Guid id,
        int version, Actor actor, DateTimeOffset at, string snapshotId, ArrangementEvent payload, CancellationToken token)
    {
        if (payload.ArrangementId != id || payload.Version != version)
            throw InvalidJournal("Arrangement event payload differs from its record.");
        if (type == Deleted)
        {
            if (await ExecuteAsync(tx, """
                    UPDATE workspace_projection.arrangements
                       SET version = $3, deleted = true, changed_at = $4
                     WHERE generation = $1 AND arrangement_id = $2 AND version = $3 - 1 AND NOT deleted
                    """, token, state.Generation, id, version, at) != 1)
                throw InvalidJournal("Arrangement deletion does not follow a live arrangement's previous version.");
            return;
        }
        if (type != Saved)
            throw InvalidJournal($"Arrangement event {type} is not supported yet.");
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
                         saved_by_issuer, saved_by_subject, saved_at, changed_at)
                    VALUES ($1, $2, 1, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12::jsonb, $13, $14, $15, $16, $15, $16, $17, $17)
                    ON CONFLICT DO NOTHING
                    """, token, state.Generation, id, name, scope, owner.Issuer, owner.Subject, focus.StorageKey, direction,
                    viewport.CentreX, viewport.CentreY, viewport.Zoom, positionsJson, snapshotId, fingerprint,
                    actor.Issuer, actor.Subject, at) != 1)
                throw InvalidJournal("Arrangement creation repeats an id or a live name.");
            return;
        }
        if (await ExecuteAsync(tx, """
                UPDATE workspace_projection.arrangements
                   SET version = $3, name = $4, scope = $5, owner_issuer = $6, owner_subject = $7, focus_key = $8,
                       direction = $9, centre_x = $10, centre_y = $11, zoom = $12, positions = $13::jsonb, snapshot_id = $14,
                       fingerprint = $15, saved_by_issuer = $16, saved_by_subject = $17, saved_at = $18, changed_at = $18
                 WHERE generation = $1 AND arrangement_id = $2 AND version = $3 - 1 AND NOT deleted
                """, token, state.Generation, id, version, name, scope, owner.Issuer, owner.Subject, focus.StorageKey, direction,
                viewport.CentreX, viewport.CentreY, viewport.Zoom, positionsJson, snapshotId, fingerprint,
                actor.Issuer, actor.Subject, at) != 1)
            throw InvalidJournal("Arrangement save does not follow a live arrangement's previous version.");
    }

    private sealed record StoredArrangement(int Version, string Name, string Scope, Actor Owner, PublishedKey Focus,
        string Direction, ArrangementViewport Viewport, IReadOnlyList<HeldPosition> Positions, string SnapshotId,
        Actor CreatedBy, Actor SavedBy, DateTimeOffset SavedAt);

    private static async Task<StoredArrangement?> ReadAsync(NpgsqlTransaction tx, ProjectionState state, Guid id,
        bool forUpdate, CancellationToken token)
    {
        await using var command = Command(tx, $"""
            SELECT version, name, scope, owner_issuer, owner_subject, focus_key, direction, centre_x, centre_y, zoom,
                   positions::text, snapshot_id, created_by_issuer, created_by_subject, saved_by_issuer, saved_by_subject, saved_at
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
            row.GetFieldValue<DateTimeOffset>(16));
    }

    // The same predicate as the partial unique indexes: one owner's personal names, or all shared names, ignoring case.
    private static async Task<(Guid Id, int Version)?> SameNameAsync(NpgsqlTransaction tx, ProjectionState state, string scope,
        Actor owner, string name, CancellationToken token)
    {
        await using var command = Command(tx, """
            SELECT arrangement_id, version FROM workspace_projection.arrangements
             WHERE generation = $1 AND scope = $2 AND NOT deleted AND lower(name) = lower($3)
               AND ($2 = 'shared' OR (owner_issuer = $4 AND owner_subject = $5))
             FOR UPDATE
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
        return trimmed;
    }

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

    private static bool ValidKey(PublishedKey? key) =>
        key is not null && !string.IsNullOrWhiteSpace(key.SourceId) && !string.IsNullOrWhiteSpace(key.Kind) &&
        !string.IsNullOrWhiteSpace(key.Identifier);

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

    private static WorkspaceException InvalidJournal(string message) => new("invalidJournal", message);
}

/// <summary>The payload of every arrangement event. <c>arrangementSaved</c> carries the whole arrangement;
/// <c>arrangementDeleted</c> carries only the id and version.</summary>
internal sealed record ArrangementEvent(Guid ArrangementId, int Version, string? Name, string? Scope, Actor? Owner,
    PublishedKey? Focus, string? Direction, ArrangementViewport? Viewport, IReadOnlyList<HeldPosition>? Positions,
    string? Fingerprint);
