#!/usr/bin/env node
// Feature lifecycle command line. The persona skills and the feature-gate workflow call this,
// so the gate rules are the same in every agent and in CI. GitHub access is all in feature-gh.mjs.
//
// Usage: node scripts/feature.mjs <subcommand> [--option value ...]

import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { pathToFileURL } from "node:url";
import { makeGh } from "./feature-gh.mjs";
// pro
import { CONFIG_PATH, consultText, getEntry, notConsulted, parseConfig } from "./feature-catalog.mjs";
import { runCatalogCheck } from "./feature-catalog-contract.mjs";
import { makeCatalogIo, readSnapshot, saveSnapshot } from "./feature-catalog-fetch.mjs";
// /pro
import {
  FULL_ARTEFACTS,
  PHASES,
  adrNumberOf,
  checkAdr,
  checkFeatureArtefact,
  classifyPr,
  currentPhase,
  evaluateGate,
  getPhase,
  isAdrPath,
  isArtefactName,
  isDone,
  landingReasons,
  nextSkill,
  parseLiteSections,
  parseFrontmatter,
  parseParent,
  parseSubIssue,
  phaseIndex,
  projectBranchFor,
  renderParentBody,
  renderSubIssueBody,
  setParentBase,
  setParentMode,
  slugify,
  subIssueFor,
  tickItem,
  untickSection,
} from "./feature-lib.mjs";

class UsageError extends Error {}

const SLUG = /^[a-z0-9]+(-[a-z0-9]+)*$/;

const FLAGS = new Set(["lite", "project", "trunk"]);

function parseOptions(argv) {
  const opts = {};
  for (let i = 0; i < argv.length; i++) {
    const arg = argv[i];
    if (!arg.startsWith("--")) throw new UsageError(`unexpected argument "${arg}"`);
    const key = arg.slice(2);
    if (FLAGS.has(key)) {
      opts[key] = true;
      continue;
    }
    const value = argv[++i];
    if (value === undefined || value.startsWith("--")) throw new UsageError(`${arg} needs a value`);
    opts[key] = value;
  }
  return opts;
}

function need(opts, ...keys) {
  for (const key of keys) if (opts[key] === undefined) throw new UsageError(`--${key} is required`);
}

function issueNumber(opts, key) {
  const n = Number(opts[key]);
  if (!Number.isInteger(n) || n <= 0) throw new UsageError(`--${key} must be an issue or PR number`);
  return n;
}

function phaseOption(opts, key) {
  try {
    return getPhase(opts[key]).id;
  } catch (error) {
    throw new UsageError(error.message);
  }
}

function findSub(state, phaseId) {
  const sub = subIssueFor(state, phaseId);
  if (!sub) throw new Error(`feature #${state.number} has no sub-issue for ${getPhase(phaseId).title}`);
  return sub;
}

export const LIFECYCLE_CONFIG = ".pencils-down/lifecycle.json";
const STRATEGIES = ["trunk", "project"];

// The repository default init-repo records (B16); with no file the default is trunk (B15).
function repositoryStrategy(cwd) {
  const file = join(cwd, LIFECYCLE_CONFIG);
  if (!existsSync(file)) return "trunk";
  let config;
  try {
    config = JSON.parse(readFileSync(file, "utf8"));
  } catch (error) {
    throw new Error(`${LIFECYCLE_CONFIG} is not valid JSON: ${error.message}`);
  }
  const strategy = config.branchStrategy ?? "trunk";
  if (!STRATEGIES.includes(strategy)) throw new Error(`${LIFECYCLE_CONFIG} sets branchStrategy to "${strategy}"; expected trunk or project`);
  return strategy;
}

function chooseStrategy(opts, cwd) {
  if (opts.project && opts.trunk) throw new UsageError("pass --project or --trunk, not both");
  if (opts.project) return "project";
  if (opts.trunk || opts.lite) return "trunk";
  return repositoryStrategy(cwd);
}

const NOT_PROTECTED = "project branches cannot be protected here";

// Checks that a project branch can be made for slug, before anything is created (B2, B34).
function refuseProjectBranch(gh, slug, out, trunkHint) {
  const ruleset = gh.projectRuleset();
  if (!ruleset.protected) {
    out(`${NOT_PROTECTED}: ${ruleset.reason}.`);
    out(trunkHint);
    return true;
  }
  const branch = projectBranchFor(slug);
  if (gh.branchExists(branch)) {
    out(`branch ${branch} already exists; nothing created`);
    return true;
  }
  return false;
}

