---
date: 2026-12-05
slug: docs-plan-large-workspace-responses-through-signed-links
title: "docs: plan large workspace responses through signed links"
summary: "A response above 5 MiB is written to a private bucket, and the client receives a five-minute signed link instead. The client handles this in one shared handler, so pages never see the difference."
kind: product
status: accepted
sequence: 2026-12-05T07:56:41.000Z
evidence: "https://github.com/jamiemitchellconsultants/division-ontology/pull/380; merge commit 7c79b17ff4df57cc0d427b4d90b85630f7d1dfe3"
---

## Context

The API Lambda can return at most 6 MiB. Because of that, impact traces stop at 500 paths, and contribution reads refuse above 5 MiB. Graph-only traversal pages (#265) and oversized impact leads (#267) have no limit at all and fail on AWS. Kestrel has no such limit, so the Mac and home lab already answer these responses in full. A fix used only on AWS would leave its code path untested until deployed AWS acceptance, and that acceptance is deferred (#269, #115).

## Decision

A response above 5 MiB is written to a private bucket, and the client receives a five-minute signed link instead. The client handles this in one shared handler, so pages never see the difference. The same spill middleware and threshold apply on every deployment:
- **AWS:** a new S3 payload bucket.
- **Mac and home lab:** the existing MinIO, reached on the same origin through a Caddy route limited to GET and HEAD.

Rejected:
- **AWS-only spilling.** The spill path would go untested before AWS acceptance.
- **A `303` redirect.** A same-origin redirect would carry the sign-in token to a presigned request, which S3 and MinIO refuse.

Three decisions pass to feature #373's phases:
- **Product owner:** whether to lift or keep the 500-path cap.
- **Analyst:** B29 amendments for evidence text behind a signed link.
- **Architect:** whether AWS uses S3 presigned links or CloudFront signed links.

## Consequences

- #265 and #267 are resolved by spilling instead of refusing or trimming. Their behaviour changes move to the analyst phase of #373.
- The home-lab deployment contract changes: MinIO joins the ingress network so Caddy can serve the payload bucket.
- Evidence text in a spilled response is protected by a short-lived link rather than by sign-in, which B29 must accept explicitly.
- Payload objects are temporary and excluded from backup (#53).
- Raising the path cap would increase engine memory, which makes #241 more pressing.

---

AI-Fingerprint: sha256:d0710687217d

🤖 Generated with [Claude Code](https://claude.com/claude-code)
