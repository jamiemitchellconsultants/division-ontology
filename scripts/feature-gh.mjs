// The only code in the lifecycle kit that talks to GitHub. Everything goes through the gh CLI
// (never an MCP server) so it runs the same in every agent and in Actions.
// Every call is `gh api` against a REST endpoint: the `gh issue` / `gh pr` porcelain uses GraphQL,
// which Claude Code cloud sessions block.

import { execFileSync } from "node:child_process";
import { parseParent, parseSubIssue } from "./feature-lib.mjs";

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
const labelNames = (labels) => (labels ?? []).map((l) => (typeof l === "string" ? l : l.name));
const lower = (value) => String(value).toLowerCase();
const escapeRegExp = (value) => value.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");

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
export function makeGh(runner = runGh) {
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
        labels: labelNames(pr.labels),
        head: pr.head?.ref ?? "",
        headSha: pr.head?.sha ?? "",
      };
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
      return { number, slug: marker.slug, mode: "full", subIssues };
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
