---
feature: 244
slug: bound-workspace-api-working-sets
phase: user
sources: [02-behaviours.md, 03-architecture.md]
---

# Workspace working-set runbook

## Deploy

Use a disposable Docker Compose workspace on the Mac for local walkthroughs. AWS acceptance is deferred to [#269](https://github.com/jamiemitchellconsultants/division-ontology/issues/269). When it resumes, use a dedicated AWS Lambda workspace, its PostgreSQL database and a separate baseline deployment. Record both release IDs, the origin and API function version in the evidence.

For a local workspace, use the merged release checkout, Node, Docker Desktop, jq and the SDK pinned in `runtime/global.json`. Allocate a free loopback port and fresh directories for demo state and evidence.

```bash
run_dir=$(mktemp -d) || exit 1
mkdir "$run_dir/evidence" || exit 1
export WORKSPACE_DEMO_DIR="$run_dir/demo"
export WORKSPACE_SCENARIO_DIR="$run_dir/evidence"
export WORKSPACE_PORT=18088
npm ci && node node_modules/playwright/cli.js install chromium && npm run demo:up
```

Open `http://workspace.localhost:18088`. Use `workspace-reader` for reads and `workspace-manager` for assessment writes. The demo generates their credentials in its private `demo.env`. Keep that file out of evidence and version control.

In the same terminal, select a walkthrough from B1 through B5. The demo startup wrote the active snapshot pin to the evidence directory.

```bash
(
  check=B1
  set -a
  . "$WORKSPACE_DEMO_DIR/demo.env" || exit 1
  set +a
  WORKSPACE_VERIFY_ORIGIN="http://workspace.localhost:$WORKSPACE_PORT" \
  WORKSPACE_VERIFY_READER_USERNAME=workspace-reader \
  WORKSPACE_VERIFY_READER_PASSWORD="$WORKSPACE_DEV_READER_PASSWORD" \
  WORKSPACE_VERIFY_MANAGER_USERNAME=workspace-manager \
  WORKSPACE_VERIFY_MANAGER_PASSWORD="$WORKSPACE_DEV_MANAGER_PASSWORD" \
    node deploy/workspace/verify-working-set-walkthrough.mjs "$check"
)
```

For AWS, package the reviewed release and provide the deployment and identity inputs in the [AWS workspace guide](../../../deploy/workspace/aws/simulation.md). Record the baseline package, fixture manifests, source and vector pins before the upgrade. Use the existing snapshot bundle, data and object storage for a compatibility upgrade rehearsal.

1. Apply the additive migrations, backfill contribution reads and verify the current revisions and digests.
2. Start the dual-format publisher. Stop new starts of the previous revision and observe its in-flight work draining. Record the deployment, releases, observation and time.
3. With the candidate worker, run `repair-models`, describe the live head with `describe-current`, rebuild with `replay --through POSITION` and run `verify-impact-release --generation GENERATION --expect-position POSITION --publisher-drain DRAIN.json`. Require matching live and replay digests at the same head. For Compose, the [release verifier](../../../deploy/workspace/home-lab/deployment-contract.md#storage-and-rollout) runs these operations together.
4. Deploy the API and Web as a pair. Check health readiness, reader access to `/api/session` and anonymous refusal with `deploy/workspace/verify.sh working-set-smoke`. Set `WORKSPACE_VERIFY_ORIGIN`, `WORKSPACE_VERIFY_APP_VERSION` and `WORKSPACE_VERIFY_RELEASE_FILE` from the running deployment and supply the access token interactively. Use `WORKSPACE_VERIFY_HEALTH_ORIGIN` if the health endpoint is exposed separately.

## Operate

- Use an acceptance-only dataset for snapshot switches, contribution edits and assessment saves. Record the original snapshot before testing and restore it afterwards.
- For Q1 and Q2, retain invocation IDs, execution-environment IDs, actual overlaps, peak memory and failures. Run the approved impact and contribution matrices at one and four concurrent requests.
- For Q3, measure the baseline PostgreSQL memory peak above idle and available headroom before loading the candidate. Publish the numeric budget and retain per-request timing and the matched query and result evidence. Record temporary I/O separately.
- For Q5, correlate each fixture request with the Lambda invocation's actual marshalled envelope measurement. Record expected and observed parity digests and collection or record progress. Keep evidence and access credentials in private locations.
- Use `node deploy/workspace/verify-working-set.mjs qualify-impact RUN.json BASELINE.json`, `compare-semantic BASELINE.json CANDIDATE.json` and `qualify-contributions RUN.json` with their respective files. The commands validate run records. Capture workloads and measurements before invoking them.

## Recover

- If readiness, parity or deployed acceptance fails after switching readers, restore the previous compatible API and Web images together and repeat the health, reader and snapshot checks. Keep the journal, object store and both impact formats.
- If a snapshot switch fails, reactivate the last known good manifest from the retained bundles and verify that new reads report its pinned ID. Reopen old cursors or drafts from the active snapshot.
- For projection recovery, follow the [workspace replay procedure](../runtime-knowledge-workspace/05-runbook.md#recover). Run the candidate repair before pausing writes. Require live and rebuilt state digests at the same head before cutover, then resume writes. Preserve the journals and immutable bundles.
- To retire a disposable Mac demo, set `WORKSPACE_DEMO_DIR` to that demo's state directory and use `npm run demo:down`.
