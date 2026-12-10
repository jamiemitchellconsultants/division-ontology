using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using NodeKey = (string SourceId, string NodeIri);

namespace RuntimeKnowledge.Impact.Engine;

public static partial class Paths
{
    public static async Task<JsonObject> TraceAsync(IImpactSnapshotReader reader,
        IReadOnlyList<NodeKey> starts, int maxDepth, CancellationToken token, bool includeOrdinaryLines = false)
    {
        using var spill = new ImpactSpillBudget();
        return await TraceAsync(reader, starts, maxDepth, token, spill, includeOrdinaryLines: includeOrdinaryLines);
    }

    internal static Task<JsonObject> TraceAsync(IImpactSnapshotReader reader, IReadOnlyList<NodeKey> starts,
        int maxDepth, CancellationToken token, ImpactSpillBudget spill, Func<string, bool>? retain = null,
        bool includeOrdinaryLines = false) =>
        new SnapshotWalk(reader, maxDepth, spill, retain, includeOrdinaryLines, token).RunAsync(starts);

    internal static async IAsyncEnumerable<JsonObject> ModelGapsAsync(IImpactSnapshotReader reader,
        [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var row in reader.RowsAsync(new("registry-gap"), token))
            yield return (await reader.BodyAsync(row, token))!.AsObject();
        if (await reader.FindAsync("master", null, null, token) is null)
        {
            yield return new JsonObject
            {
                ["code"] = "no-relationship-master-list",
                ["reason"] = "Impact direction is assumed from subject to object; no relationship master list is defined"
            };
            yield break;
        }
        var invalid = new SortedSet<string>(StringComparer.Ordinal);
        await foreach (var row in reader.RowsAsync(new("source"), token))
            if ((string?)(await reader.BodyAsync(row, token))!["relationshipDeclaration"] == "invalid") invalid.Add(row.SourceId);
        foreach (var sourceId in invalid) yield return InvalidDeclarationGap(sourceId);
    }

    private sealed record ReadEdge(NodeKey Target, string TargetOrder, string AssertionIri, string Type,
        string Direction, JsonObject Value, long Ordinal)
    {
        public static readonly Comparer<ReadEdge> Order = Comparer<ReadEdge>.Create((left, right) =>
        {
            var comparison = string.CompareOrdinal(left.TargetOrder, right.TargetOrder);
            if (comparison == 0) comparison = string.CompareOrdinal(left.AssertionIri, right.AssertionIri);
            if (comparison == 0) comparison = string.CompareOrdinal(left.Type, right.Type);
            if (comparison == 0) comparison = string.CompareOrdinal(left.Direction, right.Direction);
            if (comparison == 0) comparison = left.Ordinal.CompareTo(right.Ordinal);
            return comparison;
        });
    }

