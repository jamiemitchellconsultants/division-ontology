using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using ImpactModel = RuntimeKnowledge.Impact.Model.ImpactModel;

namespace RuntimeKnowledge.Impact.Engine;

public sealed record ImpactLeadSortKey(int Rank, string SourceId, string NodeIri, string Kind, long Ordinal)
    : IComparable<ImpactLeadSortKey>
{
    public int CompareTo(ImpactLeadSortKey? other)
    {
        if (other is null) return 1;
        var comparison = Rank.CompareTo(other.Rank);
        if (comparison == 0) comparison = string.CompareOrdinal(SourceId, other.SourceId);
        if (comparison == 0) comparison = string.CompareOrdinal(NodeIri, other.NodeIri);
        if (comparison == 0) comparison = string.CompareOrdinal(Kind, other.Kind);
        if (comparison == 0) comparison = Ordinal.CompareTo(other.Ordinal);
        return comparison;
    }
}

public sealed record ImpactLeadPage(JsonObject Result, ImpactLeadSortKey? NextKey);

/// <summary>Port of findCandidates from the Node C4 pilot.</summary>
public static class Candidates
{
    /// <summary>Retained lead bytes per page; a page ends early rather than hold more (B3 allows at most 100).</summary>
    public const int PageLeadBytes = 4 * 1024 * 1024;

    private static IEnumerable<CitedText> PageEvidence(ImpactModel model, SourceModel source, string nodeIri) =>
        source.CitingEvidence(nodeIri)
            .Where(e => e["role"]?.GetValue<string>() == EvidenceText.PageRole)
            .Select(e => EvidenceText.Read(model, source.Id, e));

    /// <summary>The gaps search reports about one graph lead: those of its page evidence (B30).</summary>
    public static IEnumerable<JsonObject> LeadGaps(ImpactModel model, string sourceId, string nodeIri)
    {
        var source = model.Source(sourceId);
        if (source == null || !model.IsSupported(sourceId, nodeIri)) return [];
        return PageEvidence(model, source, nodeIri).Select(c => c.Gap).OfType<JsonObject>();
    }

