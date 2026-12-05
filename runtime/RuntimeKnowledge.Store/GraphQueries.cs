using System.Data;
using System.Text.Json;
using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

public sealed class GraphQueries(Db db)
{
    private const int MaxPaths = 100;

    private const int MaxExaminedSteps = 1000;

    public async Task<InventoryPage> InventoryAsync(PageRequest request, CancellationToken cancellationToken,
        IReadOnlyCollection<string>? kinds = null)
    {
        if (request.Limit is < 1 or > 100)
            throw new WorkspaceException("invalidLimit", "Inventory limit must be from 1 to 100.");
        var filter = InventoryFilter(kinds);
        var recordKinds = (filter.Count == 0 ? InventoryKinds.All : filter).SelectMany(RecordKinds).ToArray();
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var state = await ReadStateAsync(tx, cancellationToken);
        var snapshot = state.RequireSnapshot();
        var after = DecodeCursor(request, snapshot, filter);
        var entities = new List<PublishedEntity>();
        var types = new List<RelationshipType>();
        var relationships = new List<PublishedEdge>();
        string? last = null;
        var more = false;
        await using (var command = Command(tx, """
            SELECT record_key, kind, body::text FROM workspace_projection.published_records
             WHERE generation = $1 AND snapshot_id = $2 AND record_key > $3
               AND kind = ANY($5)
             ORDER BY record_key LIMIT $4
            """, state.Generation, snapshot, after, request.Limit + 1, recordKinds))
        await using (var rows = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await rows.ReadAsync(cancellationToken))
            {
                if (entities.Count + types.Count + relationships.Count == request.Limit)
                {
                    more = true;
                    break;
                }
                last = rows.GetString(0);
                var body = rows.GetString(2);
                switch (rows.GetString(1))
                {
                    case "concept" or "node":
                        entities.Add(ReadJson<PublishedEntity>(body));
                        break;
                    case "relationshipType":
                        types.Add(ReadJson<RelationshipType>(body));
                        break;
                    default:
                        relationships.Add(ReadJson<PublishedEdge>(body));
                        break;
                }
            }
        }

