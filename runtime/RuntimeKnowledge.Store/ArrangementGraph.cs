using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RuntimeKnowledge.Contracts;
using static RuntimeKnowledge.Store.WorkspaceSql;

namespace RuntimeKnowledge.Store;

/// <summary>Graph reads for saved arrangements (ADR 0050).</summary>
internal static class ArrangementGraph
{
    /// <summary>Held entities per open page (Global constraints).</summary>
    public const int PageSize = 200;

    /// <summary>
    /// The order in which an arrangement opens: the focus first, then every other held key by squared distance from
    /// the focus's saved position, then by the key's storage form with ordinal comparison.
    /// </summary>
    public static IReadOnlyList<PublishedKey> Order(IReadOnlyList<HeldPosition> positions, PublishedKey focus)
    {
        var origin = positions.Single(position => position.Key.StorageKey == focus.StorageKey);
        var rest = positions.Where(position => position.Key.StorageKey != origin.Key.StorageKey)
            .Select(position => (position.Key, Storage: position.Key.StorageKey,
                Distance: (position.X - origin.X) * (position.X - origin.X) + (position.Y - origin.Y) * (position.Y - origin.Y)))
            .OrderBy(entry => entry.Distance).ThenBy(entry => entry.Storage, StringComparer.Ordinal)
            .Select(entry => entry.Key);
        return [origin.Key, .. rest];
    }

