#!/usr/bin/env bash
# Activates the large landscape fixture in the local demo stack, runs the Graph Explorer
# measurements against it, then restores the standard fixture (GRAPH_REGRESSION_FIXTURE_ROOT). The local stack is
# throwaway, so the arrangement stage (Q1, Q9) may save and delete its temporary personal arrangement.
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"
tmp="${TMPDIR:-/tmp}"
state="${WORKSPACE_DEMO_DIR:-${tmp%/}/division-workspace-demo}"
standard="${GRAPH_REGRESSION_FIXTURE_ROOT:?Set GRAPH_REGRESSION_FIXTURE_ROOT to the retained standard fixture run root}"
seed="${GRAPH_LANDSCAPE_SEED:-17}"
set -a
# shellcheck disable=SC1091
source "$state/demo.env"
set +a
[[ "$COMPOSE_PROJECT_NAME" =~ ^workspace-demo-[a-f0-9]{10}$ ]]
large="$(mktemp -d)"
standard_digest="$(jq -er .manifestId "$standard/fixture-state.json")"
standard_bundle="$standard/$(jq -er .directory "$standard/fixture-state.json")/bundle"
restore() {
    status=$?
    trap - EXIT
    "$root/deploy/workspace/local/bootstrap.sh" "$standard_bundle" "$standard_digest" >/dev/null || status=1
    rm -rf "$large"
    exit "$status"
}
trap restore EXIT
docker compose --project-name "$COMPOSE_PROJECT_NAME" -f "$root/deploy/workspace/local/compose.yml" up --build -d --wait web
digest="$(node "$root/deploy/workspace/graph-regression/seed-large-graph-fixture.mjs" "$large/checkouts" "$large/bundle" --seed "$seed")"
jq -n --arg snapshot "$digest" --argjson seed "$seed" '{snapshot: $snapshot, seed: $seed}' > "$large/large-fixture.json"
WORKSPACE_ACTIVATE_ATTEMPTS=200 "$root/deploy/workspace/local/bootstrap.sh" "$large/bundle" "$digest"
export WORKSPACE_VERIFY_READER_USERNAME=workspace-reader WORKSPACE_VERIFY_READER_PASSWORD="$WORKSPACE_DEV_READER_PASSWORD"
mkdir -p "$standard/evidence"
node "$root/deploy/workspace/graph-regression/run.mjs" --local-origin "http://workspace.localhost:$WORKSPACE_PORT" \
    --fixture-root "$large" --snapshot "$digest" --evidence-dir "$standard/evidence" --local-ingress --measure --allow-fixture-writes "$@"
