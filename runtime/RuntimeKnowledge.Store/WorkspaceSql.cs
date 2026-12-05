using System.Data;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Store;

internal sealed record ProjectionState(Guid Generation, string GraphName, string? SnapshotId,
    long? ActivationPosition, bool WritesPaused)
{
    public string RequireSnapshot() => SnapshotId ??
        throw new WorkspaceException("snapshotUnavailable", "No published knowledge snapshot is active.");
}

internal static class WorkspaceSql
{
    public static string Json<T>(T value) => JsonSerializer.Serialize(value, WorkspaceJson.Options);
    public static T ReadJson<T>(string value) =>
        JsonSerializer.Deserialize<T>(value, WorkspaceJson.Options) ??
        throw new InvalidOperationException("Missing stored workspace data.");

    public static NpgsqlCommand Command(NpgsqlTransaction tx, string sql, params object?[] values)
    {
        var command = new NpgsqlCommand(sql, tx.Connection!, tx);
        foreach (var value in values)
        {
            if (value is null)
                command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Unknown, Value = DBNull.Value });
            else
                command.Parameters.AddWithValue(value);
        }
        return command;
    }

    public static async Task<int> ExecuteAsync(NpgsqlTransaction tx, string sql, CancellationToken token,
        params object?[] values)
    {
        await using var command = Command(tx, sql, values);
        return await command.ExecuteNonQueryAsync(token);
    }

    public static async Task<object?> ScalarAsync(NpgsqlTransaction tx, string sql, CancellationToken token,
        params object?[] values)
    {
        await using var command = Command(tx, sql, values);
        return await command.ExecuteScalarAsync(token);
    }

    public static async Task<ProjectionState> ReadStateAsync(NpgsqlTransaction tx, CancellationToken token)
    {
        await using var command = Command(tx, """
            SELECT generation, graph_name, snapshot_id, activation_position, writes_paused
              FROM workspace_projection.state WHERE singleton
            """);
        await using var row = await command.ExecuteReaderAsync(CommandBehavior.SingleRow, token);
        if (!await row.ReadAsync(token)) throw new InvalidOperationException("Workspace state is missing.");
        return new ProjectionState(row.GetGuid(0), row.GetString(1),
            row.IsDBNull(2) ? null : row.GetString(2), row.IsDBNull(3) ? null : row.GetInt64(3), row.GetBoolean(4));
    }

    public static async Task<long> LockHeadAsync(NpgsqlTransaction tx, CancellationToken token) =>
        (long)(await ScalarAsync(tx, """
            SELECT workspace_journal.lock_head()
            """, token) ?? throw new InvalidOperationException("Workspace journal head is missing."));

    public static async Task<long> AppendAsync(NpgsqlTransaction tx, string type, string snapshotId,
        Guid? id, int? revision, Actor? actor, DateTimeOffset occurredAt, object payload, CancellationToken token)
    {
        return (long)(await ScalarAsync(tx, """
            INSERT INTO workspace_journal.events
                (position, event_id, event_type, schema_version, actor_issuer, actor_subject,
                 occurred_at, snapshot_id, aggregate_id, aggregate_revision, payload)
            VALUES (workspace_journal.next_position(), $1, $2, 1, $3, $4, $5, $6, $7, $8, $9::jsonb)
            RETURNING position
            """, token, Guid.NewGuid(), type, actor?.Issuer, actor?.Subject, occurredAt, snapshotId,
            id, revision, Json(payload)) ?? throw new InvalidOperationException("Journal append returned no position."));
    }

    public static async Task<IReadOnlyList<CoverageGap>> GapsAsync(NpgsqlTransaction tx,
        ProjectionState state, CancellationToken token) =>
        ReadJson<CoverageGap[]>((string?)await ScalarAsync(tx, """
            SELECT gaps::text FROM workspace_projection.snapshots WHERE generation = $1 AND snapshot_id = $2
            """, token, state.Generation, state.RequireSnapshot()) ??
            throw new InvalidOperationException("Active snapshot is missing."));
}

internal static class AgeGraph
{
    public static Task AddVertexAsync(NpgsqlTransaction tx, string graph, string key, CancellationToken token) =>
        WriteAsync(tx, graph, "CREATE (:Entity { key: $key })", new { key }, token);

    public static Task AddEdgeAsync(NpgsqlTransaction tx, string graph, string key, string from, string to,
        string scope, CancellationToken token) =>
        WriteAsync(tx, graph, """
            MATCH (a:Entity {key: $from}), (b:Entity {key: $to})
            CREATE (a)-[:Relationship {key: $key, scope: $scope}]->(b)
            """, new { key, from, to, scope }, token);

