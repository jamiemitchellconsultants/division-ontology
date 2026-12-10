// Relationship master list rules (feature #387, ADRs 0053–0056). Pure functions: no file or network access, never writes.
import { parseTurtle } from './rdf.mjs';

export const RELATIONSHIP_LIST_PATH = 'relationships/master-list.json';
export const TEST_LIST_PATH = 'relationships/test-list.json';
export const DECLARATION_PATH = '.division-relationships.json';
export const IMPACTS = ['subject-to-object', 'object-to-subject', 'both', 'none'];
export const STATUSES = ['current', 'retired'];

const NAME = /^[A-Za-z][A-Za-z0-9_-]{0,63}$/;
const HTTP_IRI = /^https?:\/\/\S+$/;
const ENTRY_KEYS = new Set(['name', 'iri', 'definition', 'impact', 'status', 'alternativeIris', 'replacedBy', 'retirementReason']);
const REQUIRED = ['name', 'iri', 'definition', 'impact', 'status'];
const PACKAGING = 'invalid relationship master list';

const problem = (file, entry, message) => ({ file, entry, message });
export const formatProblem = (p) => `${p.file}: ${p.entry}: ${p.message}`;
const text = (value) => typeof value === 'string' && value.trim() !== '';
const isObject = (value) => value !== null && typeof value === 'object' && !Array.isArray(value);
const labelOf = (entry, index) => (text(entry?.name) ? entry.name : `entry ${index + 1}`);
const squash = (value) => value.toLowerCase().replace(/[-_]/g, '');

export function parseList(raw, file) {
  let list;
  try { list = JSON.parse(raw); } catch { return { list: null, problems: [problem(file, 'list', 'is not valid JSON')] }; }
  if (!isObject(list)) return { list: null, problems: [problem(file, 'list', 'must be a JSON object')] };
  if (list.schemaVersion !== 1) return { list: null, problems: [problem(file, 'list', 'schemaVersion must be 1')] };
  if (!Array.isArray(list.relationships)) return { list: null, problems: [problem(file, 'list', 'relationships must be an array')] };
  return { list, problems: [] };
}

export function validateList(list, { file, namespace, coreIris = new Set() }) {
  const problems = [];
  const names = new Map();
  const iris = new Map();
  const alternatives = new Map();
  list.relationships.forEach((entry, index) => {
    const at = labelOf(entry, index);
    const add = (message) => problems.push(problem(file, at, message));
    if (!isObject(entry)) { add('must be a JSON object'); return; }
    for (const key of Object.keys(entry)) if (!ENTRY_KEYS.has(key)) add(`has unknown field ${key}`);
    for (const key of REQUIRED) if (!text(entry[key])) add(`has no ${key}`);
    if (text(entry.impact) && !IMPACTS.includes(entry.impact)) add(`impact must be one of ${IMPACTS.join(', ')}`);
    if (text(entry.status) && !STATUSES.includes(entry.status)) add('status must be current or retired');
    if (text(entry.name)) {
      if (!NAME.test(entry.name)) add('name must start with a letter, use only letters, digits, hyphen and underscore, and be at most 64 characters');
      const key = entry.name.toLowerCase();
      if (names.has(key)) add(`name duplicates ${names.get(key)} ignoring case`);
      else names.set(key, at);
    }
    if (text(entry.iri)) {
      if (iris.has(entry.iri)) add(`iri duplicates ${iris.get(entry.iri)}`);
      else iris.set(entry.iri, at);
      if (!entry.iri.startsWith(namespace)) add(`iri must be under the division namespace ${namespace}`);
      else if (text(entry.name) && entry.iri !== namespace + entry.name) add(`iri must be ${namespace}${entry.name}`);
      if (coreIris.has(entry.iri)) add('iri is a core ontology term');
    }
    if (entry.alternativeIris !== undefined) {
      if (!Array.isArray(entry.alternativeIris) || !entry.alternativeIris.every((v) => typeof v === 'string' && HTTP_IRI.test(v))) {
        add('alternativeIris must be a list of HTTP IRIs');
      } else {
        for (const alt of entry.alternativeIris) {
          if (alt.startsWith(namespace)) add(`alternative IRI ${alt} is under the division namespace`);
          if (alternatives.has(alt)) add(`alternative IRI ${alt} is also on ${alternatives.get(alt)}`);
          else alternatives.set(alt, at);
        }
      }
    }
    if (text(entry.definition) && text(entry.name) && squash(entry.definition) === squash(entry.name)) add('definition must say more than the name');
    if (entry.status === 'current' && (entry.replacedBy !== undefined || entry.retirementReason !== undefined)) add('only a retired entry has replacedBy or retirementReason');
    for (const key of ['replacedBy', 'retirementReason']) if (entry[key] !== undefined && !text(entry[key])) add(`${key} must be text`);
  });
  for (const [alt, at] of alternatives) if (iris.has(alt)) problems.push(problem(file, at, `alternative IRI ${alt} is the IRI of ${iris.get(alt)}`));
  const byName = new Map(list.relationships.filter((e) => text(e?.name)).map((e) => [e.name, e]));
  list.relationships.forEach((entry, index) => {
    if (!text(entry?.replacedBy)) return;
    const target = byName.get(entry.replacedBy);
    if (!target) problems.push(problem(file, labelOf(entry, index), `replacement ${entry.replacedBy} is not in the list`));
    else if (target.status !== 'current') problems.push(problem(file, labelOf(entry, index), `replacement ${entry.replacedBy} is retired`));
  });
  return problems;
}

