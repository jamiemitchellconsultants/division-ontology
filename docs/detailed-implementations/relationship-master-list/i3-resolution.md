# I3. Resolution in the impact engine: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/relationship-master-list/02-behaviours.md). Delivered here: B3, B4, B5, B6 and B22.
- ADRs [0053](../../adr/0053-publish-the-relationship-master-list-as-versioned-json-in-relationships.md), [0056](../../adr/0056-declare-relationship-names-in-sources-json-or-a-granted-sources-own-file.md) and [0057](../../adr/0057-resolve-relationships-and-report-retired-ones-in-the-impact-engine.md).
- [Task overview](../../superpowers/plans/relationship-master-list/plan.md).

**Start:** I2 is done and its handoff is posted. Follow the same task routine as I1. After each .NET task, also run `dotnet test runtime/RuntimeKnowledge.Tests`.

**Baselines:** no existing impact corpus file, manifest or expected output may change in this increment. Every new key is omitted when it does not apply. If a corpus test fails on bytes, the new key leaked into a fixture without declarations: fix the code, not the baseline.

**Stored models:** no division has published `relationships/master-list.json` before this feature, so no stored impact model holds a list. Models stored before this feature trace exactly as before (`generalise-impact-assessment#B9`). The windowed resolver still falls back to legacy `direction` rows (Task 11), so a model built from a hand-written pre-feature list keeps its IRI-only meaning. This answers the handoff question for ADR 0057: no migration is needed.

---

## Task 8: Declaration rules and registered declarations (B6)

### 8.1 `test/relationships-declarations.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { declaredNamespace, formatProblem, parseDeclarationFile, validateDeclarations } from '../src/relationships.mjs';

const DIV = 'https://example.test/division#';
const opts = { file: 'sources.json (fixture/a)', coreNamespace: DIV, otherNamespaces: ['https://example.test/b#'] };
const messages = (value) => validateDeclarations(value, opts).problems.map(formatProblem);

test('a valid declaration names a division and a namespace', () => {
  const { declarations, problems } = validateDeclarations([{ division: DIV, namespace: 'https://example.test/a#' }, { division: 'https://other.test/div#', namespace: 'https://example.test/a#' }], opts);
  assert.deepEqual(problems, []);
  assert.equal(declaredNamespace(declarations, DIV), 'https://example.test/a#');
  assert.equal(declaredNamespace(declarations, 'https://nobody.test/#'), null);
});

test('invalid declarations are reported and yield no declarations', () => {
  assert.match(messages({})[0], /relationshipNames: must be a list/);
  assert.match(messages([{ division: DIV }])[0], /namespace must be an HTTP IRI/);
  assert.match(messages([{ division: 'urn:x', namespace: 'https://example.test/a#' }])[0], /division must be an HTTP IRI/);
  assert.match(messages([{ division: DIV, namespace: DIV }])[0], /must not be the core namespace/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/b#' }])[0], /must not be another source's namespace/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/a#' }, { division: DIV, namespace: 'https://example.test/c#' }]).join('\n'), /names the same division twice/);
  assert.match(messages([{ division: DIV, namespace: 'https://example.test/a#', extra: 1 }])[0], /must be an object with division and namespace/);
  assert.deepEqual(validateDeclarations([{ division: DIV }], opts).declarations, []);
});

test('a granted declaration file has schemaVersion 1 and only relationshipNames', () => {
  const ok = JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: 'https://example.test/a#' }] });
  assert.equal(declaredNamespace(parseDeclarationFile(ok, opts).declarations, DIV), 'https://example.test/a#');
  for (const bad of ['{', '[]', JSON.stringify({ schemaVersion: 2, relationshipNames: [] }), JSON.stringify({ schemaVersion: 1, relationshipNames: [], more: true })]) {
    assert.ok(parseDeclarationFile(bad, opts).problems.length > 0, bad);
  }
});
```

### 8.2 Add to `test/relationships-check.test.mjs`

```js
test('B6: registered declarations are checked against the core and other sources', () => {
  const sources = JSON.stringify({ sources: [
    { id: 'fixture/a', namespace: 'https://example.test/a#', relationshipNames: [{ division: NS, namespace: 'https://example.test/b#' }] },
    { id: 'fixture/b', namespace: 'https://example.test/b#' }] });
  const problems = checkRelationships({ readHead: reader(files({ 'sources.json': sources })) }).map(formatProblem);
  assert.deepEqual(problems, ["sources.json (fixture/a): relationshipNames 1: namespace must not be another source's namespace"]);
});