function start(opts, { gh, out, cwd }) {
  need(opts, "name");
  const slug = opts.slug ?? slugify(opts.name);
  if (!SLUG.test(slug)) throw new UsageError(`--slug must match ${SLUG} (lowercase words joined by single hyphens)`);
  const mode = opts.lite ? "lite" : "full";
  if (opts.lite && opts.project) {
    throw new UsageError("lite features run on trunk. Start it without --project; once promoted to full mode it can be moved to a project branch.");
  }
  const strategy = chooseStrategy(opts, cwd);
  const existing = gh.listFeatures().find((f) => parseParent(f.body)?.slug === slug);
  if (existing) {
    out(`feature "${slug}" already exists as #${existing.number}; nothing created`);
    return 1;
  }
  let base;
  if (strategy === "project") {
    if (refuseProjectBranch(gh, slug, out, "The feature can run on trunk instead: run start again with --trunk.")) return 1;
    base = projectBranchFor(slug);
    const from = gh.defaultBranch();
    gh.createBranch(base, from);
    out(`created branch ${base} from ${from}`);
  }
  const parent = gh.createIssue({
    title: `Feature: ${opts.name}`,
    body: renderParentBody({ name: opts.name, slug, mode, owner: opts.owner, base }),
    labels: ["feature"],
    assignee: opts.owner,
  });
  if (mode === "full") {
    const children = PHASES.map((p) =>
      gh.createIssue({ title: p.title, body: renderSubIssueBody({ phaseId: p.id, parentNumber: parent }), labels: [p.label], assignee: opts.owner }),
    );
    for (const child of children) gh.addSubIssue(parent, child);
  }
  const dir = join(cwd, "docs", "features", slug);
  mkdirSync(dir, { recursive: true });
  writeFileSync(join(dir, ".gitkeep"), "");
  out(`started feature #${parent} (${mode} mode) in docs/features/${slug}/`);
  if (base) out(`branch strategy: project; every phase pull request targets ${base}`);
  out(`next: run the ${nextSkill(PHASES[0].id)} skill`);
  return 0;
}

function status(opts, { gh, out }) {
  if (opts.feature === undefined) {
    const features = gh.listFeatures();
    if (features.length === 0) out("no open features");
    for (const f of features) {
      const marker = parseParent(f.body);
      out(`#${f.number} ${f.title} (${marker?.mode ?? "unknown"} mode${marker?.base ? `, ${marker.base}` : ""})`);
    }
    return 0;
  }
  const n = issueNumber(opts, "feature");
  const state = gh.loadFeature(n);
  out(`feature #${n} ${state.slug} (${state.mode} mode)`);
  if (state.base) out(`branch strategy: project, on ${state.base}`);
  if (state.base && state.closed) return reportClosedProject(state, gh, out);
  if (state.base) reportBehind(state, gh, out);
  for (const s of state.subIssues ?? []) {
    if (s.labels.includes("pushback")) out(`pushback: ${getPhase(s.phaseId).title} (#${s.number})`);
  }
  for (const side of gh.listSideIssues(n)) out(`side issue: #${side.number} ${side.title}`);
  const current = currentPhase(state);
  if (current === null) {
    out("all phases are done");
    if (state.base) reportLanding(state, gh, out);
    return 0;
  }
  const result = evaluateGate(state, current);
  out(`current phase: ${getPhase(current).title}`);
  const currentSub = subIssueFor(state, current);
  const linked = currentSub ? gh.linkedPullRequests(currentSub.number) : [];
  for (const pr of linked) out(`pull request: #${pr.number} (${pr.state})`);
  const waiting = linked.find((pr) => pr.state === "open");
  // B10: a merge into the project branch that the workflow did not record, for example from a fork.
  // A sub-issue reopened by pushback still links its earlier merged pull request, so it is skipped.
  const recoverable = state.base && currentSub && !currentSub.labels.includes("pushback");
  const unrecorded = recoverable ? linked.find((pr) => pr.state === "merged") : undefined;
  if (unrecorded) {
    out(`unrecorded merge: #${unrecorded.number} has merged, but ${getPhase(current).title} (#${currentSub.number}) is still open`);
    out(`next: record it with node scripts/feature.mjs record-merge --pr ${unrecorded.number}`);
    return 0;
  }
  if (waiting) out(`next: wait for review of #${waiting.number}, then merge it`);
  else out(result.open ? `next: run the ${nextSkill(current)} skill` : "next: the gate is closed, because:");
  for (const reason of result.reasons) out(`  - ${reason}`);
  return 0;
}