    private sealed class SnapshotWalk(IImpactSnapshotReader reader, int depth, ImpactSpillBudget spill,
        Func<string, bool>? retain, bool includeOrdinaryLines, CancellationToken token)
    {
        private readonly Dictionary<string, JsonObject> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, RelationshipRule?> _rules = new(StringComparer.Ordinal);
        // B20: the replacement named by each retired relationship met in the walk.
        private readonly Dictionary<string, string?> _replacedBy = new(StringComparer.Ordinal);
        private readonly Dictionary<NodeKey, JsonObject?> _evidence = [];
        private readonly Dictionary<(NodeKey Key, bool Reverse), ImpactRowWindow> _edgeWindows = [];
        private int _edgeCacheBytes;
        private readonly Dictionary<(string Source, string Iri, bool Lines), CitedText> _cited = [];
        private int _evidenceCacheBytes;
        private int _citedCacheBytes;
        private bool _hasTerms;
        private bool _hasBindings;
        private readonly HashSet<string> _pageSources = new(StringComparer.Ordinal);
        private JsonObject? _master;
        private JsonObject? _snapshot;
        private string _registry = "";
        private readonly JsonArray _paths = [];
        private readonly List<JsonObject> _walkGaps = [];
        private int _pathCount;
        private bool _truncated;

        public async Task<JsonObject> RunAsync(IReadOnlyList<NodeKey> starts)
        {
            if (starts.Count == 0) throw new ImpactException("at least one start is required");
            if (depth is < 1 or > 6) throw new ImpactException("depth must be from 1 to 6");
            _snapshot = await reader.FindAsync("snapshot", null, null, token);
            _master = await reader.FindAsync("master", null, null, token);
            _registry = (string?)(await reader.FindAsync("registry", null, null, token))?["commit"] ?? "";
            await foreach (var row in reader.RowsAsync(new("source"), token))
                _sources[row.SourceId] = (await reader.BodyAsync(row, token))!.AsObject();
            _hasTerms = (await reader.ReadWindowAsync(new("term"), null, token)).Rows.Count > 0;
            _hasBindings = (await reader.ReadWindowAsync(new("binding"), null, token)).Rows.Count > 0;
            foreach (var source in _sources.Keys)
                if ((await reader.ReadWindowAsync(new("evidence", source, From: EvidenceText.PageRole), null, token)).Rows.Count > 0)
                    _pageSources.Add(source);
            var gaps = new JsonArray();
            await foreach (var row in reader.RowsAsync(new("registry-gap"), token))
                gaps.Add(await reader.BodyAsync(row, token));
            if (_master is null)
                gaps.Add(new JsonObject
                {
                    ["code"] = "no-relationship-master-list",
                    ["reason"] = "Impact direction is assumed from subject to object; no relationship master list is defined"
                });
            else
                foreach (var (id, source) in _sources.OrderBy(s => s.Key, StringComparer.Ordinal))
                    if ((string?)source["relationshipDeclaration"] == "invalid") gaps.Add(InvalidDeclarationGap(id));

            using var facts = new ImpactDiagnosticReducer(spill);
            foreach (var start in starts.OrderBy(Key, StringComparer.Ordinal))
            {
                if (!await reader.IsSupportedAsync(start.SourceId, start.NodeIri, token))
                {
                    _walkGaps.Add(new JsonObject
                    {
                        ["code"] = "unsupported-start", ["sourceId"] = start.SourceId, ["nodeIri"] = start.NodeIri,
                        ["reason"] = "Start lacks verified evidence or a supported mapping"
                    });
                    continue;
                }

                if (_truncated) break;
                await VisitAsync(start, [], [], [start], facts);
            }

            var notFollowed = Reduce(facts, gaps);
            var coverage = new List<JsonObject>();
            var coverageGaps = new List<JsonObject>();
            foreach (var (id, source) in _sources)
            {
                var available = (string?)source["status"] == "available";
                if (!available) coverageGaps.Add(Coverage.Unavailable(id, (string?)source["reason"]));
                await foreach (var row in reader.RowsAsync(new("coverage", id), token))
                {
                    var entry = (await reader.BodyAsync(row, token))!.AsObject();
                    coverage.Add(Coverage.Record(id, entry));
                    if (available && Coverage.RecordGap(id, entry) is { } gap) coverageGaps.Add(gap);
                }
            }

            foreach (var gap in coverageGaps.OrderBy(g => EcmaJson.Stringify(g), StringComparer.Ordinal)) gaps.Add(gap);
            foreach (var gap in _walkGaps) gaps.Add(gap);
            if (_truncated)
                gaps.Add(new JsonObject
                {
                    ["code"] = "paths-truncated", ["limit"] = MaxPaths,
                    ["reason"] = $"More paths exist than the {MaxPaths} shown; fewer starts or a lower depth narrows the trace"
                });
            if (_pathCount == 0)
                gaps.Add(new JsonObject { ["code"] = "unknown-paths", ["reason"] = "No paths found; missing relationships do not prove no impact" });

            var result = new JsonObject { ["snapshotId"] = _snapshot, ["registryCommit"] = _registry };
            if (_master is not null)
            {
                result["masterList"] = _master;
                result["notFollowed"] = notFollowed;
            }
            result["coverage"] = new JsonArray(coverage.OrderBy(g => EcmaJson.Stringify(g), StringComparer.Ordinal).ToArray());
            result["paths"] = _paths;
            result["gaps"] = gaps;
            if (includeOrdinaryLines) await AddOrdinaryLinesAsync(gaps);
            return result;
        }

        private async Task VisitAsync(NodeKey current, List<JsonObject> steps, List<byte[]> encodedSteps, HashSet<NodeKey> visited,
            ImpactDiagnosticReducer diagnostics)
        {
            if (_truncated) return;
            var atLimit = steps.Count >= depth;
            var available = _sources.TryGetValue(current.SourceId, out var source) && (string?)source["status"] == "available";
            using var crossings = new ImpactDiagnosticReducer(spill);
            if (_hasTerms) await PrepareCrossingsAsync(current, diagnostics, crossings, !atLimit && available);
            if (atLimit && (!available || _master is null)) return;
            if (!available)
            {
                _walkGaps.Add(Coverage.Unavailable(current.SourceId, null));
                return;
            }

            await CountDiagnosticsAsync(current, atLimit, diagnostics);
            if (atLimit) return;

            var binding = _hasBindings ? await reader.FindAsync("binding", current.SourceId, current.NodeIri, token) : null;
            var streams = new List<IAsyncEnumerable<ReadEdge>>
            {
                AssertionsAsync(current, false, token), Crossings(crossings.Read(token), token)
            };
            if (_master is not null) streams.Add(AssertionsAsync(current, true, token));
            if (binding is not null)
            {
                NodeKey target = ((string)binding["toSourceId"]!, (string)binding["targetNodeIri"]!);
                streams.Add(One(new ReadEdge(target, Key(target), "", "binding", "", new JsonObject
                {
                    ["type"] = "binding", ["from"] = Pair(current), ["to"] = Pair(target),
                    ["registryCommit"] = _registry, ["identityEvidence"] = binding["identityEvidence"]?.DeepClone()
                }, 0)));
            }

            await foreach (var edge in MergeAsync(streams, token))
            {
                if (!visited.Add(edge.Target)) continue;
                if (_pathCount == MaxPaths)
                {
                    _truncated = true;
                    return;
                }

                var step = edge.Type == "assertion"
                    ? await HydrateAssertionAsync(current.SourceId, (string)source!["commit"]!, edge)
                    : edge.Value;
                steps.Add(step);
                _pathCount++;
                encodedSteps.Add(Encoding.UTF8.GetBytes(EcmaJson.Stringify(step)));
                var id = PathId(encodedSteps);
                if (retain?.Invoke(id) != false)
                    _paths.Add(new JsonObject
                    {
                        ["id"] = id, ["steps"] = new JsonArray(steps.Select(item => item.DeepClone()).ToArray())
                    });
                await VisitAsync(edge.Target, steps, encodedSteps, visited, diagnostics);
                encodedSteps.RemoveAt(encodedSteps.Count - 1);
                steps.RemoveAt(steps.Count - 1);
                visited.Remove(edge.Target);
                if (_truncated) return;
            }
        }

        private static string PathId(List<byte[]> steps)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData("["u8);
            for (var index = 0; index < steps.Count; index++)
            {
                if (index > 0) hash.AppendData(","u8);
                hash.AppendData(steps[index]);
            }
            hash.AppendData("]"u8);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }

