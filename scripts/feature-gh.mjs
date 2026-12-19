// The only code in the lifecycle kit that talks to GitHub. Everything goes through the gh CLI
// (never an MCP server) so it runs the same in every agent and in Actions.
// Every call is `gh api` against a REST endpoint: the `gh issue` / `gh pr` porcelain uses GraphQL,
// which Claude Code cloud sessions block.

import { execFileSync } from "node:child_process";
import { PROJECT_REF_PATTERN, PROJECT_RULESET, parseParent, parseSubIssue } from "./feature-lib.mjs";

export const AUTH_HINT = "Check that gh is installed and authenticated: run gh auth status.";

/**
 * Runs the gh CLI and returns its standard output.
 * @param {string[]} args - Arguments passed to gh.
 * @param {Function} [exec] - Replacement for execFileSync, for tests.
 * @returns {string} The command's standard output.
 * @throws {Error} When gh exits non-zero, with its stderr and {@link AUTH_HINT}.
 */
export function runGh(args, exec = execFileSync) {
  try {
    return exec("gh", args, { encoding: "utf8", stdio: ["ignore", "pipe", "pipe"] });
  } catch (error) {
    const detail = (error.stderr?.toString() || error.message).trim();
    throw new Error(`gh ${args.slice(0, 2).join(" ")} failed: ${detail}. ${AUTH_HINT}`);
  }
}

const REPO = "repos/{owner}/{repo}";
const RERUN_PAUSE_MS = 10_000;
const RERUN_LIMIT_MS = 300_000;
const sleep = (ms) => Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
const labelNames = (labels) => (labels ?? []).map((l) => (typeof l === "string" ? l : l.name));
const lower = (value) => String(value).toLowerCase();
const escapeRegExp = (value) => value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
const refPath = (branch) => branch.split("/").map(encodeURIComponent).join("/");

/**
 * Tells whether a pull request body closes an issue in its own repository with a closing keyword.
 * @param {string} body - The pull request body.
 * @param {number} issueNumber - The issue number.
 * @param {string} [issueHtmlUrl] - The issue's web URL, which GitHub also accepts after a keyword.
 * @returns {boolean} True when the body contains a closing reference to the issue.
 */
export function closesIssue(body, issueNumber, issueHtmlUrl) {
  const targets = [`#${issueNumber}`, ...(issueHtmlUrl ? [escapeRegExp(issueHtmlUrl)] : [])];
  const pattern = new RegExp(`\\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\\s*:?\\s+(?:${targets.join("|")})(?![\\w/])`, "i");
  return pattern.test(body ?? "");
}

/**
 * Builds the GitHub adapter used by feature.mjs.
 * @param {Function} [runner] - Runs gh with an argument list and returns stdout; defaults to {@link runGh}.
 * @returns {object} The adapter's operations on issues, sub-issues and pull requests.
 */
