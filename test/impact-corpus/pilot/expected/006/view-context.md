# C4 context view

Catalog commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
Registry commit: `d4f504885676dbf2882ab6967eb11aab4ac1a870`
View digest: 19fa8f3d04c2be441353680743c1407e7d92661dca153f8c814dd73d1459f261

```mermaid
flowchart LR
  subgraph boundary["https://alpha.example/#system boundary"]
    nfb7eb6c0de6ffb77["Alpha API"]
  end
  click nfb7eb6c0de6ffb77 "#evidence-fb7eb6c0de6ffb77"
```

Legend: dashed relationships are inferred and tentative; architect-inspected code is separately identified.

## Evidence

| Item | Assertion / basis | Repository | Commit | Source | Blob |
| --- | --- | --- | --- | --- | --- |
| <a id="evidence-fb7eb6c0de6ffb77"></a>Alpha API | https://alpha.example/#assertion | fixture/Alpha | 980b69eca326c7bc54d4c8e34aa067b6fd509409 | [src/app.ts:1-1](https://github.com/fixture/Alpha/blob/980b69eca326c7bc54d4c8e34aa067b6fd509409/src/app.ts#L1) | 129fbfa125de7a8b2b24c3dbc34ef5d0e0570747 |

## Coverage

| Source | Scope | Status | Reason |
| --- | --- | --- | --- |
| fixture/Alpha | src/** | covered |  |
| fixture/Beta | src/** | covered |  |

## Gaps

| Code | Source | Scope | Reason |
| --- | --- | --- | --- |
| None recorded | | | Coverage does not establish architectural completeness. |
