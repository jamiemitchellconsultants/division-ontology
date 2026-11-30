using RuntimeKnowledge.Contracts;
using Npgsql;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

public sealed class SnapshotStore(Db db, IBundleObjects objects, TimeProvider? clock = null)
{
    private readonly BundleReader _reader = new(objects);
    private readonly ImpactProjectionWriter _impact = new(objects);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<SnapshotCandidate> StageAsync(string manifestId, CancellationToken cancellationToken)
    {
        var bundle = await _reader.ReadAsync(manifestId, cancellationToken);
        await using var indexed = ImpactModels.HasImpactInput(bundle)
            ? await _impact.PrepareAsync(manifestId, cancellationToken) : null;
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(cancellationToken);
        var state = await ReadStateAsync(tx, cancellationToken);
        await StageProjectionAsync(tx, state, bundle, cancellationToken);
        if (indexed is not null) await _impact.PublishAsync(tx, state.Generation, indexed, cancellationToken);
        await ExecuteAsync(tx, """
            UPDATE workspace_projection.snapshots SET index_requested = true
            WHERE generation = $1 AND snapshot_id = $2
            """, cancellationToken, state.Generation, manifestId);
        await tx.CommitAsync(cancellationToken);
        return new SnapshotCandidate(manifestId, state.SnapshotId == manifestId ? "active" : "staged");
    }

