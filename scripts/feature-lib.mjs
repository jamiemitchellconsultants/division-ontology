// Pure model of the feature lifecycle: phases, exit criteria, checklists, issue markers, gates
// and pull-request classification. No I/O — feature-gh.mjs reads GitHub and feature.mjs wires
// the two together, so the same rules run in every agent and in CI.

export const PHASES = [
  { id: "po", persona: "po", title: "[PO] Vision", label: "phase:po" },
  { id: "analyst", persona: "analyst", title: "[Analyst] Behaviours", label: "phase:analyst" },
  { id: "architect", persona: "architect", title: "[Architect] Structure", label: "phase:architect" },
  { id: "dev-plan", persona: "dev", title: "[Dev] Plan", label: "phase:dev" },
  { id: "dev-build", persona: "dev", title: "[Dev] Build", label: "phase:dev" },
  { id: "user", persona: "user", title: "[User] Docs & acceptance", label: "phase:user" },
];

export const FULL_ARTEFACTS = [
  "01-vision.md",
  "02-behaviours.md",
  "03-architecture.md",
  "05-runbook.md",
  "05-user-guide.md",
  "05-acceptance.md",
];

const item = (text, lite) => ({ text, lite });

export const EXIT_CRITERIA = {
  po: [
    item("the problem is stated in user terms", true),
    item("the target users are named", true),
    item("outcomes and success measures are listed", false),
    item("scope and out-of-scope are explicit", true),
    item("research findings are summarised with sources", false),
  ],
  analyst: [
    item("every outcome is covered by at least one behaviour", false),
    item("each behaviour is a Given/When/Then scenario", true),
    item("no uncertainty is left unresolved (each one is either decided or explicitly deferred as out of scope)", true),
    item("new domain terms are added to the target repo's ontology", true),
  ],
  architect: [
    item("components are listed with their responsibilities", true),
    item("every behaviour is served by at least one component", false),
    item("deployment and runtime are described", false),
    item("each significant decision has an ADR, linked from the Narrative sections", true),
  ],
  "dev-plan": [
    item("a superpowers plan exists", true),
    item("the plan opens with its increments, and every behaviour id belongs to exactly one increment", true),
    item("the detailed implementation plan exists, following the target repo's convention", true),
  ],
  "dev-build": [
    item("every task in the detailed plan is executed and committed", true),
    item("each increment ended with green CI, a handoff and a stop before the next began", true),
    item("tests pass", true),
  ],
  user: [
    item("the runbook covers deploy, operate and recover", false),
    item("the user guide covers each user-facing behaviour", true),
    item("every behaviour has a scripted walkthrough and an executable acceptance test", true),
    item("in a local build, every walkthrough has been followed and passed, and every executable test has been approved and passes", true),
    item("in the deployed environment, every walkthrough has been followed and passed, and every executable test passes", true),
    item("the results are recorded in 05-acceptance.md", true),
  ],
};

