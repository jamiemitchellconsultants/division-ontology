using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using ImpactModel = RuntimeKnowledge.Impact.Model.ImpactModel;

namespace RuntimeKnowledge.Impact.Engine;

/// <summary>Port of projectView from the Node C4 pilot.</summary>
public static class Views
{
    private static readonly string[] Levels = ["context", "container", "component", "code"];

    public static JsonObject Project(ImpactModel model, (string SourceId, string NodeIri) focus, string level, JsonObject? supplement = null) =>
        ProjectOfflineAsync(model, focus, level, supplement).GetAwaiter().GetResult();

    private static async Task<JsonObject> ProjectOfflineAsync(ImpactModel model, (string SourceId, string NodeIri) focus,
        string level, JsonObject? supplement)
    {
        await using var reader = model.OpenReader();
        return await ProjectAsync(reader, focus, level, supplement, CancellationToken.None);
    }

    public static async Task<JsonObject> ProjectAsync(IImpactSnapshotReader reader, (string SourceId, string NodeIri) focus,
        string level, JsonObject? supplement, CancellationToken token)
    {
        if (!Levels.Contains(level))
            throw new ImpactException("invalid C4 level");

        var gaps = new List<JsonObject>();
        await foreach (var row in reader.RowsAsync(new("registry-gap"), token))
            gaps.Add((await reader.BodyAsync(row, token))!.AsObject());
        var coverage = await Coverage.ReadAsync(reader, token);
        gaps.AddRange(coverage.Gaps);

        var registry = await Assessments.ReadRegistryAsync(reader, token);
        var focusMapping = await reader.FindAsync("mapping", focus.SourceId, focus.NodeIri, token);
        var expected = level switch
        {
            "context" => "context",
            "container" => "context",
            "component" => "container",
            "code" => "component",
            _ => throw new ImpactException("invalid C4 level")
        };

        var view = new JsonObject
        {
            ["snapshotId"] = await reader.FindAsync("snapshot", null, null, token),
            ["registryCommit"] = registry.Commit,
            ["registryDigests"] = new JsonObject
            {
                ["mappings"] = registry.MappingSha256,
                ["bindings"] = registry.BindingSha256
            },
            ["focus"] = new JsonObject { ["sourceId"] = focus.SourceId, ["nodeIri"] = focus.NodeIri },
            ["level"] = level,
            ["boundary"] = new JsonObject { ["sourceId"] = focus.SourceId, ["nodeIri"] = focus.NodeIri },
            ["coverage"] = coverage.Inventory,
            ["items"] = new JsonArray(),
            ["edges"] = new JsonArray(),
            ["nextFocus"] = new JsonArray(),
            ["gaps"] = new JsonArray(gaps.ToArray())
        };

        if (focusMapping == null)
        {
            view["gaps"]!.AsArray().Add(new JsonObject
            {
                ["code"] = "no-c4-mapping",
                ["sourceId"] = focus.SourceId,
                ["nodeIri"] = focus.NodeIri,
                ["reason"] = "Node has no C4 mapping; C4 views need a reviewed mapping"
            });
            return view;
        }

        if (focusMapping["level"]!.GetValue<string>() != expected)
        {
            var gap = new JsonObject { ["code"] = "unsupported-focus" };
            gap["sourceId"] = focus.SourceId;
            gap["nodeIri"] = focus.NodeIri;
            gap["reason"] = "Focus lacks the required supported mapping";
            view["gaps"]!.AsArray().Add(gap);
            return view;
        }

        // Selected mappings
        var selected = new List<JsonObject>();

        if (level == "context")
        {
            // Context: all context-level mappings that are the focus or share source and are connected by an assertion
            await foreach (var m in MappingsAsync(reader, new("mapping", focus.SourceId), token))
            {
                if ((string?)m["level"] != "context") continue;
                var iri = (string)m["nodeIri"]!;
                if (iri == focus.NodeIri || await ConnectedAsync(focus.SourceId, iri, other => other == focus.NodeIri))
                    selected.Add(m);
            }
        }
        else
        {
            await foreach (var m in MappingsAsync(reader, new("mapping", From: focus.NodeIri, To: focus.SourceId), token))
                if ((string?)m["level"] == level) selected.Add(m);

            if (level == "container" || level == "component")
            {
                var inner = selected.Select(m => Key((string)m["sourceId"]!, (string)m["nodeIri"]!))
                    .ToHashSet(StringComparer.Ordinal);
                await foreach (var m in MappingsAsync(reader, new("mapping"), token))
                {
                    var source = (string)m["sourceId"]!;
                    var iri = (string)m["nodeIri"]!;
                    if (inner.Contains(Key(source, iri)) || (source, iri) == focus) continue;
                    if (await ConnectedAsync(source, iri, other => inner.Contains(Key(source, other)), skipContains: true))
                        selected.Add(m);
                }
            }
        }

        async Task<bool> ConnectedAsync(string source, string iri, Func<string, bool> includes, bool skipContains = false)
        {
            foreach (var query in new[] { new ImpactRowQuery("edge", source, From: iri), new ImpactRowQuery("edge", source, To: iri) })
            await foreach (var row in reader.RowsAsync(query, token))
            {
                var other = query.From is null ? row.From : row.To;
                if (other is null || !includes(other)) continue;
                if (skipContains)
                {
                    var assertion = await reader.BodyAsync(row, token);
                    if ((string?)assertion?["relationship"] == "https://ontology-kit.dev/schema#contains") continue;
                }
                return true;
            }
            return false;
        }

        // Build items
        var items = new List<JsonObject>();
        foreach (var m in selected)
        {
            var mSourceId = m["sourceId"]!.GetValue<string>();
            var mNodeIri = m["nodeIri"]!.GetValue<string>();
            var source = await reader.FindAsync("source", mSourceId, mSourceId, token);
            if (source == null) continue;

            var node = await reader.FindAsync("lead-node", mSourceId, mNodeIri, token, last: true);
            var assertionIri = m["supportAssertionIri"]!.GetValue<string>();
            var assertion = await reader.FindAsync("edge", mSourceId, assertionIri, token);
            var evidenceIri = m["supportEvidenceIri"]!.GetValue<string>();
            var evidence = await reader.FindAsync("evidence", mSourceId, evidenceIri, token, last: true);

            if (node == null || assertion == null || evidence == null)
            {
                var gap = new JsonObject
                {
                    ["code"] = "unsupported-node",
                    ["sourceId"] = mSourceId,
                    ["nodeIri"] = mNodeIri,
                    ["reason"] = "Mapping support is unavailable"
                };
                view["gaps"]!.AsArray().Add(gap);
                continue;
            }

            var insideBoundary = level == "context"
                ? (mSourceId == focus.SourceId && mNodeIri == focus.NodeIri)
                : (m["parent"] != null && m["parent"]!.AsObject()["sourceId"]!.GetValue<string>() == focus.SourceId &&
                   m["parent"]!.AsObject()["nodeIri"]!.GetValue<string>() == focus.NodeIri);

            var item = new JsonObject
            {
                ["key"] = new JsonObject { ["sourceId"] = mSourceId, ["nodeIri"] = mNodeIri },
                ["label"] = node["label"]!.GetValue<string>(),
                ["role"] = m["role"]!.GetValue<string>(),
                ["insideBoundary"] = insideBoundary,
                ["supported"] = true,
                ["assertionIri"] = assertionIri,
                ["evidenceIris"] = new JsonArray(evidenceIri),
                ["evidence"] = new JsonArray(evidence.DeepClone()!),
                ["commit"] = (string?)source["commit"]
            };
            items.Add(item);

            var index = Array.IndexOf(Levels, level);
            if (index < 3 && await HasChildAsync(mSourceId, mNodeIri, Levels[index + 1]))
            {
                view["nextFocus"]!.AsArray().Add(new JsonObject
                {
                    ["focus"] = new JsonObject { ["sourceId"] = mSourceId, ["nodeIri"] = mNodeIri },
                    ["level"] = Levels[index + 1]
                });
            }
        }

        async Task<bool> HasChildAsync(string sourceId, string iri, string childLevel)
        {
            await foreach (var mapping in MappingsAsync(reader, new("mapping", From: iri, To: sourceId), token))
                if ((string?)mapping["level"] == childLevel) return true;
            return false;
        }

        // Supplement
        if (supplement != null)
        {
            if (level != "code")
                throw new ImpactException("code supplement requires a code view");

            var inspected = await CodeSupplement.VerifyAsync(reader, focus, supplement, token);
            var inspectedItem = new JsonObject
            {
                ["key"] = new JsonObject
                {
                    ["sourceId"] = inspected["sourceId"]!.GetValue<string>(),
                    ["nodeIri"] = "inspected:" + inspected["blobId"]!.GetValue<string>() + ":" +
                                  inspected["startLine"]!.GetValue<int>() + "-" + inspected["endLine"]!.GetValue<int>()
                },
                ["label"] = inspected["path"]!.GetValue<string>(),
                ["role"] = "code",
                ["insideBoundary"] = true,
                ["supported"] = true,
                ["basis"] = inspected["basis"]!.GetValue<string>(),
                ["path"] = inspected["path"]!.GetValue<string>(),
                ["evidenceIris"] = new JsonArray(),
                ["evidence"] = new JsonArray(inspected.DeepClone()!),
                ["commit"] = inspected["commit"]!.GetValue<string>()
            };
            items.Add(inspectedItem);
        }

        // Edges
        var included = new HashSet<string>(items.Select(i => Key(i["key"]!.AsObject()["sourceId"]!.GetValue<string>(),
            i["key"]!.AsObject()["nodeIri"]!.GetValue<string>())));

        await foreach (var sourceRow in reader.RowsAsync(new("source"), token))
        {
            var id = sourceRow.SourceId;
            var source = (await reader.BodyAsync(sourceRow, token))!.AsObject();
            await foreach (var row in reader.RowsAsync(new("edge", id), token))
            {
                if (!included.Contains(Key(id, row.From!)) || !included.Contains(Key(id, row.To!))) continue;
                var assertion = (await reader.BodyAsync(row, token))!.AsObject();

                var evidenceNodes = new JsonArray();
                if (assertion["evidenceIris"] is JsonArray eiris)
                {
                    foreach (var eiri in eiris)
                    {
                        var eiriStr = eiri!.GetValue<string>();
                        var enode = await reader.FindAsync("evidence", id, eiriStr, token, last: true);
                        if (enode != null) evidenceNodes.Add(enode.DeepClone()!);
                    }
                }

                view["edges"]!.AsArray().Add(new JsonObject
                {
                    ["from"] = new JsonObject { ["sourceId"] = id, ["nodeIri"] = assertion["subject"]!.GetValue<string>() },
                    ["to"] = new JsonObject { ["sourceId"] = id, ["nodeIri"] = assertion["object"]!.GetValue<string>() },
                    ["assertionIri"] = assertion["iri"]!.GetValue<string>(),
                    ["relationship"] = assertion["relationship"]!.GetValue<string>(),
                    ["basis"] = assertion["basis"]!.GetValue<string>(),
                    ["evidenceIris"] = new JsonArray(assertion["evidenceIris"]!.AsArray().Select(e => e!.DeepClone()!).ToArray()),
                    ["evidence"] = evidenceNodes,
                    ["commit"] = (string?)source["commit"]
                });
            }
        }

        // Sort items and edges
        items.StableSort((a, b) => string.CompareOrdinal(Key(a["key"]!.AsObject()["sourceId"]!.GetValue<string>(),
            a["key"]!.AsObject()["nodeIri"]!.GetValue<string>()),
            Key(b["key"]!.AsObject()["sourceId"]!.GetValue<string>(),
            b["key"]!.AsObject()["nodeIri"]!.GetValue<string>())));

        var edges = view["edges"]!.AsArray();
        var edgeList = new List<JsonObject>();
        foreach (var e in edges) edgeList.Add(e!.AsObject());
        edgeList.StableSort((a, b) => string.CompareOrdinal(a["assertionIri"]!.GetValue<string>(), b["assertionIri"]!.GetValue<string>()));
        view["edges"] = new JsonArray(edgeList.Select(e => e.DeepClone()!).ToArray());

        view["items"] = new JsonArray(items.Select(i => i.DeepClone()!).ToArray());

        if (!items.Any())
        {
            var gap = new JsonObject
            {
                ["code"] = "empty-level",
                ["reason"] = "No supported items at this level; coverage is unknown"
            };
            view["gaps"]!.AsArray().Add(gap);
        }

        return view;
    }

    private static async IAsyncEnumerable<JsonObject> MappingsAsync(IImpactSnapshotReader reader, ImpactRowQuery query,
        [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var row in reader.RowsAsync(query, token))
            yield return (await reader.BodyAsync(row, token))!.AsObject();
    }

    private static string Key(string sourceId, string nodeIri) => EcmaJson.Stringify(new JsonObject
    {
        ["sourceId"] = sourceId,
        ["nodeIri"] = nodeIri
    });
}