test('B6: granted sources in the catalog count as other sources', () => {
  const sources = JSON.stringify({ sources: [{ id: 'fixture/a', namespace: 'https://example.test/a#', relationshipNames: [{ division: NS, namespace: 'https://example.test/g#' }] }] });
  const catalog = JSON.stringify({ sources: [{ id: 'fixture/g', namespace: 'https://example.test/g#', origin: 'granted' }] });
  assert.equal(checkRelationships({ readHead: reader(files({ 'sources.json': sources, 'dist/catalog.json': catalog })) }).length, 1);
});
```

### 8.3 Code in `src/relationships.mjs`

- `validateDeclarations(value, { file, coreNamespace, otherNamespaces = [] })`:
  - when `value` is not an array: one problem, `relationshipNames` / `must be a list`;
  - for each item, labelled `relationshipNames <index + 1>`:
    - not a plain object, or having a key other than `division` and `namespace`: `must be an object with division and namespace`;
    - `division` fails `HTTP_IRI`: `division must be an HTTP IRI`;
    - `namespace` fails `HTTP_IRI`: `namespace must be an HTTP IRI`. Otherwise, when it equals `coreNamespace`: `namespace must not be the core namespace`; and when `otherNamespaces` includes it: `namespace must not be another source's namespace`;
    - a division already seen: `names the same division twice`.
  - Return `{ declarations: problems.length ? [] : items, problems }`.
- `parseDeclarationFile(text, options)` parses JSON. The result must be a plain object with exactly the keys `schemaVersion` (=== 1) and `relationshipNames`; otherwise one problem: `.division-relationships.json` / `file` / `must be {"schemaVersion": 1, "relationshipNames": [...]}`. Then it returns `validateDeclarations(value.relationshipNames, { ...options, file: DECLARATION_PATH })`.
- `declaredNamespace(declarations, divisionNamespace)` returns the namespace of the item whose `division` equals `divisionNamespace`, or null.
- In `checkRelationships`, after the lists:
  - parse `sources.json` (`{sources: []}` when absent) and `dist/catalog.json` (`sources ?? []`, or `[]` when absent);
  - for each `sources.json` entry with `relationshipNames !== undefined`, call `validateDeclarations(entry.relationshipNames, { file: \`sources.json (${entry.id})\`, coreNamespace: namespace, otherNamespaces })`. Here `otherNamespaces` is the namespaces of every `sources.json` entry and catalog source whose `id` differs;
  - push its problems.
- `src/sources.mjs` `loadSources` is **not** changed. It already ignores unknown fields, which is what keeps the build and the sync safe (ADR 0056).

Commit: `feat: validate relationship name declarations`

---

## Task 9: Snapshot declarations, impact input and packaging validation (B3, B5, B6, B22)

### 9.1 `test/impact-relationship-names.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { withPilotFixture } from './fixtures/c4/fixture-repos.mjs';
import { loadSnapshot } from '../src/c4/snapshot.mjs';
import { buildImpactInput, impactInputBytes } from '../src/c4/impact-input.mjs';

const DIV = 'https://example.test/division#';
const ALPHA_NS = 'https://alpha.example/#';
const keysOf = (input, id) => Object.keys(input.sources.find((s) => s.id === id));