export function makeGh(runner = runGh, { pause = sleep } = {}) {
  const json = (args) => JSON.parse(runner(["api", ...args]));
  const list = (path) => json([path, "--paginate", "--slurp"]).flat();
  const fields = (name, values) => values.flatMap((v) => ["-f", `${name}=${v}`]);

  function openIssues(label) {
    return list(`${REPO}/issues?labels=${encodeURIComponent(label)}&state=open&per_page=100`).filter((i) => !i.pull_request);
  }

  function viewIssue(number) {
    const issue = json([`${REPO}/issues/${number}`]);
    return { number: issue.number, title: issue.title, body: issue.body ?? "", state: lower(issue.state), labels: labelNames(issue.labels) };
  }

  function setState(number, state) {
    runner(["api", "-X", "PATCH", `${REPO}/issues/${number}`, "-f", `state=${state}`]);
  }

  return {
    createIssue({ title, body, labels = [], assignee }) {
      const login = assignee === "@me" ? runner(["api", "user", "--jq", ".login"]).trim() : assignee;
      const issue = json([
        "-X", "POST", `${REPO}/issues`, "-f", `title=${title}`, "-f", `body=${body}`,
        ...fields("labels[]", labels),
        ...(login ? fields("assignees[]", [login]) : []),
      ]);
      if (!Number.isInteger(issue.number)) throw new Error("could not read the new issue number from the GitHub response");
      return issue.number;
    },

    addSubIssue(parentNumber, childNumber) {
      // The sub-issues API takes the child's database id, not its number.
      const id = runner(["api", `${REPO}/issues/${childNumber}`, "--jq", ".id"]).trim();
      runner(["api", "-X", "POST", `${REPO}/issues/${parentNumber}/sub_issues`, "-F", `sub_issue_id=${id}`]);
    },

    listFeatures() {
      return openIssues("feature").map(({ number, title, body }) => ({ number, title, body: body ?? "" }));
    },

    listSideIssues(featureNumber) {
      const marker = `Side issue of #${featureNumber},`;
      return openIssues("side-issue")
        .filter((i) => (i.body ?? "").includes(marker))
        .map(({ number, title }) => ({ number, title }));
    },

    // REST has no closing-references field, so linked pull requests are found from cross-references in the
    // issue's timeline and kept when their body closes the issue, as `Closes #<sub-issue>` does.
    linkedPullRequests(issueNumber) {
      const issue = json([`${REPO}/issues/${issueNumber}`]);
      const seen = new Set();
      return list(`${REPO}/issues/${issueNumber}/timeline?per_page=100`)
        .filter((event) => event.event === "cross-referenced")
        .map((event) => event.source?.issue)
        .filter((pr) => pr?.pull_request && pr.repository_url === issue.repository_url)
        .filter((pr) => closesIssue(pr.body, issueNumber, issue.html_url))
        .filter((pr) => !seen.has(pr.number) && seen.add(pr.number))
        .map((pr) => ({ number: pr.number, state: pr.pull_request.merged_at ? "merged" : lower(pr.state) }));
    },

    viewIssue,

    viewPr(number) {
      const pr = json([`${REPO}/pulls/${number}`]);
      const files = list(`${REPO}/pulls/${number}/files?per_page=100`);
      return {
        body: pr.body ?? "",
        files: files.map((f) => f.filename),
        deleted: files.filter((f) => f.status === "removed").map((f) => f.filename),
        added: files.filter((f) => f.status === "added").map((f) => f.filename),
        // GitHub leaves patch out for a binary or very large diff.
        patches: Object.fromEntries(files.filter((f) => typeof f.patch === "string").map((f) => [f.filename, f.patch])),
        labels: labelNames(pr.labels),
        head: pr.head?.ref ?? "",
        headSha: pr.head?.sha ?? "",
        base: pr.base?.ref ?? "",
        defaultBranch: pr.base?.repo?.default_branch ?? "",
        merged: Boolean(pr.merged_at),
        mergedAt: pr.merged_at ?? null,
      };
    },

    mergedPullsInto(base) {
      return list(`${REPO}/pulls?state=closed&base=${encodeURIComponent(base)}&per_page=100`)
        .filter((pr) => pr.merged_at)
        .map((pr) => ({ number: pr.number, head: pr.head?.ref ?? "", body: pr.body ?? "", mergedAt: pr.merged_at }));
    },

    // Only a same-repository head counts, so a fork's branch of the same name is never taken for it.
    openPullFrom(head, base) {
      const pr = list(`${REPO}/pulls?state=open&base=${encodeURIComponent(base)}&per_page=100`).find(
        (p) => p.head?.ref === head && p.head?.repo?.full_name === p.base?.repo?.full_name,
      );
      return pr ? { number: pr.number, headSha: pr.head.sha } : null;
    },

    // A branch with no docs/adr folder answers 404, which means it has no ADRs.
    adrNames(ref) {
      try {
        return json([`${REPO}/contents/docs/adr?ref=${encodeURIComponent(ref)}`]).filter((f) => f.type === "file").map((f) => f.name);
      } catch (error) {
        if (/\b404\b|Not Found/.test(error.message)) return [];
        throw error;
      }
    },

    compare(base, head) {
      const result = json([`${REPO}/compare/${refPath(base)}...${refPath(head)}`]);
      return { ahead: result.ahead_by, behind: result.behind_by };
    },

    // Re-runs the newest feature-gate run for a commit, and returns its id, or null when there is none.
    // GitHub refuses to re-run a run that is still going, and a run that started before the event
    // may have read the old state, so it waits for that run to finish and then re-runs it.
    rerunGate(headSha) {
      let run;
      for (let waited = 0; ; waited += RERUN_PAUSE_MS) {
        [run] = json([`${REPO}/actions/workflows/feature-gate.yml/runs?head_sha=${headSha}&per_page=1`]).workflow_runs ?? [];
        if (!run) return null;
        if (run.status === "completed") {
          try {
            runner(["api", "-X", "POST", `${REPO}/actions/runs/${run.id}/rerun`]);
            return run.id;
          } catch (error) {
            if (!/already running/i.test(error.message)) throw error;
          }
        }
        if (waited >= RERUN_LIMIT_MS) break;
        pause(RERUN_PAUSE_MS);
      }
      throw new Error(`feature-gate run ${run.id} is still ${run.status} after ${RERUN_LIMIT_MS / 60_000} minutes; re-run it from the Actions tab once it finishes`);
    },

    commentBodies(number) {
      return list(`${REPO}/issues/${number}/comments?per_page=100`).map((c) => c.body ?? "");
    },

    // The gate runs on the base commit, so a PR's own files are read from GitHub at its head.
    readPrFile(path, sha) {
      const encoded = path.split("/").map(encodeURIComponent).join("/");
      return runner(["api", "-H", "Accept: application/vnd.github.raw", `${REPO}/contents/${encoded}?ref=${sha}`]);
    },

    loadFeature(number) {
      const parent = viewIssue(number);
      const marker = parseParent(parent.body);
      if (!marker) throw new Error(`#${number} is not a feature issue: its body has no feature marker`);
      if (marker.mode === "lite") return { number, slug: marker.slug, mode: "lite", body: parent.body, labels: parent.labels };
      const subIssues = list(`${REPO}/issues/${number}/sub_issues`).flatMap((issue) => {
        const sub = parseSubIssue(issue.body ?? "");
        return sub
          ? [{ phaseId: sub.phaseId, number: issue.number, state: lower(issue.state), labels: labelNames(issue.labels), body: issue.body ?? "" }]
          : [];
      });
      if (subIssues.length === 0) throw new Error(`feature #${number} has no readable sub-issues, so its gates cannot be evaluated`);
      return {
        number,
        slug: marker.slug,
        mode: "full",
        subIssues,
        ...(marker.base ? { base: marker.base, closed: parent.state === "closed" } : {}),
      };
    },

    defaultBranch() {
      return runner(["api", REPO, "--jq", ".default_branch"]).trim();
    },

    // matching-refs is a prefix match, so the exact ref is looked for in what it returns.
    branchExists(branch) {
      return json([`${REPO}/git/matching-refs/heads/${refPath(branch)}`]).some((r) => r.ref === `refs/heads/${branch}`);
    },

    createBranch(branch, from) {
      const sha = runner(["api", `${REPO}/git/ref/heads/${refPath(from)}`, "--jq", ".object.sha"]).trim();
      runner(["api", "-X", "POST", `${REPO}/git/refs`, "-f", `ref=refs/heads/${branch}`, "-f", `sha=${sha}`]);
    },

    // Where GitHub offers no rulesets the API refuses, and that refusal is the reason given (B34).
    projectRuleset() {
      let rulesets;
      try {
        rulesets = list(`${REPO}/rulesets?per_page=100`);
      } catch (error) {
        return { protected: false, reason: `GitHub refused to list rulesets: ${error.message}` };
      }
      const summary = rulesets.find((r) => r.name === PROJECT_RULESET);
      if (!summary) return { protected: false, reason: `there is no "${PROJECT_RULESET}" ruleset; run init-repo's settings step` };
      const ruleset = json([`${REPO}/rulesets/${summary.id}`]);
      if (ruleset.enforcement !== "active") return { protected: false, reason: `the "${PROJECT_RULESET}" ruleset is ${ruleset.enforcement}, not active` };
      if (!(ruleset.conditions?.ref_name?.include ?? []).includes(PROJECT_REF_PATTERN)) {
        return { protected: false, reason: `the "${PROJECT_RULESET}" ruleset does not cover ${PROJECT_REF_PATTERN}` };
      }
      return { protected: true };
    },

    comment(number, body) {
      runner(["api", "-X", "POST", `${REPO}/issues/${number}/comments`, "-f", `body=${body}`]);
    },
    reopen(number) {
      setState(number, "open");
    },
    close(number) {
      setState(number, "closed");
    },
    addLabels(number, labels) {
      runner(["api", "-X", "POST", `${REPO}/issues/${number}/labels`, ...fields("labels[]", labels)]);
    },
    // Only labels the issue carries are deleted, because the REST endpoint answers 404 for any other.
    removeLabels(number, labels) {
      const present = new Set(viewIssue(number).labels);
      for (const label of labels.filter((l) => present.has(l))) {
        runner(["api", "-X", "DELETE", `${REPO}/issues/${number}/labels/${encodeURIComponent(label)}`]);
      }
    },
    editBody(number, body) {
      runner(["api", "-X", "PATCH", `${REPO}/issues/${number}`, "-f", `body=${body}`]);
    },
  };
}
