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

    public static async Task<SortedSet<string>> CitingIrisAsync(this IImpactSnapshotReader reader, string sourceId,
        string nodeIri, CancellationToken token)
    {
        var irises = new SortedSet<string>(StringComparer.Ordinal);
        await foreach (var cite in reader.RowsAsync(new("citation", sourceId, nodeIri), token))
            if (cite.From is { } iri) irises.Add(iri);
        return irises;
    }

    public static async Task<(bool Supported, string Reason)> SupportAsync(this IImpactSnapshotReader reader,
        string sourceId, string nodeIri, CancellationToken token)
    {
        if (await reader.FindAsync("mapping", sourceId, nodeIri, token) is not null) return (true, "Reviewed mapping");
        var roles = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var iri in await reader.CitingIrisAsync(sourceId, nodeIri, token))
        {
            var evidence = await reader.FindAsync("evidence", sourceId, iri, token, last: true);
            if ((string?)evidence?["role"] is { Length: > 0 } role) roles.Add(role);
        }
        return roles.Count > 0
            ? (true, "Verified evidence: " + string.Join(", ", roles))
            : (false, "No verified evidence or supported mapping");
    }
}

internal sealed record ImpactEvidenceFile(string Sha256, long Bytes, EvidenceFileDescription? Description);
