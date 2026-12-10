using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Json;
using Xunit;

namespace RuntimeKnowledge.Tests.Impact;

public sealed class WindowedTraceTests
{
    private static readonly CancellationToken None = CancellationToken.None;
    private const string Alpha = "fixture/Alpha";
    private const string Prefix = "https://alpha.example/#";
    private static readonly (string SourceId, string NodeIri)[] Start = [(Alpha, Prefix + "system")];

    [Theory]
    [InlineData(499)]
    [InlineData(500)]
    [InlineData(501)]
    public async Task PreservesPathPrefixAndDiagnosticsBeyondTheReturnLimit(int count)
    {
        var model = TestModels.MakeModel(input =>
        {
            var graph = input["sources"]![0]!["graph"]!.AsObject();
            var assertions = graph["assertions"]!.AsArray();
            assertions.Clear();
            graph["evidence"]!.AsArray().Add(new JsonObject
            {
                ["iri"] = Prefix + "missing", ["path"] = "uncaptured.md", ["startLine"] = 1, ["endLine"] = 2,
                ["role"] = "selected-document"
            });
            for (var index = 0; index < count; index++)
            {
                assertions.Add(new JsonObject
                {
                    ["iri"] = Prefix + $"a{index:000}", ["subject"] = Prefix + "system",
                    ["object"] = Prefix + $"next{index:000}", ["relationship"] = "listed", ["basis"] = "direct",
                    ["evidenceIris"] = new JsonArray(Prefix + (index == 500 ? "missing" : "evidence"))
                });
            }
            assertions.Add(new JsonObject
            {
                ["iri"] = Prefix + "cycle", ["subject"] = Prefix + "system", ["object"] = Prefix + "system",
                ["relationship"] = "listed", ["basis"] = "direct", ["evidenceIris"] = new JsonArray(Prefix + "evidence")
            });
            for (var index = 0; index < 100; index++)
            {
                assertions.Add(new JsonObject
                {
                    ["iri"] = Prefix + $"ignored{index:000}", ["subject"] = Prefix + "next000",
                    ["object"] = Prefix + $"skipped{index:000}", ["relationship"] = "not-listed", ["basis"] = "direct",
                    ["evidenceIris"] = new JsonArray(Prefix + "evidence")
                });
            }
        }, masterList: new JsonObject
        {
            ["relationships"] = new JsonArray(new JsonObject { ["iri"] = "listed", ["impact"] = "both" })
        });
        var pinned = Paths.Read(model, Start, 1);
        await using var reader = model.OpenReader();
        using var spill = new ImpactSpillBudget(128L * 1024 * 1024, 2048);
        var current = await Paths.TraceAsync(reader, Start, 1, None, spill);
        Assert.Equal(Math.Min(count, 500), current["paths"]!.AsArray().Count);
        Assert.Equal(EcmaJson.File(pinned), EcmaJson.File(current));
        Assert.InRange(spill.PeakBytes, 1, 128L * 1024 * 1024);
        Assert.Empty(spill.RemainingFiles);
    }

    [Fact]
    public void CancellationReleasesSpillEvenDuringAnIncompleteReduction()
    {
        using var spill = new ImpactSpillBudget(20_000, 256);
        using var cancellation = new CancellationTokenSource();
        using (var reduction = new ImpactDiagnosticReducer(spill))
        {
            for (var index = 0; index < 10; index++)
                reduction.Add(new string('a', 150) + index, cancellation.Token);
            Assert.NotEmpty(spill.RemainingFiles);
            cancellation.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => { _ = reduction.Read(cancellation.Token).ToList(); });
        }
        Assert.Empty(spill.RemainingFiles);
    }

    public static TheoryData<string> ResolutionCases => new() { "alternative", "declared", "undeclared", "invalid", "legacy", "retired" };

    [Theory]
    [MemberData(nameof(ResolutionCases))]
    public async Task WindowedResolutionMatchesTheInMemoryTrace(string name)
    {
        const string K = ResolutionTests.K;
        var model = name switch
        {
            "alternative" => ResolutionTests.Model(ResolutionTests.List(ResolutionTests.Entry("contains", "subject-to-object", alternatives: [K + "contains"]))),
            "declared" => ResolutionTests.Model(ResolutionTests.List(ResolutionTests.Entry("contains", "both"), ResolutionTests.Entry("communicates-with", "none")), alphaNamespace: K),
            "undeclared" => ResolutionTests.Model(ResolutionTests.List(ResolutionTests.Entry("contains", "both"))),
            "invalid" => ResolutionTests.Model(ResolutionTests.List(ResolutionTests.Entry("contains", "both", alternatives: [K + "contains"])), alphaInvalid: true),
            "retired" => ResolutionTests.Model(ResolutionTests.List(
                ResolutionTests.Entry("contains", "subject-to-object", "retired", [K + "contains"], replacedBy: "has-part"),
                ResolutionTests.Entry("has-part", "subject-to-object"),
                ResolutionTests.Entry("communicates-with", "none", alternatives: [K + "communicates-with"]))),
            _ => TestModels.MakeModel(masterList: new JsonObject { ["schemaVersion"] = 1, ["relationships"] = new JsonArray(new JsonObject { ["iri"] = K + "contains", ["impact"] = "both" }) }),
        };
        var pinned = Paths.Read(model, Start, 3);
        await using var reader = model.OpenReader();
        var current = await Paths.TraceAsync(reader, Start, 3, None);
        Assert.Equal(EcmaJson.File(pinned), EcmaJson.File(current));
        var gaps = new List<string>();
        await foreach (var gap in Paths.ModelGapsAsync(reader, None)) gaps.Add(gap.ToJsonString());
        Assert.Equal(Paths.ModelGaps(model).Select(g => g.ToJsonString()), gaps);
    }
}
