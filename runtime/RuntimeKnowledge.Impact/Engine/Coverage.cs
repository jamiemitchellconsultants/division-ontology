using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;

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

    internal static async Task<(JsonArray Inventory, List<JsonObject> Gaps)> ReadAsync(
        IImpactSnapshotReader reader, CancellationToken token)
    {
        List<JsonObject> records = [];
        List<JsonObject> gaps = [];
        await foreach (var row in reader.RowsAsync(new("source"), token))
        {
            var source = (await reader.BodyAsync(row, token))!.AsObject();
            var available = (string?)source["status"] == "available";
            if (!available) gaps.Add(Unavailable(row.SourceId, (string?)source["reason"]));
            await foreach (var entryRow in reader.RowsAsync(new("coverage", row.SourceId), token))
            {
                var entry = (await reader.BodyAsync(entryRow, token))!.AsObject();
                records.Add(Record(row.SourceId, entry));
                if (available && RecordGap(row.SourceId, entry) is { } gap) gaps.Add(gap);
            }
        }
        records.StableSort(Compare);
        gaps.StableSort(Compare);
        return (new JsonArray(records.ToArray()), gaps);

        static int Compare(JsonObject a, JsonObject b) => string.CompareOrdinal(EcmaJson.Stringify(a), EcmaJson.Stringify(b));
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
