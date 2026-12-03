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

    private const int NeighbourPage = 101;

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
    /// endpoint are left out, as traversal leaves them out by default.
    /// </summary>
    public static async Task<ArrangementSlice> SliceAsync(NpgsqlTransaction tx, ProjectionState state,
        IReadOnlyList<PublishedKey> ordered, int page, CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var start = page * PageSize;
        var slice = ordered.Skip(start).Take(PageSize).ToArray();
        // The slice resolves in one batch, as traversal resolves each key (ResolveEndpointAsync's two reads).
        var endpoints = await GraphQueries.EndpointsAsync(tx, state, slice, token);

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

        // Every published relationship's record in one read, rather than one ReadPublishedAsync per edge.
        var published = await GraphQueries.ReadPublishedManyAsync(tx, state,
            edges.Where(edge => edge.Scope != "runtime").Select(edge => edge.EdgeKey).ToArray(), token);
        var steps = new List<TraversalStep>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (scope, edgeKey, _, _) in edges)
        {
            if (scope == "runtime")
            {
                if (!seen.Add("r:" + edgeKey)) continue;
                var runtime = await ContributionStore.FindAsync(tx, state, Guid.Parse(edgeKey), token);
                if (runtime is not { Relationship: { } relationship, Removed: false })
                    throw new InvalidOperationException("AGE edge lacks an active runtime relationship.");
                var from = await ResolveAsync(relationship.From) ??
                    throw new InvalidOperationException("Missing recorded runtime endpoint.");
                var to = await ResolveAsync(relationship.To) ??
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

        async Task<EndpointContext?> ResolveAsync(PublishedKey key)
        {
            if (endpoints.TryGetValue(key.StorageKey, out var known)) return known;
            return endpoints[key.StorageKey] = await GraphQueries.EndpointAsync(tx, state, key, token);
        }
    }

    /// <summary>
    /// Lowercase hex SHA-256 over the sorted, <c>\n</c>-joined identities of every relationship a held key has in
    /// the direction: <c>p:&lt;edge storage key&gt;</c> for the active snapshot's relationships, and
    /// <c>r:&lt;guid D&gt;</c> for runtime relationships whose endpoints are both available, as traversal decides by
    /// default. Identities are compared ordinally and counted once.
    /// </summary>
    public static async Task<string> FingerprintAsync(NpgsqlTransaction tx, ProjectionState state,
        IReadOnlyCollection<PublishedKey> keys, string direction, CancellationToken token)
    {
        var snapshot = state.RequireSnapshot();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var available = new Dictionary<string, bool>(StringComparer.Ordinal);
        var seenRuntime = new HashSet<string>(StringComparer.Ordinal);
        foreach (var at in keys.Select(key => key.StorageKey).Distinct(StringComparer.Ordinal))
        {
            foreach (var edgeKey in await EdgeKeysAsync(tx, state.GraphName, at, snapshot, direction, token))
                identities.Add("p:" + edgeKey);
            foreach (var edgeKey in await EdgeKeysAsync(tx, state.GraphName, at, "runtime", direction, token))
            {
                if (!seenRuntime.Add(edgeKey)) continue;
                var runtime = await ContributionStore.FindAsync(tx, state, Guid.Parse(edgeKey), token);
                if (runtime is not { Relationship: { } relationship, Removed: false })
                    throw new InvalidOperationException("AGE edge lacks an active runtime relationship.");
                if (await AvailableAsync(relationship.From) && await AvailableAsync(relationship.To))
                    identities.Add("r:" + runtime.Id.ToString("D"));
            }
        }

        var text = string.Join('\n', identities.Order(StringComparer.Ordinal));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

        async Task<bool> AvailableAsync(PublishedKey key)
        {
            if (available.TryGetValue(key.StorageKey, out var known)) return known;
            var entity = await ContributionStore.ResolveEndpointAsync(tx, state, key, token);
            return available[key.StorageKey] = entity is not null && entity.Provenance.SnapshotId == snapshot;
        }
    }

    private static async Task<List<string>> EdgeKeysAsync(NpgsqlTransaction tx, string graph, string at, string scope,
        string direction, CancellationToken token)
    {
        var keys = new List<string>();
        var after = "";
        while (true)
        {
            var page = await AgeGraph.NeighborsAsync(tx, graph, at, scope, direction, token, after, NeighbourPage);
            keys.AddRange(page.Select(row => row.EdgeKey));
            if (page.Count < NeighbourPage) return keys;
            after = page[^1].EdgeKey;
        }
    }
}

/// <summary>One open page's entities, relationships and unavailable keys.</summary>
internal sealed record ArrangementSlice(IReadOnlyList<TraversalEntity> Entities, IReadOnlyList<TraversalStep> Relationships,
    IReadOnlyList<PublishedKey> Unavailable);
