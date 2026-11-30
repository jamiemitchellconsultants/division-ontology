using System.Text;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact;
using RuntimeKnowledge.Impact.Bundle;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Json;
using RuntimeKnowledge.Impact.Model;
using Xunit;

namespace RuntimeKnowledge.Tests.Impact;

public sealed class CandidatesTests
{
    private static JsonArray Leads(JsonObject result) => result["leads"]!.AsArray();

    [Fact]
    public void Description_gives_leads_without_an_impact_conclusion()
    {
        var r = Candidates.Find(TestModels.MakeModel(), "change Alpha API");
        Assert.Contains(Leads(r), x => x!["key"]!["sourceId"]!.GetValue<string>() == "fixture/Alpha");
        Assert.All(Leads(r), x => Assert.False(x!.AsObject().ContainsKey("impact")));
    }

    [Fact]
    public void Exact_iri_and_no_match_gap()
    {
        var model = TestModels.MakeModel();
        Assert.Equal("https://alpha.example/#system", Leads(Candidates.Find(model, exactIri: "https://alpha.example/#system"))[0]!["key"]!["nodeIri"]!.GetValue<string>());
        var empty = Candidates.Find(model, "unmatched phrase");
        Assert.Empty(Leads(empty));
        Assert.Contains(empty["gaps"]!.AsArray(), g => g!["code"]!.GetValue<string>() == "unknown-search");
    }

    [Fact]
    public void Catalog_only_matches_stay_unsupported_leads() =>
        Assert.Contains(Leads(Candidates.Find(TestModels.MakeModel(), "catalog only")),
            x => x!["key"]!["nodeIri"]!.GetValue<string>() == "https://alpha.example/concept" && !x["supported"]!.GetValue<bool>());

    [Fact]
    public void Equal_labels_remain_separate_source_owned_leads()
    {
        var r = Candidates.Find(TestModels.MakeModel(), "Beta");
        Assert.Contains(Leads(r), x => x!["key"]!["sourceId"]!.GetValue<string>() == "fixture/Alpha");
        Assert.Contains(Leads(r), x => x!["key"]!["sourceId"]!.GetValue<string>() == "fixture/Beta");
    }

    [Fact]
    public void Search_reports_partial_source_coverage_with_results()
    {
        var model = TestModels.MakeModel(input => input["sources"]![0]!["graph"]!["coverage"]!.AsArray().Add(new JsonObject
            { ["iri"] = "gap", ["selector"] = "legacy/**", ["status"] = "excluded", ["priority"] = 5, ["reason"] = "Not reviewed" }));
        var r = Candidates.Find(model, "Alpha");
        Assert.NotEmpty(Leads(r));
        Assert.Contains(r["gaps"]!.AsArray(), g => g!["reason"]?.GetValue<string>() == "Not reviewed");
    }

    [Fact]
    public void A_query_or_exact_iri_is_required() =>
        Assert.Equal("query or exact IRI is required",
            Assert.Throws<ImpactException>(() => Candidates.Find(TestModels.MakeModel(), "  ")).Message);

