---
feature: 305
slug: rearrange-and-save-graph-layout
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Rearrange and save graph layout runbook

[Feature #305](https://github.com/jamiemitchellconsultants/division-ontology/issues/305) · [User Docs & acceptance #311](https://github.com/jamiemitchellconsultants/division-ontology/issues/311) · [Acceptance](05-acceptance.md) · [User guide](05-user-guide.md)

Arrangements ship in the existing workspace images. They add no service, secret, setting or browser library. The one deployment change is migration `010_arrangements.sql`, which adds the arrangement projections and the reader view marks. The other migrations apply it in the same way.

Acceptance uses two environments:

| Environment | Where | Sign-in | Fixture |
| --- | --- | --- | --- |
| Local build | Disposable Docker demo on the `<local-build-host>`, `http://workspace.localhost:18877` | Local Keycloak, `workspace-reader` and `workspace-manager` | Order Fulfilment standard fixture, plus the seed 17 large fixture for measurements |
| Deployed | Home lab on `<home-lab-host>`, `https://division.tqaentry.com` | Shared Keycloak on `<home-lab-host>`, `readknowledgegraph` and `manageknowledgegraph` | Same fixtures, published through the workspace publisher |

## Deploy

### Local build (`<local-build-host>`, bash)

Run from a checkout at the release revision. The demo generates its own passwords into `demo.env`, and the scripts read them from there.

```bash
DEMO_DIR="$HOME/division-305/demo"
FIXTURE_ROOT="$HOME/division-305/fixture"
PORT=18877

npm ci
node node_modules/playwright/cli.js install chromium
WORKSPACE_DEMO_DIR="$DEMO_DIR" WORKSPACE_PORT="$PORT" npm run demo:up
mkdir -p "$FIXTURE_ROOT/fixture"
manifest="$(node src/workspace/seed-fixture.mjs "$FIXTURE_ROOT/fixture/checkouts" "$FIXTURE_ROOT/fixture/bundle")"
printf '{"directory":"fixture","manifestId":"%s"}\n' "$manifest" > "$FIXTURE_ROOT/fixture-state.json"
( set -a; source "$DEMO_DIR/demo.env"; set +a
  bash deploy/workspace/local/bootstrap.sh "$FIXTURE_ROOT/fixture/bundle" "$manifest" )
```

Open `http://workspace.localhost:18877` and sign in as `workspace-reader` or `workspace-manager`.

### Home lab (`<home-lab-host>`, Administrator PowerShell)

Deploy `main` at or after `458adee`. First run **Publish workspace images** on `main` (`gh workflow run workspace-images.yml --ref main`) and wait for it to succeed. Then, in an interactive Administrator PowerShell 7 session on `<home-lab-host>`, pull that commit's images and run the host's redeploy script. Docker reaches its credential store only from an interactive session, not over SSH. The script records the running deployment as the rollback point. It then installs the commit through the staged-image installer, which runs the migration job (applying `010`), and keeps the standard Order Fulfilment snapshot active. The PostgreSQL and MinIO volumes are kept.

```powershell
$Commit = '<40-character main commit with published images>'
$Root = '<acceptance-root>\division-277-acceptance'
foreach ($Component in 'api', 'worker', 'web', 'db', 'minio') {
    docker pull "ghcr.io/jamiemitchellconsultants/division-ontology-workspace-${Component}:sha-$Commit"
    if ($LASTEXITCODE -ne 0) { throw "Pull of $Component failed." }
}
& "$Root\issue-305-redeploy.ps1" -Expected $Commit
```

The acceptance checkout is `<acceptance-root>\division-277-acceptance\src`. Move it to the harness revision with `git fetch https://github.com/jamiemitchellconsultants/division-ontology.git <branch>`, then `git checkout --detach FETCH_HEAD` and `npm ci`.

### Configuration and health

No new configuration. Check the deployment like any workspace release:

```powershell
$WorkspaceRoot = '<acceptance-root>\division-workspace'
$ComposeArgs = @('compose', '-p', 'runtime-knowledge-workspace',
    '-f', "$WorkspaceRoot\src\deploy\workspace\home-lab\compose.yml", '--env-file', "$WorkspaceRoot\workspace.env")
docker @ComposeArgs logs --tail 40 migrate
docker @ComposeArgs exec -T api curl -fsS http://127.0.0.1:8080/health
(Get-Content -LiteralPath "$WorkspaceRoot\deployment-evidence.json" -Raw | ConvertFrom-Json).commit
```

Expect the migrate log to list `010_arrangements.sql` once, the health check to return OK, and the commit to be the release revision. In the browser, sign in, open any entity's graph and expect the view picker to read **Automatic placement · 0 views**, then open **Arrangements** in the top navigation and expect the list page.

## Operate

### Everyday use

Readers save personal arrangements and managers save shared ones and mark defaults, all from the explorer. Nothing needs scheduling. Arrangements are kept until someone deletes them, and they follow the workspace's journal retention (#53).

### Acceptance runs

The browser regression in `deploy/workspace/graph-regression` runs the earlier explorer checks (B1–B15, E1–E19) and this feature's checks (L1–L30, Q5) in one run. Each arrangement case saves arrangements named `acceptance-<run>-…` and deletes them before it ends. The runner removes the temporary notes and relationships it adds. Q7 runs separately, with a restart between its two halves. The large-fixture measurements (Q1, Q3, Q4, Q8, Q9) run with `--measure`.

**`<local-build-host>`, bash.** Run the full regression, then Q7 with a restart, then the measurements:

```bash
DEMO_DIR="$HOME/division-305/demo"
FIXTURE_ROOT="$HOME/division-305/fixture"
export WORKSPACE_DEMO_DIR="$DEMO_DIR" GRAPH_REGRESSION_FIXTURE_ROOT="$FIXTURE_ROOT"

bash deploy/workspace/local/graph-regression.sh --allow-fixture-writes
bash deploy/workspace/local/graph-regression.sh --allow-fixture-writes --case Q7SAVE
( set -a; source "$DEMO_DIR/demo.env"; set +a
  docker compose --project-name "$COMPOSE_PROJECT_NAME" -f deploy/workspace/local/compose.yml restart db api web
  docker compose --project-name "$COMPOSE_PROJECT_NAME" -f deploy/workspace/local/compose.yml up -d --wait db api web )
bash deploy/workspace/local/graph-regression.sh --allow-fixture-writes --case Q7CHECK
GRAPH_LANDSCAPE_SEED=18 bash deploy/workspace/local/graph-measure.sh
GRAPH_LANDSCAPE_SEED=19 bash deploy/workspace/local/graph-measure.sh
bash deploy/workspace/local/graph-measure.sh
```

The two runs with seeds 18 and 19 leave two more large snapshots in the journal, so the seed 17 run measures save and reopen with several activated snapshots, as the build's handoff asked.

**`<home-lab-host>`, Administrator PowerShell.** `<acceptance-root>\division-277-acceptance\issue-305-acceptance.ps1` runs everything below in order after one masked prompt per fixture account, carries on past a failure, and prints a summary. The steps it runs are as follows. The wrapper prompts for each fixture account's password with masked input and keeps it only in the process environment.

```powershell
$FixtureRunRoot = '<acceptance-root>\division-277-acceptance'
$WorkspaceRoot = '<acceptance-root>\division-workspace'
$Revision = (Get-Content -LiteralPath "$WorkspaceRoot\deployment-evidence.json" -Raw | ConvertFrom-Json).commit
$Snapshot = (Get-Content -LiteralPath "$FixtureRunRoot\fixture-state.json" -Raw | ConvertFrom-Json).manifestId
& ./deploy/workspace/run-home-lab-graph-regression.ps1 -FixtureRunRoot $FixtureRunRoot -ExpectedRevision $Revision -WorkspaceRoot $WorkspaceRoot `
    -Snapshot $Snapshot -AllowFixtureWrites
& ./deploy/workspace/run-home-lab-graph-regression.ps1 -FixtureRunRoot $FixtureRunRoot -ExpectedRevision $Revision -WorkspaceRoot $WorkspaceRoot `
    -Snapshot $Snapshot -AllowFixtureWrites -Behaviour Q7SAVE
$ComposeArgs = @('compose', '-p', 'runtime-knowledge-workspace',
    '-f', "$WorkspaceRoot\src\deploy\workspace\home-lab\compose.yml", '--env-file', "$WorkspaceRoot\workspace.env")
docker @ComposeArgs restart db api web
docker @ComposeArgs up -d --wait db api web
& ./deploy/workspace/run-home-lab-graph-regression.ps1 -FixtureRunRoot $FixtureRunRoot -ExpectedRevision $Revision -WorkspaceRoot $WorkspaceRoot `
    -Snapshot $Snapshot -AllowFixtureWrites -Behaviour Q7CHECK
```

For the deployed measurements, run the next block in the same terminal. It activates the large fixtures with seeds 18, 19 and 17 in that order, measures against seed 17, then activates the standard fixture again.

```powershell
$LargeRoot = '<acceptance-root>\division-305-large'
$Origin = 'https://division.tqaentry.com'
$Reader = 'readknowledgegraph'

function Publish-Bundle([string] $Bundle, [string] $Digest) {
    docker @ComposeArgs run --rm --no-deps -T -v "${Bundle}:/bundle:ro" publisher upload /bundle
    if ($LASTEXITCODE -ne 0) { throw "Upload of $Digest failed." }
    docker @ComposeArgs run --rm --no-deps -T publisher stage $Digest
    if ($LASTEXITCODE -ne 0) { throw "Staging of $Digest failed." }
    for ($Attempt = 1; $Attempt -le 200; $Attempt++) {
        $Out = docker @ComposeArgs run --rm --no-deps -T publisher activate $Digest 2>&1
        if ($LASTEXITCODE -eq 0) { return }
        if ("$Out" -notmatch 'snapshotIndexPending') { throw "Activation of $Digest failed: $Out" }
        Start-Sleep -Seconds 3
    }
    throw "Activation of $Digest did not finish."
}

foreach ($Seed in 18, 19, 17) {
    $Root = Join-Path $LargeRoot "seed-$Seed"
    New-Item -ItemType Directory -Path $Root -Force | Out-Null
    $Digest = node deploy/workspace/graph-regression/seed-large-graph-fixture.mjs (Join-Path $Root 'checkouts') (Join-Path $Root 'bundle') --seed $Seed
    if ($LASTEXITCODE -ne 0 -or $Digest -notmatch '^[a-f0-9]{64}$') { throw "Seed $Seed fixture build failed." }
    @{ snapshot = $Digest; seed = $Seed } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Root 'large-fixture.json') -Encoding utf8
    Publish-Bundle (Join-Path $Root 'bundle') $Digest
}
$secret = Read-Host "Keycloak password for $Reader" -AsSecureString
try {
    $env:WORKSPACE_VERIFY_READER_USERNAME = $Reader
    $env:WORKSPACE_VERIFY_READER_PASSWORD = [Net.NetworkCredential]::new('', $secret).Password
    node deploy/workspace/graph-regression/run.mjs --deployment "$WorkspaceRoot\deployment-evidence.json" --expected-revision $Revision `
        --origin $Origin --local-ingress --fixture-root (Join-Path $LargeRoot 'seed-17') --snapshot $Digest `
        --evidence-dir $LargeRoot --measure --allow-fixture-writes
} finally {
    Remove-Item Env:/WORKSPACE_VERIFY_READER_USERNAME, Env:/WORKSPACE_VERIFY_READER_PASSWORD -ErrorAction SilentlyContinue
    $secret.Dispose()
    $Standard = Get-Content -LiteralPath "$FixtureRunRoot\fixture-state.json" -Raw | ConvertFrom-Json
    Publish-Bundle (Join-Path $FixtureRunRoot "$($Standard.directory)\bundle") $Standard.manifestId
    docker @ComposeArgs run --rm --no-deps -T replay describe-current
}
```

Expect `describe-current` to name the standard snapshot `$Snapshot` at the end.

Keep the printed evidence directories. `run.json` lists every result. `arrangement-fidelity-standard.json`, `accessibility-305.json` and `expansion-report.json` hold the fidelity, accessibility and measurement detail.

## Recover

| Symptom | Action |
| --- | --- |
| The migrate job fails on `010_arrangements.sql` | Leave the previous release serving. Read `docker @ComposeArgs logs migrate`, fix the cause and install again. The migration only adds tables and indexes. |
| A reader's save says the arrangement has changed since they opened it | Expected (B20). They choose **Open newer**, **Save as** or **Replace**. Nothing is lost. |
| A link says **This arrangement no longer exists.** | The arrangement was deleted, and deleting cannot be undone. The owner saves a new one and shares its link. |
| An arrangement says **This arrangement's focus is no longer available.** | Its focus entity left the active snapshot. Whoever may change it deletes it from the explorer, or waits for the entity to return, when it works again. |
| A shared default stops applying | Check that the default's focus is still available, and that no manager cleared it or saved it with another focus. A manager marks it again from the explorer. |
| The acceptance preflight reports arrangements already saved for the acceptance foci | An interrupted run left `acceptance-…` arrangements. Sign in as each fixture account, open **Arrangements**, search `acceptance-` and delete each one from the explorer, then run again. |
| A release must be rolled back | Install the previous reviewed image set with the existing volumes. Releases before `458adee` ignore the arrangement tables, so readers simply lose arrangements until the roll-forward. Once any arrangement has been saved, do not run a guarded replay on a release before `458adee`: it does not know the arrangement journal events and stops with an invalid-journal error. |
| A fixture run leaves the large snapshot active | Activate the standard bundle again through the publisher and check its digest with `replay describe-current`. |
| The local demo is finished | Run `WORKSPACE_DEMO_DIR="$DEMO_DIR" npm run demo:down` to remove its containers, volumes and images. Keep the evidence directory. |

For snapshot and release rollback in general, follow the [workspace recovery commands](../runtime-knowledge-workspace/05-runbook.md#recover).