        private async Task CountDiagnosticsAsync(NodeKey current, bool atLimit, ImpactDiagnosticReducer diagnostics)
        {
            var pageEvidence = !atLimit && _pageSources.Contains(current.SourceId);
            if (_master is null && !pageEvidence) return;
            await ScanAsync(false);
            if (_master is not null) await ScanAsync(true);

            async Task ScanAsync(bool reverse)
            {
                await foreach (var row in EdgesAsync(current, reverse, token))
                {
                    if (reverse && row.From == current.NodeIri) continue;
                    var assertion = (await reader.BodyAsync(row, token))!.AsObject();
                    var relationship = (string)assertion["relationship"]!;
                    var direction = await DirectionAsync(current.SourceId, relationship);
                    if (_master is not null && await ResolveAsync(current.SourceId, relationship) is { Retired: true } rule)
                    {
                        Fact(diagnostics, "retired-count", rule.Iri, current.SourceId, row.ItemKey);
                        Fact(diagnostics, "retired-node", rule.Iri, current.SourceId, current.NodeIri);
                        _replacedBy[rule.Iri] = rule.ReplacedBy;
                    }
                    if (direction is null or "none")
                    {
                        Fact(diagnostics, direction is null ? "unlisted-count" : "not-followed",
                            relationship, current.SourceId, row.ItemKey);
                        if (direction is null) Fact(diagnostics, "unlisted-node", relationship, current.SourceId, current.NodeIri);
                    }

                    if (!pageEvidence || direction is null or "none") continue;
                    var applicable = (row.From == current.NodeIri && direction is "outgoing" or "subject-to-object" or "both")
                        || (row.To == current.NodeIri && direction is "object-to-subject" or "both");
                    if (!applicable || assertion["evidenceIris"] is not JsonArray irises) continue;
                    foreach (var item in irises)
                    {
                        var evidence = await FindEvidenceAsync(current.SourceId, (string)item!);
                        if ((string?)evidence?["role"] != EvidenceText.PageRole) continue;
                        var cited = await CiteAsync(current.SourceId, evidence!, false);
                        if (cited.Gap is { } gap) diagnostics.Add("evidence\t" + EcmaJson.Stringify(gap), token);
                    }
                }
            }
        }

