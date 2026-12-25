# Source graphs in the division repository

Each time the division is built, it collects every source's knowledge graph, with the lines the graph cites, into `dist/graphs.nq`. You can answer questions about any source, and across sources, from a clone of the division repository. You need no access to the sources.

## Where things are

| File | What it holds |
| --- | --- |
| `dist/graphs.nq` | Every collected graph and its cited lines, as N-Quads. |
| `dist/combined.nq` | The shared core, each source's ontology and the reviewed links, as N-Quads. |
| `dist/catalog.json`, `dist/catalog.md` | Every source with its commit, its state and the status of its graph. |

Load both `.nq` files into any SPARQL 1.1 tool. The queries below run as they are.

## Which graph a statement is in

The named graph says where a statement came from. `<source>` is the repository id with `/` written as `%2F`.

| Named graph | Statements |
| --- | --- |
| `urn:division-ontology:core` | The shared core. |
| `urn:division-ontology:links` | Reviewed links from a source's terms to shared terms. |
| `urn:division-ontology:source:<source>:<commit>` | The source's ontology, as the source wrote it. |
| `urn:division-ontology:source-graph:<source>:<commit>` | The source's knowledge graph, as the source wrote it. |
| `urn:division-ontology:cited:<source>:<commit>` | What the division added: cited lines and coverage. |

A source's ontology and graph always come from the same commit. A relative address in a graph file is resolved against the source's namespace, as it is in the source's ontology. A node's `denotes` is the source's own claim; only a reviewed link connects a source's term to a shared one.

## What the division adds

These terms are in the namespace `urn:division-ontology:term:`.

| Subject | Term | Value |
| --- | --- | --- |
| Evidence record | `citedText` | The cited lines, exactly as in the source file. |
| Evidence record | `coverageStatus` | `covered`, `unknown` or `excluded`: how the source marks the area the file is in. |
| Cited file | `path`, `blobId`, `lineCount` | The file's path, Git blob id and number of lines at the commit. |
| Cited file | `pageHeader` | For an exported page, its front matter with every line except its title and address left empty. |
| Binding evidence | `path`, `startLine`, `endLine`, `blobId`, `citedText` | Lines that a reviewed C4 binding cites. |
| Source | `evidenceSelectors`, `relationshipNames` | Configuration that workspace snapshots need. |

Only cited lines are collected, not whole files. The build checks each blob id and line range against the whole file before it takes the lines. The blob id identifies the source's file, so use it to match a surviving copy of that file.

When a new C4 binding cites lines in a source, the next sync collects them. Until then a snapshot reports the binding as stale. A retired source cannot gain new lines, so add its bindings before you retire it.

The workspace is given a copy of each cited file with the uncited lines left empty. That copy is not the source file and does not match its blob id.

## Graph status

| Status | Reason | Meaning |
| --- | --- | --- |
| `available` | | The graph was collected. |
| `unavailable` | `graph-not-enabled` | The source has no knowledge graph turned on. |
| `unavailable` | `graph-absent` | The graph is turned on, but its folder is empty or missing at this commit. |
| `unavailable` | `graph-not-collected` | The source was last published before graphs were collected and has not been read since. |
| `invalid` | `graph-invalid` | The graph failed validation, or has an address or language tag that other RDF tools would refuse. The detail says what is wrong and where. |

A missing or invalid graph never stops the source's ontology from being published. No older graph stands in for an invalid one. The next build after the graph is fixed collects it again.

A `stale` source is a granted source whose last import failed or whose access was removed. A `retired` source is one a steward has retired. Both keep their last published ontology, graph and cited lines.

## Retiring a source

Add the source's id to the `retired` list in `sources.json`, in a steward-reviewed pull request:

```json
{ "sources": [], "retired": ["owner/name"] }
```

Keep a registered source's own entry and its links file. From the next build, the source is not read, and everything last published from it stays. The source must have been published at least once. To bring it back, remove its id from the list.

Usage stays under its own consent. If you remove `publishUsage` from a retired source, or register a retired granted source without it, the source's usage records are withdrawn. They come back only when the source is un-retired and read again.