const PARENT_MARKER = /<!--\s*feature:\s*slug=([a-z0-9-]+)\s+mode=(full|lite)(?:\s+base=(project\/[a-z0-9-]+))?\s*-->/;
const PHASE_MARKER = /<!--\s*feature-phase:\s*([a-z-]+)\s*-->/;
const PHASE_OF = /Phase of #(\d+)\./;
const CHECKBOX = /^(\s*[-*+]\s+)\[([ xX])\]\s+(.*?)\s*$/;
const HEADING = /^#{1,6}\s+(.*?)\s*$/;
const CLOSING = /\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):?\s+(?:(?:[\w.-]+\/[\w.-]+#)|(?:https:\/\/github\.com\/[\w.-]+\/[\w.-]+\/issues\/)|#)(\d+)/gi;
const FEATURE_PATH = /^docs\/features\/([^/]+)\//;

const normalise = (text) => text.replace(/\s+/g, " ").trim();

export function getPhase(id) {
  const phase = PHASES.find((p) => p.id === id);
  if (!phase) throw new Error(`unknown phase "${id}" (expected one of ${PHASES.map((p) => p.id).join(", ")})`);
  return phase;
}

export function phaseIndex(id) {
  return PHASES.indexOf(getPhase(id));
}

export function nextSkill(id) {
  return `feature-${getPhase(id).persona}`;
}

export function slugify(name) {
  const slug = name.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "");
  if (!slug) throw new Error(`cannot make a slug from "${name}"; pass --slug`);
  return slug;
}

export function renderChecklist(phaseId, mode = "full", ticked = new Set()) {
  getPhase(phaseId);
  return EXIT_CRITERIA[phaseId]
    .filter((c) => mode === "full" || c.lite)
    .map((c) => `- [${ticked.has(c.text) ? "x" : " "}] ${c.text}`)
    .join("\n");
}

export function parseChecklist(markdown) {
  return (markdown ?? "").split("\n").flatMap((line) => {
    const m = line.match(CHECKBOX);
    return m ? [{ text: normalise(m[3]), checked: m[2] !== " " }] : [];
  });
}

// A trunk feature has no base, so its marker reads exactly as it did before project branches (0005).
const marker = (slug, mode, base) => `<!-- feature: slug=${slug} mode=${mode}${base ? ` base=${base}` : ""} -->`;

export const PROJECT_RULESET = "pencils-down project branches";
export const PROJECT_REF_PATTERN = "refs/heads/project/*";

export function projectBranchFor(slug) {
  return `project/${slug}`;
}

export function renderParentBody({ name, slug, mode, owner, base }) {
  const lines = [marker(slug, mode, base), "", `**Feature:** ${name}`];
  if (owner) lines.push(`**Owner:** ${owner}`);
  lines.push(`**Artefacts:** docs/features/${slug}/`, "");
  if (mode === "full") {
    lines.push("## Phases", "", ...PHASES.map((p) => `- ${p.title}`));
  } else {
    lines.push("## Checklist");
    for (const p of PHASES) lines.push("", `### ${p.title}`, "", renderChecklist(p.id, "lite"));
  }
  return `${lines.join("\n")}\n`;
}

export function parseParent(body) {
  const m = (body ?? "").match(PARENT_MARKER);
  if (!m) return null;
  return m[3] ? { slug: m[1], mode: m[2], base: m[3] } : { slug: m[1], mode: m[2] };
}

export function setParentMode(body, mode) {
  return body.replace(PARENT_MARKER, (_, slug, _mode, base) => marker(slug, mode, base));
}

export function setParentBase(body, base) {
  return body.replace(PARENT_MARKER, (_, slug, mode) => marker(slug, mode, base));
}

export function renderSubIssueBody({ phaseId, parentNumber, mode = "full", ticked = new Set() }) {
  return [
    `<!-- feature-phase: ${phaseId} -->`,
    "",
    `Phase of #${parentNumber}.`,
    "",
    "## Exit criteria",
    "",
    renderChecklist(phaseId, mode, ticked),
    "",
  ].join("\n");
}

export function parseSubIssue(body) {
  const phase = (body ?? "").match(PHASE_MARKER);
  if (!phase || !PHASES.some((p) => p.id === phase[1])) return null;
  const parent = body.match(PHASE_OF);
  return { phaseId: phase[1], parentNumber: parent ? Number(parent[1]) : null };
}

export function parseLiteSections(body) {
  const sections = Object.fromEntries(PHASES.map((p) => [p.id, []]));
  let current = null;
  for (const line of (body ?? "").split("\n")) {
    const heading = line.match(HEADING);
    if (heading) {
      current = PHASES.find((p) => p.title === heading[1])?.id ?? null;
      continue;
    }
    if (current) sections[current].push(...parseChecklist(line));
  }
  return sections;
}

// Walks the body line by line, tracking which "###" section each line is in, and lets edit()
// rewrite the checkbox lines that pass inSection.
function mapCheckboxes(body, inSection, edit) {
  let section = null;
  return body
    .split("\n")
    .map((line) => {
      const heading = line.match(HEADING);
      if (heading) section = heading[1];
      const box = line.match(CHECKBOX);
      return box && inSection(section) ? edit(line, box) : line;
    })
    .join("\n");
}

export function tickItem(body, text, sectionTitle = null) {
  const wanted = normalise(text);
  let found = false;
  const next = mapCheckboxes(
    body,
    (section) => sectionTitle === null || section === sectionTitle,
    (line, box) => {
      if (found || normalise(box[3]) !== wanted) return line;
      found = true;
      return `${box[1]}[x] ${box[3]}`;
    },
  );
  return { body: next, found };
}

export function untickSection(body, phaseId) {
  const title = getPhase(phaseId).title;
  return mapCheckboxes(body, (section) => section === title, (line, box) => `${box[1]}[ ] ${box[3]}`);
}

export function subIssueFor(state, phaseId) {
  return state.subIssues?.find((s) => s.phaseId === phaseId);
}

export function isDone(state, phaseId) {
  if (state.mode === "lite") {
    const items = parseLiteSections(state.body)[phaseId];
    return items.length > 0 && items.every((i) => i.checked);
  }
  return subIssueFor(state, phaseId)?.state === "closed";
}

export function currentPhase(state) {
  return PHASES.find((p) => !isDone(state, p.id))?.id ?? null;
}

export function evaluateGate(state, phaseId) {
  const reasons = [];
  for (const p of PHASES.slice(0, phaseIndex(phaseId))) {
    if (state.mode === "lite") {
      const items = parseLiteSections(state.body)[p.id];
      if (items.length === 0) reasons.push(`${p.title} has no checklist on feature #${state.number}.`);
      for (const i of items.filter((x) => !x.checked)) {
        reasons.push(`${p.title} has an unticked exit criterion: "${i.text}". Tick it on feature #${state.number} once it is met.`);
      }
      continue;
    }
    const sub = subIssueFor(state, p.id);
    if (!sub) {
      reasons.push(`${p.title} has no sub-issue on feature #${state.number}. It may have been deleted or not linked; link or recreate it on GitHub as a sub-issue of #${state.number}.`);
      continue;
    }
    if (sub.state !== "closed") reasons.push(`${p.title} (#${sub.number}) is still open. Merge the PR that closes it first.`);
    if (sub.labels.includes("pushback")) {
      reasons.push(
        sub.state === "closed"
          ? `${p.title} (#${sub.number}) has pushback but is closed. Run node scripts/feature.mjs clear-pushback --feature ${state.number} --phase ${p.id} once its amendment has merged.`
          : `${p.title} (#${sub.number}) has pushback. Re-run ${nextSkill(p.id)} in amendment mode.`,
      );
    }
    for (const i of parseChecklist(sub.body).filter((x) => !x.checked)) {
      reasons.push(`${p.title} (#${sub.number}) has an unticked exit criterion: "${i.text}". Tick it once it is met.`);
    }
  }
  return { open: reasons.length === 0, reasons };
}

// Frontmatter carries only facts that never change for a file. Progress stays on the issues,
// so it cannot drift from a second copy here; an ADR's status is the one exception, since no
// issue tracks it.

export const ARTEFACT_PHASE = {
  "01-vision.md": "po",
  "02-behaviours.md": "analyst",
  "03-architecture.md": "architect",
  "05-runbook.md": "user",
  "05-user-guide.md": "user",
  "05-acceptance.md": "user",
};

export const ADR_STATUSES = ["proposed", "accepted", "superseded", "deprecated"];

const FENCE = /^---\s*$/;
const FIELD = /^([a-z][a-z-]*):\s*(.*?)\s*$/;
const ADR_PATH = /^docs\/adr\/\d{4}-[^/]+\.md$/;

export const isAdrPath = (path) => ADR_PATH.test(path);
export const isArtefactName = (name) => name === "feature.md" || Object.hasOwn(ARTEFACT_PHASE, name);
const ADR_ID = /^\d{4}$/;
const DATE = /^\d{4}-\d{2}-\d{2}$/;

const unquote = (value) => value.replace(/^(["'])(.*)\1$/, "$2");

// A deliberately small YAML subset (key: scalar, key: [a, b]) so the kit needs no dependencies.
export function parseFrontmatter(text) {
  const lines = (text ?? "").split(/\r?\n/);
  if (!FENCE.test(lines[0] ?? "")) return null;
  const end = lines.findIndex((line, i) => i > 0 && FENCE.test(line));
  if (end < 0) return { error: "the frontmatter has no closing --- line" };
  const fields = {};
  for (const [i, line] of lines.slice(1, end).entries()) {
    if (!line.trim()) continue;
    const m = line.match(FIELD);
    if (!m) return { error: `frontmatter line ${i + 1} is not "key: value": ${line.trim()}` };
    if (Object.hasOwn(fields, m[1])) return { error: `frontmatter sets ${m[1]} twice` };
    const list = m[2].match(/^\[(.*)\]$/);
    fields[m[1]] = list ? list[1].split(",").map((v) => unquote(v.trim())).filter(Boolean) : unquote(m[2]);
  }
  return { fields };
}

const asList = (value) => (value === undefined ? [] : Array.isArray(value) ? value : [value]);

function readFields(path, text, allowed, expected) {
  const parsed = parseFrontmatter(text);
  if (parsed === null) return { reasons: [`${path} has no frontmatter. Start it with ${expected}.`] };
  if (parsed.error) return { reasons: [`${path}: ${parsed.error}.`] };
  const unknown = Object.keys(parsed.fields).filter((k) => !allowed.includes(k));
  return { fields: parsed.fields, reasons: unknown.map((k) => `${path}: unknown key ${k} (allowed: ${allowed.join(", ")}).`) };
}

export function checkFeatureArtefact({ path, text, feature }) {
  const name = path.slice(`docs/features/${feature.slug}/`.length);
  if (!isArtefactName(name)) return [];
  const lite = name === "feature.md";
  const phaseId = ARTEFACT_PHASE[name];
  const lines = [`feature: ${feature.number}`, `slug: ${feature.slug}`];
  if (!lite) lines.push(`phase: ${phaseId}`);
  if (phaseId && phaseId !== "po") lines.push("sources: [<the artefacts this one was generated from>]");
  const regenerate = lite ? "" : `, by re-running the ${nextSkill(phaseId)} skill`;
  const expected = `a --- block holding ${lines.join("; ")}${regenerate}`;
  const allowed = lite ? ["feature", "slug"] : ["feature", "slug", "phase", "sources"];
  const { fields, reasons } = readFields(path, text, allowed, expected);
  if (!fields) return reasons;
  const expect = (key, want) => {
    if (fields[key] !== String(want)) reasons.push(`${path}: ${key} is ${fields[key] ?? "missing"}, expected ${want}.`);
  };
  expect("feature", feature.number);
  expect("slug", feature.slug);
  if (lite) return reasons;
  expect("phase", phaseId);
  const sources = asList(fields.sources);
  if (phaseId === "po") {
    if (sources.length > 0) reasons.push(`${path}: a po artefact has no sources; remove the sources key.`);
    return reasons;
  }
  if (sources.length === 0) reasons.push(`${path}: sources must list the earlier artefacts it was generated from.`);
  for (const source of sources) {
    const from = ARTEFACT_PHASE[source];
    if (!from || phaseIndex(from) >= phaseIndex(phaseId)) reasons.push(`${path}: source ${source} is not an earlier artefact of this feature.`);
  }
  return reasons;
}

const SUPERSEDE_LINE = /^[+-](status|superseded-by):/;

// Another feature's ADR may only be marked superseded by an ADR of this change (#117). `others`
// maps ADR numbers to the frontmatter fields of the ADRs that could supersede it. `patch` is the
// unified diff of the ADR: undefined skips that check, null means the diff could not be seen.
function foreignAdrReasons({ path, fields, features, others, patch }) {
  const wanted = features.length > 0 ? features.map((n) => `#${n}`).join(" or ") : "the number of the feature that wrote it";
  const own = `${path}: feature is ${fields.feature ?? "missing"}`;
  const byId = fields["superseded-by"];
  if (fields.status !== "superseded" || !ADR_ID.test(byId ?? "") || features.length === 0) return [`${own}, expected ${wanted}.`];
  const id = adrNumberOf(path);
  const by = others.get(byId);
  if (!by) return [`${own}, so this pull request may change it only to mark it superseded by an ADR it adds or changes for ${wanted}; ${byId} is not one.`];
  if (!features.map(String).includes(by.feature)) return [`${own}, and ADR ${byId}, which supersedes it, is for feature ${by.feature ?? "missing"}, not ${wanted}.`];
  if (!asList(by.supersedes).includes(id)) return [`${own}, and ADR ${byId} does not list ${id} in its supersedes.`];
  if (patch === null) return [`${own}, and the gate cannot see the change to it, so cannot tell that only its status and superseded-by changed.`];
  if (patch !== undefined) {
    const changed = patch.split(/\r?\n/).filter((line) => /^[+-]/.test(line));
    if (!changed.every((line) => SUPERSEDE_LINE.test(line))) return [`${own}, so this pull request may change only its status and superseded-by.`];
  }
  return [];
}

export function checkAdr({ path, text, features, others = new Map(), patch }) {
  if (!isAdrPath(path)) return [];
  const expected = "a --- block holding status, date and feature, as the ADR template shows";
  const { fields, reasons } = readFields(path, text, ["status", "date", "feature", "supersedes", "superseded-by"], expected);
  if (!fields) return reasons;
  if (!ADR_STATUSES.includes(fields.status)) {
    reasons.push(`${path}: status is ${fields.status ?? "missing"}, expected one of ${ADR_STATUSES.join(", ")}.`);
  }
  if (!DATE.test(fields.date ?? "")) reasons.push(`${path}: date is ${fields.date ?? "missing"}, expected YYYY-MM-DD.`);
  if (!features.map(String).includes(fields.feature)) reasons.push(...foreignAdrReasons({ path, fields, features, others, patch }));
  for (const id of asList(fields.supersedes)) {
    if (!ADR_ID.test(id)) reasons.push(`${path}: supersedes entry ${id} is not a four-digit ADR number.`);
  }
  const by = fields["superseded-by"];
  if (fields.status === "superseded" && !ADR_ID.test(by ?? "")) {
    reasons.push(`${path}: a superseded ADR needs superseded-by, the four-digit number of the ADR that replaces it.`);
  }
  if (by !== undefined && fields.status !== "superseded") reasons.push(`${path}: only a superseded ADR has superseded-by.`);
  return reasons;
}

export function classifyPr({ body, files, labels }) {
  const slugs = [...new Set(files.map((f) => f.match(FEATURE_PATH)?.[1]).filter(Boolean))].sort();
  const closes = [...new Set([...(body ?? "").matchAll(CLOSING)].map((m) => Number(m[1])))];
  return { phasePr: slugs.length > 0 || closes.length > 0, slugs, closes, override: labels.includes("gate-override") };
}

// Landing rules (0007, 0010). `merged` lists the pull requests merged into the project branch,
// each { number, head, body, mergedAt } with mergedAt an ISO 8601 time.

export function isExemptHead(head, slug) {
  return head.startsWith(`feature/${slug}/sync-`) || head.startsWith("automation/narrative-pr-");
}

const closesNumber = (body, number) => classifyPr({ body, files: [], labels: [] }).closes.includes(number);

// Acceptance is the merge of the latest pull request that closes the user sub-issue: the user phase
// pull request or a later user-phase amendment. The sub-issue's own close follows it by a minute or
// two, and a fix merged in that gap must count as after acceptance.
export function acceptanceTime(state, merged) {
  const user = subIssueFor(state, "user");
  if (!user) return null;
  const times = merged.filter((m) => closesNumber(m.body, user.number)).map((m) => m.mergedAt).sort();
  return times.at(-1) ?? null;
}

const ADR_NUMBER = /^docs\/adr\/(\d{4})-[^/]+\.md$/;

export const adrNumberOf = (path) => path.match(ADR_NUMBER)?.[1];

// ADRs the branch adds whose number a different ADR on the default branch already has.
export function adrCollisions(addedPaths, defaultNames) {
  const onDefault = new Map(defaultNames.map((name) => [name.slice(0, 4), name]));
  return addedPaths.flatMap((path) => {
    const number = path.match(ADR_NUMBER)?.[1];
    const other = number && onDefault.get(number);
    return other && `docs/adr/${other}` !== path ? [{ path, number, other: `docs/adr/${other}` }] : [];
  });
}

export function landingReasons({ state, merged, addedAdrs = [], defaultAdrNames = [], defaultBranch }) {
  const reasons = [];
  const reopen = `node scripts/feature.mjs pushback --feature ${state.number} --from user --to user --body-file <file>`;
  for (const p of PHASES) {
    const sub = subIssueFor(state, p.id);
    if (!sub) reasons.push(`${p.title} has no sub-issue on feature #${state.number}.`);
    else if (sub.labels.includes("pushback")) reasons.push(`${p.title} (#${sub.number}) has pushback.`);
    else if (sub.state !== "closed") reasons.push(`${p.title} (#${sub.number}) is not done.`);
  }
  if (reasons.length === 0) {
    const accepted = acceptanceTime(state, merged);
    const user = subIssueFor(state, "user");
    if (accepted === null) {
      reasons.push(`no pull request merged into ${state.base} closes ${getPhase("user").title} (#${user.number}), so what was accepted is not known. Reopen acceptance with ${reopen}.`);
    } else {
      const after = merged
        .filter((m) => m.mergedAt > accepted && !closesNumber(m.body, user.number) && !isExemptHead(m.head, state.slug))
        .sort((a, b) => a.mergedAt.localeCompare(b.mergedAt));
      for (const m of after) {
        reasons.push(`#${m.number} (${m.head}) merged into ${state.base} after acceptance, so it was not accepted. Reopen acceptance with ${reopen}.`);
      }
    }
  }
  for (const c of adrCollisions(addedAdrs, defaultAdrNames)) {
    reasons.push(`${c.path} reuses ADR number ${c.number}, which ${c.other} already has on ${defaultBranch}. Renumber it on ${state.base}.`);
  }
  return reasons;
}