    /// <summary>
    /// One open page of <paramref name="ordered"/> keys: the slice's available entities, resolved as traversal
    /// resolves them; its unavailable keys; and every relationship between the slice and itself or the earlier
    /// slices, built as traversal builds its steps, with the direction <c>outgoing</c> relative to each step's
    /// <c>From</c>. A relationship between held keys on pages <c>i</c> and <c>j</c> is returned only on page
    /// <c>max(i, j)</c>, so each appears exactly once across the pages. Runtime relationships with an unavailable
    /// endpoint are left out, as traversal leaves them out by default. When page one's first key, the focus, is
    /// unavailable, the slice holds only that key, unavailable, and reads no relationships (B24).
    /// </summary>
    public static async Task<ArrangementSlice> SliceAsync(NpgsqlTransaction tx, ProjectionState state,
        IReadOnlyList<PublishedKey> ordered, int page, CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var start = page * PageSize;
        var slice = ordered.Skip(start).Take(PageSize).ToArray();
        // The slice resolves in one batch, as traversal resolves each key (ResolveEndpointAsync's two reads).
        var endpoints = await GraphQueries.EndpointsAsync(tx, state, slice, token);
        if (page == 0 && endpoints[slice[0].StorageKey] is not { Available: true })
            return new ArrangementSlice([], [], [slice[0]], FocusUnavailable: true);

        var entities = new List<TraversalEntity>();
        var unavailable = new List<PublishedKey>();
        foreach (var key in slice)
        {
            if (endpoints[key.StorageKey] is { Available: true } endpoint)
                entities.Add(new TraversalEntity(endpoint.Key, endpoint.Label, endpoint.Provenance, true, ContributionPage.Empty));
            else
                unavailable.Add(key);
        }

        // Slice × slice, then slice × earlier and earlier × slice, one earlier page at a time.
        var sliceKeys = slice.Select(key => key.StorageKey).ToArray();
        var edges = new List<(string Scope, string EdgeKey, string FromKey, string ToKey)>(
            await AgeGraph.EdgesAmongAsync(tx, state.GraphName, sliceKeys, sliceKeys, snapshot, token));
        for (var earlier = 0; earlier < start; earlier += PageSize)
        {
            var earlierKeys = ordered.Skip(earlier).Take(Math.Min(PageSize, start - earlier))
                .Select(key => key.StorageKey).ToArray();
            edges.AddRange(await AgeGraph.EdgesAmongAsync(tx, state.GraphName, sliceKeys, earlierKeys, snapshot, token));
            edges.AddRange(await AgeGraph.EdgesAmongAsync(tx, state.GraphName, earlierKeys, sliceKeys, snapshot, token));
        }

        // Every published relationship's record in one read, rather than one ReadPublishedAsync per edge; likewise every
        // runtime relationship, and every runtime endpoint the slice did not already resolve.
        var published = await GraphQueries.ReadPublishedManyAsync(tx, state,
            edges.Where(edge => edge.Scope != "runtime").Select(edge => edge.EdgeKey).ToArray(), token);
        var runtimeIds = edges.Where(edge => edge.Scope == "runtime").Select(edge => Guid.Parse(edge.EdgeKey)).Distinct().ToArray();
        var runtimes = await RuntimeRelationshipsAsync(tx, state, runtimeIds, token);
        var unresolved = runtimes.Values.SelectMany(runtime => new[] { runtime.Relationship!.From, runtime.Relationship.To })
            .Where(key => !endpoints.ContainsKey(key.StorageKey)).DistinctBy(key => key.StorageKey, StringComparer.Ordinal).ToArray();
        if (unresolved.Length > 0)
            foreach (var (key, endpoint) in await GraphQueries.EndpointsAsync(tx, state, unresolved, token))
                endpoints[key] = endpoint;

        var steps = new List<TraversalStep>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (scope, edgeKey, _, _) in edges)
        {
            if (scope == "runtime")
            {
                if (!seen.Add("r:" + edgeKey)) continue;
                var runtime = runtimes[Guid.Parse(edgeKey)];
                var relationship = runtime.Relationship!;
                var from = endpoints[relationship.From.StorageKey] ??
                    throw new InvalidOperationException("Missing recorded runtime endpoint.");
                var to = endpoints[relationship.To.StorageKey] ??
                    throw new InvalidOperationException("Missing recorded runtime endpoint.");
                if (!from.Available || !to.Available) continue;
                steps.Add(GraphQueries.RuntimeStep(runtime, relationship, from, to, "outgoing"));
            }
            else
            {
                if (!seen.Add("p:" + edgeKey)) continue;
                var raw = published.GetValueOrDefault(edgeKey) ??
                    throw new InvalidOperationException("AGE edge lacks a published record.");
                steps.Add(GraphQueries.PublishedStep(ReadJson<PublishedEdge>(raw), "outgoing"));
            }
        }
        return new ArrangementSlice(entities, steps, unavailable);
    }

    /// <summary>
    /// Lowercase hex SHA-256 over the sorted, <c>\n</c>-joined identities of every relationship a held key has in
    /// the direction: <c>p:&lt;edge storage key&gt;</c> for the active snapshot's relationships, and
    /// <c>r:&lt;guid D&gt;</c> for runtime relationships whose endpoints are both available, as traversal decides by
    /// default. Identities are compared ordinally and counted once. The held keys are read set by set, a bounded
    /// chunk per graph query, and the runtime relationships and their endpoints in one batch each.
    /// </summary>
    public static async Task<string> FingerprintAsync(NpgsqlTransaction tx, ProjectionState state,
        IReadOnlyCollection<PublishedKey> keys, string direction, CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var runtimeKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var chunk in keys.Select(key => key.StorageKey).Distinct(StringComparer.Ordinal).Chunk(FingerprintChunk))
        {
            foreach (var edgeKey in await AgeGraph.EdgeKeysAtAsync(tx, state.GraphName, chunk, snapshot, direction, token))
                identities.Add("p:" + edgeKey);
            runtimeKeys.UnionWith(await AgeGraph.EdgeKeysAtAsync(tx, state.GraphName, chunk, "runtime", direction, token));
        }

        var runtimes = await RuntimeRelationshipsAsync(tx, state, runtimeKeys.Select(Guid.Parse).Distinct().ToArray(), token);
        var resolved = await ContributionStore.ResolveEndpointsAsync(tx, state,
            runtimes.Values.SelectMany(runtime => new[] { runtime.Relationship!.From, runtime.Relationship.To }).ToArray(), token);
        foreach (var runtime in runtimes.Values)
            if (Available(runtime.Relationship!.From) && Available(runtime.Relationship.To))
                identities.Add("r:" + runtime.Id.ToString("D"));

        var text = string.Join('\n', identities.Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        bool Available(PublishedKey key) =>
            resolved.TryGetValue(key.StorageKey, out var entity) && entity.Provenance.SnapshotId == snapshot;
    }

    // The keys of the held entities per fingerprint graph query: AGE checks list membership row by row, so the list is bounded.
    private const int FingerprintChunk = AgeGraph.MaxAmongKeys;

    // Every runtime relationship an AGE edge names, in one read. An edge without an active runtime relationship is a broken
    // projection, as it was when each edge was read on its own.
    private static async Task<Dictionary<Guid, RuntimeContribution>> RuntimeRelationshipsAsync(NpgsqlTransaction tx,
        ProjectionState state, IReadOnlyCollection<Guid> ids, CancellationToken token)
    {
        var found = await ContributionStore.FindManyAsync(tx, state, ids, token);
        foreach (var id in ids)
            if (found.GetValueOrDefault(id) is not { Relationship: not null, Removed: false })
                throw new InvalidOperationException("AGE edge lacks an active runtime relationship.");
        return found;
    }
}
/// <summary>One open page's entities, relationships and unavailable keys, and whether the focus is unavailable.</summary>
internal sealed record ArrangementSlice(IReadOnlyList<TraversalEntity> Entities, IReadOnlyList<TraversalStep> Relationships,
    IReadOnlyList<PublishedKey> Unavailable, bool FocusUnavailable = false);