// B28: a project feature is done when its landing pull request has merged and closed the parent.
function reportClosedProject(state, gh, out) {
  const defaultBranch = gh.defaultBranch();
  const { ahead } = gh.compare(defaultBranch, state.base);
  if (ahead === 0) out(`landed: every commit on ${state.base} is on ${defaultBranch}, and the feature is done`);
  else out(`closed without landing: ${state.base} has ${ahead} commit${ahead === 1 ? "" : "s"} that ${defaultBranch} does not`);
  return 0;
}

// B38: how far the project branch is behind the default branch. Being behind fails nothing (B37).
function reportBehind(state, gh, out) {
  const defaultBranch = gh.defaultBranch();
  const { behind } = gh.compare(defaultBranch, state.base);
  out(behind === 0 ? `${state.base} is up to date with ${defaultBranch}` : `${state.base} is ${behind} commit${behind === 1 ? "" : "s"} behind ${defaultBranch}`);
}

function reportLanding(state, gh, out) {
  const defaultBranch = gh.defaultBranch();
  const landing = gh.openPullFrom(state.base, defaultBranch);
  if (landing) out(`next: landing pull request #${landing.number} is open; its feature-gate check says whether it can merge`);
  else out(`next: land the feature: ask the feature skill to open the landing pull request from ${state.base} into ${defaultBranch}`);
}

function gate(opts, { gh, out }) {
  need(opts, "feature", "phase");
  const phaseId = phaseOption(opts, "phase");
  const result = evaluateGate(gh.loadFeature(issueNumber(opts, "feature")), phaseId);
  out(`gate ${result.open ? "open" : "closed"}: ${getPhase(phaseId).title}`);
  for (const reason of result.reasons) out(`  - ${reason}`);
  return result.open ? 0 : 2;
}

function readBodyFile(opts, cwd) {
  need(opts, "body-file");
  return readFileSync(resolve(cwd, opts["body-file"]), "utf8");
}

function pushback(opts, { gh, out, cwd }) {
  need(opts, "feature", "from", "to");
  const from = phaseOption(opts, "from");
  const to = phaseOption(opts, "to");
  const acceptance = from === "user" && to === "user";
  if (!acceptance && phaseIndex(to) >= phaseIndex(from)) throw new UsageError("--to must be an earlier phase than --from");
  const body = readBodyFile(opts, cwd);
  const n = issueNumber(opts, "feature");
  const state = gh.loadFeature(n);
  if (acceptance) return reopenAcceptance(state, body, { gh, out });
  if (state.mode === "lite") {
    gh.editBody(n, untickSection(state.body, to));
    gh.comment(n, body);
  } else {
    const earlier = findSub(state, to);
    const current = findSub(state, from);
    gh.comment(earlier.number, body);
    gh.reopen(earlier.number);
    gh.addLabels(earlier.number, ["pushback"]);
    gh.comment(current.number, `Blocked by #${earlier.number} (pushback from ${getPhase(from).title}).`);
  }
  out(`pushback recorded against ${getPhase(to).title}.`);
  if (state.mode === "full") {
    out("The blocked pull request's feature-gate check does not re-run by itself: re-run it with gh run rerun or push to the branch, so it reflects the pushback.");
  }
  out(`Checkpoint reached: stop and take a break, then re-run ${nextSkill(to)} in amendment mode.`);
  return 0;
}

// A project feature's acceptance is reopened by pushback from the user phase to itself (0007).
function reopenAcceptance(state, body, { gh, out }) {
  if (!state.base) {
    throw new UsageError("--from user --to user reopens a project feature's acceptance only; otherwise --to must be an earlier phase than --from");
  }
  const user = findSub(state, "user");
  gh.comment(user.number, body);
  gh.reopen(user.number);
  gh.addLabels(user.number, ["pushback"]);
  out(`acceptance reopened on ${getPhase("user").title} (#${user.number}).`);
  out(`The landing check fails until a user-phase amendment merges into ${state.base}.`);
  out(`Checkpoint reached: stop and take a break, then re-run ${nextSkill("user")} in amendment mode.`);
  return 0;
}