        private async IAsyncEnumerable<ReadEdge> AssertionsAsync(NodeKey current, bool reverse,
            [EnumeratorCancellation] CancellationToken cancellation)
        {
            await foreach (var row in EdgesAsync(current, reverse, cancellation))
            {
                var assertion = (await reader.BodyAsync(row, cancellation))!.AsObject();
                var direction = await DirectionAsync(current.SourceId, (string)assertion["relationship"]!);
                if (reverse && direction is not ("object-to-subject" or "both")) continue;
                if (!reverse && direction is not ("outgoing" or "subject-to-object" or "both")) continue;
                direction = _master is null ? "outgoing" : reverse ? "object-to-subject" : "subject-to-object";
                NodeKey target = (current.SourceId, (reverse ? row.From : row.To)!);
                yield return new ReadEdge(target, Key(target), row.ItemKey, "assertion", direction, assertion, row.Ordinal);
            }
        }

        private async IAsyncEnumerable<ImpactRow> EdgesAsync(NodeKey current, bool reverse,
            [EnumeratorCancellation] CancellationToken cancellation)
        {
            var query = AssertionQuery(current, reverse, reverse ? ImpactRowOrder.Reverse : ImpactRowOrder.Forward);
            var key = (current, reverse);
            if (!_edgeWindows.TryGetValue(key, out var window))
            {
                window = await reader.ReadWindowAsync(query, null, cancellation);
                var cost = 192 + window.DecodedBytes + current.SourceId.Length * 2 + current.NodeIri.Length * 2;
                if (window.Next is null && window.Rows.All(row => row.Body is not null)
                    && cost <= 16 * 1024 && cost <= 512 * 1024 - _edgeCacheBytes)
                {
                    _edgeCacheBytes += cost;
                    _edgeWindows[key] = window;
                }
            }
            while (true)
            {
                foreach (var row in window.Rows)
                {
                    cancellation.ThrowIfCancellationRequested();
                    yield return row;
                }
                if (window.Next is null) yield break;
                window = await reader.ReadWindowAsync(query, window.Next, cancellation);
            }
        }

        private static ImpactRowQuery AssertionQuery(NodeKey current, bool reverse, ImpactRowOrder order) =>
            new("edge", current.SourceId, From: reverse ? null : current.NodeIri, To: reverse ? current.NodeIri : null,
                Order: order, WindowBytes: ImpactReaderLimits.WindowBytes / 2);

        private async Task<string?> DirectionAsync(string sourceId, string relationship) =>
            _master is null ? "outgoing" : (await ResolveAsync(sourceId, relationship))?.Impact;

        // B5, ADR 0057: the same order as MasterList.Resolve, read from projection rows.
        private async Task<RelationshipRule?> ResolveAsync(string sourceId, string relationship)
        {
            var key = sourceId + "\u0000" + relationship;
            if (_rules.TryGetValue(key, out var known)) return known;
            var rule = await RuleAsync(relationship);
            if (rule is null)
            {
                // Stored before the feature: only the IRI-only direction rows exist.
                var legacy = await reader.ReadWindowAsync(new("direction", ItemKey: relationship), null, token);
                if (legacy.Rows.Count > 0)
                    rule = new RelationshipRule(relationship, "", (string)(await reader.BodyAsync(legacy.Rows[0], token))!, false, null);
            }
            if (rule is null && _sources.TryGetValue(sourceId, out var source)
                && source["relationshipNamespace"] is JsonValue value && value.TryGetValue<string>(out var ns)
                && relationship.StartsWith(ns, StringComparison.Ordinal))
            {
                var named = await reader.ReadWindowAsync(new("relationship-name", ItemKey: relationship[ns.Length..]), null, token);
                if (named.Rows.Count > 0) rule = await RuleAsync((string)(await reader.BodyAsync(named.Rows[0], token))!);
            }
            if (_rules.Count < 128 && key.Length <= 512) _rules[key] = rule;
            return rule;
        }