    public static Task RemoveEdgeAsync(NpgsqlTransaction tx, string graph, string key, string scope,
        CancellationToken token) =>
        WriteAsync(tx, graph, "MATCH ()-[r:Relationship {key: $key, scope: $scope}]->() DELETE r",
            new { key, scope }, token);

    public static async Task<IReadOnlyList<(string EdgeKey, string NextKey)>> NeighborsAsync(
        NpgsqlTransaction tx, string graph, string at, string scope, string direction, CancellationToken token, string after = "", int limit = 101)
    {
        if (limit is < 1 or > 101) throw new ArgumentOutOfRangeException(nameof(limit));
        var pattern = direction switch
        {
            "outgoing" => "(a:Entity {key: $at})-[r:Relationship]->(b:Entity)",
            "incoming" => "(a:Entity {key: $at})<-[r:Relationship]-(b:Entity)",
            "both" => "(a:Entity {key: $at})-[r:Relationship]-(b:Entity)",
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
        await using var command = await PrepareAsync(tx, graph, $"""
            MATCH {pattern}
            WHERE r.scope = $scope AND r.key > $after
            RETURN r.key, b.key ORDER BY r.key, b.key LIMIT {limit}
            """, "edge_key ag_catalog.agtype, next_key ag_catalog.agtype",
            "edge_key::text, next_key::text", new { at, scope, after }, token);
        await using var rows = await command.ExecuteReaderAsync(token);
        var result = new List<(string, string)>();
        while (await rows.ReadAsync(token))
            result.Add((rows.GetString(0), rows.GetString(1)));
        return result;
    }

    /// <summary>The largest key list <see cref="EdgesAmongAsync"/> takes on either side: one open page of held entities.</summary>
    public const int MaxAmongKeys = ArrangementGraph.PageSize;

    /// <summary>
    /// The scope and key of every relationship of <paramref name="snapshotScope"/> or runtime that one of <paramref name="atKeys"/> has
    /// in the direction, as <see cref="NeighborsAsync"/> finds them key by key: <c>outgoing</c> leaves the key,
    /// <c>incoming</c> reaches it and <c>both</c> does either. Each relationship is returned once, in no particular order.
    /// </summary>
    /// <remarks>R55: this reads the graph's label tables in plain SQL rather than through Cypher, so that every key is
    /// matched in one hash or merge join. Cypher checked <c>a.key IN $at</c> against each vertex in turn, which grows with
    /// the key count, and planned the undirected pattern as a nested loop over every vertex pair and edge, which ran past
    /// the command timeout at a few hundred keys. Every vertex is an <c>Entity</c> and every edge a <c>Relationship</c>,
    /// and an AGE edge's endpoints always exist, so this matches what <c>(a:Entity)-[r:Relationship]-(b:Entity)</c>
    /// matches. The held keys' edges are materialized before any properties are cast (#351): otherwise the planner
    /// tests the scope on every edge before the semi-join on its endpoint, and snapshots add edges that are never
    /// removed, so a one-way read grew with every catalog sync.</remarks>
    public static async Task<IReadOnlyList<(string Scope, string EdgeKey)>> EdgeKeysAtAsync(NpgsqlTransaction tx,
        string graph, IReadOnlyCollection<string> atKeys, string snapshotScope, string direction, CancellationToken token)
    {
        var at = direction switch
        {
            "outgoing" => "r.start_id IN (SELECT id FROM held)",
            "incoming" => "r.end_id IN (SELECT id FROM held)",
            "both" => "(r.start_id IN (SELECT id FROM held) OR r.end_id IN (SELECT id FROM held))",
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
        if (atKeys.Count == 0) return [];
        RequireGraph(graph);
        await using var command = new NpgsqlCommand($"""
            WITH held AS MATERIALIZED (
                SELECT v.id FROM "{graph}"."Entity" v
                  JOIN unnest($1::text[]) AS k(key) ON v.properties::text::jsonb ->> 'key' = k.key),
            edges AS MATERIALIZED (
                SELECT r.properties FROM "{graph}"."Relationship" r WHERE {at}),
            read AS (SELECT properties::text::jsonb AS p FROM edges)
            SELECT DISTINCT p ->> 'scope', p ->> 'key' FROM read
             WHERE p ->> 'scope' IN ($2, 'runtime')
            """, tx.Connection!, tx);
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text, Value = atKeys.ToArray() });
        command.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Text, Value = snapshotScope });
        await using var rows = await command.ExecuteReaderAsync(token);
        var result = new List<(string, string)>();
        while (await rows.ReadAsync(token))
            result.Add((rows.GetString(0), rows.GetString(1)));
        return result;
    }

    /// <summary>Every relationship of the snapshot scope or runtime that leaves one of <paramref name="fromKeys"/> and
    /// reaches one of <paramref name="toKeys"/>, both given in their storage form, ordered by scope and edge key.</summary>
    public static async Task<IReadOnlyList<(string Scope, string EdgeKey, string FromKey, string ToKey)>> EdgesAmongAsync(
        NpgsqlTransaction tx, string graph, IReadOnlyCollection<string> fromKeys, IReadOnlyCollection<string> toKeys,
        string scope, CancellationToken token)
    {
        if (fromKeys.Count > MaxAmongKeys) throw new ArgumentOutOfRangeException(nameof(fromKeys));
        if (toKeys.Count > MaxAmongKeys) throw new ArgumentOutOfRangeException(nameof(toKeys));
        if (fromKeys.Count == 0 || toKeys.Count == 0) return [];
        await using var command = await PrepareAsync(tx, graph, """
            MATCH (a:Entity)-[r:Relationship]->(b:Entity)
            WHERE a.key IN $from AND b.key IN $to AND (r.scope = $scope OR r.scope = 'runtime')
            RETURN r.scope, r.key, a.key, b.key ORDER BY r.scope, r.key, a.key, b.key
            """, "scope ag_catalog.agtype, edge_key ag_catalog.agtype, from_key ag_catalog.agtype, to_key ag_catalog.agtype",
            "scope::text, edge_key::text, from_key::text, to_key::text",
            new { from = fromKeys.ToArray(), to = toKeys.ToArray(), scope }, token);
        await using var rows = await command.ExecuteReaderAsync(token);
        var result = new List<(string, string, string, string)>();
        while (await rows.ReadAsync(token))
            result.Add((rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3)));
        return result;
    }

    public static async Task<IReadOnlyList<string>> ReadActiveEdgesAsync(NpgsqlTransaction tx, string graph,
        string scope, CancellationToken token)
    {
        await using var command = await PrepareAsync(tx, graph, """
            MATCH (a:Entity)-[r:Relationship]->(b:Entity)
            WHERE r.scope = $scope OR r.scope = 'runtime'
            RETURN r.scope, r.key, a.key, b.key ORDER BY r.scope, r.key, a.key, b.key
            """, "scope ag_catalog.agtype, edge_key ag_catalog.agtype, from_key ag_catalog.agtype, to_key ag_catalog.agtype",
            "scope::text, edge_key::text, from_key::text, to_key::text", new { scope }, token);
        await using var rows = await command.ExecuteReaderAsync(token);
        var results = new List<string>();
        while (await rows.ReadAsync(token))
            results.Add(WorkspaceSql.Json(new[] { rows.GetString(0), rows.GetString(1), rows.GetString(2), rows.GetString(3) }));
        return results;
    }

    private static async Task WriteAsync(NpgsqlTransaction tx, string graph, string cypher, object args,
        CancellationToken token)
    {
        await using var command = await PrepareAsync(tx, graph, cypher, "v ag_catalog.agtype", "v", args, token);
        await command.ExecuteNonQueryAsync(token);
    }

    // The graph name is spliced into SQL, so it must be one of the workspace's own: workspace_g and lowercase hex.
    private static void RequireGraph(string graph)
    {
        const string prefix = "workspace_g";
        if (!graph.StartsWith(prefix, StringComparison.Ordinal) || graph.Length is < 12 or > 43 ||
            !graph[prefix.Length..].All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'))
            throw new InvalidOperationException("Invalid internal workspace graph name.");
    }

    private static async Task<NpgsqlCommand> PrepareAsync(NpgsqlTransaction tx, string graph, string cypher,
        string columns, string select, object args, CancellationToken token)
    {
        RequireGraph(graph);
        var command = new NpgsqlCommand($"""
            SELECT {select} FROM ag_catalog.cypher('{graph}', $cypher$ {cypher} $cypher$, $1)
                AS result ({columns})
            """, tx.Connection!, tx);
        try
        {
            command.Parameters.Add(new NpgsqlParameter
            {
                NpgsqlDbType = NpgsqlDbType.Unknown,
                Value = WorkspaceSql.Json(args)
            });
            await command.PrepareAsync(token);
            return command;
        }
        catch
        {
            await command.DisposeAsync();
            throw;
        }
    }
}