function park(opts, { gh, out, cwd }) {
  need(opts, "feature", "title");
  const n = issueNumber(opts, "feature");
  const text = readBodyFile(opts, cwd);
  const current = currentPhase(gh.loadFeature(n));
  const during = current ? getPhase(current).title : "a completed feature";
  const issue = gh.createIssue({
    title: opts.title,
    body: `Side issue of #${n}, noticed during ${during}.\n\n${text}`,
    labels: ["side-issue"],
  });
  out(`parked as #${issue}. Back to ${during}.`);
  return 0;
}

function handoff(opts, { gh, out, cwd }) {
  need(opts, "feature");
  const n = issueNumber(opts, "feature");
  gh.comment(n, readBodyFile(opts, cwd));
  out(`handoff posted on #${n}.`);
  out("Checkpoint reached: stop here and take a break before the next role starts.");
  return 0;
}

function tick(opts, { gh, out }) {
  need(opts, "feature", "phase", "text");
  const phaseId = phaseOption(opts, "phase");
  const n = issueNumber(opts, "feature");
  const state = gh.loadFeature(n);
  const target = state.mode === "lite"
    ? { number: n, body: state.body, section: getPhase(phaseId).title }
    : { ...findSub(state, phaseId), section: null };
  const result = tickItem(target.body, opts.text, target.section);
  if (!result.found) throw new Error(`no exit criterion "${opts.text}" on ${getPhase(phaseId).title}`);
  gh.editBody(target.number, result.body);
  out(`ticked on #${target.number}: ${opts.text}`);
  return 0;
}

function clearPushback(opts, { gh, out }) {
  need(opts, "feature", "phase");
  const phaseId = phaseOption(opts, "phase");
  const state = gh.loadFeature(issueNumber(opts, "feature"));
  if (state.mode === "lite") {
    out("lite features carry no pushback label; nothing to clear");
    return 0;
  }
  const sub = findSub(state, phaseId);
  gh.removeLabels(sub.number, ["pushback"]);
  out(`pushback cleared on ${getPhase(phaseId).title} (#${sub.number})`);
  return 0;
}

function promote(opts, { gh, out }) {
  need(opts, "feature");
  const n = issueNumber(opts, "feature");
  const state = gh.loadFeature(n);
  if (state.mode !== "lite") throw new UsageError(`feature #${n} is already in full mode`);
  const sections = parseLiteSections(state.body);
  const children = PHASES.map((p) => {
    const items = sections[p.id];
    const done = items.length > 0 && items.every((i) => i.checked);
    const ticked = new Set(items.filter((i) => i.checked).map((i) => i.text));
    const number = gh.createIssue({
      title: p.title,
      body: renderSubIssueBody({ phaseId: p.id, parentNumber: n, mode: done ? "lite" : "full", ticked }),
      labels: [p.label],
    });
    return { number, done };
  });
  for (const child of children) gh.addSubIssue(n, child.number);
  for (const child of children.filter((c) => c.done)) gh.close(child.number);
  gh.editBody(n, setParentMode(state.body, "full"));
  out(`feature #${n} promoted to full mode. Regenerate docs/features/${state.slug}/feature.md as:`);
  for (const file of FULL_ARTEFACTS) out(`  - docs/features/${state.slug}/${file}`);
  return 0;
}

const RECORD_MARK = "<!-- feature-record-merge -->";

// GitHub closes issues only for merges into the default branch, so merges into a project branch
// are recorded here (0006). Only the branch's own feature's sub-issues are closed (B6, B17), and a
// second run changes nothing (Q2).
function recordMerge(opts, { gh, out }) {
  need(opts, "pr");
  const n = issueNumber(opts, "pr");
  const pr = gh.viewPr(n);
  if (!pr.merged) {
    out(`#${n} was closed without merging; nothing recorded`);
    return 0;
  }
  if (!pr.base.startsWith("project/")) {
    out(`#${n} merged into ${pr.base}, not a project branch; GitHub closes its issues itself`);
    return 0;
  }
  const feature = gh.listFeatures().find((f) => parseParent(f.body)?.base === pr.base);
  if (!feature) {
    out(`no open feature runs on ${pr.base}; nothing recorded`);
    return 0;
  }
  const ignored = [];
  for (const number of classifyPr(pr).closes) {
    const issue = gh.viewIssue(number);
    const sub = parseSubIssue(issue.body);
    if (sub?.parentNumber !== feature.number) {
      ignored.push(number);
      continue;
    }
    const title = getPhase(sub.phaseId).title;
    if (issue.state === "closed") {
      out(`#${number} (${title}) is already closed`);
      continue;
    }
    gh.close(number);
    gh.comment(number, `Closed by #${n}, merged into ${pr.base}.`);
    out(`closed #${number} (${title}): #${n} merged into ${pr.base}`);
  }
  if (ignored.length > 0) {
    const refs = ignored.map((i) => `#${i}`).join(", ");
    out(`ignored ${refs}: not a sub-issue of feature #${feature.number}`);
    if (!gh.commentBodies(n).some((body) => body.includes(RECORD_MARK))) {
      gh.comment(
        n,
        `${RECORD_MARK}\nThe merge into ${pr.base} did not close ${refs}: only sub-issues of feature #${feature.number}, which runs on ${pr.base}, are closed by a merge into it. Close ${ignored.length > 1 ? "them" : "it"} by hand if that was intended.`,
      );
    }
  }
  return 0;
}

