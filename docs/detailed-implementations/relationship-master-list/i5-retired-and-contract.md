# I5. Retired relationships and the consumer contract: detailed implementation plan

**Inputs:**
- [Behaviours](../../features/relationship-master-list/02-behaviours.md). Delivered here: B20 and B27.
- ADR [0057](../../adr/0057-resolve-relationships-and-report-retired-ones-in-the-impact-engine.md).
- [Task overview](../../superpowers/plans/relationship-master-list/plan.md).

**Start:** I4 is done and its handoff is posted. Follow the same task routine as I1, and run `dotnet test runtime/RuntimeKnowledge.Tests` after Task 15.

---

## Task 15: The retired-relationship gap (B20)

### 15.1 Add to `runtime/RuntimeKnowledge.Tests/Impact/ResolutionTests.cs`

```csharp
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
```

### 15.2 Add `"retired"` to `WindowedTraceTests.ResolutionCases`

Map it to the model from `A_retired_relationship_is_followed_and_reported_once`. The parity assertion stays the same.

### 15.3 Code

- **`Paths.cs`:**
  - `Walk` gains `Retired: SortedDictionary<string, (HashSet<string> Assertions, SortedDictionary<string, (string, string)> Nodes, string? ReplacedBy)>`, using an ordinal comparer.
  - In the assertion loop, before the switch: `if (rule is { Retired: true })` add the assertion key and the current node, exactly as `Unlisted` does, keyed by `rule.Iri`.
  - Add `RetiredGaps(walk)`, which yields for each key in order:

```csharp
var gap = new JsonObject { ["code"] = "retired-relationship", ["relationship"] = iri };
if (replacedBy != null) gap["replacedBy"] = replacedBy;
gap["nodes"] = Nodes(nodes); gap["assertions"] = assertions.Count;
gap["reason"] = "This relationship is retired in the relationship master list; its impact direction is still followed";
```

  Use the same `Nodes` helper and node shape as the `unlisted-relationship` gap.
  - Change the insert to `walk.EvidenceGaps.Values.Concat(UnlistedGaps(walk)).Concat(RetiredGaps(walk)).Concat(TermGaps(walk))`.
- **`Paths.Windowed.cs`:**
  - In `CountDiagnosticsAsync`'s `ScanAsync`, after resolving the rule, when it is retired: `Fact(diagnostics, "retired-count", rule.Iri, current.SourceId, row.ItemKey)` and `Fact(diagnostics, "retired-node", rule.Iri, current.SourceId, current.NodeIri)`. Also record `rule.ReplacedBy` in a private `Dictionary<string, string?> _replacedBy`.
  - In the reducer switch, collect `retired-count` and `retired-node` like their `unlisted-` twins.
  - Right after the `unlisted-relationship` loop, emit the retired gaps in ordinal key order with the same field order as `Paths.cs`.

Commit: `feat: report retired relationships in impact traces`

---

## Task 16: Consumer contract complete (B27)

### 16.1 `docs/relationships.md`

Add `## For consumers` at the top, after the title, as a short checklist that links to the sections below it:

- finding and pinning the real list and the test list (Location);
- the format and its versions (Format and versions);
- the resolution rule and both declaration forms (Resolution; Declaring relationship names);
- what each status and impact direction means (Entries);
- how to submit and follow a proposal (Proposing a relationship).

End the section with: "This document is the contract. A division that moves its lists or changes these rules updates this document in the same pull request." Name no particular consuming tool.

Add a line to `README.md` that links `docs/relationships.md` as the relationship master list contract.

### 16.2 `test/relationships-contract-docs.test.mjs`

```js
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const doc = readFileSync('docs/relationships.md', 'utf8');

test('B27: the consumer contract covers every item', () => {
  for (const heading of ['## For consumers', '## Location', '## Format and versions', '## Entries', '## IRIs', '## Proposing a relationship', '## Resolution', '## Declaring relationship names']) {
    assert.ok(doc.includes(heading), heading);
  }
  for (const text of ['relationships/master-list.json', 'relationships/test-list.json', '.division-relationships.json', 'relationshipNames', 'retired', 'current',
    'updates this document in the same pull request']) assert.ok(doc.includes(text), text);
});

test('B27: the contract is written for consumers in general', () => {
  assert.ok(!doc.toLowerCase().includes(['confluence', 'ontology', 'import'].join('-')));
  assert.ok(readFileSync('README.md', 'utf8').includes('docs/relationships.md'));
});
```

Commit: `docs: complete the relationship list consumer contract`

**I5 boundary, end of build:** run `npm test` and `dotnet test runtime/RuntimeKnowledge.Tests`, push, check CI, and post the increment handoff naming I5 done, B20 and B27, and the build complete. Then the developer (Claude, through feature-dev) checks every task's commit and the tests, ticks the [Dev] Build criteria on #392, opens the build pull request closing #392, and hands off to the user role.