// What an impact packager needs to read the list (Q4, ADR 0053). Review-time rules live in validateList.
export function validateForPackaging(raw) {
  const { list } = parseList(raw, RELATIONSHIP_LIST_PATH);
  if (!list) throw new Error(PACKAGING);
  const seen = new Set();
  for (const entry of list.relationships) {
    const usable = isObject(entry)
      && typeof entry.iri === 'string' && entry.iri !== '' && !seen.has(entry.iri)
      && IMPACTS.includes(entry.impact)
      && (entry.name === undefined || (typeof entry.name === 'string' && NAME.test(entry.name)))
      && (entry.status === undefined || STATUSES.includes(entry.status))
      && (entry.alternativeIris === undefined || (Array.isArray(entry.alternativeIris) && entry.alternativeIris.every((v) => typeof v === 'string')))
      && (entry.replacedBy === undefined || typeof entry.replacedBy === 'string');
    if (!usable) throw new Error(PACKAGING);
    seen.add(entry.iri);
  }
  return list;
}

// B11, B18, B19: what may change between a list and its base version.
export function compareLists(base, head, file) {
  const problems = [];
  const byIri = new Map(head.relationships.filter((e) => text(e?.iri)).map((e) => [e.iri, e]));
  const byName = new Map(head.relationships.filter((e) => text(e?.name)).map((e) => [e.name, e]));
  for (const before of base.relationships) {
    if (!text(before?.iri)) continue;
    const at = text(before.name) ? before.name : before.iri;
    const add = (message) => problems.push(problem(file, at, message));
    const after = byIri.get(before.iri);
    if (!after) {
      add(byName.has(before.name) ? 'iri cannot change; retire the entry and add a new one' : 'was deleted; retire it instead');
      continue;
    }
    for (const key of ['name', 'impact']) if (after[key] !== before[key]) add(`${key} cannot change; retire the entry and add a new one`);
    for (const alt of before.alternativeIris ?? []) if (!(after.alternativeIris ?? []).includes(alt)) add(`alternative IRI ${alt} cannot be removed`);
    if (before.status === 'retired' && after.status !== 'retired') add('a retired entry cannot become current again');
    if (before.status === 'current' && after.status === 'retired' && after.definition !== before.definition) add('definition cannot change while the entry is retired');
  }
  return problems;
}

// B21: the test list never shares a name or IRI with the real list.
export function checkOverlap(real, test) {
  const problems = [];
  const names = new Set(real.relationships.filter((e) => text(e?.name)).map((e) => e.name.toLowerCase()));
  const iris = new Set(real.relationships.flatMap((e) => [e?.iri, ...(Array.isArray(e?.alternativeIris) ? e.alternativeIris : [])]).filter(text));
  test.relationships.forEach((entry, index) => {
    if (!isObject(entry)) return;
    const at = labelOf(entry, index);
    if (text(entry.name) && names.has(entry.name.toLowerCase())) problems.push(problem(TEST_LIST_PATH, at, 'name is also in the real list'));
    for (const iri of [entry.iri, ...(Array.isArray(entry.alternativeIris) ? entry.alternativeIris : [])]) {
      if (text(iri) && iris.has(iri)) problems.push(problem(TEST_LIST_PATH, at, `IRI ${iri} is also in the real list`));
    }
  });
  return problems;
}

