# Runtime knowledge workspace on the home lab

Division Ontology supplies the versioned API, worker, web, PostgreSQL and MinIO images and the Compose, Caddy and Keycloak templates in this release. LocalAI resolves the reviewed commit or release, chooses the deployment settings, creates the persistent volumes, manages the shared Caddy and Keycloak services and applies upgrades.

## Release inputs

- Set `WORKSPACE_API_IMAGE`, `WORKSPACE_WORKER_IMAGE`, `WORKSPACE_WEB_IMAGE`, `WORKSPACE_DB_IMAGE` and `WORKSPACE_MINIO_IMAGE` from one reviewed revision. The image workflow publishes each as `ghcr.io/<owner>/division-ontology-workspace-<component>:sha-<commit>`. Pin the resolved digests when installing. The Compose file consumes these images.
- Supply the HTTPS workspace host, the shared ingress network, the exact HTTPS Keycloak realm issuer, the public SPA client ID, the API audience and the Keycloak API client ID that owns the workspace roles. Render the realm template's four public placeholders, validate it and import into the shared Keycloak. Assign `ReadKnowledgeGraph` or `ManageKnowledgeGraph` to the intended users there. Set the Caddy fragment's host placeholder to the same HTTPS workspace hostname, then validate the shared configuration before reloading it.
- The realm template's public SPA client also allows `https://<host>/api/docs/oauth2-redirect.html`, the callback of the API docs UI at `/api/docs`. On a Keycloak realm managed outside the template, add that redirect URI to the SPA client. The API reads `Workspace__Docs__ClientId` from `WORKSPACE_SPA_CLIENT`. After deployment, run `deploy/workspace/verify-docs.sh https://<host> --expect-sign-in`.
- Provision a private MinIO bucket and a publisher service account that can read and put the `blobs/` and `manifests/` keys. Set the endpoint, bucket and publisher credentials. Root credentials are used by the private MinIO service for bootstrap. Keep every credential in LocalAI's secret store and inject it at deployment.
- Supply separate PostgreSQL connection strings for bootstrap, API, publisher and indexer, and the corresponding passwords for initial role provisioning. The Compose migration job applies migrations and provisions `workspace_api_user`, `workspace_publisher_user` and `workspace_indexer_user` before those services start. Keep these passwords stable during ordinary redeploys and coordinate any rotation across the affected services. PostgreSQL and MinIO attach only to the backend network.
- Set `WORKSPACE_EMBEDDING_ENDPOINT` to the private OpenAI-compatible `/v1/embeddings` endpoint, `WORKSPACE_EMBEDDING_MODEL` to the served Qwen3 Embedding 8B Q4 model name and `WORKSPACE_EMBEDDING_REVISION` to the immutable GGUF digest or equivalent version identifier. The endpoint must return 4,096 dimensions. Keep the provider reachable from the API and indexer and record the model and revision in deployment evidence.

## Storage and rollout

Create and supply the two external named volumes for PostgreSQL and MinIO. The PostgreSQL volume contains the contribution journal. MinIO retains the content-addressed bundles referenced by the journal. Keep both volumes across restarts, replay and release changes within a use case. On the home lab, assign the single workspace deployment to one use case at a time. Use the synthetic snapshot while it is assigned to acceptance. When the use case changes and its data can be discarded, reset both volumes together using the [runbook](../../../docs/features/runtime-knowledge-workspace/05-runbook.md). Import the next bundle through the publisher's `upload`, `stage` and `activate` commands after bootstrap. Wait for baseline indexing before activating.

For an upgrade to indexed impact reads, apply the additive migration and start the dual-format
publisher while the previous API and Web images still serve traffic. Stop new starts of the
previous publisher and wait for its current invocations to finish. Record the deployment and
candidate release, the previous publisher revision, the drain observation ID, `startsDisabled: true`,
`inFlight: 0` and the observation time as ISO 8601 `observedAt` in a JSON file. Run the check below
within 15 minutes of that observation, before replacing API and Web. It also refuses while any
publisher database session is active, so retry once current publisher work has finished:

```sh
node deploy/workspace/verify-replay.mjs impact-release DEPLOYMENT RELEASE SNAPSHOT DRAIN.json PROOF.json \
  compose --env-file /path/to/workspace.env -f deploy/workspace/home-lab/compose.yml
```

Use the candidate worker image for this command. It repairs missing formats, rebuilds at the live
journal head and verifies both impact digests. Keep the proof alongside the deployment release. If
the journal moves during the check, rerun against its new head before switching traffic. A first
installation with no active snapshot can migrate and start the dual-format publisher directly.
Keep the previous API and Web image digests for rollback against the same compatibility packages.

Run `verify-config.sh` with Docker Compose and jq for the local contract check. The live smoke uses the deployed host, controlled reader and manager identities, and a dedicated synthetic snapshot. Record the image revision, snapshot, indexing lag, exact search latency and results after restart. Acceptance checks that search works using the deployed embedding service.

Before applying Compose, run `bash deploy/workspace/home-lab/verify-config.sh --env-file /path/to/workspace.env` with the same environment overrides you will deploy. Leave `WORKSPACE_EVIDENCE_REPOSITORIES` unset or supply a JSON object whose values are HTTPS GitHub repository roots such as `{"fixture/ecommerce":"https://github.com/fixture/ecommerce"}`. Compose inserts this value into the web settings JSON. Malformed settings can prevent the SPA from starting, and an incorrect `Identity` block can break sign-in. The preflight checks the rendered map and verifies that the web identity matches the API settings.

For the browser smoke, place the expected synthetic snapshot digest in the `snapshot` file under a fresh `WORKSPACE_SCENARIO_DIR`. Provide `WORKSPACE_VERIFY_ORIGIN`, `WORKSPACE_VERIFY_MODEL_REVISION`, `WORKSPACE_VERIFY_APP_VERSION` and the controlled `WORKSPACE_VERIFY_MANAGER_USERNAME`, `WORKSPACE_VERIFY_MANAGER_PASSWORD`, `WORKSPACE_VERIFY_READER_USERNAME` and `WORKSPACE_VERIFY_READER_PASSWORD` in the runner environment. Run `deploy/workspace/verify.sh home-lab` while the deployment is assigned to acceptance, then repeat with `--check-persistence` after the operator restarts it. The runner checks the expected snapshot and synthetic entity before it writes.
