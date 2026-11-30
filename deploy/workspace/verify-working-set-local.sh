#!/usr/bin/env bash
set -uo pipefail
umask 077

root="$(cd "$(dirname "$0")/../.." && pwd)"
if [[ "$#" != 2 || ( "$1" != walkthrough && "$1" != executable ) ]]; then
    printf 'Usage: bash %s walkthrough|executable NEW_EVIDENCE_DIRECTORY\n' "$0" >&2
    exit 2
fi
mode="$1"
mkdir -- "$2" || exit 2
evidence="$(cd -- "$2" && pwd)" || exit 2
cd "$root" || exit 2

if [[ "$mode" == walkthrough ]]; then
    cases=(
        DetailAndContinuationReturnEveryAnnotationInIdOrder
        RankingPreservesExactEligibilityAndLimitsBeforeLoadingPayloads
        PublishedRelationshipDetailAndContinuationReturnEveryCodification
        GraphUsesOneBudgetAndAnIndependentCursorForADeferredOwner
        OversizedAnnotationResumesAtTheSamePartAndRetainsOneRevision
    )
else
    cases=(
        ImpactPerformanceTests
        ImpactQualificationFixtureTests
        LargeModelBaselineTests
        Preview_validates_returns_markdown_and_stores_nothing
        Preview_refuses_an_impact_not_in_a_cited_path
        A_manager_saves_and_another_reader_opens_the_same_content
        A_manager_edits_on_the_same_snapshot_and_history_shows_who_changed_it
        An_assessment_cannot_cite_a_path_from_a_start_after_the_trace_limit
        MaximumTraceListFreezesOnlyCitedPathsWithIdenticalBytes
        RankingPreservesExactEligibilityAndLimitsBeforeLoadingPayloads
        SemanticSearchFollowsCurrentAnnotationVersionAndAvailability
        ContributionPagingTests
        ContributionReadStoreTests
        ContributionRecordReadTests
        ContributionRecordViewTests
        ContributionResponseBudgetTests
        Every_impact_route_refuses_unauthenticated_calls
        Every_assessment_route_refuses_unauthenticated_calls
    )
fi

filter="FullyQualifiedName~${cases[0]}"
for check in "${cases[@]:1}"; do filter+="|FullyQualifiedName~$check"; done
{
    printf 'mode=%s\nenvironment=%s\n' "$mode" local
    printf 'revision=%s\nstarted=%s\n' "$(git rev-parse HEAD)" "$(date -u +%FT%TZ)"
    printf '%s\n' "${cases[@]}"
} >"$evidence/run.txt"

printf 'check\tstatus\tevidence\n' >"$evidence/checks.tsv"
failed=0
run() {
    local check="$1" log="$evidence/$1.log"
    shift
    if "$@" >"$log" 2>&1; then
        printf '%s\tpass\t%s\n' "$check" "$check.log" >>"$evidence/checks.tsv"
    else
        printf '%s\tfail\t%s\n' "$check" "$check.log" >>"$evidence/checks.tsv"
        printf 'FAIL %s. See %s\n' "$check" "$log" >&2
        failed=1
    fi
}

runtime_checks() {
    bash deploy/workspace/database/test-db.sh run dotnet test \
        runtime/RuntimeKnowledge.Tests/RuntimeKnowledge.Tests.csproj --nologo \
        --filter "$filter" --logger 'trx;LogFileName=runtime.trx' --results-directory "$evidence" || return 1

    local results selector
    results="$(grep '<UnitTestResult ' "$evidence/runtime.trx")" || return 1
    if grep -qv 'outcome="Passed"' <<<"$results"; then
        printf 'The runtime report contains an outcome other than Passed.\n' >&2
        return 1
    fi
    for selector in "${cases[@]}"; do
        if ! grep -Fq "$selector" <<<"$results"; then
            printf 'Missing runtime results for %s.\n' "$selector" >&2
            return 1
        fi
    done
}

run runtime runtime_checks
if [[ "$mode" == executable ]]; then
    run qualification-verifiers node --test test/workspace-working-set.test.mjs test/workspace-replay-acceptance.test.mjs
fi
exit "$failed"