// B6, ADR 0056: a source's relationshipNames declarations. Any problem means no declarations are used.
export function validateDeclarations(value, { file, coreNamespace, otherNamespaces = [] }) {
  if (!Array.isArray(value)) return { declarations: [], problems: [problem(file, 'relationshipNames', 'must be a list')] };
  const problems = [];
  const divisions = new Set();
  value.forEach((item, index) => {
    const add = (message) => problems.push(problem(file, `relationshipNames ${index + 1}`, message));
    if (!isObject(item) || Object.keys(item).some((key) => key !== 'division' && key !== 'namespace')) {
      add('must be an object with division and namespace');
      return;
    }
    if (typeof item.division !== 'string' || !HTTP_IRI.test(item.division)) add('division must be an HTTP IRI');
    if (typeof item.namespace !== 'string' || !HTTP_IRI.test(item.namespace)) add('namespace must be an HTTP IRI');
    else {
      if (item.namespace === coreNamespace) add('namespace must not be the core namespace');
      if (otherNamespaces.includes(item.namespace)) add("namespace must not be another source's namespace");
    }
    if (divisions.has(item.division)) add('names the same division twice');
    divisions.add(item.division);
  });
  return { declarations: problems.length ? [] : value, problems };
}

export function parseDeclarationFile(raw, options) {
  let value;
  try { value = JSON.parse(raw); } catch { value = null; }
  const keys = isObject(value) ? Object.keys(value).sort() : [];
  if (!isObject(value) || keys.length !== 2 || keys[0] !== 'relationshipNames' || keys[1] !== 'schemaVersion' || value.schemaVersion !== 1) {
    return { declarations: [], problems: [problem(DECLARATION_PATH, 'file', 'must be {"schemaVersion": 1, "relationshipNames": [...]}')] };
  }
  return validateDeclarations(value.relationshipNames, { ...options, file: DECLARATION_PATH });
}

export const declaredNamespace = (declarations, divisionNamespace) =>
  declarations.find((d) => d.division === divisionNamespace)?.namespace ?? null;

// Every rule a division's lists must meet. readHead/readBase map a repository path to its text, or null when absent.
// Without readBase (a push, `npm run check`, a division's initialisation commit) nothing is compared (ADR 0055).
export function checkRelationships({ readHead, readBase = null }) {
  const problems = [];
  const { namespace } = JSON.parse(readHead('division.json'));
  const coreText = readHead('core/ontology.ttl');
  const coreIris = new Set(coreText ? parseTurtle(coreText, namespace).map((q) => q.subject.value) : []);
  const lists = new Map();
  for (const file of [RELATIONSHIP_LIST_PATH, TEST_LIST_PATH]) {
    const raw = readHead(file);
    if (raw === null) continue;
    const parsed = parseList(raw, file);
    problems.push(...parsed.problems);
    if (!parsed.list) continue;
    lists.set(file, parsed.list);
    problems.push(...validateList(parsed.list, { file, namespace, coreIris }));
    const baseRaw = readBase ? readBase(file) : null;
    const base = baseRaw === null ? null : parseList(baseRaw, file).list;
    if (base) problems.push(...compareLists(base, parsed.list, file));
  }
  if (lists.has(RELATIONSHIP_LIST_PATH) && lists.has(TEST_LIST_PATH)) problems.push(...checkOverlap(lists.get(RELATIONSHIP_LIST_PATH), lists.get(TEST_LIST_PATH)));
  const registered = JSON.parse(readHead('sources.json') ?? '{"sources":[]}').sources ?? [];
  const catalogRaw = readHead('dist/catalog.json');
  const published = catalogRaw === null ? [] : (JSON.parse(catalogRaw).sources ?? []);
  for (const entry of registered) {
    if (entry.relationshipNames === undefined) continue;
    const otherNamespaces = [...registered, ...published].filter((s) => s.id !== entry.id).map((s) => s.namespace).filter(Boolean);
    problems.push(...validateDeclarations(entry.relationshipNames, { file: `sources.json (${entry.id})`, coreNamespace: namespace, otherNamespaces }).problems);
  }
  return problems;
}
