using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Engine;
using RuntimeKnowledge.Impact.Model;
using Xunit;

namespace RuntimeKnowledge.Tests.Impact;

public sealed class ResolutionTests
{
    internal const string A = "https://alpha.example/#", K = "https://ontology-kit.dev/schema#", D = "https://example.test/division#";

    internal static JsonObject Entry(string name, string impact, string status = "current", string[]? alternatives = null, string? replacedBy = null)
    {
        var entry = new JsonObject { ["name"] = name, ["iri"] = D + name, ["definition"] = "Test.", ["impact"] = impact, ["status"] = status };
        if (alternatives != null) entry["alternativeIris"] = new JsonArray(alternatives.Select(a => (JsonNode)a).ToArray());
        if (replacedBy != null) entry["replacedBy"] = replacedBy;
        return entry;
    }

    internal static JsonObject List(params JsonObject[] entries) =>
        new() { ["schemaVersion"] = 1, ["relationships"] = new JsonArray(entries.Cast<JsonNode>().ToArray()) };

    // The fixture's Alpha graph uses kit:contains and kit:communicates-with. Optionally declare Alpha's namespace.
    internal static ImpactModel Model(JsonObject list, string? alphaNamespace = null, bool alphaInvalid = false) =>
        TestModels.MakeModel(input =>
        {
            var alpha = input["sources"]![0]!.AsObject();
            if (alphaNamespace != null) alpha["relationshipNamespace"] = alphaNamespace;
            if (alphaInvalid) alpha["relationshipDeclaration"] = "invalid";
        }, masterList: list);

    private static IEnumerable<JsonObject> Steps(JsonObject r) =>
        r["paths"]!.AsArray().SelectMany(p => p!["steps"]!.AsArray()).Select(s => s!.AsObject()).Where(s => (string)s["type"]! == "assertion");

    private static IEnumerable<JsonObject> Gaps(JsonObject r, string code) =>
        r["gaps"]!.AsArray().Select(g => g!.AsObject()).Where(g => (string)g["code"]! == code);

    [Fact]
    public void Alternative_iris_resolve_kit_relationships()                                       // B5
    {
        var r = Paths.Read(Model(List(Entry("contains", "subject-to-object", alternatives: [K + "contains"]),
            Entry("communicates-with", "none", alternatives: [K + "communicates-with"]))), [("fixture/Alpha", A + "system")]);
        Assert.NotEmpty(Steps(r));
        Assert.All(Steps(r), s => Assert.Equal("subject-to-object", (string)s["direction"]!));
        Assert.Empty(Gaps(r, "unlisted-relationship"));
    }

    [Fact]
    public void Declared_names_resolve_only_for_the_declaring_source()                             // B5
    {
        var list = List(Entry("contains", "subject-to-object"), Entry("communicates-with", "none"));
        var declared = Paths.Read(Model(list, alphaNamespace: K), [("fixture/Alpha", A + "system")]);
        Assert.NotEmpty(Steps(declared));
        Assert.Empty(Gaps(declared, "unlisted-relationship"));

        var undeclared = Paths.Read(Model(list), [("fixture/Alpha", A + "system")]);
        Assert.Empty(Steps(undeclared));
        Assert.Contains(Gaps(undeclared, "unlisted-relationship"), g => (string)g["relationship"]! == K + "contains");
    }

    [Fact]
    public void Resolution_order_is_iri_then_alternative_then_name()                               // ADR 0057, #399
    {
        var list = MasterList.ReadUnverified(Bytes(List(
                Entry("contains", "none", alternatives: [K + "holds"]),
                Entry("holds", "both"))),
            new Dictionary<string, string> { ["fixture/Alpha"] = K }, []);
        Assert.Equal(D + "contains", list.Resolve("fixture/Alpha", K + "holds")!.Iri);
        Assert.Equal(D + "holds", list.Resolve("fixture/Alpha", D + "holds")!.Iri);
        Assert.Equal(D + "contains", list.Resolve("fixture/Alpha", K + "contains")!.Iri);
        Assert.Null(list.Resolve("fixture/Beta", K + "contains"));
        Assert.Null(list.Resolve("fixture/Alpha", K + "Contains"));
    }

    [Fact]
    public void Legacy_iri_only_lists_still_resolve_by_iri()                                       // Q4
    {
        var legacy = new JsonObject { ["schemaVersion"] = 1, ["relationships"] = new JsonArray(new JsonObject { ["iri"] = K + "contains", ["impact"] = "both" }) };
        var list = MasterList.ReadUnverified(Bytes(legacy), new Dictionary<string, string>(), []);
        var rule = list.Resolve("fixture/Alpha", K + "contains")!;
        Assert.Equal(("both", "", false), (rule.Impact, rule.Name, rule.Retired));
        Assert.Equal("both", list.Impact(K + "contains"));
    }

    [Fact]
    public void An_invalid_declaration_is_one_gap_per_source()                                     // B6
    {
        var r = Paths.Read(Model(List(Entry("contains", "subject-to-object", alternatives: [K + "contains"])), alphaInvalid: true),
            [("fixture/Alpha", A + "system")]);
        var gap = Assert.Single(Gaps(r, "invalid-relationship-declaration"));
        Assert.Equal("fixture/Alpha", (string)gap["sourceId"]!);
        Assert.Equal("The source's relationship name declaration is invalid, so its relationship names are not resolved", (string)gap["reason"]!);
    }

    [Fact]
    public void A_retired_relationship_is_followed_and_reported_once()                                 // B20
    {
        var r = Paths.Read(Model(List(
                Entry("contains", "subject-to-object", "retired", [K + "contains"], replacedBy: "has-part"),
                Entry("has-part", "subject-to-object"),
                Entry("communicates-with", "none", alternatives: [K + "communicates-with"]))),
            [("fixture/Alpha", A + "system")]);
        Assert.NotEmpty(Steps(r));
        var gap = Assert.Single(Gaps(r, "retired-relationship"));
        Assert.Equal(D + "contains", (string)gap["relationship"]!);
        Assert.Equal("has-part", (string)gap["replacedBy"]!);
        Assert.True((int)gap["assertions"]! >= 1);
        Assert.NotEmpty(gap["nodes"]!.AsArray());
        Assert.Equal("This relationship is retired in the relationship master list; its impact direction is still followed", (string)gap["reason"]!);
    }

    [Fact]
    public void A_retired_relationship_without_replacement_has_no_replacedBy()                         // B20
    {
        var r = Paths.Read(Model(List(Entry("contains", "subject-to-object", "retired", [K + "contains"]))), [("fixture/Alpha", A + "system")]);
        Assert.False(Assert.Single(Gaps(r, "retired-relationship")).ContainsKey("replacedBy"));
    }

    [Fact]
    public void Retired_gaps_sit_after_unlisted_gaps()                                                 // B20 ordering
    {
        var r = Paths.Read(Model(List(Entry("contains", "subject-to-object", "retired", [K + "contains"]))), [("fixture/Alpha", A + "system")]);
        var codes = r["gaps"]!.AsArray().Select(g => (string)g!["code"]!).ToList();
        Assert.True(codes.LastIndexOf("unlisted-relationship") < codes.IndexOf("retired-relationship"));
    }

    private static byte[] Bytes(JsonObject list) => System.Text.Encoding.UTF8.GetBytes(list.ToJsonString());
}
