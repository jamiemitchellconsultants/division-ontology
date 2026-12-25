# C4 component view

Catalog commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
Registry commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
View digest: f9e92056d30b011498e77ae48a7aa4ee382963e3e4c7cb5644a3362beeb86538

```mermaid
flowchart LR
  subgraph boundary["https://alpha.example/#container boundary"]
    nb593fe97e1c097aa["API handler"]
  end
  click nb593fe97e1c097aa "#evidence-b593fe97e1c097aa"
```

Legend: dashed relationships are inferred and tentative; architect-inspected code is separately identified.

## Evidence

| Item | Assertion / basis | Repository | Commit | Source | Blob |
| --- | --- | --- | --- | --- | --- |
| <a id="evidence-b593fe97e1c097aa"></a>API handler | https://alpha.example/#contains2 | fixture/Alpha | 980b69eca326c7bc54d4c8e34aa067b6fd509409 | [src/app.ts:1-1](https://github.com/fixture/Alpha/blob/980b69eca326c7bc54d4c8e34aa067b6fd509409/src/app.ts#L1) | 129fbfa125de7a8b2b24c3dbc34ef5d0e0570747 |

## Coverage

| Source | Scope | Status | Reason |
| --- | --- | --- | --- |
| fixture/Alpha | src/** | covered |  |
| fixture/Beta | src/** | covered |  |

## Gaps

| Code | Source | Scope | Reason |
| --- | --- | --- | --- |
| None recorded | | | Coverage does not establish architectural completeness. |