## Upgrading a division

Merge the template change, let one catalog sync run and merge, then publish a workspace snapshot from the commit it produces. Until then the running workspace keeps its current snapshot.

## Queries

The source names and labels are those of the linked test division. Replace them with your own.

### 1. What does a component communicate with, and what text supports each claim?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
PREFIX division: <urn:division-ontology:term:>
SELECT ?target ?path ?text WHERE {
  GRAPH ?graph {
    ?assertion kit:subject/rdfs:label "Checkout service" ; kit:relationship kit:communicates-with ;
      kit:object/rdfs:label ?target ; kit:evidence ?evidence .
    ?evidence kit:path ?path .
  }
  FILTER(STRSTARTS(STR(?graph), "urn:division-ontology:source-graph:fixture%2Fecommerce:"))
  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
  GRAPH ?cited { ?evidence division:citedText ?text }
} ORDER BY ?target
```

### 2. Which decisions are accepted, and what do they apply to?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
SELECT ?decision ?target WHERE {
  GRAPH ?graph {
    ?node kit:kind kit:decision ; kit:designStatus kit:accepted ; rdfs:label ?decision .
    ?assertion kit:subject ?node ; kit:relationship <https://example.test/architecture#applies-to> ;
      kit:object/rdfs:label ?target .
  }
  FILTER(STRSTARTS(STR(?graph), "urn:division-ontology:source-graph:fixture%2Fwarehouse:"))
} ORDER BY ?decision
```

### 3. Which claims are inferred, and on what evidence?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
PREFIX division: <urn:division-ontology:term:>
SELECT ?graph ?from ?to ?text WHERE {
  GRAPH ?graph {
    ?assertion kit:basis kit:inferred ; kit:subject/rdfs:label ?from ; kit:object/rdfs:label ?to ; kit:evidence ?evidence .
  }
  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
  GRAPH ?cited { ?evidence division:citedText ?text }
} ORDER BY ?graph ?from
```

### 4. Which areas does each source mark as unknown or excluded?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
SELECT ?graph ?area ?status WHERE {
  GRAPH ?graph { ?coverage kit:pathSelector ?area ; kit:status ?status }
  FILTER(?status IN (kit:unknown, kit:excluded))
} ORDER BY ?graph ?area
```

### 5. Which sources have something that denotes a shared term, or a term linked to it?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
PREFIX owl: <http://www.w3.org/2002/07/owl#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
SELECT ?graph ?node ?label WHERE {
  GRAPH <urn:division-ontology:core> { ?shared rdfs:label "BusinessOrder" }
  GRAPH ?graph { ?node kit:denotes ?term ; rdfs:label ?label }
  FILTER(?term = ?shared || EXISTS { GRAPH <urn:division-ontology:links> { ?term owl:equivalentClass|rdfs:subClassOf ?shared } })
} ORDER BY ?graph
```

### 6. What does each of those sources claim about those things, with the supporting text?

```sparql
PREFIX kit: <https://ontology-kit.dev/schema#>
PREFIX owl: <http://www.w3.org/2002/07/owl#>
PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
PREFIX division: <urn:division-ontology:term:>
SELECT DISTINCT ?graph ?assertion ?from ?relationship ?to ?text WHERE {
  GRAPH <urn:division-ontology:core> { ?shared rdfs:label "BusinessOrder" }
  GRAPH ?graph {
    ?node kit:denotes ?term .
    ?assertion kit:subject|kit:object ?node ; kit:subject/rdfs:label ?from ; kit:relationship ?relationship ;
      kit:object/rdfs:label ?to ; kit:evidence ?evidence .
  }
  FILTER(?term = ?shared || EXISTS { GRAPH <urn:division-ontology:links> { ?term owl:equivalentClass|rdfs:subClassOf ?shared } })
  BIND(IRI(REPLACE(STR(?graph), ":source-graph:", ":cited:")) AS ?cited)
  GRAPH ?cited { ?evidence division:citedText ?text }
} ORDER BY ?graph ?assertion
```
