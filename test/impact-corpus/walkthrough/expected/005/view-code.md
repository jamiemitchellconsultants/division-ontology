# C4 code view

Catalog commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
Registry commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
View digest: b6000f05f228f48142ce08c52d963f35dce1cc4a8dacf34f1a3b9458da286a43

```mermaid
flowchart LR
  subgraph boundary["https://alpha.example/#component boundary"]
    n3c90a62097b91358["handle"]
    na8c48bc8da559d02["src/app.ts"]
  end
  click n3c90a62097b91358 "#evidence-3c90a62097b91358"
  click na8c48bc8da559d02 "#evidence-a8c48bc8da559d02"
```

Legend: dashed relationships are inferred and tentative; architect-inspected code is separately identified.

## Evidence

| Item | Assertion / basis | Repository | Commit | Source | Blob |
| --- | --- | --- | --- | --- | --- |
| <a id="evidence-3c90a62097b91358"></a>handle | https://alpha.example/#contains3 | fixture/Alpha | 980b69eca326c7bc54d4c8e34aa067b6fd509409 | [src/app.ts:1-1](https://github.com/fixture/Alpha/blob/980b69eca326c7bc54d4c8e34aa067b6fd509409/src/app.ts#L1) | 129fbfa125de7a8b2b24c3dbc34ef5d0e0570747 |
| <a id="evidence-a8c48bc8da559d02"></a>src/app.ts | architect-inspected | fixture/Alpha | 980b69eca326c7bc54d4c8e34aa067b6fd509409 | [src/app.ts:1-1](https://github.com/fixture/Alpha/blob/980b69eca326c7bc54d4c8e34aa067b6fd509409/src/app.ts#L1) | 129fbfa125de7a8b2b24c3dbc34ef5d0e0570747 |

## Coverage

| Source | Scope | Status | Reason |
| --- | --- | --- | --- |
| fixture/Alpha | src/** | covered |  |
| fixture/Beta | src/** | covered |  |

## Gaps

| Code | Source | Scope | Reason |
| --- | --- | --- | --- |
| None recorded | | | Coverage does not establish architectural completeness. |
