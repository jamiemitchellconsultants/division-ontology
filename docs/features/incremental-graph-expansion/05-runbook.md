---
feature: 277
slug: incremental-graph-expansion
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Incremental graph expansion runbook

[User phase #283](https://github.com/jamiemitchellconsultants/division-ontology/issues/283) · [Acceptance walkthrough](05-acceptance.md)

## Deploy

Use a reviewed workspace release containing PRs #298 and #300. Record the full revision, web image digest, active snapshot, browser version, screen scale, and graph settings in the acceptance evidence. Local acceptance uses a disposable Mac Docker workspace. Deployed acceptance uses the Windows operator host `<home-lab-host>` and `https://division.tqaentry.com` when the home lab is assigned to synthetic acceptance.

### Mac local build

Install the locked dependencies with `npm ci` and Chromium with `node node_modules/playwright/cli.js install chromium`. From the repository root, set a fresh state directory, a free loopback port, and the path to the retained Order Fulfilment fixture that matches the committed false-click baseline.

```bash
export WORKSPACE_DEMO_DIR="$(mktemp -d)/demo"
export WORKSPACE_PORT=18877
export GRAPH_REGRESSION_FIXTURE_ROOT='<retained Order Fulfilment fixture root>'
npm run demo:up
(
    set -a
    source "$WORKSPACE_DEMO_DIR/demo.env"
    set +a
    fixture="$GRAPH_REGRESSION_FIXTURE_ROOT"
    directory="$(jq -er .directory "$fixture/fixture-state.json")"
    snapshot="$(jq -er .manifestId "$fixture/fixture-state.json")"
    bash deploy/workspace/local/bootstrap.sh "$fixture/$directory/bundle" "$snapshot"
)
```

Open `http://workspace.localhost:18877`. The demo generates the reader and manager credentials in its private `demo.env`. The runner loads them from that file.

### Home lab

Use the existing LocalAI workspace installer and the image set for the pinned release. Preserve the PostgreSQL and MinIO volumes. Publish and activate the retained synthetic fixture through the workspace publisher once the installation is assigned to acceptance. Keep the previous active bundle and image digests available for recovery. Use the [home-lab deployment contract](../../../deploy/workspace/home-lab/deployment-contract.md) and the [workspace publication commands](../runtime-knowledge-workspace/05-runbook.md#operate).

The reader needs `ReadKnowledgeGraph` and the separate fixture manager needs `ManageKnowledgeGraph`. Use the deployed revision in `<acceptance-root>\division-workspace\deployment-evidence.json` and the active synthetic snapshot as pins. The PowerShell runner prompts for missing credentials with masked input.

### Configuration and health

The public web settings are served at `/appsettings.json`. The `GraphExpansion` section accepts `LoadedNodeCap` (default 1,500) and `Concurrency` (default and maximum 4). When the operator needs different values, put the section in the rendered web settings that the deployment mounts, preserve its identity and API settings, and recreate the web service. Read the settings back from the workspace origin.

Check the workspace and authentication using the [workspace health checks](../runtime-knowledge-workspace/05-runbook.md#operate). Sign in as the fixture reader, verify **Active snapshot**, search for **Order processing**, open its graph and observe the status move from **Filling in the graph…** to a stop reason. The browser should serve the diagram and Cytoscape modules as JavaScript.

## Operate

On the Mac, run the browser regression, the reused false-click task set, and the large-fixture measurements in order against the same demo. The measurement script temporarily activates seed 17 and restores the retained Order Fulfilment bundle when it exits.

```bash
bash deploy/workspace/local/graph-regression.sh --allow-fixture-writes
bash deploy/workspace/local/graph-regression.sh --false-clicks
bash deploy/workspace/local/graph-measure.sh
bash deploy/workspace/database/test-db.sh run dotnet test runtime/RuntimeKnowledge.Tests/RuntimeKnowledge.Tests.csproj
```

On `<home-lab-host>`, run from a checkout containing the acceptance harness in [PR #302](https://github.com/jamiemitchellconsultants/division-ontology/pull/302), with Node dependencies and Chromium installed. Use the standard fixture first. `$Revision` is the installed application revision from `deployment-evidence.json`. The acceptance harness checkout can be newer than that revision.

```powershell
$FixtureRunRoot = '<retained Order Fulfilment fixture root>'
$Revision = '<installed 40-character revision>'
$Snapshot = '<active 64-character snapshot>'
& ./deploy/workspace/run-home-lab-graph-regression.ps1 `
    -FixtureRunRoot $FixtureRunRoot -ExpectedRevision $Revision -WorkspaceRoot '<acceptance-root>\division-workspace' -Snapshot $Snapshot -AllowFixtureWrites
```

For the read-only false-click comparison, use the same revision and standard fixture pins. On the operator host, `--local-ingress` sends the browser to local Caddy while preserving the HTTPS host.

```powershell
$WorkspaceRoot = '<acceptance-root>\division-workspace'
$Origin = 'https://division.tqaentry.com'
$EvidenceRoot = $FixtureRunRoot
$Reader = 'readknowledgegraph'
$Runner = 'deploy/workspace/graph-regression/run.mjs'
$Deployment = Join-Path $WorkspaceRoot 'deployment-evidence.json'
$secret = Read-Host "Keycloak password for $Reader" -AsSecureString
try {
    $env:WORKSPACE_VERIFY_READER_USERNAME = $Reader
    $env:WORKSPACE_VERIFY_READER_PASSWORD = [Net.NetworkCredential]::new('', $secret).Password
    node $Runner --deployment $Deployment --expected-revision $Revision --origin $Origin `
        --local-ingress --fixture-root $FixtureRunRoot --snapshot $Snapshot --evidence-dir $EvidenceRoot --false-clicks
    if ($LASTEXITCODE -ne 0) { throw "False-click comparison failed with exit code $LASTEXITCODE." }
} finally {
    Remove-Item Env:/WORKSPACE_VERIFY_READER_USERNAME, Env:/WORKSPACE_VERIFY_READER_PASSWORD -ErrorAction SilentlyContinue
    $secret.Dispose()
}
```

For the large-fixture run, generate the bundle with `seed-large-graph-fixture.mjs` and `--seed 17`. Put the bundle in the large fixture root under `bundle/` and write `large-fixture.json` in that root with `snapshot` set to the generated digest and `seed` set to 17. Activate that bundle. Run the same fragment with the large fixture root and digest as `$FixtureRunRoot` and `$Snapshot`, and replace `--false-clicks` with `--measure`. Keep the installed application revision pin and save both run reports in the evidence directory. Restore the standard snapshot and verify it afterwards.

Keep `run.json`, `expansion-report.json`, `false-clicks-wide.json`, and the relevant accessibility and label screenshots with the acceptance record. The runner records temporary graph writes in `records.jsonl` and removes the live records on completion. Inspect every unconfirmed cleanup ID in the workspace history before retrying.

## Recover

| Symptom | Action |
| --- | --- |
| **Some of the graph could not be loaded** | Choose **Retry** and confirm expansion resumes around the current focus. Use the neighbour list while diagnosing a diagram startup failure. |
| **Results have changed** | Choose **Reload** and confirm that the focus is reopened against the active snapshot. |
| The loaded-graph cap is reached | Inspect or follow a loaded node, use **Load more** for a single busy node, or start a fresh view by changing direction or reloading. |
| The deployed web build fails its health check | Reinstall the previous reviewed image set with the existing volumes after checking database compatibility. Verify sign-in, active snapshot and graph delivery. |
| A fixture run leaves the large snapshot active | Activate the previous standard bundle through the publisher and verify its digest in the workspace. |
| The local demo is finished | Run `npm run demo:down` with the same `WORKSPACE_DEMO_DIR` to remove its disposable services and data. Keep the retained evidence directory. |

For release and snapshot rollback, follow the [workspace recovery commands](../runtime-knowledge-workspace/05-runbook.md#recover).