// Re-runs the open landing pull request's feature-gate check, so it reflects a recorded merge or a
// pushback at once (B27, Q4). The project workflow calls it with --branch after a merge into a
// project branch, and with --issue when a sub-issue is reopened or gains or loses the pushback label.
function refreshLanding(opts, { gh, out }) {
  let base;
  if (opts.branch !== undefined) {
    base = opts.branch;
  } else if (opts.issue !== undefined) {
    const n = issueNumber(opts, "issue");
    const sub = parseSubIssue(gh.viewIssue(n).body);
    if (!sub?.parentNumber) {
      out(`#${n} is not a phase sub-issue; nothing to refresh`);
      return 0;
    }
    base = gh.loadFeature(sub.parentNumber).base;
    if (!base) {
      out(`feature #${sub.parentNumber} runs on trunk; nothing to refresh`);
      return 0;
    }
  } else {
    throw new UsageError("refresh-landing needs --branch or --issue");
  }
  if (!base.startsWith("project/")) {
    out(`${base} is not a project branch; nothing to refresh`);
    return 0;
  }
  const pr = gh.openPullFrom(base, gh.defaultBranch());
  if (!pr) {
    out(`no open landing pull request from ${base}; nothing to refresh`);
    return 0;
  }
  const id = gh.rerunGate(pr.headSha);
  out(id === null ? `landing pull request #${pr.number} has no feature-gate run yet; its first run will be current` : `re-ran feature-gate (run ${id}) on landing pull request #${pr.number}`);
  return 0;
}

// Moves a full-mode trunk feature onto a new project branch between phases (B18 to B21).
function move(opts, { gh, out }) {
  need(opts, "feature");
  const n = issueNumber(opts, "feature");
  const state = gh.loadFeature(n);
  if (state.mode === "lite") {
    out(`feature #${n} is in lite mode, and lite features run on trunk. Promote it first (node scripts/feature.mjs promote --feature ${n}), then move it.`);
    return 1;
  }
  if (state.base) {
    out(`feature #${n} already runs on ${state.base}, and a project feature does not move back to trunk. Land it, or abandon it by closing #${n}.`);
    return 1;
  }
  const done = PHASES.filter((p) => isDone(state, p.id));
  if (done.length === PHASES.length) {
    out(`every phase of feature #${n} is done; there is nothing left to move`);
    return 1;
  }
  for (const sub of state.subIssues) {
    const open = gh.linkedPullRequests(sub.number).find((pr) => pr.state === "open");
    if (open) {
      out(`#${open.number} is open for ${getPhase(sub.phaseId).title}. Merge or close it, then move the feature.`);
      return 1;
    }
  }
  if (refuseProjectBranch(gh, state.slug, out, `Feature #${n} can carry on running on trunk.`)) return 1;
  const base = projectBranchFor(state.slug);
  const from = gh.defaultBranch();
  gh.createBranch(base, from);
  gh.editBody(n, setParentBase(gh.viewIssue(n).body, base));
  out(`moved feature #${n} to ${base}, created from ${from}; every later phase pull request targets it`);
  if (done.length > 0) {
    out(`already on ${from}, and not part of the landing pull request: ${done.map((p) => p.title).join(", ")}`);
  }
  if (done.some((p) => p.id === "dev-build")) {
    out(`${getPhase("dev-build").title} is done, so the feature's code is already on ${from}.`);
  }
  return 0;
}

const BRANCH_PHASE = { design: "architect", plan: "dev-plan", build: "dev-build" };

function litePhaseFromBranch(head) {
  const m = (head ?? "").match(/^feature\/[^/]+\/(design|plan|build)$/);
  return m ? BRANCH_PHASE[m[1]] : null;
}