        private async Task<RelationshipRule?> RuleAsync(string iri)
        {
            var window = await reader.ReadWindowAsync(new("relationship", ItemKey: iri), null, token);
            return window.Rows.Count == 0 ? null : RelationshipRule.FromJson((await reader.BodyAsync(window.Rows[0], token))!.AsObject());
        }

        private async Task<JsonObject> HydrateAssertionAsync(string sourceId, string commit, ReadEdge edge)
        {
            var records = new JsonArray();
            foreach (var item in edge.Value["evidenceIris"]!.AsArray())
            {
                if (await FindEvidenceAsync(sourceId, (string)item!) is not { } cached) continue;
                var evidence = cached.DeepClone().AsObject();
                if ((string?)evidence["role"] == EvidenceText.PageRole)
                {
                    var cited = await CiteAsync(sourceId, evidence, true);
                    if (cited.Page is not null) evidence["page"] = EvidenceText.StepPage(cited);
                }
                records.Add(evidence);
            }
            return AssertionStep(sourceId, commit, edge.Value, edge.Direction, records);
        }

        private async Task<CitedText> CiteAsync(string sourceId, JsonObject evidence, bool includeLines)
        {
            var key = (sourceId, (string)evidence["iri"]!, includeLines);
            if (_cited.TryGetValue(key, out var known)) return known;
            var cited = await EvidenceText.ReadAsync(reader, sourceId, evidence, includeLines, token);
            var lineBytes = cited.Lines?.Sum(line => 32L + 2L * line.Length) ?? 0;
            var metadataBytes = 256L + 2L * (sourceId.Length + key.Item2.Length + cited.Path.Length +
                (cited.Page?.Title?.Length ?? 0) + (cited.Page?.ConfluenceUrl?.Length ?? 0));
            if (lineBytes + metadataBytes <= 512 * 1024 - _citedCacheBytes)
            {
                _citedCacheBytes += (int)(lineBytes + metadataBytes);
                _cited.Add(key, cited);
            }
            return cited;
        }

        private async Task<JsonObject?> FindEvidenceAsync(string sourceId, string iri)
        {
            if (_evidence.TryGetValue((sourceId, iri), out var known)) return known;
            var found = await reader.FindAsync("evidence", sourceId, iri, token, last: true);
            var cost = (found?.ToJsonString().Length ?? 0) * 4 + (sourceId.Length + iri.Length) * 2 + 192;
            if (cost <= 512 * 1024 - _evidenceCacheBytes)
            {
                _evidenceCacheBytes += cost;
                _evidence.Add((sourceId, iri), found);
            }
            return found;
        }

        private async Task PrepareCrossingsAsync(NodeKey current, ImpactDiagnosticReducer diagnostics,
            ImpactDiagnosticReducer crossings, bool discoverTargets)
        {
            var members = await reader.ReadWindowAsync(new("term", current.SourceId, current.NodeIri), null, token);
            if (members.Rows.LastOrDefault()?.From is not { } term) return;
            var hasLink = false;
            long order = 0;
            await foreach (var from in LinksAsync(current.SourceId, term, false, token))
            {
                hasLink = true;
                var shared = (string)from["shared"]!;
                if ((string?)from["relation"] != "exact")
                {
                    Fact(diagnostics, "boundary", current.SourceId, term, shared);
                    continue;
                }
                if (!discoverTargets) continue;
                foreach (var sourceId in _sources.Keys)
                {
                    if (sourceId == current.SourceId) continue;
                    await foreach (var to in LinksAsync(sourceId, shared, true, token))
                    await foreach (var member in reader.RowsAsync(new("term", sourceId, From: (string)to["local"]!), token))
                    {
                        var target = (sourceId, member.ItemKey);
                        var step = new JsonObject
                        {
                            ["type"] = "reviewedLinkCrossing", ["from"] = Pair(current), ["to"] = Pair(target),
                            ["sharedTerm"] = shared, ["links"] = new JsonArray(from.DeepClone(), to.DeepClone()),
                            ["catalogCommit"] = _snapshot!["catalogCommit"]!.DeepClone()
                        };
                        crossings.Add(Key(target) + "\t" + (order++).ToString("D20", CultureInfo.InvariantCulture)
                            + "\t" + EcmaJson.Stringify(step), token);
                    }
                }
            }
            if (!hasLink) Fact(diagnostics, "unlinked", current.SourceId, term, current.NodeIri);
        }

