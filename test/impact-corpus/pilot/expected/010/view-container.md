# C4 container view

Catalog commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
Registry commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
View digest: fcebf628a2798d7649a6fd04da1d457619713bf83e2986f68648df9b349d6094

```mermaid
flowchart LR
  subgraph boundary["https://beta.example/#system boundary"]
  end
```

Legend: dashed relationships are inferred and tentative; architect-inspected code is separately identified.

## Evidence

| Item | Assertion / basis | Repository | Commit | Source | Blob |
| --- | --- | --- | --- | --- | --- |

## Coverage

| Source | Scope | Status | Reason |
| --- | --- | --- | --- |
| fixture/Alpha | src/** | covered |  |
| fixture/Beta | src/** | covered |  |

## Gaps

| Code | Source | Scope | Reason |
| --- | --- | --- | --- |
| no-c4-mapping | fixture/Beta |  | Node has no C4 mapping; C4 views need a reviewed mapping |