const OVERRIDDEN = "gate-override label present: the feature gate is not enforced. Give the reason in the Narrative sections.";

// A landing pull request comes from an open feature's project branch into the default branch.
function landingFeature(pr, gh) {
  const head = pr.head ?? "";
  if (!head.startsWith("project/") || pr.base !== pr.defaultBranch) return null;
  return gh.listFeatures().find((f) => parseParent(f.body)?.base === head) ?? null;
}

// Nothing lands while a phase is unfinished or in pushback, or after a change acceptance did not
// see, or with an ADR number the default branch already uses (B24, B25, B26, 0010).
function checkLanding(pr, feature, gh, out) {
  if (pr.labels.includes("gate-override")) {
    out(OVERRIDDEN);
    return 0;
  }
  const state = gh.loadFeature(feature.number);
  const reasons = landingReasons({
    state,
    merged: gh.mergedPullsInto(state.base),
    addedAdrs: (pr.added ?? []).filter(isAdrPath),
    defaultAdrNames: gh.adrNames(pr.defaultBranch),
    defaultBranch: pr.defaultBranch,
  });
  out(`landing feature #${state.number} from ${state.base}: ${reasons.length > 0 ? "not ready" : "ready"}`);
  for (const reason of reasons) out(`  - ${reason}`);
  return reasons.length > 0 ? 2 : 0;
}

// A project branch that no open feature runs on belongs to a landed or closed feature (B29).
function isLandedBranch(pr, gh) {
  const base = pr.base ?? "";
  return base.startsWith("project/") && !gh.listFeatures().some((f) => parseParent(f.body)?.base === base);
}

const SYNC_HEAD = /^feature\/([a-z0-9-]+)\/sync-/;

// A sync pull request brings the default branch into feature/<slug>/sync-* and then into project/<slug>.
function isSync(pr) {
  const m = (pr.head ?? "").match(SYNC_HEAD);
  return m !== null && pr.base === projectBranchFor(m[1]);
}

// A sync carries other features' artefacts and ADRs from the default branch, so it is not a phase
// pull request: only the frontmatter of what it brings is checked, each file against its own feature (B36).
function checkSync(pr, gh, out) {
  out(`sync pull request into ${pr.base}: not a phase pull request, so only frontmatter is checked`);
  const featureOfSlug = new Map(gh.listFeatures().flatMap((f) => {
    const marker = parseParent(f.body);
    return marker ? [[marker.slug, f.number]] : [];
  }));
  const reasons = [];
  const deleted = new Set(pr.deleted ?? []);
  for (const path of pr.files.filter((f) => !deleted.has(f))) {
    const m = path.match(FEATURE_FILE);
    if (m && featureOfSlug.has(m[1]) && isArtefactName(m[2])) {
      const feature = { number: featureOfSlug.get(m[1]), slug: m[1] };
      reasons.push(...checkFeatureArtefact({ path, text: gh.readPrFile(path, pr.headSha), feature }));
    } else if (isAdrPath(path)) {
      const text = gh.readPrFile(path, pr.headSha);
      const own = parseFrontmatter(text)?.fields?.feature;
      reasons.push(...checkAdr({ path, text, features: /^\d+$/.test(own ?? "") ? [own] : [] }));
    }
  }
  reportFrontmatter(reasons, out);
  return reasons.length > 0 ? 2 : 0;
}

