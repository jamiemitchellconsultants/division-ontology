---
date: 2026-12-10
slug: dev-build-i2-steward-review-route-for-the-relationship-master-list
title: "[Dev] Build I2: steward review route for the relationship master list"
summary: "- The merge policy now steward-governs `relationships/master-list.json` and `relationships/test-list.json`."
kind: product
status: accepted
sequence: 2026-12-10T12:45:25.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/406; merge commit 44ff118f2a6c6d58addd9f65257e6d51858b25b2"
---

## Context

I1 (#404) published the relationship lists and their validator. Suppliers propose relationships from forks, and a pull request's own code must never judge itself. The list also needs steward review before the automation setup is done.

## Decision

- The merge policy now steward-governs `relationships/master-list.json` and `relationships/test-list.json`.
- For any change to those lists or to `sources.json`, the trusted `pull_request_target` job fetches the head and base files as data through the contents API and runs the default branch's validator on them. Any problem blocks the merge, whatever the reviews say, and is listed in the step summary.
- CODEOWNERS gives `/relationships/` to the stewards.
- The pull request template gains a public-safe "Relationship proposal" section.
- `GOVERNANCE.md` and `docs/relationships.md` state the review rules and the proposal statuses: open is pending, merged is accepted, closed is rejected.

## Consequences

A fork cannot loosen the rules that judge it. List proposals need current steward approval both before and after the automation setup. Unreviewed proposals stay open with no reminder, as decided (U20).
