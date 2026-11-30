using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace RuntimeKnowledge.Impact.Model;

internal static class ImpactReadData
{
    public static async IAsyncEnumerable<ImpactRow> RowsAsync(this IImpactSnapshotReader reader, ImpactRowQuery query,
        [EnumeratorCancellation] CancellationToken token)
    {
        ImpactRowCursor? after = null;
        do
        {
            var window = await reader.ReadWindowAsync(query, after, token);
            foreach (var row in window.Rows) yield return row;
            after = window.Next;
        } while (after is not null);
    }

    public static Task<JsonNode?> BodyAsync(this IImpactSnapshotReader reader, ImpactRow row, CancellationToken token) =>
        row.Body is { } body ? Task.FromResult(JsonNode.Parse(body)) : reader.ReadLargeRowAsync(row.Ordinal,
            async (text, cancellation) => JsonNode.Parse(await text.ReadToEndAsync(cancellation)), token);

    public static async Task<JsonObject?> FindAsync(this IImpactSnapshotReader reader, string kind, string? sourceId,
        string? itemKey, CancellationToken token, bool last = false)
    {
        ImpactRow? found = null;
        await foreach (var row in reader.RowsAsync(new(kind, sourceId, itemKey), token))
        {
            found = row;
            if (!last) break;
        }
        return found is null ? null : (await reader.BodyAsync(found, token))?.AsObject();
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<ImpactEvidenceFile?> FileAsync(this IImpactSnapshotReader reader, string role, string sourceId,
        string path, CancellationToken token)
    {
        var file = await reader.FindAsync(role, sourceId, path, token);
        return file?.Deserialize<ImpactEvidenceFile>(Json);
    }

    public static async IAsyncEnumerable<string> CitingIrisAsync(this IImpactSnapshotReader reader,
        string sourceId, string nodeIri, [EnumeratorCancellation] CancellationToken token)
    {
        string? previous = null;
        var query = new ImpactRowQuery("citation", sourceId, nodeIri, Order: ImpactRowOrder.Reverse);
        await foreach (var cite in reader.RowsAsync(query, token))
        {
            if (cite.From is not { } iri || iri == previous) continue;
            previous = iri;
            yield return iri;
        }
    }

    public static async Task<Dictionary<string, (bool Supported, string Reason)>> SupportsAsync(
        this IImpactSnapshotReader reader, string sourceId, string[] keys, CancellationToken token)
    {
        var reviewed = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var row in reader.RowsAsync(new("mapping", sourceId, ItemKeys: keys), token))
            reviewed.Add(row.ItemKey);

        var roles = keys.ToDictionary(key => key, _ => new SortedSet<string>(StringComparer.Ordinal), StringComparer.Ordinal);
        var remaining = keys.Where(key => !reviewed.Contains(key)).ToArray();
        string? previous = null, role = null;
        if (remaining.Length > 0)
        {
            var citations = new ImpactRowQuery("citation", sourceId, ItemKeys: remaining, Order: ImpactRowOrder.Reverse);
            await foreach (var cite in reader.RowsAsync(citations, token))
            {
                if (cite.From is not { } iri) continue;
                if (previous != iri)
                {
                    previous = iri;
                    var evidence = await reader.FindAsync("evidence", sourceId, iri, token, last: true);
                    role = (string?)evidence?["role"];
                }
                if (!string.IsNullOrEmpty(role)) roles[cite.ItemKey].Add(role);
            }
        }
        return roles.ToDictionary(item => item.Key, item => reviewed.Contains(item.Key)
            ? (true, "Reviewed mapping") : Reason(item.Value), StringComparer.Ordinal);
    }

    public static async Task<bool> IsSupportedAsync(this IImpactSnapshotReader reader,
        string sourceId, string nodeIri, CancellationToken token)
    {
        if (await reader.FindAsync("mapping", sourceId, nodeIri, token) is not null) return true;
        await foreach (var iri in reader.CitingIrisAsync(sourceId, nodeIri, token))
        {
            var evidence = await reader.FindAsync("evidence", sourceId, iri, token, last: true);
            if ((string?)evidence?["role"] is { Length: > 0 }) return true;
        }
        return false;
    }

    private static (bool Supported, string Reason) Reason(SortedSet<string> roles) => roles.Count > 0
        ? (true, "Verified evidence: " + string.Join(", ", roles))
        : (false, "No verified evidence or supported mapping");
}

internal sealed record ImpactEvidenceFile(string Sha256, long Bytes, EvidenceFileDescription? Description);