function withDeclarations(f, { registered, granted }) {
  f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
  const manifest = JSON.parse(f.readDivision('sources.json'));
  manifest.sources = manifest.sources.filter((s) => s.id !== 'fixture/Beta')
    .map((s) => (s.id === 'fixture/Alpha' && registered !== undefined ? { ...s, relationshipNames: registered } : s));
  f.writeDivision('sources.json', JSON.stringify(manifest));
  const catalog = JSON.parse(f.readDivision('dist/catalog.json'));
  catalog.sources = catalog.sources.map((s) => (s.id === 'fixture/Beta' ? { ...s, origin: 'granted' } : s));
  f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
  if (granted !== undefined) {
    f.writeSource('fixture/Beta', '.division-relationships.json', granted);
    const commit = f.commitSource('fixture/Beta', 'declare');
    catalog.sources = catalog.sources.map((s) => (s.id === 'fixture/Beta' ? { ...s, commit } : s));
    f.writeDivision('dist/catalog.json', JSON.stringify(catalog));
  }
  return f.commitDivision('declarations');
}

test('without declarations the impact input bytes are unchanged', () => withPilotFixture((f) => {
  const before = impactInputBytes(buildImpactInput({ snapshot: loadSnapshot(f), registry: null }));
  f.writeDivision('division.json', JSON.stringify({ namespace: DIV, stewards: ['steward-one'] }));
  const catalogCommit = f.commitDivision('division only');
  const after = impactInputBytes(buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null }));
  assert.equal(after.toString().replace(/"catalogCommit":"[0-9a-f]+","catalogSha256":"[0-9a-f]+"/, ''), before.toString().replace(/"catalogCommit":"[0-9a-f]+","catalogSha256":"[0-9a-f]+"/, ''));
}));

test('a registered and a granted declaration reach the impact input in order (B6)', () => withPilotFixture((f) => {
  const catalogCommit = withDeclarations(f, {
    registered: [{ division: DIV, namespace: ALPHA_NS }],
    granted: JSON.stringify({ schemaVersion: 1, relationshipNames: [{ division: DIV, namespace: 'https://beta.example/#' }] }) });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Alpha').relationshipNamespace, ALPHA_NS);
  assert.equal(input.sources.find((s) => s.id === 'fixture/Beta').relationshipNamespace, 'https://beta.example/#');
  assert.deepEqual(keysOf(input, 'fixture/Alpha').filter((k) => ['commit', 'relationshipNamespace', 'graph'].includes(k)), ['commit', 'relationshipNamespace', 'graph']);
}));

test('an invalid granted file marks the source, and another division is ignored', () => withPilotFixture((f) => {
  const catalogCommit = withDeclarations(f, { registered: [{ division: 'https://other.test/#', namespace: ALPHA_NS }], granted: '{ not json' });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Beta').relationshipDeclaration, 'invalid');
  assert.ok(!('relationshipNamespace' in input.sources.find((s) => s.id === 'fixture/Alpha')));
  assert.ok(!('relationshipDeclaration' in input.sources.find((s) => s.id === 'fixture/Alpha')));
}));

test('an invalid registered declaration that reached main is marked, not fatal', () => withPilotFixture((f) => {
  const catalogCommit = withDeclarations(f, { registered: [{ division: DIV, namespace: DIV }] });
  const input = buildImpactInput({ snapshot: loadSnapshot({ ...f, catalogCommit }), registry: null });
  assert.equal(input.sources.find((s) => s.id === 'fixture/Alpha').relationshipDeclaration, 'invalid');
}));
```

### 9.2 Change `test/impact-master-list.test.mjs`

- Keep every existing case. It still passes, because `validateForPackaging` accepts IRI-only lists.
- Add:

```js
test('the test list is never packaged as the division list (B22)', () => withPilotFixture(f => {
  f.writeDivision('relationships/test-list.json', JSON.stringify(list));
  const catalogCommit = f.commitDivision('test list only');
  assert.equal(loadMasterList({ divisionRoot: f.divisionRoot, catalogCommit }), null);
}));

