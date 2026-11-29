using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Json;

namespace RuntimeKnowledge.Impact.Engine;

/// <summary>Ports of coverageGaps and coverageInventory from the Node graph loader.</summary>
public static class Coverage
{
    public static List<JsonObject> Gaps(Impact.Model.ImpactModel model)
    {
        var gaps = new List<JsonObject>();
        foreach (var source in model.Sources)
        {
            if (source.Status != "available")
            {
                gaps.Add(Unavailable(source.Id, source.Reason));
                continue;
            }
            foreach (var c in source.Coverage)
            {
                if (RecordGap(source.Id, c) is { } gap) gaps.Add(gap);
            }
        }
        gaps.StableSort((a, b) => string.CompareOrdinal(EcmaJson.Stringify(a), EcmaJson.Stringify(b)));
        return gaps;
    }

    public static List<JsonObject> Inventory(Impact.Model.ImpactModel model)
    {
        var records = new List<JsonObject>();
        foreach (var source in model.Sources)
            foreach (var entry in source.Coverage)
            {
                records.Add(Record(source.Id, entry));
            }
        records.StableSort((a, b) => string.CompareOrdinal(EcmaJson.Stringify(a), EcmaJson.Stringify(b)));
        return records;
    }

    internal static JsonObject Unavailable(string sourceId, string? reason) => new()
    {
        ["code"] = "graph-unavailable",
        ["sourceId"] = sourceId,
        ["reason"] = reason ?? "Graph unavailable"
    };

    internal static JsonObject? RecordGap(string sourceId, JsonObject entry)
    {
        var status = (string)entry["status"]!;
        if (status == "covered") return null;
        var gap = new JsonObject
        {
            ["code"] = "coverage-" + status,
            ["sourceId"] = sourceId,
            ["coverageIri"] = (string)entry["iri"]!,
            ["selector"] = (string)entry["selector"]!
        };
        if (entry["reason"] is JsonValue reason) gap["reason"] = reason.DeepClone();
        return gap;
    }

    internal static JsonObject Record(string sourceId, JsonObject entry)
    {
        var record = new JsonObject { ["sourceId"] = sourceId };
        foreach (var (key, value) in entry)
            if (key != "sourceId") record[key] = value?.DeepClone();
        return record;
    }
}
