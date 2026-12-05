# Large workspace responses through signed links — plan

**Date:** 2026-12-05
**Status:** Accepted direction. It resolves #234, #265 and #267. Feature [#373](https://github.com/jamiemitchellconsultants/division-ontology/issues/373) builds it through the persona workflow, so its product owner, analyst and architect phases can still change any decision recorded here.

## Problem

The deployed API Lambda can return at most 6 MiB. The workspace works around that limit in three places:

- **Impact traces.** A trace stops at 500 paths (B40 of generalise-impact-assessment). On the Q1 fixture one trace reaches 74 MB at depth 6.
- **Contribution reads.** These refuse with 422 `responseBudgetExceeded` above 5 MiB (`ContributionResponseBudget.MaxBytes`). `LambdaHosting.PostMarshallResponseFeature` checks the final envelope.
- **Responses with no limit.** Graph-only traversal pages have no size limit, and a single impact lead can exceed its page budget. #265 and #267 asked how either should behave. On AWS both fail.

Kestrel has no such limit, so on the Mac and home lab these responses succeed. On AWS they fail.

## Direction

A response that is too large is written to private object storage. The client receives a short-lived signed link to it instead of the body. The mechanism is the same on every deployment:

| | AWS | Mac (local) | Home lab |
| --- | --- | --- | --- |
| Object storage | New S3 payload bucket | Existing MinIO, new payload bucket | Existing MinIO, new payload bucket |
| Link | Signed link (see decision A1) | MinIO presigned URL, same origin through Caddy | MinIO presigned URL, same origin through the shared Caddy |
| Expiry | S3 lifecycle rule, 1 day | MinIO lifecycle rule, 1 day | MinIO lifecycle rule, 1 day |
| Spill threshold | 5 MiB | 5 MiB (tests lower it) | 5 MiB |