        private async IAsyncEnumerable<JsonObject> LinksAsync(string sourceId, string term, bool incoming,
            [EnumeratorCancellation] CancellationToken cancellation)
        {
            var query = new ImpactRowQuery("link", sourceId, From: incoming ? null : term, To: incoming ? term : null);
            await foreach (var row in reader.RowsAsync(query, cancellation))
            {
                var link = (await reader.BodyAsync(row, cancellation))!.AsObject();
                yield return Link(sourceId, (string)link["local"]!, (string)link["shared"]!, (string)link["relation"]!);
            }
            if (await reader.FindAsync("concept", "division-core", term, cancellation) is not null)
                yield return Link(sourceId, term, term, "exact");
        }

        private static JsonObject Link(string sourceId, string local, string shared, string relation) =>
            new() { ["source"] = sourceId, ["local"] = local, ["shared"] = shared, ["relation"] = relation };

        private static JsonObject Pair(NodeKey pair) => new() { ["sourceId"] = pair.SourceId, ["nodeIri"] = pair.NodeIri };
        private static NodeKey ParsePair(JsonNode pair) => ((string)pair["sourceId"]!, (string)pair["nodeIri"]!);
        private static string StringKey(JsonNode? node) => EcmaJson.Stringify(node);

        private void Fact(ImpactDiagnosticReducer diagnostics, string kind, string one, string two, string three) =>
            diagnostics.Add(kind + "\t" + EcmaJson.Stringify(new JsonArray(one, two, three)), token);

        private JsonArray Reduce(ImpactDiagnosticReducer facts, JsonArray gaps)
        {
            var ignored = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var reached = new Dictionary<string, List<NodeKey>>(StringComparer.Ordinal);
            var retiredCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var retiredReached = new Dictionary<string, List<NodeKey>>(StringComparer.Ordinal);
            var unlinked = new Dictionary<(string Source, string Term), List<NodeKey>>();
            var boundaries = new List<JsonObject>();

            foreach (var fact in facts.Read(token))
            {
                var split = fact.IndexOf('\t');
                var kind = fact[..split];
                var value = JsonNode.Parse(fact[(split + 1)..])!;
                if (kind == "evidence")
                {
                    gaps.Add(value);
                    continue;
                }
                var first = (string)value[0]!;
                var second = (string)value[1]!;
                var third = (string)value[2]!;
                switch (kind)
                {
                    case "not-followed": ignored[first] = ignored.GetValueOrDefault(first) + 1; break;
                    case "unlisted-count": counts[first] = counts.GetValueOrDefault(first) + 1; break;
                    case "unlisted-node": Add(reached, first, (second, third)); break;
                    case "retired-count": retiredCounts[first] = retiredCounts.GetValueOrDefault(first) + 1; break;
                    case "retired-node": Add(retiredReached, first, (second, third)); break;
                    case "unlinked": Add(unlinked, (first, second), (first, third)); break;
                    case "boundary":
                        boundaries.Add(new JsonObject
                        {
                            ["code"] = "specialization-boundary", ["sourceId"] = first, ["term"] = second, ["sharedTerm"] = third,
                            ["reason"] = "Impact is not followed from a specialised term to its general term"
                        });
                        break;
                }
            }
            foreach (var (relationship, count) in counts)
                gaps.Add(new JsonObject
                {
                    ["code"] = "unlisted-relationship", ["relationship"] = relationship,
                    ["nodes"] = Nodes(reached[relationship]), ["assertions"] = count,
                    ["reason"] = "The impact of this relationship is unknown: it is not in the relationship master list"
                });
            foreach (var (relationship, count) in retiredCounts)
            {
                var gap = new JsonObject { ["code"] = "retired-relationship", ["relationship"] = relationship };
                if (_replacedBy.GetValueOrDefault(relationship) is { } replacedBy) gap["replacedBy"] = replacedBy;
                gap["nodes"] = Nodes(retiredReached[relationship]);
                gap["assertions"] = count;
                gap["reason"] = "This relationship is retired in the relationship master list; its impact direction is still followed";
                gaps.Add(gap);
            }
            var termGaps = unlinked.Select(item => new JsonObject
            {
                ["code"] = "unlinked-term", ["sourceId"] = item.Key.Source, ["term"] = item.Key.Term,
                ["nodes"] = Nodes(item.Value),
                ["reason"] = "Term has no reviewed link, so other sources are not reached from it"
            });
            foreach (var gap in termGaps.OrderBy(StringKey, StringComparer.Ordinal)) gaps.Add(gap);
            foreach (var gap in boundaries.OrderBy(StringKey, StringComparer.Ordinal)) gaps.Add(gap);
            return new JsonArray(ignored.Select(item =>
                new JsonObject { ["relationship"] = item.Key, ["assertions"] = item.Value }).ToArray());

            static void Add<T>(Dictionary<T, List<NodeKey>> data, T key, NodeKey item) where T : notnull
            {
                if (!data.TryGetValue(key, out var list)) data[key] = list = [];
                list.Add(item);
            }
            static JsonArray Nodes(IEnumerable<NodeKey> nodes) => new(nodes.OrderBy(Key, StringComparer.Ordinal).Select(Pair).ToArray());
        }