    public static Task<ImpactLeadPage> FindPageAsync(IImpactSnapshotReader reader, string query, string? exactIri,
        ImpactLeadSortKey? after, int pageSize, CancellationToken token)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(pageSize, 100);
        return FindAsync(reader, query, exactIri, after, pageSize, token);
    }

    public static async Task<JsonObject> FindAllAsync(IImpactSnapshotReader reader, string query, string? exactIri,
        CancellationToken token) => (await FindAsync(reader, query, exactIri, null, null, token)).Result;

    private static async Task<ImpactLeadPage> FindAsync(IImpactSnapshotReader reader, string query,
        string? exactIri, ImpactLeadSortKey? after, int? pageSize, CancellationToken token)
    {
        var match = exactIri is null ? new ImpactLeadMatcher(query) : null;
        var order = Comparer<RankedLead>.Create((left, right) => left.Key.CompareTo(right.Key));
        var selected = new PriorityQueue<RankedLead, RankedLead>(Comparer<RankedLead>.Create((a, b) => order.Compare(b, a)));
        var sources = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        var pageSources = new HashSet<string>(StringComparer.Ordinal);
        using var spill = new ImpactSpillBudget();
        using var evidenceGaps = new ImpactDiagnosticReducer(spill);
        var anyMatches = false;
        await foreach (var row in reader.RowsAsync(new("source"), token))
            sources[row.SourceId] = (await reader.BodyAsync(row, token))!.AsObject();
        foreach (var source in sources.Keys)
            if ((await reader.ReadWindowAsync(new("evidence", source, From: EvidenceText.PageRole), null, token)).Rows.Count > 0)
                pageSources.Add(source);

        await ScanAsync("lead-node", "graph");
        await ScanAsync("lead-concept", "concept");
        var sorted = selected.UnorderedItems.Select(item => item.Element).Order(order).ToList();
        var next = pageSize is { } size && sorted.Count > size ? sorted[size - 1].Key : null;
        var returned = sorted.Take(pageSize ?? sorted.Count).ToArray();
        var budget = pageSize is null ? long.MaxValue : PageLeadBytes;
        var textByOrdinal = new Dictionary<long, string>();
        var textBytes = new Dictionary<long, long>();
        long retained = 0;
        var support = new Dictionary<(string Source, string Iri), (bool Supported, string Reason)>();
        foreach (var group in returned.GroupBy(lead => (lead.Key.SourceId, lead.Key.Kind)))
        {
            var kind = group.Key.Kind == "graph" ? "lead-node" : "lead-concept";
            var ordinals = group.Select(lead => lead.Ordinal).ToHashSet();
            var iris = group.Select(lead => lead.Key.NodeIri).Distinct(StringComparer.Ordinal).ToArray();
            if (group.Key.Kind == "graph")
                foreach (var (iri, result) in await reader.SupportsAsync(group.Key.SourceId, iris, token))
                    support[(group.Key.SourceId, iri)] = result;
            await foreach (var row in reader.RowsAsync(new(kind, group.Key.SourceId, ItemKeys: iris), token))
            {
                if (!ordinals.Contains(row.Ordinal)) continue;
                var text = Text((await reader.BodyAsync(row, token))!.AsObject());
                var textSize = TextBytes(text);
                textBytes[row.Ordinal] = textSize;
                if (retained + textSize > budget) continue;
                textByOrdinal[row.Ordinal] = text;
                retained += textSize;
            }
        }
        var leads = new JsonArray();
        long used = 0;
        var taken = 0;
        foreach (var lead in returned)
        {
            if (taken > 0 && used + textBytes[lead.Ordinal] > budget) break;
            var key = lead.Key;
            if (!textByOrdinal.Remove(lead.Ordinal, out var text))
                text = await ReadTextAsync(reader, key, lead.Ordinal, token);
            var (supported, reason) = key.Kind == "graph"
                ? support[(key.SourceId, key.NodeIri)]
                : (false, "Catalog concept is not a supported graph node");
            var result = Lead(key.SourceId, key.NodeIri, text, MatchName(key.Rank),
                (string?)sources[key.SourceId]["commit"], supported, reason, key.Kind);
            if (key.Kind == "graph" && supported && pageSources.Contains(key.SourceId))
            {
                var citations = new SortedSet<string>(StringComparer.Ordinal);
                await foreach (var row in reader.RowsAsync(new("citation", key.SourceId, key.NodeIri, PageCitationsOnly: true), token))
                    if (row.From is { } iri) citations.Add(iri);
                var pages = new JsonArray();
                foreach (var iri in citations)
                {
                    var evidence = await reader.FindAsync("evidence", key.SourceId, iri, token, last: true);
                    if ((string?)evidence?["role"] != EvidenceText.PageRole) continue;
                    var cited = await EvidenceText.ReadAsync(reader, key.SourceId, evidence!, true, token);
                    if (cited.Page is not null) pages.Add(EvidenceText.LeadPage(cited));
                }
                if (pages.Count > 0) result["pageEvidence"] = pages;
            }
            var bytes = TextBytes(result.ToJsonString());
            if (taken > 0 && used + bytes > budget) break;
            leads.Add(result);
            used += bytes;
            taken++;
        }
        textByOrdinal.Clear();
        if (taken < returned.Length) next = returned[taken - 1].Key;

        var gaps = new JsonArray();
        await foreach (var row in reader.RowsAsync(new("registry-gap"), token))
            gaps.Add(await reader.BodyAsync(row, token));
        var inventory = new List<JsonObject>();
        var coverageGaps = new List<JsonObject>();
        foreach (var (id, source) in sources)
        {
            if ((string?)source["status"] != "available")
                coverageGaps.Add(Coverage.Unavailable(id, (string?)source["reason"]));
            await foreach (var row in reader.RowsAsync(new("coverage", id), token))
            {
                var entry = (await reader.BodyAsync(row, token))!.AsObject();
                inventory.Add(Coverage.Record(id, entry));
                if ((string?)source["status"] == "available" && Coverage.RecordGap(id, entry) is { } gap)
                    coverageGaps.Add(gap);
            }
        }
        foreach (var gap in coverageGaps.OrderBy(EcmaJsonKey, StringComparer.Ordinal)) gaps.Add(gap);
        foreach (var gap in evidenceGaps.Read(token)) gaps.Add(JsonNode.Parse(gap));
        if (!anyMatches)
            gaps.Add(new JsonObject { ["code"] = "unknown-search", ["reason"] = "No matching lead; coverage does not prove no impact" });
        var registry = await reader.FindAsync("registry", null, null, token);
        return new(new JsonObject
        {
            ["snapshotId"] = await reader.FindAsync("snapshot", null, null, token),
            ["registryCommit"] = (string?)registry?["commit"] ?? "",
            ["coverage"] = new JsonArray(inventory.OrderBy(EcmaJsonKey, StringComparer.Ordinal).ToArray()),
            ["leads"] = leads,
            ["gaps"] = gaps
        }, next);

        async Task ScanAsync(string rowKind, string leadKind)
        {
            ImpactRowCursor? cursor = null;
            do
            {
                var window = await reader.ReadWindowAsync(new(rowKind, ItemKey: exactIri), cursor, token);
                var matched = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                foreach (var row in window.Rows)
                {
                    if (!sources.ContainsKey(row.SourceId)) continue;
                    var rank = match is null ? 0 : row.From is not null
                        ? await match.RankPartsAsync(TextPartsAsync(reader, rowKind, row, token), token)
                        : match.Rank(Text((await reader.BodyAsync(row, token))!.AsObject()));
                    if (rank is null) continue;
                    anyMatches = true;
                    var key = new ImpactLeadSortKey(rank.Value, row.SourceId, row.ItemKey, leadKind, row.Ordinal);
                    if (after is null || key.CompareTo(after) > 0)
                    {
                        var item = new RankedLead(key, row.Ordinal);
                        if (pageSize is null || selected.Count <= pageSize)
                            selected.Enqueue(item, item);
                        else
                            selected.EnqueueDequeue(item, item);
                    }
                    if (leadKind == "graph" && pageSources.Contains(row.SourceId))
                    {
                        if (!matched.TryGetValue(row.SourceId, out var keys)) matched[row.SourceId] = keys = new(StringComparer.Ordinal);
                        keys.Add(row.ItemKey);
                    }
                }
                foreach (var (sourceId, keys) in matched)
                {
                    // A verified selected-document citation is itself a support role (B1).
                    string? previous = null;
                    await foreach (var cite in reader.RowsAsync(new("citation", sourceId, Order: ImpactRowOrder.Reverse,
                        ItemKeys: keys.ToArray(), PageCitationsOnly: true), token))
                    {
                        if (cite.From is not { } iri || iri == previous) continue;
                        previous = iri;
                        var evidence = await reader.FindAsync("evidence", sourceId, iri, token, last: true);
                        if ((string?)evidence?["role"] != EvidenceText.PageRole) continue;
                        var described = await EvidenceText.ReadAsync(reader, sourceId, evidence!, false, token);
                        if (described.Gap is { } gap) evidenceGaps.Add(EcmaJsonKey(gap), token);
                    }
                }
                cursor = window.Next;
            } while (cursor is not null);
        }
    }

    private static async Task<string> ReadTextAsync(IImpactSnapshotReader reader, ImpactLeadSortKey key, long ordinal,
        CancellationToken token)
    {
        var kind = key.Kind == "graph" ? "lead-node" : "lead-concept";
        await foreach (var row in reader.RowsAsync(new(kind, key.SourceId, ItemKeys: [key.NodeIri]), token))
            if (row.Ordinal == ordinal)
                return Text((await reader.BodyAsync(row, token))!.AsObject());
        throw new InvalidDataException("A selected impact lead disappeared from its snapshot.");
    }

    private static long TextBytes(string text) => System.Text.Encoding.UTF8.GetByteCount(text);

    private static async IAsyncEnumerable<string> TextPartsAsync(IImpactSnapshotReader reader, string rowKind, ImpactRow row,
        [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var part in reader.RowsAsync(new(rowKind + "-text", row.SourceId, row.ItemKey, From: row.From), token))
            yield return (string)(await reader.BodyAsync(part, token))!;
    }

    private static string Text(JsonObject descriptor)
    {
        var label = (string)descriptor["label"]!;
        return ImpactLeadText.Display(label, (string?)descriptor["definition"]);
    }

    private static string EcmaJsonKey(JsonObject item) => EcmaJson.Stringify(item);
    private static string MatchName(int rank) => rank switch { 0 => "exact-iri", 1 => "phrase", _ => "token" };

    private static Func<string, string, int?> Matcher(string query, string? exactIri)
    {
        if (exactIri is not null) return (iri, _) => iri == exactIri ? 0 : null;
        var matcher = new ImpactLeadMatcher(query);
        return (_, text) => matcher.Rank(text);
    }

    private static JsonObject Lead(string sourceId, string nodeIri, string text, string matchKind, string? commit,
        bool supported, string reason, string kind) => new()
        {
            ["key"] = new JsonObject { ["sourceId"] = sourceId, ["nodeIri"] = nodeIri },
            ["matchedText"] = text,
            ["matchKind"] = matchKind,
            ["sourceCommit"] = commit,
            ["supported"] = supported,
            ["reason"] = reason,
            ["kind"] = kind
        };

    private sealed record RankedLead(ImpactLeadSortKey Key, long Ordinal);

    /// <summary>Finds candidate nodes matching the query or exact IRI.
    /// Lower-casing is JavaScript's, through EcmaText.ToLower.</summary>
    public static JsonObject Find(ImpactModel model, string query = "", string? exactIri = null)
    {
        var match = Matcher(query, exactIri);

        var leads = new List<JsonObject>();
        var evidenceGaps = new SortedDictionary<string, JsonObject>(StringComparer.Ordinal);

        // Graph nodes
        foreach (var source in model.Sources)
        {
            foreach (var node in source.Nodes)
            {
                var nodeIri = node["iri"]!.GetValue<string>();
                var label = node["label"]!.GetValue<string>();
                var (supported, reason) = model.Support(source.Id, nodeIri);
                Add(source.Id, nodeIri, label, "graph", supported, reason);
            }
        }

        // Catalog concepts
        foreach (var concept in model.Concepts)
        {
            var sourceId = concept["source"]!.GetValue<string>();
            if (!model.Sources.Any(s => s.Id == sourceId)) continue;
            var iri = concept["iri"]!.GetValue<string>();
            var label = concept["label"]!.GetValue<string>();
            var definition = concept["definition"]?.GetValue<string>();
            var text = definition != null ? label + " \u2014 " + definition : label;
            Add(sourceId, iri, text, "concept", false, "Catalog concept is not a supported graph node");
        }

        // Sort by rank, then sourceId, then nodeIri, then kind
        leads.StableSort((a, b) =>
        {
            var rankA = a["_rank"]!.GetValue<int>();
            var rankB = b["_rank"]!.GetValue<int>();
            var cmp = rankA - rankB;
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a["key"]!.AsObject()["sourceId"]!.GetValue<string>(),
                b["key"]!.AsObject()["sourceId"]!.GetValue<string>());
            if (cmp != 0) return cmp;
            cmp = string.CompareOrdinal(a["key"]!.AsObject()["nodeIri"]!.GetValue<string>(),
                b["key"]!.AsObject()["nodeIri"]!.GetValue<string>());
            if (cmp != 0) return cmp;
            return string.CompareOrdinal(a["kind"]!.GetValue<string>(), b["kind"]!.GetValue<string>());
        });

        // Remove _rank from output
        foreach (var lead in leads) lead.Remove("_rank");

        var gaps = new List<JsonObject>();
        foreach (var gap in model.Registry.Gaps) gaps.Add(gap.DeepClone()!.AsObject());
        gaps.AddRange(Coverage.Gaps(model));
        gaps.AddRange(evidenceGaps.Values);

        if (!leads.Any())
            gaps.Add(new JsonObject { ["code"] = "unknown-search", ["reason"] = "No matching lead; coverage does not prove no impact" });

        return new JsonObject
        {
            ["snapshotId"] = model.SnapshotId.DeepClone(),
            ["registryCommit"] = model.Registry.Commit,
            ["coverage"] = new JsonArray(Coverage.Inventory(model).Select(r => r.DeepClone()!).ToArray()),
            ["leads"] = new JsonArray(leads.Select(l => l.DeepClone()!).ToArray()),
            ["gaps"] = new JsonArray(gaps.Select(g => g.DeepClone()!).ToArray())
        };

        void Add(string sourceId, string nodeIri, string text, string kind, bool supported, string reason)
        {
            if (match(nodeIri, text) is not { } rank) return;
            var source = model.Source(sourceId);
            var lead = Lead(sourceId, nodeIri, text, MatchName(rank), source?.Commit, supported, reason, kind);
            lead["_rank"] = rank;
            if (kind == "graph" && supported && source != null)
            {
                var pages = new JsonArray();
                foreach (var cited in PageEvidence(model, source, nodeIri))
                {
                    if (cited.Gap != null) evidenceGaps.TryAdd(EcmaJson.Stringify(cited.Gap), cited.Gap);
                    if (cited.Page != null) pages.Add(EvidenceText.LeadPage(cited));
                }
                if (pages.Count > 0) lead["pageEvidence"] = pages;
            }
            leads.Add(lead);
        }
    }
}