    [Fact]
    public async Task WindowsKeepTheFullSearchOrderAndReportGapsFromLaterPages()
    {
        const string prefix = "https://alpha.example/#";
        var model = TestModels.MakeModel(input =>
        {
            var graph = input["sources"]![0]!["graph"]!.AsObject();
            var evidence = graph["evidence"]!.AsArray();
            evidence.Add(new JsonObject
            {
                ["iri"] = prefix + "page", ["path"] = "src/app.md", ["role"] = "selected-document",
                ["startLine"] = 5, ["endLine"] = 5
            });
            evidence.Add(new JsonObject
            {
                ["iri"] = prefix + "missing-page", ["path"] = "missing.md", ["role"] = "selected-document",
                ["startLine"] = 5, ["endLine"] = 5
            });
            foreach (var suffix in Enumerable.Range(0, 201).Select(i => $"match{i:000}").Concat(["\uE000", "\U00010000"]))
            {
                graph["nodes"]!.AsArray().Add(new JsonObject
                {
                    ["iri"] = prefix + suffix, ["label"] = "Repeated search label", ["kind"] = "fixture",
                    ["evidenceIris"] = new JsonArray(prefix + (suffix == "match200" ? "missing-page" : "page"))
                });
            }
            input["sources"]![1]!["graph"]!["nodes"]!.AsArray().Add(new JsonObject
            {
                ["iri"] = prefix + "match001", ["label"] = "Repeated search label", ["kind"] = "fixture"
            });
        }, _ => Encoding.UTF8.GetBytes("---\ntitle: Page\nconfluence_url: https://example.test/pages/7\n---\nCited line.\n"),
            appPath: "src/app.md");
        var baseline = Candidates.Find(model, "repeated search");
        Assert.Equal(204, Leads(baseline).Count);
        Assert.Contains(baseline["gaps"]!.AsArray(), gap => (string?)gap!["evidenceIri"] == prefix + "missing-page");

        await using var reader = new ObservedReader(model.OpenReader());
        List<JsonNode?> results = [];
        ImpactLeadSortKey? next = null;
        do
        {
            var before = reader.BlockReads;
            var page = await Candidates.FindPageAsync(reader, "repeated search", null, next, 100, CancellationToken.None);
            Assert.Equal(EcmaJson.Stringify(baseline["gaps"]), EcmaJson.Stringify(page.Result["gaps"]));
            Assert.InRange(Leads(page.Result).Count, 1, 100);
            if (next is null)
            {
                Assert.All(Leads(page.Result), lead => Assert.NotNull(lead!["pageEvidence"]));
                Assert.Equal(100, reader.BlockReads - before);
            }
            results.AddRange(Leads(page.Result).Select(lead => lead?.DeepClone()));
            next = page.NextKey;
        } while (next is not null);
        Assert.Equal(EcmaJson.Stringify(Leads(baseline)), EcmaJson.Stringify(new JsonArray(results.ToArray())));
        Assert.Equal(204, results.Count);
    }

    [Fact]
    public async Task LeadsWithEqualKeysStraddlingAPageBoundaryAreEachReturnedOnce()
    {
        const string prefix = "https://alpha.example/#tie";
        var model = TestModels.MakeModel(input =>
        {
            var nodes = input["sources"]![0]!["graph"]!["nodes"]!.AsArray();
            foreach (var suffix in Enumerable.Range(0, 100).Select(i => $"{i:000}").Append("099"))
                nodes.Add(new JsonObject { ["iri"] = prefix + suffix, ["label"] = "Tied lead label", ["kind"] = "fixture" });
        });
        var baseline = Leads(Candidates.Find(model, "tied lead label"));
        Assert.Equal(101, baseline.Count);

        await using var reader = model.OpenReader();
        var first = await Candidates.FindPageAsync(reader, "tied lead label", null, null, 100, CancellationToken.None);
        Assert.Equal(100, Leads(first.Result).Count);
        Assert.Equal(prefix + "099", first.NextKey!.NodeIri);
        var second = await Candidates.FindPageAsync(reader, "tied lead label", null, first.NextKey, 100, CancellationToken.None);
        Assert.Null(second.NextKey);
        var paged = new JsonArray(Leads(first.Result).Concat(Leads(second.Result)).Select(lead => lead?.DeepClone()).ToArray());
        Assert.Equal(EcmaJson.Stringify(baseline), EcmaJson.Stringify(paged));
    }

