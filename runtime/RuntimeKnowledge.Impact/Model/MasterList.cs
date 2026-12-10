using System.Security.Cryptography;
using System.Text.Json.Nodes;
using RuntimeKnowledge.Impact.Bundle;

namespace RuntimeKnowledge.Impact.Model;

/// <summary>One resolved relationship (ADR 0057). Name is empty for a pre-feature IRI-only entry.</summary>
public sealed record RelationshipRule(string Iri, string Name, string Impact, bool Retired, string? ReplacedBy)
{
    public JsonObject ToJson()
    {
        var o = new JsonObject { ["iri"] = Iri, ["name"] = Name, ["impact"] = Impact, ["status"] = Retired ? "retired" : "current" };
        if (ReplacedBy != null) o["replacedBy"] = ReplacedBy;
        return o;
    }

    public static RelationshipRule FromJson(JsonObject o) => new((string)o["iri"]!, (string?)o["name"] ?? "", (string)o["impact"]!,
        (string?)o["status"] == "retired", (string?)o["replacedBy"]);
}

/// <summary>The division's relationship master list, pinned to the catalog commit (ADRs 0053, 0057).</summary>
public sealed class MasterList
{
    public const string Path = "relationships/master-list.json";

    public JsonObject Identity { get; }

    /// <summary>Entry IRI → impact. Alternative IRIs are left out, so the legacy direction rows are unchanged.</summary>
    public IEnumerable<KeyValuePair<string, string>> Directions => _impacts;

    /// <summary>Entry IRIs and alternative IRIs → rule.</summary>
    public IEnumerable<KeyValuePair<string, RelationshipRule>> Rules => _byIri;

    /// <summary>Name → entry IRI, for named entries.</summary>
    public IEnumerable<KeyValuePair<string, string>> Names => _byName.Select(p => new KeyValuePair<string, string>(p.Key, p.Value.Iri));

    /// <summary>Sources whose relationship name declaration is invalid (B6), in ordinal order.</summary>
    public IReadOnlyCollection<string> InvalidDeclarationSources => _invalid;

    private readonly Dictionary<string, string> _impacts;
    private readonly Dictionary<string, RelationshipRule> _byIri;
    private readonly Dictionary<string, RelationshipRule> _byName;
    private readonly Dictionary<string, string> _namespaces;
    private readonly SortedSet<string> _invalid;

    private MasterList(JsonObject identity, Dictionary<string, string> impacts, Dictionary<string, RelationshipRule> byIri,
        Dictionary<string, RelationshipRule> byName, Dictionary<string, string> namespaces, SortedSet<string> invalid)
    {
        Identity = identity;
        _impacts = impacts;
        _byIri = byIri;
        _byName = byName;
        _namespaces = namespaces;
        _invalid = invalid;
    }

    /// <summary>subject-to-object, object-to-subject, both or none; null when the IRI is not listed (B8).</summary>
    public string? Impact(string relationshipIri) => _byIri.TryGetValue(relationshipIri, out var rule) ? rule.Impact : null;

    /// <summary>B5: by entry IRI or alternative IRI, else by exact name under the source's declared namespace; null when unlisted.</summary>
    public RelationshipRule? Resolve(string sourceId, string relationshipIri)
    {
        if (_byIri.TryGetValue(relationshipIri, out var rule)) return rule;
        if (_namespaces.TryGetValue(sourceId, out var ns) && relationshipIri.StartsWith(ns, StringComparison.Ordinal)
            && _byName.TryGetValue(relationshipIri[ns.Length..], out var named))
            return named;
        return null;
    }

    internal static MasterList? Read(JsonObject input, ImpactBundle bundle)
    {
        if (input["masterList"] is not JsonObject identity) return null;
        var bytes = bundle.Read("relationshipMasterList", "division-core", Path)
            ?? throw new ImpactException("invalid impact bundle: master list digest");
        var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        var invalid = new List<string>();
        foreach (var node in input["sources"]!.AsArray())
        {
            var source = node!.AsObject();
            var id = source["id"]!.GetValue<string>();
            if (source["relationshipNamespace"] is JsonValue ns) namespaces[id] = ns.GetValue<string>();
            if ((string?)source["relationshipDeclaration"] == "invalid") invalid.Add(id);
        }
        return ReadVerified(identity, bytes, namespaces, invalid);
    }

    public static MasterList ReadVerified(JsonObject identity, byte[] bytes) =>
        ReadVerified(identity, bytes, new Dictionary<string, string>(), []);

    public static MasterList ReadVerified(JsonObject identity, byte[] bytes, IReadOnlyDictionary<string, string> namespaces, IEnumerable<string> invalid)
    {
        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != identity["sha256"]?.GetValue<string>())
            throw new ImpactException("invalid impact bundle: master list digest");
        return Build(identity.DeepClone().AsObject(), bytes, namespaces, invalid);
    }

    internal static MasterList ReadUnverified(byte[] bytes, IReadOnlyDictionary<string, string> namespaces, IEnumerable<string> invalid) =>
        Build(new JsonObject { ["status"] = "listed" }, bytes, namespaces, invalid);

    private static MasterList Build(JsonObject identity, byte[] bytes, IReadOnlyDictionary<string, string> namespaces, IEnumerable<string> invalid)
    {
        var impacts = new Dictionary<string, string>(StringComparer.Ordinal);
        var byIri = new Dictionary<string, RelationshipRule>(StringComparer.Ordinal);
        var byName = new Dictionary<string, RelationshipRule>(StringComparer.Ordinal);
        var entries = JsonNode.Parse(bytes)!["relationships"]!.AsArray().Select(e => e!.AsObject()).ToList();
        var alternatives = new List<(string Iri, RelationshipRule Rule)>();
        foreach (var entry in entries)
        {
            var rule = new RelationshipRule(entry["iri"]!.GetValue<string>(), (string?)entry["name"] ?? "", entry["impact"]!.GetValue<string>(),
                (string?)entry["status"] == "retired", (string?)entry["replacedBy"]);
            impacts[rule.Iri] = rule.Impact;
            byIri[rule.Iri] = rule;
            if (rule.Name != "") byName[rule.Name] = rule;
            if (entry["alternativeIris"] is JsonArray alts)
                alternatives.AddRange(alts.Select(a => (a!.GetValue<string>(), rule)));
        }
        // Entry IRIs win over alternative IRIs (ADR 0057).
        foreach (var (iri, rule) in alternatives) byIri.TryAdd(iri, rule);
        return new MasterList(identity, impacts, byIri, byName,
            new Dictionary<string, string>(namespaces, StringComparer.Ordinal), new SortedSet<string>(invalid, StringComparer.Ordinal));
    }
}
