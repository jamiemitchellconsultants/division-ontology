using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Json;

namespace RuntimeKnowledge.Impact.Model;

/// <summary>Adapts the verified bundle used by the CLI and parity tests to the projection reader.</summary>
internal sealed class OfflineImpactSnapshotReader(ImpactModel model) : IImpactSnapshotReader
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly Lazy<ILookup<string, (Descriptor Descriptor, int Ordinal)>> _rows = new(() =>
        Descriptors(model).Select((descriptor, ordinal) => (Descriptor: descriptor, Ordinal: ordinal))
            .ToLookup(item => item.Descriptor.Kind, StringComparer.Ordinal));
    private readonly Lazy<Dictionary<string, SourceModel>> _sources = new(() =>
        model.Sources.ToDictionary(source => source.Id, StringComparer.Ordinal));
    public ImpactSnapshotIdentity Identity { get; } = new(Guid.Empty, model.Bundle.Id, 2);

    public Task<ImpactRowWindow> ReadWindowAsync(ImpactRowQuery query, ImpactRowCursor? after, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(query.WindowBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(query.WindowBytes, ImpactReaderLimits.WindowBytes);
        var matches = _rows.Value[query.Kind]
            .Where(item => (query.SourceId is null || item.Descriptor.Source == query.SourceId)
                && (query.ItemKey is null || item.Descriptor.Key == query.ItemKey)
                && (query.From is null || item.Descriptor.From == query.From)
                && (query.To is null || item.Descriptor.To == query.To)
                && (query.ItemKeys is null || query.ItemKeys.Contains(item.Descriptor.Key, StringComparer.Ordinal))
                && (!query.PageCitationsOnly || (_sources.Value.TryGetValue(item.Descriptor.Source, out var source)
                    && item.Descriptor.From is { } iri && (string?)source.EvidenceNode(iri)?["role"] == EvidenceText.PageRole)))
            .Select(item => (item.Descriptor, Cursor: ToCursor(item.Ordinal, item.Descriptor, query.Order)));
        var comparer = Comparer<ImpactRowCursor>.Create(Compare);
        var page = matches.Where(item => after is null || Compare(item.Cursor, after) > 0);
        if (query.Order != ImpactRowOrder.Original) page = page.OrderBy(item => item.Cursor, comparer);

        List<ImpactRow> rows = [];
        int bytes = 0;
        ImpactRowCursor? last = null;
        var more = false;
        foreach (var (descriptor, cursor) in page)
        {
            token.ThrowIfCancellationRequested();
            if (rows.Count == ImpactReaderLimits.WindowRows)
            {
                more = true;
                break;
            }
            var body = descriptor.Body();
            var metadata = 128 + 2 * (Utf8(descriptor.Source) + Utf8(descriptor.Key) + Utf8(descriptor.From) + Utf8(descriptor.To))
                + cursor.KeyOrder.Length + cursor.EndpointOrder.Length;
            var charged = metadata + 2L * Utf8(body);
            if (charged > query.WindowBytes - bytes)
            {
                if (rows.Count != 0)
                {
                    more = true;
                    break;
                }
                if (metadata > query.WindowBytes) throw new ImpactException("An impact key exceeds the reader window.");
                body = null;
                charged = metadata;
            }
            rows.Add(new(cursor.Ordinal, descriptor.Source, descriptor.Key, descriptor.From, descriptor.To, body));
            bytes += (int)charged;
            last = cursor;
        }
        return Task.FromResult(new ImpactRowWindow(rows, more ? last : null, bytes));

        int Compare(ImpactRowCursor left, ImpactRowCursor right)
        {
            if (query.Order is ImpactRowOrder.Forward or ImpactRowOrder.Reverse &&
                left.EndpointOrder.AsSpan().SequenceCompareTo(right.EndpointOrder) is var byEndpoint && byEndpoint != 0)
                return byEndpoint;
            if (query.Order != ImpactRowOrder.Original &&
                left.KeyOrder.AsSpan().SequenceCompareTo(right.KeyOrder) is var byKey && byKey != 0)
                return byKey;
            return left.Ordinal.CompareTo(right.Ordinal);
        }
    }

    public async Task<T> ReadLargeRowAsync<T>(long ordinal, Func<TextReader, CancellationToken, Task<T>> consume,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var reader = new StringReader(Descriptors(model).ElementAt(checked((int)ordinal)).Body()!);
        return await consume(reader, token);
    }

    public ValueTask<IImpactBlockLease> ReadBlockAsync(string digest, long fileBytes, int ordinal, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        var file = model.Bundle.Files.FirstOrDefault(item => item.Sha256 == digest && item.Bytes == fileBytes
            && item.Role is "graphEvidence" or "inspectedSource");
        var bytes = file is null ? null : model.Bundle.Read(file.Role, file.SourceId, file.Path);
        if (bytes is null) throw new ImpactException("Missing impact evidence block.");
        var start = checked(ordinal * ImpactReaderLimits.BlockBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(start, bytes.Length);
        return ValueTask.FromResult<IImpactBlockLease>(new BundleBlock(bytes.AsMemory(start,
            Math.Min(ImpactReaderLimits.BlockBytes, bytes.Length - start))));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static IEnumerable<Descriptor> Descriptors(ImpactModel model)
    {
        if (model.Bundle.Manifest["sources"] is JsonArray revisions)
            foreach (var revision in revisions)
            {
                var id = (string)revision!["id"]!;
                yield return new("revision", id, id, () => revision.ToJsonString());
            }
        foreach (var source in model.Sources)
        {
            var id = source.Id;
            yield return new("source", id, id, () => JsonSerializer.Serialize(new
            {
                source.Commit, source.Status, source.Reason, source.SchemaVersion, source.EvidenceSelectors,
                source.RelationshipNamespace, source.RelationshipDeclaration
            }, Json));
            long nodeSequence = 0;
            foreach (var node in source.Nodes)
            {
                var iri = Get(node, "iri");
                yield return Row("node", id, iri, node);
                foreach (var lead in LeadRows("lead-node", id, iri, (string)node["label"]!, null, nodeSequence++))
                    yield return lead;
                if (node["denotes"]?.GetValue<string>() is { } term)
                    yield return new("term", id, iri, () => "null", term, iri);
                foreach (var citation in Cite(id, node, iri)) yield return citation;
            }
            foreach (var assertion in source.Assertions)
            {
                var from = Get(assertion, "subject");
                var to = Get(assertion, "object");
                yield return Row("assertion", id, Get(assertion, "iri"), assertion, from, to);
                yield return new("edge", id, Get(assertion, "iri"), () => new JsonObject
                {
                    ["iri"] = assertion["iri"]?.DeepClone(), ["subject"] = from, ["object"] = to,
                    ["relationship"] = assertion["relationship"]?.DeepClone(), ["basis"] = assertion["basis"]?.DeepClone(),
                    ["evidenceIris"] = assertion["evidenceIris"]?.DeepClone()
                }.ToJsonString(), from, to);
                foreach (var citation in Cite(id, assertion, from, to == from ? null : to)) yield return citation;
            }
            foreach (var evidence in source.Evidence)
                yield return Row("evidence", id, Get(evidence, "iri"), evidence, (string?)evidence["role"]);
            foreach (var coverage in source.Coverage)
                yield return Row("coverage", id, "", coverage);
        }
        long conceptSequence = 0;
        foreach (var concept in model.Concepts)
        {
            yield return Row("concept", Get(concept, "source"), Get(concept, "iri"), concept);
            foreach (var lead in LeadRows("lead-concept", Get(concept, "source"), Get(concept, "iri"), (string)concept["label"]!,
                (string?)concept["definition"], conceptSequence++))
                yield return lead;
        }
        foreach (var link in model.ReviewedLinks)
            yield return Row("link", Get(link, "source"), Get(link, "local"), link, Get(link, "local"), Get(link, "shared"));
        foreach (var mapping in model.Registry.Mappings)
            yield return Row("mapping", Get(mapping, "sourceId"), Get(mapping, "nodeIri"), mapping,
                (string?)mapping["parent"]?["nodeIri"], (string?)mapping["parent"]?["sourceId"]);
        foreach (var binding in model.Registry.Bindings)
            yield return Row("binding", Get(binding, "fromSourceId"), Get(binding, "externalNodeIri"), binding,
                Get(binding, "externalNodeIri"), Get(binding, "targetNodeIri"));
        foreach (var gap in model.Registry.Gaps)
            yield return Row("registry-gap", "", "", gap);
        if (model.Registry.Commit.Length != 0)
            yield return new("registry", "", "", () => JsonSerializer.Serialize(new
            {
                model.Registry.Commit, model.Registry.MappingSha256, model.Registry.BindingSha256
            }, Json));
        yield return Row("snapshot", "", "", model.SnapshotId);
        if (model.MasterList is { } master)
        {
            yield return Row("master", "", "", master.Identity);
            foreach (var (iri, direction) in master.Directions)
                yield return new("direction", "", iri, () => JsonSerializer.Serialize(direction, Json));
            foreach (var (key, rule) in master.Rules)
                yield return new("relationship", "", key, () => rule.ToJson().ToJsonString());
            foreach (var (name, iri) in master.Names)
                yield return new("relationship-name", "", name, () => JsonSerializer.Serialize(iri, Json));
        }
        foreach (var file in model.Bundle.Files)
        {
            if (file.Role is not ("graphEvidence" or "inspectedSource")) continue;
            yield return new(file.Role, file.SourceId, file.Path, () =>
            {
                EvidenceFileDescription? description = null;
                if (file.Role == "graphEvidence")
                {
                    using var content = new MemoryStream(model.Bundle.Read(file.Role, file.SourceId, file.Path)!);
                    description = EvidenceText.Describe(content, file.Path, CancellationToken.None);
                }
                return JsonSerializer.Serialize(new { file.Sha256, file.Bytes, description }, Json);
            });
        }
    }

    private static IEnumerable<Descriptor> LeadRows(string kind, string source, string iri, string label, string? definition, long sequence)
    {
        var body = JsonSerializer.Serialize(new { label, definition }, Json);
        var parts = ImpactLeadText.NeedsParts(body) ? sequence.ToString(CultureInfo.InvariantCulture) : null;
        yield return new(kind, source, iri, () => body, parts);
        if (parts is null) yield break;
        foreach (var part in ImpactLeadText.Parts(label, definition))
            yield return new(kind + "-text", source, iri, () => JsonSerializer.Serialize(part, Json), parts);
    }

    private static IEnumerable<Descriptor> Cite(string id, JsonObject item, string owner, string? other = null)
    {
        if (item["evidenceIris"] is not JsonArray evidence) yield break;
        foreach (var iri in evidence)
        {
            if (iri?.GetValue<string>() is not { } key) continue;
            yield return new("citation", id, owner, () => "null", key);
            if (other is not null) yield return new("citation", id, other, () => "null", key);
        }
    }

    private static string Get(JsonObject item, string name) => item[name]!.GetValue<string>();

    private static Descriptor Row(string kind, string source, string key, JsonObject body, string? from = null, string? to = null) =>
        new(kind, source, key, () => body.ToJsonString(), from, to);

    private static ImpactRowCursor ToCursor(int ordinal, Descriptor row, ImpactRowOrder order)
    {
        var endpoint = order switch { ImpactRowOrder.Forward => row.To, ImpactRowOrder.Reverse => row.From, _ => null };
        var sort = endpoint is null ? [] : Encode(EcmaJson.Stringify(new JsonObject { ["sourceId"] = row.Source, ["nodeIri"] = endpoint }));
        return new(ordinal, Encode(row.Key), sort);
    }

    private static byte[] Encode(string value) => Encoding.BigEndianUnicode.GetBytes(value);
    private static int Utf8(string? value) => value is null ? 0 : Encoding.UTF8.GetByteCount(value);

    private sealed record Descriptor(string Kind, string Source, string Key, Func<string?> Body, string? From = null, string? To = null);

    private sealed class BundleBlock(ReadOnlyMemory<byte> content) : IImpactBlockLease
    {
        public ReadOnlyMemory<byte> Content { get; private set; } = content;
        public void Dispose() => Content = default;
    }
}
