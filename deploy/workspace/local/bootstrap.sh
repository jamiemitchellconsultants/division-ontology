#!/usr/bin/env bash
# Kept for existing runbooks; npm run workspace:publish is the cross-platform command.
set -euo pipefail
root="$(cd "$(dirname "$0")/../../.." && pwd)"
if [[ "$#" == 2 ]]; then
    exec node "$root/src/workspace/publish.mjs" --bundle "$1" --manifest "$2"
elif [[ "$#" == 0 ]]; then
    exec node "$root/src/workspace/publish.mjs"
fi
printf 'Usage: %s [bundle-directory manifest-digest]\n' "$0" >&2
exit 2