test('a full-format list with names and alternatives packages', () => withPilotFixture(f => {
  f.writeDivision('relationships/master-list.json', JSON.stringify({ schemaVersion: 1, relationships: [
    { name: 'contains', iri: 'https://example.test/division#contains', definition: 'Whole to part.', impact: 'subject-to-object', status: 'current', alternativeIris: ['https://ontology-kit.dev/schema#contains'] },
    { name: 'old', iri: 'https://example.test/division#old', definition: 'Retired example.', impact: 'none', status: 'retired', replacedBy: 'contains' }] }));
  const catalogCommit = f.commitDivision('full list');
  assert.equal(loadMasterList({ divisionRoot: f.divisionRoot, catalogCommit }).identity.status, 'listed');
}));
```

- Extend the invalid-list cases with `['bad name', { schemaVersion: 1, relationships: [{ iri: 'x', impact: 'none', name: '1bad' }] }]`.

### 9.3 Code

- **`src/c4/master-list.mjs`:** replace the hand-written checks with `validateForPackaging(raw)` from `../relationships.mjs`. Keep `MASTER_LIST_PATH`, the null return for a missing file, and the identity unchanged. Drop the local `IMPACTS`.
- **`src/c4/snapshot.mjs`:**
  - Read `division.json` at the catalog commit with `readAtCommit`. `divisionNamespace` is its `namespace`, or null when the file is missing or unparsable.
  - For each source, compute `relationshipNames`:
    - When `divisionNamespace` is null: `null`.
    - `otherNamespaces` is `catalog.sources.filter((s) => s.id !== id).map((s) => s.namespace).filter(Boolean)`. `coreNamespace` is `divisionNamespace`.
    - Registered source (`(source.origin ?? 'registered') !== 'granted'`): when `configEntry.relationshipNames === undefined`, the result is `null`. Otherwise run `validateDeclarations(configEntry.relationshipNames, …)`.
    - Granted source: `text = readAtCommit(checkout, source.commit, DECLARATION_PATH)`. When `text === null`, the result is `null`. Otherwise run `parseDeclarationFile(text, …)`.
    - On any problem the result is `{ invalid: true }`. Otherwise it is `{ namespace }` when `declaredNamespace(declarations, divisionNamespace)` is non-null, else `null`.
  - Store it on the source object: `{ id, commit, checkout, config, relationshipNames, graphState }`.
- **`src/c4/impact-input.mjs`:** destructure `relationshipNames`. Between the `evidenceSelectors` spread and `graph`, add:

```js
...(relationshipNames?.namespace ? { relationshipNamespace: relationshipNames.namespace } : {}),
...(relationshipNames?.invalid ? { relationshipDeclaration: 'invalid' } : {}),
```

- `src/workspace/bundle.mjs` and `src/c4/impact-bundle.mjs` need no change: they call `buildImpactInput` with the snapshot. They package only `MASTER_LIST_PATH` (B22).

Commit: `feat: package relationship name declarations for the impact engine`

---

## Task 10: .NET resolver and the in-memory trace (B5, B6)

### 10.1 `runtime/RuntimeKnowledge.Tests/Impact/ResolutionTests.cs`

```csharp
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

    private static byte[] Bytes(JsonObject list) => System.Text.Encoding.UTF8.GetBytes(list.ToJsonString());
}
```

`RuntimeKnowledge.Impact.csproj` already has `<InternalsVisibleTo Include="RuntimeKnowledge.Tests" />`, so the tests can call the `internal static MasterList ReadUnverified(byte[] bytes, IReadOnlyDictionary<string, string> namespaces, IEnumerable<string> invalid)` described in 10.2. It builds a list with a fixed identity of `{"status":"listed"}` and no digest check.

### 10.2 `Model/MasterList.cs`

```csharp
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
```

`MasterList` keeps `Path`, `Identity`, `Directions` (entry IRI → impact, as today) and `Impact(iri)`. It adds:

- private `Dictionary<string, RelationshipRule> _byIri`, filled from entry IRIs and then alternative IRIs (ordinal);
- `_byName` (name → rule, only for entries with a name);
- `_namespaces` (source id → namespace);
- `_invalid` (a `SortedSet<string>` with an ordinal comparer);
- `public RelationshipRule? Resolve(string sourceId, string relationshipIri)`:
  1. `_byIri` lookup;
  2. else, when `_namespaces` has the source, the IRI starts with that namespace (ordinal) and `_byName` has the exact remainder: that rule;
  3. else null;
- `public IEnumerable<KeyValuePair<string, RelationshipRule>> Rules => _byIri`, `public IEnumerable<KeyValuePair<string, string>> Names` (name → entry IRI), and `public IReadOnlyCollection<string> InvalidDeclarationSources => _invalid`;
- `Impact(iri)` returns `_byIri.TryGetValue(iri, out var r) ? r.Impact : null`. Keep `Directions` on entry IRIs only, so the legacy `direction` rows are unchanged;
- `ReadVerified(identity, bytes, namespaces, invalid)` checks the digest as today, then builds all of these through a private `Build(identity, bytes, namespaces, invalid)`. `internal static ReadUnverified(bytes, namespaces, invalid)` calls `Build(new JsonObject { ["status"] = "listed" }, bytes, namespaces, invalid)`. An entry without `status` counts as current, and an entry without `name` gets `""` and no `_byName` entry. The existing two-argument `ReadVerified(identity, bytes)` stays and passes empty collections, so `ImpactProjectionWriter` compiles unchanged until Task 11;
- `Read(input, bundle)` collects `namespaces` and `invalid` from `input["sources"]` (`relationshipNamespace` and `relationshipDeclaration == "invalid"`) and calls the four-argument `ReadVerified`.

In `ImpactModel.cs`, add `SourceModel.RelationshipNamespace` and `SourceModel.RelationshipDeclaration` (`string?`), read from the source object in the parse loop. Pass them through the constructor, after `schemaVersion`.

### 10.3 `Engine/Paths.cs`

- In the assertion loop, replace `model.MasterList.Impact(relationship)` with `var rule = model.MasterList.Resolve(source.Id, relationship);` and switch on `rule?.Impact`. The `case null`, `"none"`, `atLimit` and directional branches keep their bodies.
- In `ModelGaps`, when `model.MasterList != null`, yield for each source in `model.MasterList.InvalidDeclarationSources`:

```csharp
new JsonObject { ["code"] = "invalid-relationship-declaration", ["sourceId"] = sourceId,
    ["reason"] = "The source's relationship name declaration is invalid, so its relationship names are not resolved" }
