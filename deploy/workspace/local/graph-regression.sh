#!/usr/bin/env bash
# Rebuilds the web image into the running local demo stack and runs the Graph Explorer
# browser regression suite against it. Extra arguments (for example --case E14) pass to run.mjs.
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"
tmp="${TMPDIR:-/tmp}"
state="${WORKSPACE_DEMO_DIR:-${tmp%/}/division-workspace-demo}"
fixture="${GRAPH_REGRESSION_FIXTURE_ROOT:?Set GRAPH_REGRESSION_FIXTURE_ROOT to the retained fixture run root}"
set -a
# shellcheck disable=SC1091
source "$state/demo.env"
set +a
[[ "$COMPOSE_PROJECT_NAME" =~ ^workspace-demo-[a-f0-9]{10}$ ]]
docker compose --project-name "$COMPOSE_PROJECT_NAME" -f "$root/deploy/workspace/local/compose.yml" up --build -d --wait web
export WORKSPACE_VERIFY_READER_USERNAME=workspace-reader WORKSPACE_VERIFY_READER_PASSWORD="$WORKSPACE_DEV_READER_PASSWORD"
export WORKSPACE_VERIFY_MANAGER_USERNAME=workspace-manager WORKSPACE_VERIFY_MANAGER_PASSWORD="$WORKSPACE_DEV_MANAGER_PASSWORD"
snapshot="$(jq -er .manifestId "$fixture/fixture-state.json")"
mkdir -p "$fixture/evidence"
exec node "$root/deploy/workspace/graph-regression/run.mjs" --local-origin "http://workspace.localhost:$WORKSPACE_PORT" \
    --fixture-root "$fixture" --snapshot "$snapshot" --evidence-dir "$fixture/evidence" --local-ingress "$@"
