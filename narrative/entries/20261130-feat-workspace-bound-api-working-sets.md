---
date: 2026-11-30
slug: feat-workspace-bound-api-working-sets
title: "feat(workspace): bound API working sets"
summary: "Publish both impact formats through rollout, verify drain and replay evidence before switching the API and Web, and qualify the deployed working set with observed invocation memory and workload timing."
kind: product
status: accepted
sequence: 2026-11-30T12:20:16.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/264; merge commit a114f70738f74a6c5f890f84389f6235131d360e"
---

## Context

The workspace needs predictable memory for impact requests across large snapshots while preserving search, trace and assessment results and allowing rollback during the read-format change.

## Decision

Publish both impact formats through rollout, verify drain and replay evidence before switching the API and Web, and qualify the deployed working set with observed invocation memory and workload timing.

## Consequences

The API reads pinned indexed windows and retains compatibility packages for the previous reader. Local parity and simulation evidence supplement the separate named deployment qualification.

AI-Fingerprint: sha256:9b785429eb2d
