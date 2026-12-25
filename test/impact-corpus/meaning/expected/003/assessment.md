# Impact assessment: CR-21

Change how claims affect cases 

Assessor: Analyst A
Snapshot: 08983bb41a280980983b6e42584115f0788d8f04
Source fixture/claims: 5687e7eab469364f156583ae33ccb689a7bac135
Source fixture/ledger: 2720c5f8ed371a8de4ee62e2193834655f569cd0
Relationship master list: 08983bb41a280980983b6e42584115f0788d8f04 (sha256 649981f0d27e975b7c0d78aa09173d3685d6369b59e8507871815cc9c4d21b4d)
C4 registry: 08983bb41a280980983b6e42584115f0788d8f04 (mappings sha256 348327c19705e40b1fdb3036c5e5fc033cd278133cc7bbfbdac4961df2f5c2c9, bindings sha256 8b9f67aab692f50b53b67407fc6197303537b8018395e13071524d599d7c8724)
Assessment digest: f48fbebffea2ac15b057fb17b0e1edc3c41f0ac165dbf03721073648473fe2ab

## Confirmed leads
- fixture/claims: https://example.test/claims/graph#claim — Claim

## Not expected to be affected

## Likely impacts
- fixture/claims: https://example.test/claims/graph#case — Claims affect cases; paths d09de9d96d9c72e495fc83ae94730f25ba3f365ee3b4cf2c5e6c47e2eea2041d; evidence https://example.test/claims/graph#ev-page; views 

## Cited paths
- d09de9d96d9c72e495fc83ae94730f25ba3f365ee3b4cf2c5e6c47e2eea2041d
  1. fixture/claims: https://example.test/claims/graph#claim → fixture/claims: https://example.test/claims/graph#case via https://example.test/rel#affects (subject-to-object); assertion https://example.test/claims/graph#assert-0 at 5687e7eab469364f156583ae33ccb689a7bac135; evidence https://example.test/claims/graph#ev-page

## Evidence
- https://example.test/claims/graph#ev-page — selected-document in fixture/claims pages/claim-policy.md:5-8 at 5687e7eab469364f156583ae33ccb689a7bac135
  Page: Claim policy (https://confluence.example.test/pages/3001)
      A claim affects its case.
      Auditors review every claim.
      A claim relates to its archive record.
      Claims mention the archive and are archived by it.

## Unresolved gaps and questions

## Snapshot coverage gaps

## Gaps from cited path traces
- unlisted-relationship: The impact of this relationship is unknown: it is not in the relationship master list

## Evidence gaps