```

Commit: `feat: resolve claim relationships through the master list`

---

## Task 11: Windowed trace and projection rows (B5, B6)

### 11.1 Add to `runtime/RuntimeKnowledge.Tests/Impact/WindowedTraceTests.cs`

```csharp
public static TheoryData<string> ResolutionCases => new() { "alternative", "declared", "undeclared", "invalid", "legacy" };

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
        _ => TestModels.MakeModel(masterList: new JsonObject { ["schemaVersion"] = 1, ["relationships"] = new JsonArray(new JsonObject { ["iri"] = K + "contains", ["impact"] = "both" }) }),
    };
    var pinned = Paths.Read(model, Start, 3);
    await using var reader = model.OpenReader();
    var current = await Paths.TraceAsync(reader, Start, 3, None);
    Assert.Equal(EcmaJson.File(pinned), EcmaJson.File(current));
}
```

### 11.2 Rows

- **`OfflineImpactSnapshotReader.Rows`:**
  - In the `source` row's anonymous object, add `source.RelationshipNamespace, source.RelationshipDeclaration` after `source.EvidenceSelectors`. Null values are omitted, as `Reason` already is.
  - After the `direction` rows, add:

```csharp
foreach (var (key, rule) in master.Rules)
    yield return new("relationship", "", key, () => rule.ToJson().ToJsonString());
foreach (var (name, iri) in master.Names)
    yield return new("relationship-name", "", name, () => JsonSerializer.Serialize(iri, Json));