    public async Task<long> ActivateAsync(string manifestId, CancellationToken token)
    {
        if (!BundleReader.Hex(manifestId, 64)) throw new WorkspaceException("invalidBundle", "Invalid snapshot digest.");
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var (position, repair) = await ActivateIfReadyAsync(manifestId, token);
            if (position is { } activated) return activated;
            await RepairSnapshotAsync(repair!, token);
        }
        throw new WorkspaceException("snapshotProjectionPending", "The impact projection is not ready in the active generation.");
    }

    private async Task<(long? Position, RepairPlan? Repair)> ActivateIfReadyAsync(string manifestId, CancellationToken token)
    {
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockHeadAsync(tx, token);
        var state = await ReadStateAsync(tx, token);
        if (state.WritesPaused) throw new WorkspaceException("writesPaused", "Workspace writes are paused for rebuild.");

        var impactInput = (bool?)await ScalarAsync(tx, """
            SELECT EXISTS (SELECT FROM jsonb_array_elements(s.manifest->'files') f WHERE f->>'role' = 'impactInput')
            FROM workspace_projection.snapshots s WHERE s.generation = $1 AND s.snapshot_id = $2
            """, token, state.Generation, manifestId)
            ?? throw new WorkspaceException("snapshotNotStaged", "Stage and validate the snapshot before activation.");

        if (state.SnapshotId != manifestId)
        {
            var profile = await IndexRepository.ReadActiveProfileAsync(tx, token);
            if (profile is not null && !await IndexRepository.BaselineReadyAsync(tx, state.Generation, manifestId, profile.Id, token))
                throw new WorkspaceException("snapshotIndexPending", "The staged snapshot is waiting for its baseline search index.");
        }
        if (impactInput)
        {
            var legacy = !await ImpactModels.ExistsAsync(tx, state.Generation, manifestId, token);
            var indexed = await ImpactProjectionWriter.ReadDigestAsync(tx, state.Generation, manifestId, token) is null;
            if (legacy || indexed) return (null, new RepairPlan(state.Generation, manifestId, legacy, indexed));
        }

        if (state.SnapshotId == manifestId)
            return (state.ActivationPosition ?? throw new InvalidOperationException("Activation position missing."), null);

        var position = await AppendAsync(tx, "snapshotActivated", manifestId, null, null, null,
            _clock.GetUtcNow(), new { manifestId }, token);
        await ExecuteAsync(tx, """
            UPDATE workspace_projection.state SET snapshot_id = $1, activation_position = $2 WHERE singleton
            """, token, manifestId, position);
        await ExecuteAsync(tx, """
            UPDATE workspace_projection.snapshots SET index_requested = false
            WHERE generation = $1 AND snapshot_id = $2
            """, token, state.Generation, manifestId);
        await tx.CommitAsync(token);
        return (position, null);
    }

    /// <summary>Repairs legacy packages for activated snapshots and v2 for activated or staged snapshots.</summary>
    public async Task<int> RepairModelsAsync(CancellationToken token)
    {
        List<RepairPlan> missing = [];
        await using (var connection = await db.OpenAsync(token))
        await using (var tx = await connection.BeginTransactionAsync(token))
        {
            var state = await ReadStateAsync(tx, token);
            if (state.WritesPaused) return 0;
            await using var command = Command(tx, """
                WITH snapshots AS (
                    SELECT s.snapshot_id, s.index_requested,
                           m.snapshot_id IS NULL AS legacy, p.snapshot_id IS NULL AS indexed,
                           EXISTS (SELECT FROM workspace_journal.events e
                                   WHERE e.event_type = 'snapshotActivated' AND e.snapshot_id = s.snapshot_id) AS activated
                    FROM workspace_projection.snapshots s
                    LEFT JOIN workspace_projection.impact_models m USING (generation, snapshot_id)
                    LEFT JOIN workspace_projection.impact_projection_ready p
                      ON p.generation = s.generation AND p.snapshot_id = s.snapshot_id AND p.format = $2
                    WHERE s.generation = $1
                      AND EXISTS (SELECT FROM jsonb_array_elements(s.manifest->'files') f WHERE f->>'role' = 'impactInput')
                )
                SELECT snapshot_id, legacy, indexed FROM snapshots
                WHERE activated AND (legacy OR indexed) OR index_requested AND indexed
                ORDER BY snapshot_id
                """, state.Generation, ImpactProjectionWriter.Format);
            await using var rows = await command.ExecuteReaderAsync(token);
            while (await rows.ReadAsync(token))
                missing.Add(new RepairPlan(state.Generation, rows.GetString(0), rows.GetBoolean(1), rows.GetBoolean(2)));
        }

        var repaired = 0;
        foreach (var snapshot in missing)
            if (await RepairSnapshotAsync(snapshot, token)) repaired++;
        return repaired;
    }

    private async Task<bool> RepairSnapshotAsync(RepairPlan plan, CancellationToken token)
    {
        await using var indexed = plan.Indexed ? await _impact.PrepareAsync(plan.SnapshotId, token) : null;
        var legacy = plan.Legacy ? ImpactModels.Prepare(await _reader.ReadAsync(plan.SnapshotId, token)) : null;
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(token);
        await LockHeadAsync(tx, token);
        var state = await ReadStateAsync(tx, token);
        if (state.Generation != plan.Generation || state.WritesPaused) return false;
        var repaired = legacy is not null && await ImpactModels.StoreAsync(tx, state.Generation, plan.SnapshotId, legacy, token);
        if (indexed is not null)
            repaired |= await _impact.PublishAsync(tx, state.Generation, indexed, token);
        await tx.CommitAsync(token);
        return repaired;
    }

    private sealed record RepairPlan(Guid Generation, string SnapshotId, bool Legacy, bool Indexed);

    internal static async Task StageProjectionAsync(NpgsqlTransaction tx, ProjectionState state,
        VerifiedBundle bundle, CancellationToken token)
    {
        var snapshotId = bundle.SnapshotId;
        if (await ExecuteAsync(tx, """
            INSERT INTO workspace_projection.snapshots (generation, snapshot_id, manifest, gaps)
                VALUES ($1, $2, $3::jsonb, $4::jsonb) ON CONFLICT DO NOTHING
            """, token, state.Generation, snapshotId, Json(bundle.Manifest), Json(bundle.Projection.Gaps)) == 0)
        {
            // Already staged, perhaps by a worker that predates impact models: repair a missing one (ADR 0036).
            await ImpactModels.StageAsync(tx, state, bundle, token);
            return;
        }

        foreach (var entity in bundle.Projection.Entities.OrderBy(row => row.Key.StorageKey, StringComparer.Ordinal))
        {
            await AddRecordAsync(tx, state, snapshotId, entity.Key,
                entity with { Provenance = entity.Provenance with { SnapshotId = snapshotId } }, token);
            await EnsureVertexAsync(tx, state, entity.Key, token);
        }
        foreach (var type in bundle.Projection.RelationshipTypes.OrderBy(row => row.Key.StorageKey, StringComparer.Ordinal))
        {
            await AddRecordAsync(tx, state, snapshotId, type.Key,
                type with { Provenance = type.Provenance with { SnapshotId = snapshotId } }, token);
            await EnsureVertexAsync(tx, state, type.Key, token);
        }
        foreach (var edge in bundle.Projection.Edges)
        {
            await AddRecordAsync(tx, state, snapshotId, edge.Key,
                edge with { Provenance = edge.Provenance with { SnapshotId = snapshotId } }, token);
            await AgeGraph.AddEdgeAsync(tx, state.GraphName, edge.Key.StorageKey, edge.From.StorageKey,
                edge.To.StorageKey, snapshotId, token);
        }
        await ImpactModels.StageAsync(tx, state, bundle, token);
    }

    private static Task<int> AddRecordAsync<T>(NpgsqlTransaction tx, ProjectionState state, string snapshotId,
        PublishedKey key, T value, CancellationToken token) =>
        ExecuteAsync(tx, """
            INSERT INTO workspace_projection.published_records (generation, snapshot_id, record_key, kind, body)
                VALUES ($1, $2, $3, $4, $5::jsonb)
            """, token, state.Generation, snapshotId, key.StorageKey, key.Kind, Json(value));

    private static async Task EnsureVertexAsync(NpgsqlTransaction tx, ProjectionState state,
        PublishedKey key, CancellationToken token)
    {
        if (await ExecuteAsync(tx, """
            INSERT INTO workspace_projection.vertices (generation, record_key) VALUES ($1, $2)
                ON CONFLICT DO NOTHING
            """, token, state.Generation, key.StorageKey) == 1)
            await AgeGraph.AddVertexAsync(tx, state.GraphName, key.StorageKey, token);
    }
}
