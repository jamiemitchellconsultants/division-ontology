using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

public enum ContributionCollectionKind { Annotations, Codifications }

public sealed record ContributionDescriptor(Guid Id, int Revision, string Kind, long WireBytes);

public sealed record ContributionPart(int Ordinal, byte[] Bytes, long TotalBytes, string Sha256, int PartCount);

public static class ContributionReadStore
{
    public static async Task<IReadOnlyList<ContributionDescriptor>> ReadDescriptorsAsync(NpgsqlTransaction tx,
        Guid generation, ContributionCollectionKind kind, PublishedKey owner, Guid? afterId, CancellationToken token)
    {
        var (sql, key) = kind switch
        {
            ContributionCollectionKind.Annotations => ("""
                SELECT w.contribution_id, w.revision, c.kind, w.wire_bytes
                FROM workspace_projection.contributions c
                JOIN workspace_projection.contribution_wire_records w USING (generation, contribution_id, revision)
                WHERE c.generation = $1 AND c.target_key = $2 AND c.kind = 'annotation' AND NOT c.removed
                  AND ($3::uuid IS NULL OR c.contribution_id > $3)
                ORDER BY c.contribution_id LIMIT 51
                """, owner.StorageKey),
            ContributionCollectionKind.Codifications => ("""
                SELECT w.contribution_id, w.revision, c.kind, w.wire_bytes
                FROM workspace_projection.contribution_codifications k
                JOIN workspace_projection.contribution_wire_records w USING (generation, contribution_id)
                JOIN workspace_projection.contributions c USING (generation, contribution_id, revision)
                WHERE k.generation = $1 AND k.published_key = $2::jsonb AND c.kind = 'relationship' AND NOT c.removed
                  AND ($3::uuid IS NULL OR k.contribution_id > $3)
                ORDER BY k.contribution_id LIMIT 51
                """, Json(owner)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        await using var command = Command(tx, sql, generation, key, afterId);
        await using var rows = await command.ExecuteReaderAsync(token);
        var descriptors = new List<ContributionDescriptor>();
        while (await rows.ReadAsync(token))
            descriptors.Add(new ContributionDescriptor(rows.GetGuid(0), rows.GetInt32(1), rows.GetString(2), rows.GetInt64(3)));
        return descriptors;
    }

    public static async Task<ContributionPart?> ReadPartAsync(NpgsqlTransaction tx, Guid generation, Guid id,
        int revision, int ordinal, CancellationToken token)
    {
        await using var command = Command(tx, """
            SELECT p.bytes, w.wire_bytes, w.sha256, w.part_count
            FROM workspace_projection.contribution_wire_parts p
            JOIN workspace_projection.contribution_wire_records w USING (generation, contribution_id, revision)
            WHERE p.generation = $1 AND p.contribution_id = $2 AND p.revision = $3 AND p.ordinal = $4
            """, generation, id, revision, ordinal);
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token)
            ? new ContributionPart(ordinal, row.GetFieldValue<byte[]>(0), row.GetInt64(1), row.GetString(2), row.GetInt32(3))
            : null;
    }

    internal static async Task<bool> IsMemberAsync(NpgsqlTransaction tx, Guid generation, ContributionCollectionKind kind,
        PublishedKey owner, Guid id, int revision, CancellationToken token)
    {
        var (sql, key) = kind switch
        {
            ContributionCollectionKind.Annotations => ("""
                SELECT EXISTS (
                    SELECT FROM workspace_projection.contributions c
                    WHERE c.generation = $1 AND c.target_key = $2 AND c.contribution_id = $3
                      AND c.revision = $4 AND c.kind = 'annotation' AND NOT c.removed)
                """, owner.StorageKey),
            ContributionCollectionKind.Codifications => ("""
                SELECT EXISTS (
                    SELECT FROM workspace_projection.contribution_codifications k
                    JOIN workspace_projection.contribution_wire_records w USING (generation, contribution_id)
                    JOIN workspace_projection.contributions c USING (generation, contribution_id, revision)
                    WHERE k.generation = $1 AND k.published_key = $2::jsonb AND k.contribution_id = $3
                      AND w.revision = $4 AND c.kind = 'relationship' AND NOT c.removed)
                """, Json(owner)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return await ScalarAsync(tx, sql, token, generation, key, id, revision) is true;
    }

    internal static async Task<bool> IsReadyAsync(NpgsqlTransaction tx, Guid generation, CancellationToken token) =>
        await ScalarAsync(tx, "SELECT workspace_projection.contribution_reads_ready($1)", token, generation) is true;
}