function gatePr(opts, { gh, out }) {
  need(opts, "pr");
  const pr = gh.viewPr(issueNumber(opts, "pr"));
  const landing = landingFeature(pr, gh);
  if (landing) return checkLanding(pr, landing, gh, out);
  if (isLandedBranch(pr, gh)) {
    out(`${pr.base} takes no more work: its feature has landed or been closed. New work needs a new feature.`);
    return 2;
  }
  if (isSync(pr)) return checkSync(pr, gh, out);
  const { phasePr, slugs, closes, override } = classifyPr(pr);
  if (!phasePr) {
    out("not a phase PR: the feature gate does not apply");
    return 0;
  }
  if (override) {
    out(OVERRIDDEN);
    return 0;
  }
  // feature number → the phases the PR is for (null means "its current phase").
  const targets = new Map();
  const addTarget = (number, phaseId) => {
    if (!targets.has(number)) targets.set(number, new Set());
    targets.get(number).add(phaseId);
  };
  for (const number of closes) {
    const sub = parseSubIssue(gh.viewIssue(number).body);
    if (sub?.parentNumber) addTarget(sub.parentNumber, sub.phaseId);
  }
  const features = slugs.length > 0 ? gh.listFeatures() : [];
  const featureOfSlug = new Map();
  for (const slug of slugs) {
    const feature = features.find((f) => parseParent(f.body)?.slug === slug);
    if (!feature) {
      out(`no open feature for docs/features/${slug}/: skipped`);
      continue;
    }
    featureOfSlug.set(slug, feature.number);
    if (!targets.has(feature.number)) addTarget(feature.number, null);
  }
  let code = 0;
  for (const [number, phases] of targets) {
    const state = gh.loadFeature(number);
    // A phase pull request targets its feature's base: the project branch, or the default branch for trunk (B7).
    const expected = state.base ?? pr.defaultBranch;
    if (pr.base !== expected) {
      out(`feature #${number}: this pull request targets ${pr.base}, but the feature runs on ${expected}. Change its base to ${expected}.`);
      code = 2;
    }
    for (const phaseId of phases) {
      const phase = phaseId ?? (state.mode === "lite" ? litePhaseFromBranch(pr.head) : null) ?? currentPhase(state);
      if (phase === null) {
        out(`feature #${number}: all phases are done`);
        continue;
      }
      const result = evaluateGate(state, phase);
      out(`feature #${number}: gate ${result.open ? "open" : "closed"} for ${getPhase(phase).title}`);
      for (const reason of result.reasons) out(`  - ${reason}`);
      if (!result.open) code = 2;
    }
  }
  const reasons = prFrontmatterReasons(pr, featureOfSlug, [...targets.keys()], gh);
  reportFrontmatter(reasons, out);
  return reasons.length > 0 ? 2 : code;
}

const FEATURE_FILE = /^docs\/features\/([^/]+)\/([^/]+)$/;

function prFrontmatterReasons(pr, featureOfSlug, featureNumbers, gh) {
  const reasons = [];
  const deleted = new Set(pr.deleted ?? []);
  const files = pr.files.filter((f) => !deleted.has(f));
  const adrTexts = new Map(featureNumbers.length > 0 ? files.filter(isAdrPath).map((path) => [path, gh.readPrFile(path, pr.headSha)]) : []);
  const others = adrFieldsById(adrTexts);
  for (const path of files) {
    const m = path.match(FEATURE_FILE);
    if (m && featureOfSlug.has(m[1]) && isArtefactName(m[2])) {
      const feature = { number: featureOfSlug.get(m[1]), slug: m[1] };
      reasons.push(...checkFeatureArtefact({ path, text: gh.readPrFile(path, pr.headSha), feature }));
    } else if (adrTexts.has(path)) {
      const patch = pr.patches?.[path] ?? null;
      reasons.push(...checkAdr({ path, text: adrTexts.get(path), features: featureNumbers, others, patch }));
    }
  }
  return reasons;
}

function adrFieldsById(textsByPath) {
  const byId = new Map();
  for (const [path, text] of textsByPath) {
    const fields = parseFrontmatter(text)?.fields;
    if (fields) byId.set(adrNumberOf(path), fields);
  }
  return byId;
}

function reportFrontmatter(reasons, out) {
  if (reasons.length === 0) {
    out("frontmatter: ok");
    return;
  }
  out("frontmatter: problems found");
  for (const reason of reasons) out(`  - ${reason}`);
}