Every deployment spills at the same threshold. If Mac and home lab answered large responses inline while only AWS spilled, the reference path would run only on AWS, and AWS acceptance is deferred (#269, #115). Spilling everywhere means local tests and acceptance cover the same code that production runs.

## Contract

A spilled response is `200` with the header `Workspace-Payload: reference` and this body:

```json
{
  "payload": {
    "href": "<signed link>",
    "expiresAt": "2026-12-05T12:05:00Z",
    "bytes": 77594624,
    "sha256": "<hex>",
    "contentType": "application/json"
  }
}
```

- The object holds exactly the body the route would have returned inline. A spilled response and an inline response must give the same result.
- Small responses stay inline. Clients handle both shapes, decided by the header, never by where the API is hosted.
- An envelope is used rather than a `303` redirect. A browser keeps the `Authorization` header on a same-origin redirect, and S3 and MinIO refuse a presigned request that also carries an `Authorization` header. The envelope also documents cleanly in OpenAPI.
- The OpenAPI document describes the reference as an alternative `200` body on every route that can spill.

## Server

- **Spill middleware.** One ASP.NET Core middleware, placed before the routes, buffers the response body. If the body exceeds `Workspace:Payloads:SpillThresholdBytes`, the middleware stores it and writes the envelope in its place. It runs the same way under Kestrel and under the Lambda adapter. Buffering in a temporary file above a few MiB keeps Lambda memory flat.
- **Interface.** `IPayloadStore.PutAsync(stream, contentType) → PayloadReference` sits behind the middleware. It uploads the body with a random 128-bit object key that contains no user or route information. It then signs a GET link that lasts `Workspace:Payloads:LinkLifetime`, five minutes by default. AWS and MinIO provide the two implementations. Both use the AWS SDK S3 client, which `BundleObjects` already uses against MinIO.
- **Two endpoints for MinIO.** Uploads go to the internal endpoint (`http://minio:9000`). Links are signed against the public origin with path-style addressing, because the signature covers the host and the path. Signing makes no network call, so a second client configured with the public URL is enough.
- **Retired paths.** The `responseBudgetExceeded` replacement in `LambdaHosting` and the attachment trimming in `ContributionReadRoutes` become unnecessary once spilling is on. They stay until the analyst phase settles the behaviours, then go.
- **Settings.** All under `Workspace:Payloads`:
  - `Bucket`;
  - `Endpoint` and `PublicBaseUrl` (MinIO only);
  - `AccessKey` and `SecretKey` (MinIO only; AWS uses the Lambda role);
  - `SpillThresholdBytes`;
  - `LinkLifetime`.

  With no bucket configured, spilling is off and the responses behave as they do today.

## Client

- **Shared handler.** One handler in `RuntimeKnowledge.Web`, chained into `WorkspaceClient`, resolves a reference. Pages never see the envelope. The handler:
  - fetches the `href` with a separate `HttpClient` that has no `BaseAddressAuthorizationMessageHandler`, because a same-origin payload path would otherwise get the sign-in token attached;
  - checks `bytes` and `sha256`;
  - returns the body as if it had arrived inline.
- **Expired links.** If the link has expired (`403`), the handler retries the original API request once.
- **Command line.** `RuntimeKnowledge.Impact.Cli` reads bundles locally and does not call the API, so it needs no change. Other API consumers follow the OpenAPI document.

## AWS (`deploy/workspace/aws`)

- **Payload bucket.** `aws_s3_bucket.payloads` with:
  - public access block;
  - SSE-S3 encryption;
  - no versioning;
  - a lifecycle rule that expires objects and aborts incomplete multipart uploads after 1 day.
- **IAM.** The API Lambda role gets `s3:PutObject` on `payloads/*` and nothing on the bundles bucket.
- **Decision A1, for the architect.** How the browser reaches the bucket:
  1. **S3 presigned URL straight to the bucket.** One signer everywhere, the same code as MinIO. Needs bucket CORS allowing GET from the workspace origin only. The browser sees the bucket hostname.
  2. **CloudFront signed URL on a `/payloads/*` origin with OAC.** Same origin as the app, so no CORS. Needs a CloudFront key group, a signing key in Secrets Manager, and a second `IPayloadStore` signer.

  Lean towards option 1, because one signer keeps AWS and MinIO identical. Option 2 is the choice if the bucket hostname must stay hidden.
- **Terraform test.** Extend `tests/workspace.tftest.hcl` for the bucket, its lifecycle rule and the role policy. Add the bucket name to `outputs.tf`.

## MinIO: Mac (`deploy/workspace/local`) and home lab (`deploy/workspace/home-lab`)

- **Bucket and user.** `bucket-init` creates the payload bucket and its 1-day lifecycle rule through the S3 API (`PutLifecycleConfiguration`, which MinIO supports). It also creates an API service account that can only read and write that bucket. The API container gets `Workspace__Payloads__*` settings, and its access to MinIO stays separate from the publisher key.
- **Caddy route.** One route on each deployment, limited to GET and HEAD on the bucket's own path. Caddy keeps the original `Host` header by default, so the signature still matches.

  ```
  @payloads {
      path /<payload-bucket>/*
      method GET HEAD
  }
  handle @payloads {
      reverse_proxy minio:9000
  }
  ```

  Only that bucket's path is routed. Other buckets and MinIO's admin API stay unreachable.
- **Home lab.** The operator manages the shared Caddy and MinIO there, so the change goes into `deployment-contract.md` and `Caddyfile.fragment`:
  - provision the payload bucket and the API service account;
  - add the route;
  - attach MinIO to the ingress network under an alias such as `runtime-workspace-objects`. This deliberately changes the contract's rule that MinIO attaches only to the backend network. The architect records the change.

## Evidence text stays inside the signed-in workspace (B29)

A signed link works for anyone who holds it, so evidence text in a spilled response is protected by the link instead of by sign-in. The analyst amends B29 to accept this within these limits:

- only an authenticated, authorised request can produce a link;
- links last five minutes and point at one object per request, with a random key;
- objects are deleted within a day;
- no log line, problem response or OpenAPI example contains an `href`. Logs record the object key's hash, size and route;
- payload objects are `Cache-Control: private, no-store`, and CloudFront does not cache them.

## Decisions passed to the feature's phases

- **Product owner: the 500-path cap.** Lift it, raise it, or keep it for the browser and lift it for exports. A 74 MB trace can be delivered but not usefully drawn. Raising the cap also raises engine memory (see #241).
- **Analyst: behaviour changes.**
  - B40 (path cap), B11/U11 (contribution budget) and the leads page rule (B3): an oversized page spills instead of being refused or trimmed.
  - #265: graph-only traversal pages spill above the threshold, so they no longer return an unbounded inline `200`.
  - #267: a page holding a lead that is too large spills whole, so paging continues and no compact reference to the lead is needed.
  - New behaviours for the reference shape, link expiry and retry, and identical results inline or spilled.
- **Architect: ADRs.**
  - Decision A1 above.
  - The spill middleware and the `IPayloadStore` contract.
  - The home-lab network change.
  - Removing the `responseBudgetExceeded` replacement.

## Testing

- **Unit tests.** The middleware's threshold, envelope, checksum and pass-through below the threshold. The client handler's checksum failure, expiry retry, and that no `Authorization` header reaches a payload link.
- **MinIO integration** (local compose, threshold lowered to a few KiB). Every route that can spill gives identical results inline and spilled. The Caddy route refuses PUT, other buckets and the admin API. An expired link is refused.
- **AWS simulation.** Extend `AwsSimulationTests` with the AWS signer against MinIO, plus the Terraform test.
- **Browser acceptance.** `verify-impact-browser.mjs` and `verify-graph-explorer.mjs` run with spilling forced, and with the Q1 depth-6 trace if the cap is lifted.
- **Publication guard.** Unauthenticated responses, logs and the OpenAPI document contain no payload link and no cited text (Q7).

## Rollout

- Ship the client handler before the server spills. Both deploy together, and the SPA files are served `no-cache`, so one release is enough.
- Spilling is on only where `Workspace:Payloads:Bucket` is set, so each deployment is enabled when its bucket, user and route exist.
- AWS acceptance goes with the deferred AWS runs (#269, #115).

## Dependencies

- **#241 (chunk the impact working set)** is not covered. Spilling changes how bytes travel, not the memory used to build them. Raising the 500-path cap makes #241 more pressing: measure peak memory in the same build, or do #241 first.
- **#53 (backup and disaster recovery).** Payload objects are temporary and excluded from backup. The DR design should say so.
