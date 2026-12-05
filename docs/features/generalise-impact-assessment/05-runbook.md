---
feature: 198
slug: generalise-impact-assessment
phase: user
sources: [01-vision.md, 02-behaviours.md, 03-architecture.md]
---

# Impact assessment runbook

The deployed acceptance environment is the LocalAI home-lab workspace on `<home-lab-host>`, Compose project `runtime-knowledge-workspace`, while it is assigned to synthetic acceptance. The local environment is a disposable Docker Compose workspace on the Mac. The deployment contract, installer settings and shared recovery commands are in the [workspace runbook](../runtime-knowledge-workspace/05-runbook.md) and [home-lab deployment contract](../../../deploy/workspace/home-lab/deployment-contract.md).

## Deploy

Use a reviewed release that includes the impact assessment build and the worker command dispatch fix. Deploy the API, worker, web and database images from that release. The existing migration job applies `006_impact_models.sql` and `007_assessments.sql`. Use the existing object-store and database configuration. Readers need `ReadKnowledgeGraph`. Assign `ManageKnowledgeGraph` to assessors who save or edit assessments. Releases can roll out in the normal order because staging, activation and the publisher repair pass handle missing models. [Build PR #220](https://github.com/jamiemitchellconsultants/division-ontology/pull/220), [dispatch fix PR #240](https://github.com/jamiemitchellconsultants/division-ontology/pull/240), [ADR 0036](../../adr/0036-repair-missing-impact-models-on-import.md).

Build and publish a bundle with the current packager. Before staging, inspect the verified manifest for an `impactInput` file entry. A bundle can also contain `relationshipMasterList` when the catalog commit contains one. An older bundle can still be activated. Its impact routes return `impactUnavailable` until a bundle with impact input is activated.

### Local build

Install Node 20 or later, the SDK pinned in [`runtime/global.json`](../../../runtime/global.json), Docker Compose and jq. From the repository root, prepare the locked dependencies and browser:

```bash
npm ci && node node_modules/playwright/cli.js install chromium
```

Start a disposable demo with the Ecommerce, Warehouse and Accounting fixture. Save the directory printed by the demo because it holds the fixture sign-in credentials. Read those credentials locally and enter them at sign-in.

```bash
npm run demo:up
```

For an operator's health check, open the URL printed by the demo. Sign in as `workspace-reader`, choose **Impact**, search for `ecommerce`, and trace from a supported lead. At least one of the supported leads has paths. For formal acceptance, use the [automated acceptance run](05-acceptance.md#running-the-executable-checks), which creates its own disposable workspace.

### Home lab

Use the assigned synthetic workspace and the existing acceptance run directory on `<home-lab-host>`. In an elevated PowerShell 7 (`pwsh`) session, run the existing launcher from the checkout. It prompts for reader and manager passwords if they are absent from the environment. Choose the reviewed release using `-ReleaseRef` if the run needs to reproduce a specific version.

```powershell
& ./deploy/workspace/run-home-lab-acceptance.ps1 -RunRoot $RunRoot -WorkspaceRoot '<acceptance-root>\division-workspace'
```

The launcher verifies the deployment and active synthetic fixture before making test writes. A reused fixture without `impactInput` is rebuilt and the new manifest is recorded in `fixture-state.json`. Match `run.json` in the printed evidence directory to the intended application revision and snapshot. Check the browser and persistence results and retain the replay evidence. The browser check saves and revises a synthetic `CR-verify-*` assessment that stays in the acceptance journal. Use the [acceptance fixture table](05-acceptance.md#fixtures) to identify scenarios needing other snapshots on an isolated test deployment.

For the [supplemental fixture checks](05-acceptance.md#supplemental-home-lab-checks-for-review), add `-ImpactReferenceBundle $ReferenceBundle` to the launcher. Supply the directory containing the reference graph's manifests and blobs. The launcher verifies the existing reviewed deployment and synthetic fixture, runs the extra checks and restores the original snapshot. For a new acceptance staging directory, export the reference bundle to a new directory from a machine with the pinned .NET SDK:

```bash
dotnet run --project runtime/test-fixtures/ImpactReference -- /absolute/path/to/reference-bundle
```

### AWS

Use the existing Lambda packages and Terraform workspace. Keep the publisher EventBridge schedule enabled with or without `pending_manifest`. The idle repair pass uses one database query. Check the publisher logs and database connections after rollout. CloudFront serves the SPA for `/impact` and `/assessments` deep links. Verify both links from a fresh browser session. The synchronous API response limit is 6 MiB. [AWS deployment files](../../../deploy/workspace/aws), [large response follow-up #234](https://github.com/jamiemitchellconsultants/division-ontology/issues/234).

## Operate

Use `/health` and the API, publisher and indexer logs from the workspace runbook. Confirm the active manifest with `replay describe-current`, then sign in as a reader and run a search and trace against that snapshot. For a saved record, reopen its link and download its Markdown as a reader. This checks the read path for both impact models and stored assessments.

| Signal | Meaning and action |
| --- | --- |
| `impactUnavailable` | Check the active digest and its manifest. If `impactInput` is absent, publish a current bundle. If present, use the repair command below and inspect the publisher logs. |
| `snapshotIndexPending` during activation | Check indexer readiness and retry activation after indexing catches up. |
| `no-relationship-master-list` | The pinned catalog has no master list. Traces follow assertions from subject to object and disclose that assumption. Check the catalog commit if you expected a list. |
| `snapshotChanged` on a draft or `snapshot-mismatch` on an edit | The active snapshot changed. Open a fresh draft on the active snapshot, or use **Start a new assessment from this one** from the earlier saved record. |
| `paths-truncated` | The trace reached the 500-path cap. Select fewer starts. Clients that choose a depth can reduce it. |
| Forbidden on save, edit or successor | Check the signed-in identity's `ManageKnowledgeGraph` role and sign in again after changing the membership. |

## Recover

On the home lab, initialise `$ComposeArgs` as in the [workspace runbook](../runtime-knowledge-workspace/05-runbook.md#operate) and run the publisher repair pass. The current worker checks all activated snapshots with `impactInput` and fills missing models. After it exits successfully, repeat the reader search. On AWS the scheduled publisher runs the same pass each minute.

```powershell
docker @ComposeArgs run --rm --no-deps -T publisher repair-models
```

For a bad snapshot, stage and activate the previous verified manifest using the [shared rollback procedure](../runtime-knowledge-workspace/05-runbook.md#recover). Confirm the resulting active digest. Check that the restored bundle carries `impactInput` if users need to trace new impacts against it.

For a bad application release, choose a previous reviewed release compatible with the installed database migrations and reinstall using the existing database and object-store volumes. Assessments are journal events. Keep both volumes and use guarded replay to compare live and rebuilt state at the same journal position before switching. Reopen and download the same saved assessment to check its content after recovery.
