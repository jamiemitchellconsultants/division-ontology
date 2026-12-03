using System.Security.Cryptography;
using System.Text;
using Npgsql;
using RuntimeKnowledge.Contracts;

namespace RuntimeKnowledge.Store;

/// <summary>Graph reads for saved arrangements (ADR 0050).</summary>
internal static class ArrangementGraph
{
    private const int NeighbourPage = 101;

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
