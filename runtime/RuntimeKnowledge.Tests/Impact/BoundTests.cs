using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Bundle;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Model;
using Xunit;

namespace RuntimeKnowledge.Tests.Impact;

/// <summary>B40: a trace returns at most 500 paths, and says when more exist.</summary>
public sealed class BoundTests
{
    private static readonly Lazy<ImpactModel> Large = new(() =>
    {
        var (manifest, blobs) = LargeModel.Bundle();
        return ImpactModel.Build(ImpactBundle.FromObjects(Convert.ToHexStringLower(SHA256.HashData(manifest)), manifest, d => blobs.GetValueOrDefault(d)));
    });

    private static readonly (string SourceId, string NodeIri)[] Start = [(LargeModel.SourceId, LargeModel.Base + "n00042")];

    private static IEnumerable<string> Codes(JsonObject result) => result["gaps"]!.AsArray().Select(g => g!["code"]!.GetValue<string>());

    [Fact]
    public void A_trace_that_finds_more_than_500_paths_returns_the_first_500_and_says_so()
    {
        var bounded = Paths.Read(Large.Value, Start, 6);
        Assert.Equal(500, bounded["paths"]!.AsArray().Count);
        var gap = Assert.Single(bounded["gaps"]!.AsArray(), g => g!["code"]!.GetValue<string>() == "paths-truncated")!;
        Assert.Equal(500, gap["limit"]!.GetValue<int>());
        Assert.Contains("fewer starts or a lower depth", gap["reason"]!.GetValue<string>());

        // The bound is deterministic: the same trace returns the same 500, in the same order.
        Assert.Equal(Paths.Read(Large.Value, Start, 6)["paths"]!.AsArray().Select(p => p!["id"]!.GetValue<string>()),
                     bounded["paths"]!.AsArray().Select(p => p!["id"]!.GetValue<string>()));
    }

    [Fact]
    public void A_trace_of_500_or_fewer_paths_reports_no_truncation()
    {
        var small = Paths.Read(Large.Value, Start, 2);
        Assert.InRange(small["paths"]!.AsArray().Count, 1, 500);
        Assert.DoesNotContain("paths-truncated", Codes(small));
    }

    [Fact]
    public void An_assessment_cannot_cite_a_path_from_a_start_after_the_trace_limit()
    {
        var model = Large.Value;
        var laterStart = (SourceId: LargeModel.SourceId, NodeIri: LargeModel.Base + "n00043");
        var laterPath = Paths.Read(model, [laterStart], 6)["paths"]![0]!;
        var laterStep = laterPath["steps"]![0]!;

        var record = Assessments.New(model, "CR-198-bound", "Check the trace limit");
        record["assessor"] = "Acceptance assessor";
        record["likelyImpacts"] = new JsonArray(new JsonObject
        {
            ["key"] = laterStep["object"]!.DeepClone(),
            ["reason"] = "Reached from the later start",
            ["pathIds"] = new JsonArray(laterPath["id"]!.GetValue<string>()),
            ["evidenceIris"] = laterStep["evidenceIris"]!.DeepClone()
        });
        var starts = new JsonArray(new JsonObject { ["sourceId"] = laterStart.SourceId, ["nodeIri"] = laterStart.NodeIri });
        record["traces"] = new JsonArray(new JsonObject { ["starts"] = starts, ["maxDepth"] = 6 });
        var frozen = Assessments.Freeze(record, model, Assessments.CitablePaths(model, record), []);
        Assert.Single(frozen["paths"]!.AsArray());

        starts.Add(new JsonObject { ["sourceId"] = Start[0].SourceId, ["nodeIri"] = Start[0].NodeIri });
        var bounded = Assessments.CitablePaths(model, record);
        Assert.True(JsonNode.DeepEquals(Paths.Read(model, Start, 6)["paths"], bounded));
        var error = Assert.Throws<ImpactException>(() => Assessments.Freeze(record, model, bounded, []));
        Assert.Equal("unresolved path", error.Message);
    }

    [Fact]
    public void Traces_are_reused_within_a_scope_and_not_after_it()                        // ADR 0035 (re-review 37)
    {
        JsonObject first, again;
        using (Paths.ReuseWithin())
        {
            first = Paths.Read(Large.Value, Start, 3);
            again = Paths.Read(Large.Value, Start, 3);
            Assert.NotSame(first, again);
            Assert.True(JsonNode.DeepEquals(first, again));
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using (Paths.ReuseWithin()) Paths.Read(Large.Value, Start, 6);
            var traced = watch.Elapsed;
            watch.Restart();
            Paths.Read(Large.Value, Start, 6);
            Assert.True(watch.Elapsed < traced, "a nested scope joins the outer one, so the second read is reused");
        }
        Assert.True(JsonNode.DeepEquals(first, Paths.Read(Large.Value, Start, 3)));
    }
}