        var cursor = more ? Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(
            new InventoryCursor(snapshot, request.Limit, last!, filter.Count == 0 ? null : filter), WorkspaceJson.Options)) : null;
        return new InventoryPage(snapshot, entities, types, await GapsAsync(tx, state, cancellationToken), cursor, relationships);
    }

    public async Task<TraversalResult> TraverseAsync(TraversalRequest request, CancellationToken cancellationToken) =>
        await TraverseAsync(request, cancellationToken, null);

    internal async Task<TraversalResult> TraverseAsync(TraversalRequest request, CancellationToken cancellationToken,
        TraversalCounters? counters)
    {
        await using var connection = await db.OpenAsync(cancellationToken);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var state = await ReadStateAsync(tx, cancellationToken);
        var journalHead = await ReadJournalPositionAsync(tx, cancellationToken);
        return await TraverseAsync(tx, state, journalHead, request, cancellationToken, counters);
    }

    internal static async Task<TraversalResult> TraverseAsync(NpgsqlTransaction tx, ProjectionState state, long journalHead,
        TraversalRequest request, CancellationToken cancellationToken, TraversalCounters? counters = null)
    {
        var budget = counters?.Budget ?? MaxExaminedSteps;
        var counter = counters ?? new TraversalCounters();
        if (request.Start is null || request.MaxDepth is < 1 or > 8 ||
            request.Direction is not ("outgoing" or "incoming" or "both"))
            throw new WorkspaceException("invalidTraversal", "Traversal requires a start, a valid direction and a depth from 1 to 8.");
        var examined = 0;
        var queries = 0;
        var restorations = 0;
        var restoredEdges = new Dictionary<string, PublishedEdge>(StringComparer.Ordinal);
        var restoredRuntime = new Dictionary<string, (RuntimeContribution Runtime, RelationshipData Relationship)>(StringComparer.Ordinal);
        var restoredEndpoints = new Dictionary<string, EndpointContext?>(StringComparer.Ordinal);
        var snapshot = state.RequireSnapshot();
        TraversalCursorPayload? resume = null;
        if (request.Cursor is not null)
            resume = TraversalCursor.Decode(request.Cursor, request, snapshot, journalHead);

        if (request.Start.Kind is not ("concept" or "node" or "relationshipType"))
            throw new WorkspaceException("invalidTraversal", "Choose a published entity to start traversal.");

        var origin = await ResolveAsync(request.Start);
        if (resume is null && (origin is null || (!request.IncludeUnavailable && !origin.Available)))
            throw new WorkspaceException("entityNotFound", "The traversal start is unavailable.");

        var result = new List<TraversalPath>();
        var reached = new Dictionary<PublishedKey, EndpointContext>();
        if (origin is not null) reached[origin.Key] = origin;
        var attempted = new List<string>();
        // Restored pending paths stay as references until dequeued, so a page pays only for the nodes it expands.
        var queue = new Queue<QueuedNode>();
        WalkNode? active = null;

        if (resume is null)
        {
            var start = new WalkNode(request.Start.StorageKey, [], [], new HashSet<string>(StringComparer.Ordinal) { request.Start.StorageKey });
            queue.Enqueue(new QueuedNode(start.Refs, start));
        }
        else
        {
            var refs = resume.Resume.Refs;
            foreach (var pending in resume.Resume.Pending)
            {
                if (pending.Path.Count >= request.MaxDepth) throw InvalidResume();
                queue.Enqueue(new QueuedNode(pending.Path.Select(index => refs[index]).ToArray(), null));
            }
            if (resume.Resume.Current is { } current)
            {
                active = await RebuildAsync(current.Path.Select(index => refs[index]).ToArray());
                active.Scope = current.Scope == "runtime" ? 1 : 0;
                active.After = current.After;
            }
        }

        var exhausted = false;
        while (!exhausted)
        {
            if (result.Count >= MaxPaths || examined + restorations >= budget) break;
            if (active is null)
            {
                if (!queue.TryPeek(out var next)) { exhausted = true; break; }
                // The first restoration on a page always runs; the budget exceeds any one path's worst case.
                if (next.Walk is null && examined + restorations > 0 &&
                    examined + restorations + RestorationCeiling(next.Refs) > budget) break;
                queue.Dequeue();
                active = next.Walk ?? await RebuildAsync(next.Refs);
            }
            if (!attempted.Contains(active.At)) attempted.Add(active.At);

            var stop = false;
            while (active.Scope < 2 && !stop)
            {
                var scope = active.Scope == 0 ? snapshot : "runtime";
                var fetchLimit = Math.Min(101, budget - examined - restorations);
                // Filtered rows take no path slot, so slot-capping them costs a round trip per row.
                if (active.Scope == 0 || request.IncludeUnavailable)
                    fetchLimit = Math.Min(fetchLimit, MaxPaths - result.Count);
                if (fetchLimit <= 0) { stop = true; break; }
                var neighbors = await AgeGraph.NeighborsAsync(tx, state.GraphName, active.At, scope,
                    request.Direction, cancellationToken, active.After, fetchLimit);
                queries++;
                examined += neighbors.Count;
                if (neighbors.Count == 0) { active.Scope++; active.After = ""; continue; }
                foreach (var (edgeKey, nextKey) in neighbors)
                {
                    active.After = edgeKey;
                    TraversalStep? step = null;
                    string? reference = null;
                    if (active.Scope == 0)
                    {
                        var raw = await ReadPublishedAsync(tx, state, edgeKey, cancellationToken) ??
                            throw new InvalidOperationException("AGE edge lacks a published record.");
                        var edge = ReadJson<PublishedEdge>(raw);
                        step = PublishedStep(edge, DirectionOf(edge.From, active.At));
                        reference = "p:" + edge.Key.StorageKey;
                    }
                    else
                    {
                        var runtime = await ContributionStore.FindAsync(tx, state, Guid.Parse(edgeKey), cancellationToken);
                        if (runtime is not { Relationship: { } relationship, Removed: false })
                            throw new InvalidOperationException("AGE edge lacks an active runtime relationship.");
                        var from = await ResolveAsync(relationship.From) ??
                            throw new InvalidOperationException("Missing recorded runtime endpoint.");
                        var to = await ResolveAsync(relationship.To) ??
                            throw new InvalidOperationException("Missing recorded runtime endpoint.");
                        var unavailable = !from.Available || !to.Available;
                        if (unavailable && !request.IncludeUnavailable) continue;
                        step = RuntimeStep(runtime, relationship, from, to, DirectionOf(relationship.From, active.At));
                        reference = "r:" + runtime.Id.ToString("D");
                    }
                    var steps = active.Steps.Append(step).ToArray();
                    result.Add(new TraversalPath(steps));
                    foreach (var key in new[] { step.From, step.To })
                        if (!reached.ContainsKey(key) && await ResolveAsync(key) is { } endpoint)
                            reached.Add(key, endpoint);
                    if (steps.Length < request.MaxDepth && !active.Visited.Contains(nextKey))
                    {
                        var visited = new HashSet<string>(active.Visited, StringComparer.Ordinal) { nextKey };
                        var queued = new WalkNode(nextKey, steps, [.. active.Refs, reference], visited);
                        queue.Enqueue(new QueuedNode(queued.Refs, queued));
                    }
                    if (result.Count >= MaxPaths) { stop = true; break; }
                }
                if (!stop && neighbors.Count < fetchLimit) { active.Scope++; active.After = ""; }
            }
            if (active.Scope >= 2) active = null;
            else break;
        }

        string? nextCursor = null;
        var truncated = false;
        if (!exhausted)
        {
            if (active is not null || queue.Count > 0)
            {
                nextCursor = EncodeResume(request, snapshot, journalHead, active, queue, counters?.MaxCursorChars ?? TraversalCursor.MaxCursorChars);
                truncated = true;
            }
        }
        if (result.Count == 0)
            foreach (var at in attempted)
            {
                var key = KeyFromStorage(at, request.Start);
                if (key is not null && !reached.ContainsKey(key) && await ResolveAsync(key) is { } endpoint)
                    reached.Add(key, endpoint);
            }

        var entities = reached.Values.Select(endpoint =>
            new TraversalEntity(endpoint.Key, endpoint.Label, endpoint.Provenance, endpoint.Available, ContributionPage.Empty)).ToArray();
        counter.ExaminedSteps = examined;
        counter.NeighbourQueries = queries;
        counter.RestorationLookups = restorations;
        return new TraversalResult(snapshot, result, await GapsAsync(tx, state, cancellationToken), truncated, entities, nextCursor);

        static string DirectionOf(PublishedKey from, string at) => from.StorageKey == at ? "outgoing" : "incoming";

        static PublishedKey? KeyFromStorage(string storage, PublishedKey sample)
        {
            try
            {
                var parts = JsonSerializer.Deserialize<string[]>(storage, WorkspaceJson.Options);
                return parts is { Length: 3 } ? new PublishedKey(parts[0], parts[1], parts[2]) : null;
            }
            catch (JsonException) { return null; }
        }

        string EncodeResume(TraversalRequest req, string snap, long journal, WalkNode? current, Queue<QueuedNode> rest, int maxCursorChars)
        {
            var refs = new List<string>();
            var index = new Dictionary<string, int>(StringComparer.Ordinal);
            int RefIndex(string reference)
            {
                if (!index.TryGetValue(reference, out var idx)) { idx = refs.Count; refs.Add(reference); index[reference] = idx; }
                return idx;
            }
            TraversalCurrent? encodedCurrent = null;
            if (current is not null)
                encodedCurrent = new TraversalCurrent(current.Refs.Select(RefIndex).ToArray(),
                    current.Scope == 1 ? "runtime" : "snapshot", current.After);
            var pendingEncoded = rest.Select(node => new TraversalPending(node.Refs.Select(RefIndex).ToArray())).ToArray();
            return TraversalCursor.Encode(new TraversalCursorPayload(1, req.Start.StorageKey, req.Direction,
                req.MaxDepth, req.IncludeUnavailable, snap, journal,
                new TraversalResume(refs, pendingEncoded, encodedCurrent)), maxCursorChars);
        }

        // A restored path costs one lookup per uncached published step and up to three per uncached runtime step
        // (the contribution and its two endpoints).
        int RestorationCeiling(IReadOnlyList<string> references) => references.Sum(reference =>
            restoredEdges.ContainsKey(reference) || restoredRuntime.ContainsKey(reference) ? 0
                : reference.StartsWith("p:", StringComparison.Ordinal) ? 1 : 3);

        async Task<EndpointContext?> RestoreEndpointAsync(PublishedKey key)
        {
            if (restoredEndpoints.TryGetValue(key.StorageKey, out var known)) return known;
            restorations++;
            return restoredEndpoints[key.StorageKey] = await ResolveAsync(key);
        }

        // A restored path must be a walk the forward traversal could have queued: each step touches the node
        // reached so far in the requested direction, reaches an unvisited node, stays in scope, and the path is
        // still shorter than maxDepth. Anything else is not a continuation the caller could have requested.
        async Task<WalkNode> RebuildAsync(IReadOnlyList<string> path)
        {
            if (path.Count >= request.MaxDepth) throw InvalidResume();
            var steps = new List<TraversalStep>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { request.Start.StorageKey };
            var at = request.Start.StorageKey;
            foreach (var reference in path)
            {
                TraversalStep step;
                if (reference.StartsWith("p:", StringComparison.Ordinal))
                {
                    if (!restoredEdges.TryGetValue(reference, out var edge))
                    {
                        restorations++;
                        var raw = await ReadPublishedAsync(tx, state, reference[2..], cancellationToken) ??
                            throw InvalidResume();
                        restoredEdges[reference] = edge = ReadJson<PublishedEdge>(raw);
                    }
                    step = PublishedStep(edge, DirectionOf(edge.From, at));
                }
                else
                {
                    if (!restoredRuntime.TryGetValue(reference, out var found))
                    {
                        if (!Guid.TryParse(reference[2..], out var id)) throw InvalidResume();
                        restorations++;
                        var contribution = await ContributionStore.FindAsync(tx, state, id, cancellationToken);
                        if (contribution is not { Relationship: { } restored, Removed: false }) throw InvalidResume();
                        restoredRuntime[reference] = found = (contribution, restored);
                    }
                    var (runtime, relationship) = found;
                    var from = await RestoreEndpointAsync(relationship.From) ?? throw InvalidResume();
                    var to = await RestoreEndpointAsync(relationship.To) ?? throw InvalidResume();
                    var unavailable = !from.Available || !to.Available;
                    if (unavailable && !request.IncludeUnavailable) throw InvalidResume();
                    step = RuntimeStep(runtime, relationship, from, to, DirectionOf(relationship.From, at));
                }
                var outgoing = step.From.StorageKey == at;
                var incoming = step.To.StorageKey == at;
                if (request.Direction == "outgoing" ? !outgoing : request.Direction == "incoming" ? !incoming : !outgoing && !incoming)
                    throw InvalidResume();
                var next = outgoing ? step.To.StorageKey : step.From.StorageKey;
                if (!visited.Add(next)) throw InvalidResume();
                steps.Add(step);
                at = next;
            }
            return new WalkNode(at, steps, path, visited);
        }

        static WorkspaceException InvalidResume() =>
            new("invalidCursor", "The traversal cursor is not valid. Restart the traversal from the first page.");

        Task<EndpointContext?> ResolveAsync(PublishedKey key) => EndpointAsync(tx, state, key, cancellationToken);
    }

    /// <summary>Resolves an entity as traversal does: available when its record comes from the active snapshot.</summary>
    internal static async Task<EndpointContext?> EndpointAsync(NpgsqlTransaction tx, ProjectionState state,
        PublishedKey key, CancellationToken token)
    {
        var entity = await ContributionStore.ResolveEndpointAsync(tx, state, key, token);
        return entity is null ? null : new EndpointContext(key, entity.Label, entity.Provenance,
            entity.Provenance.SnapshotId == state.RequireSnapshot());
    }

    /// <summary><see cref="EndpointAsync"/> for many keys in at most two round trips, keyed by storage key; a key that
    /// does not resolve maps to null.</summary>
    internal static async Task<Dictionary<string, EndpointContext?>> EndpointsAsync(NpgsqlTransaction tx,
        ProjectionState state, IReadOnlyCollection<PublishedKey> keys, CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var entities = await ContributionStore.ResolveEndpointsAsync(tx, state, keys, token);
        var endpoints = new Dictionary<string, EndpointContext?>(StringComparer.Ordinal);
        foreach (var key in keys)
            endpoints[key.StorageKey] = entities.TryGetValue(key.StorageKey, out var entity)
                ? new EndpointContext(key, entity.Label, entity.Provenance, entity.Provenance.SnapshotId == snapshot)
                : null;
        return endpoints;
    }

    /// <summary>A published relationship as a traversal step, with its direction relative to the node walked from.</summary>
    internal static TraversalStep PublishedStep(PublishedEdge edge, string direction) =>
        new(edge.Key, null, edge.From, edge.To, edge.Label, direction, "published", edge.Provenance, Context: edge.Context);

    /// <summary>A runtime relationship as a traversal step, marking it when either endpoint is unavailable.</summary>
    internal static TraversalStep RuntimeStep(RuntimeContribution runtime, RelationshipData relationship,
        EndpointContext from, EndpointContext to, string direction) =>
        new(null, runtime.Id, relationship.From, relationship.To, relationship.Label, direction, "runtime", null,
            !from.Available || !to.Available,
            !from.Available ? from.Provenance.SnapshotId : !to.Available ? to.Provenance.SnapshotId : null,
            Contribution: runtime, FromEndpoint: from, ToEndpoint: to);

    private sealed class WalkNode(string at, IReadOnlyList<TraversalStep> steps, IReadOnlyList<string> refs, HashSet<string> visited)
    {
        public string At { get; } = at;
        public IReadOnlyList<TraversalStep> Steps { get; } = steps;
        public IReadOnlyList<string> Refs { get; } = refs;
        public HashSet<string> Visited { get; } = visited;
        public int Scope { get; set; }
        public string After { get; set; } = "";
    }

    /// <summary>A queued expansion: walked this request, or restored from the cursor as references only.</summary>
    private sealed record QueuedNode(IReadOnlyList<string> Refs, WalkNode? Walk);

    internal static async Task<EntityDetail> EntityDetailAsync(NpgsqlTransaction tx, ProjectionState state,
        PublishedKey key, CancellationToken token)
    {
        if (key?.Kind is not ("concept" or "node" or "relationshipType"))
            throw new WorkspaceException("entityNotFound", "Select a published entity or relationship type.");
        var snapshot = state.RequireSnapshot();
        var entity = await ContributionStore.ResolveEndpointAsync(tx, state, key, token) ??
            throw new WorkspaceException("entityNotFound", "Published entity was not found.");
        return new EntityDetail(snapshot, entity, entity.Provenance.SnapshotId == snapshot,
            ContributionPage.Empty);
    }

    public async Task<RelationshipDetail> RelationshipDetailAsync(RelationshipDetailRequest request,
        CancellationToken token)
    {
        await using var connection = await db.OpenAsync(token);
        await using var tx = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead, token);
        var state = await ReadStateAsync(tx, token);
        return await RelationshipDetailAsync(tx, state, request, token);
    }

    internal static async Task<RelationshipDetail> RelationshipDetailAsync(NpgsqlTransaction tx, ProjectionState state,
        RelationshipDetailRequest request, CancellationToken token)
    {
        if ((request.Key is null) == (request.RuntimeId is null))
            throw new WorkspaceException("invalidRelationship", "Choose one published or runtime relationship.");
        var snapshot = state.RequireSnapshot();
        if (request.RuntimeId is Guid runtimeId)
        {
            var current = await ContributionStore.FindAsync(tx, state, runtimeId, token);
            if (current is not { Removed: false, Relationship: { } relationship })
                throw new WorkspaceException("relationshipNotFound", "Runtime relationship was not found.");
            var from = await EndpointAsync(relationship.From);
            var to = await EndpointAsync(relationship.To);
            return new RelationshipDetail(snapshot, RuntimeStep(current, relationship, from, to, "outgoing"));
        }

        var key = request.Key!;
        var raw = key.Kind is "assertion" or "reviewedLink" or "denotation" or "c4Binding"
            ? await ReadPublishedAsync(tx, state, key.StorageKey, token) : null;
        if (raw is null) throw new WorkspaceException("relationshipNotFound", "Published relationship was not found.");
        var edge = ReadJson<PublishedEdge>(raw);
        return new RelationshipDetail(snapshot, new TraversalStep(edge.Key, null, edge.From, edge.To,
            edge.Label, "outgoing", "published", edge.Provenance, Context: edge.Context, CodificationPage: ContributionPage.Empty));

        async Task<EndpointContext> EndpointAsync(PublishedKey endpoint) =>
            await GraphQueries.EndpointAsync(tx, state, endpoint, token) ??
                throw new InvalidOperationException("Missing recorded runtime endpoint.");
    }

    internal static async Task<long> ReadJournalPositionAsync(NpgsqlTransaction tx, CancellationToken token) =>
        (long)(await ScalarAsync(tx, "SELECT position FROM workspace_journal.head WHERE singleton", token)
            ?? throw new InvalidOperationException("Journal head is missing."));

    internal static async Task<string?> ReadPublishedAsync(NpgsqlTransaction tx, ProjectionState state,
        string key, CancellationToken token) => (string?)await ScalarAsync(tx, """
            SELECT body::text FROM workspace_projection.published_records
                WHERE generation = $1 AND snapshot_id = $2 AND record_key = $3
            """, token, state.Generation, state.RequireSnapshot(), key);

    /// <summary><see cref="ReadPublishedAsync"/> for many keys in one round trip, keyed by record key; keys without a
    /// record in the active snapshot are absent.</summary>
    internal static async Task<Dictionary<string, string>> ReadPublishedManyAsync(NpgsqlTransaction tx,
        ProjectionState state, IReadOnlyCollection<string> keys, CancellationToken token)
    {
        var bodies = new Dictionary<string, string>(StringComparer.Ordinal);
        if (keys.Count == 0) return bodies;
        await using var command = Command(tx, """
            SELECT record_key, body::text FROM workspace_projection.published_records
                WHERE generation = $1 AND snapshot_id = $2 AND record_key = ANY($3::text[])
            """, state.Generation, state.RequireSnapshot(), keys.Distinct(StringComparer.Ordinal).ToArray());
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token)) bodies[rows.GetString(0)] = rows.GetString(1);
        return bodies;
    }

    // The stored record kinds behind each inventory kind a caller can filter by.
    private static IEnumerable<string> RecordKinds(string kind) => kind switch
    {
        "relationship" => ["assertion", "reviewedLink", "denotation", "c4Binding"],
        _ => [kind]
    };

    private static List<string> InventoryFilter(IReadOnlyCollection<string>? kinds)
    {
        if (kinds is null) return [];
        if (kinds.FirstOrDefault(kind => !InventoryKinds.All.Contains(kind)) is { } unknown)
            throw new WorkspaceException("invalidKind",
                $"Unknown inventory kind '{unknown}'. Use {string.Join(", ", InventoryKinds.All)}.");
        return [.. kinds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static string DecodeCursor(PageRequest request, string snapshot, IReadOnlyList<string> filter)
    {
        if (request.Cursor is null) return "";
        if (request.Cursor.Length > 8192) throw new WorkspaceException("invalidCursor", "Invalid inventory cursor.");
        InventoryCursor cursor;
        try
        {
            cursor = JsonSerializer.Deserialize<InventoryCursor>(Convert.FromBase64String(request.Cursor),
                WorkspaceJson.Options) ?? throw new FormatException();
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new WorkspaceException("invalidCursor", "Invalid inventory cursor.");
        }
        if (cursor.Snapshot != snapshot || cursor.Limit != request.Limit)
            throw new WorkspaceException("staleCursor", "The snapshot or page size has changed. Start a new inventory query.");
        if (string.IsNullOrEmpty(cursor.LastKey)) throw new WorkspaceException("invalidCursor", "Invalid inventory cursor.");
        if (!(cursor.Kinds ?? []).SequenceEqual(filter, StringComparer.Ordinal))
            throw new WorkspaceException("invalidCursor", "This cursor belongs to a different kind filter. Repeat the kinds it was issued with.");
        return cursor.LastKey;
    }

    private sealed record InventoryCursor(string Snapshot, int Limit, string LastKey, IReadOnlyList<string>? Kinds = null);

}