    [Fact]
    public async Task APageOfLargeLeadsEndsEarlyAtItsByteBudgetAndResumesInOrder()
    {
        const string prefix = "https://alpha.example/#large";
        var label = "Large lead label " + new string('w', 900 * 1024);
        var model = TestModels.MakeModel(input =>
        {
            var nodes = input["sources"]![0]!["graph"]!["nodes"]!.AsArray();
            foreach (var suffix in Enumerable.Range(0, 12).Select(i => $"{i:00}"))
                nodes.Add(new JsonObject { ["iri"] = prefix + suffix, ["label"] = label, ["kind"] = "fixture" });
        });
        var baseline = Leads(Candidates.Find(model, "large lead label"));
        Assert.Equal(12, baseline.Count);

        await using var reader = model.OpenReader();
        List<JsonNode?> results = [];
        ImpactLeadSortKey? next = null;
        var pages = 0;
        do
        {
            var page = await Candidates.FindPageAsync(reader, "large lead label", null, next, 100, CancellationToken.None);
            var leads = Leads(page.Result);
            Assert.InRange(leads.Count, 1, 100);
            Assert.InRange(Encoding.UTF8.GetByteCount(leads.ToJsonString()), 1, Candidates.PageLeadBytes + leads.Count);
            results.AddRange(leads.Select(lead => lead?.DeepClone()));
            next = page.NextKey;
            pages++;
        } while (next is not null);
        Assert.True(pages > 1);
        Assert.Equal(EcmaJson.Stringify(baseline), EcmaJson.Stringify(new JsonArray(results.ToArray())));
    }

    [Fact]
    public async Task OversizedNonmatchingTextIsScannedInPartsWithoutHydratingTheLargeRow()
    {
        var model = TestModels.MakeModel(input =>
        {
            input["sources"]![0]!["graph"]!["nodes"]![0]!["label"] =
                new string('q', 8190) + " ΑΣ İ seam mark " + new string('r', 1600 * 1024);
        });
        await using var reader = new ObservedReader(model.OpenReader());
        var empty = await Candidates.FindPageAsync(reader, "needle absent", null, null, 100, CancellationToken.None);
        Assert.Empty(Leads(empty.Result));
        Assert.Equal(0, reader.LargeRowReads);

        var phrase = await Candidates.FindPageAsync(reader, "ας i̇ seam mark", null, null, 100, CancellationToken.None);
        var lead = Assert.Single(Leads(phrase.Result))!;
        Assert.Equal("phrase", (string?)lead["matchKind"]);
        Assert.Equal(1, reader.LargeRowReads);
    }

    private sealed class ObservedReader(IImpactSnapshotReader inner) : IImpactSnapshotReader
    {
        public ImpactSnapshotIdentity Identity => inner.Identity;
        public int BlockReads { get; private set; }
        public int LargeRowReads { get; private set; }
        public Task<ImpactRowWindow> ReadWindowAsync(ImpactRowQuery query, ImpactRowCursor? after, CancellationToken token) =>
            inner.ReadWindowAsync(query, after, token);
        public Task<T> ReadLargeRowAsync<T>(long ordinal, Func<TextReader, CancellationToken, Task<T>> consume, CancellationToken token)
        {
            LargeRowReads++;
            return inner.ReadLargeRowAsync(ordinal, consume, token);
        }
        public ValueTask<IImpactBlockLease> ReadBlockAsync(string digest, long fileBytes, int ordinal, CancellationToken token)
        {
            BlockReads++;
            return inner.ReadBlockAsync(digest, fileBytes, ordinal, token);
        }
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    [Theory]
    [InlineData("pilot")]
    [InlineData("walkthrough")]
    public async Task Search_steps_reproduce_the_baseline_bytes(string scenario)
    {
        var steps = CorpusPaths.Steps(scenario);
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i]!;
            if (step["argv"]![0]!.GetValue<string>() != "search" || step["exit"]!.GetValue<int>() != 0) continue;
            var argv = step["argv"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            string? Flag(string name) { var at = argv.IndexOf(name); return at < 0 ? null : argv[at + 1]; }
            var model = ImpactModel.Build(ImpactBundle.Open(CorpusPaths.Objects, step["manifest"]!.GetValue<string>()));
            await using var reader = model.OpenReader();
            var actual = await Candidates.FindAllAsync(reader, Flag("--query") ?? "", Flag("--exact-iri"), CancellationToken.None);
            Assert.Equal(File.ReadAllText(CorpusPaths.Expected(scenario, i, "candidates.json")), EcmaJson.File(actual));
        }
    }
}