```

- **`ImpactProjectionWriter`:**
  - In `ReadSource`, add `case "relationshipNamespace" or "relationshipDeclaration": metadata[member] = reader.Value(); break;`.
  - After the `direction` rows, append the same `relationship` and `relationship-name` rows from `rules.Rules` and `rules.Names`, with the same bodies.

  The two-argument `ReadVerified` is enough here, because rows do not need namespaces: those travel on `source` rows.

### 11.3 `Engine/Paths.Windowed.cs`

- Replace `DirectionAsync(string relationship)` with `ResolveAsync(string sourceId, string relationship)`, returning `RelationshipRule?`:
  1. Use a cache keyed `sourceId + "\u0000" + relationship`, with the same 128-entry and 512-character limits.
  2. Read the `relationship` row with `ItemKey: relationship`. If it is present, use `RelationshipRule.FromJson`.
  3. Otherwise read the legacy `direction` row. If it is present, use `new RelationshipRule(relationship, "", direction, false, null)`.
  4. Otherwise, when `_sources[sourceId]["relationshipNamespace"]` is a string `ns` and `relationship.StartsWith(ns, StringComparison.Ordinal)`, read the `relationship-name` row with `ItemKey: relationship[ns.Length..]`. If it is present, read the `relationship` row for that entry IRI.
  5. Otherwise return null.

  When `_master is null`, keep today's `"outgoing"` behaviour at the call sites.
- Each existing call `await DirectionAsync(x)` becomes `(await ResolveAsync(current.SourceId, x))?.Impact`. The `_master is null` short-circuit stays before it.
- Model gaps: after the `registry-gap` rows, when `_master is not null`, add one `invalid-relationship-declaration` gap for each source id in `_sources` whose body has `relationshipDeclaration == "invalid"`. Use ordinal order and the exact reason. This must sit at the same position as in `Paths.ModelGaps`.

Commit: `feat: resolve relationships in the windowed impact trace`

---

## Task 12: Catalog-unchanged regression and resolution documentation (B4)

### 12.1 `test/relationships-catalog-unchanged.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { cpSync, readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { join } from 'node:path';
import { createFixtureDivision } from './fixtures/onboarding/fixture-division.mjs';
import { runCli } from '../src/cli.mjs';

const distFiles = ['dist/catalog.json', 'dist/catalog.md', 'dist/combined.nq'];
const snapshot = (root) => distFiles.map((p) => readFileSync(join(root, p)));

test('B4: lists and declarations never change the generated catalog', async () => {
  const division = createFixtureDivision();
  division.addSource('fixture/a');
  division.register('fixture/a');
  await runCli(['build'], { root: division.root, grantProvider: null });
  const plain = snapshot(division.root);

  mkdirSync(join(division.root, 'relationships'), { recursive: true });
  cpSync('relationships/test-list.json', join(division.root, 'relationships/test-list.json'));
  writeFileSync(join(division.root, 'relationships/master-list.json'), '{"schemaVersion":1,"relationships":[]}\n');
  await runCli(['build'], { root: division.root, grantProvider: null });
  assert.deepEqual(snapshot(division.root), plain, 'lists');

  const manifestPath = join(division.root, 'sources.json');
  const manifest = JSON.parse(readFileSync(manifestPath, 'utf8'));
  manifest.sources[0].relationshipNames = 'not a list';
  writeFileSync(manifestPath, JSON.stringify(manifest));
  await runCli(['build'], { root: division.root, grantProvider: null });
  assert.deepEqual(snapshot(division.root), plain, 'malformed registered declaration (Review focus 3)');
});
```

If the fixture division needs a cleanup call, use the one its other tests use. The test list's IRIs are under this repository's namespace, not the fixture's: that does not matter here, because `build` does not run the relationships check.

### 12.2 `docs/relationships.md`

Add two sections:

- **`## Resolution`:** the three-way rule from the top of `02-behaviours.md`, its order (entry IRI, then an alternative IRI, then a declared name), that name matching is exact and case-sensitive, and that anything else is unlisted.
- **`## Declaring relationship names`:**
  - the shape `relationshipNames: [{ "division": "<division namespace>", "namespace": "<N>" }]`;
  - for a registered source, the field goes on its `sources.json` entry, reviewed by stewards;
  - for a granted source, `.division-relationships.json` with `{"schemaVersion": 1, "relationshipNames": [...]}` at the repository root, declared by the owner alone;
  - divisions on older copies of the template ignore that file;
  - an invalid declaration is ignored and reported as `invalid-relationship-declaration`.

Commit: `test: prove the catalog ignores relationship lists and declarations`

**I3 boundary:** run `npm test` and `dotnet test runtime/RuntimeKnowledge.Tests`, push, and check CI. Post the increment handoff naming I3 done, B3, B4, B5, B6 and B22, and I4 as next. Then stop.