        private async Task AddOrdinaryLinesAsync(JsonArray gaps)
        {
            var known = gaps.Select(StringKey).ToHashSet(StringComparer.Ordinal);
            foreach (var path in _paths)
            foreach (var step in path!["steps"]!.AsArray())
            {
                if (step!["evidence"] is not JsonArray records || (string?)step["subject"]?["sourceId"] is not { } sourceId) continue;
                foreach (var record in records)
                {
                    var cited = await CiteAsync(sourceId, record!.AsObject(), true);
                    record["lines"] = cited.Lines is null ? null : new JsonArray(cited.Lines.Select(line => JsonValue.Create(line)).ToArray());
                    if (cited.Lines is null && cited.Gap is not null && known.Add(StringKey(cited.Gap))) gaps.Add(cited.Gap.DeepClone());
                }
            }
        }

        private static async IAsyncEnumerable<ReadEdge> One(ReadEdge edge)
        {
            await Task.CompletedTask;
            yield return edge;
        }

        private static async IAsyncEnumerable<ReadEdge> Crossings(IEnumerable<string> records,
            [EnumeratorCancellation] CancellationToken cancellation)
        {
            await Task.CompletedTask;
            foreach (var record in records)
            {
                cancellation.ThrowIfCancellationRequested();
                var field = record.IndexOf('\t');
                var value = record.IndexOf('\t', field + 1);
                var target = ParsePair(JsonNode.Parse(record[..field])!);
                yield return new ReadEdge(target, record[..field], "", "reviewedLinkCrossing", "",
                    JsonNode.Parse(record[(value + 1)..])!.AsObject(), long.Parse(record.AsSpan(field + 1, value - field - 1), CultureInfo.InvariantCulture));
            }
        }

        private static async IAsyncEnumerable<ReadEdge> MergeAsync(IEnumerable<IAsyncEnumerable<ReadEdge>> streams,
            [EnumeratorCancellation] CancellationToken cancellation)
        {
            var queue = new PriorityQueue<IAsyncEnumerator<ReadEdge>, ReadEdge>(ReadEdge.Order);
            var enumerators = streams.Select(stream => stream.GetAsyncEnumerator(cancellation)).ToArray();
            try
            {
                foreach (var enumerator in enumerators)
                    if (await enumerator.MoveNextAsync()) queue.Enqueue(enumerator, enumerator.Current);
                while (queue.TryDequeue(out var stream, out var edge))
                {
                    yield return edge;
                    if (await stream.MoveNextAsync()) queue.Enqueue(stream, stream.Current);
                }
            }
            finally
            {
                foreach (var enumerator in enumerators) await enumerator.DisposeAsync();
            }
        }
    }
}