const ADR_LINK = /adr\/(\d{4}-[^)\s#/]+\.md)/g;

// Local twin of the gate-pr frontmatter check, so a persona can catch problems before pushing.
// It cannot know which ADRs a branch touched, so it checks those that name this feature or are
// linked from its artefacts.
function checkFrontmatter(opts, { gh, out, cwd }) {
  need(opts, "feature");
  const n = issueNumber(opts, "feature");
  const { slug } = gh.loadFeature(n);
  const reasons = [];
  const linked = new Set();
  const dir = join(cwd, "docs", "features", slug);
  for (const name of existsSync(dir) ? readdirSync(dir).filter(isArtefactName).sort() : []) {
    const text = readFileSync(join(dir, name), "utf8");
    for (const m of text.matchAll(ADR_LINK)) linked.add(m[1]);
    reasons.push(...checkFeatureArtefact({ path: `docs/features/${slug}/${name}`, text, feature: { number: n, slug } }));
  }
  const adrDir = join(cwd, "docs", "adr");
  const adrTexts = new Map(
    (existsSync(adrDir) ? readdirSync(adrDir).sort() : [])
      .map((name) => `docs/adr/${name}`)
      .filter(isAdrPath)
      .map((path) => [path, readFileSync(join(cwd, path), "utf8")]),
  );
  const others = adrFieldsById(adrTexts);
  for (const [path, text] of adrTexts) {
    if (linked.has(path.slice("docs/adr/".length)) || parseFrontmatter(text)?.fields?.feature === String(n)) {
      reasons.push(...checkAdr({ path, text, features: [n], others }));
    }
  }
  reportFrontmatter(reasons, out);
  return reasons.length > 0 ? 2 : 0;
}

// pro
const printJson = (out, value) => {
  out(JSON.stringify(value));
  return 0;
};

const isoDate = (date) => date.toISOString().slice(0, 10);

// Consults the repo's catalog once and prints the result as JSON. Every outcome exits 0: the
// consult is guidance, not a gate, so the skill reads `status`, not the exit code.
async function catalogConsult({ out, cwd, io }) {
  const configFile = join(cwd, CONFIG_PATH);
  if (!existsSync(configFile)) return printJson(out, notConsulted(`there is no ${CONFIG_PATH}`));
  const parsed = parseConfig(readFileSync(configFile, "utf8"));
  if (!parsed.ok) return printJson(out, notConsulted(`${CONFIG_PATH} is invalid: ${parsed.reason}`));
  const read = await readSnapshot(parsed.config, { cwd, io });
  if (!read.ok) return printJson(out, notConsulted(read.reason));
  const result = consultText(read.text, {
    config: parsed.config,
    ignoredKeys: parsed.ignoredKeys,
    today: isoDate(io.now()),
    releaseTag: read.releaseTag ?? null,
  });
  if (result.status !== "not-consulted") result.snapshotFile = saveSnapshot(read.text, result.catalog.revision, io);
  return printJson(out, result);
}

function catalogGet(opts, { out }) {
  need(opts, "id", "snapshot");
  if (!existsSync(opts.snapshot)) throw new UsageError(`no saved snapshot at ${opts.snapshot}; run catalog consult first`);
  const snapshot = JSON.parse(readFileSync(opts.snapshot, "utf8"));
  const entry = getEntry(snapshot, opts.id);
  if (!entry) return printJson(out, { status: "not-found", id: opts.id, revision: snapshot.revision });
  return printJson(out, { status: "found", revision: snapshot.revision, entry });
}

function catalog(opts, { out, cwd, io = makeCatalogIo() }) {
  if (opts.action === "consult") return catalogConsult({ out, cwd, io });
  if (opts.action === "get") return catalogGet(opts, { out });
  if (opts.action === "check") {
    need(opts, "file");
    return runCatalogCheck(resolve(cwd, opts.file), out);
  }
  throw new UsageError("catalog needs one of consult, get or check");
}
// /pro

const COMMANDS = {
  start,
  status,
  gate,
  "gate-pr": gatePr,
  "check-frontmatter": checkFrontmatter,
  pushback,
  park,
  handoff,
  tick,
  "clear-pushback": clearPushback,
  move,
  "record-merge": recordMerge,
  "refresh-landing": refreshLanding,
  promote,
  // pro
  catalog,
  // /pro
};

export const SUBCOMMANDS = Object.keys(COMMANDS);

export function main(argv, { gh, out = console.log, cwd = process.cwd(), io } = {}) {
  const [name, ...rest] = argv;
  const command = Object.hasOwn(COMMANDS, name ?? "") ? COMMANDS[name] : undefined;
  if (!command) {
    out(`usage: feature.mjs <${SUBCOMMANDS.join("|")}> [options]`);
    return 1;
  }
  const fail = (error) => {
    out(`feature ${name}: ${error.message}`);
    return 1;
  };
  try {
    let parse = () => parseOptions(rest);
    // pro
    if (name === "catalog") parse = () => ({ ...parseOptions(rest.slice(1)), action: rest[0] });
    // /pro
    const opts = parse();
    const result = command(opts, { gh, out, cwd, io });
    return result instanceof Promise ? result.catch(fail) : result;
  } catch (error) {
    return fail(error);
  }
}

if (process.argv[1] && import.meta.url === pathToFileURL(resolve(process.argv[1])).href) {
  Promise.resolve(main(process.argv.slice(2), { gh: makeGh() })).then((code) => {
    process.exitCode = code;
  });
}
