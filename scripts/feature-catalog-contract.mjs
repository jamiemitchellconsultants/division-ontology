// The catalog contract and its check (ADR 0002, 0012): the snapshot schema, the cross-entry rules
// and the command a catalog provider runs. Both editions hold this module. It makes no network
// request and imports no other kit module.

import { readFileSync } from "node:fs";

export const STRENGTHS = ["required", "preferred", "permitted", "discouraged", "prohibited"];
export const STATUSES = ["proposed", "active", "retired"];
export const CONCERNS = [
  "identity",
  "storage",
  "messaging",
  "scheduling",
  "integration",
  "mobile",
  "access",
  "scaling",
  "availability",
  "backup",
  "security",
  "other",
];
export const SUPPORTED_MAJOR = 1;
export const CONTRACT_VERSION = "1.0.0";
export const MAX_BYTES = 5 * 1024 * 1024;

const isObject = (value) => value !== null && typeof value === "object" && !Array.isArray(value);
const nonEmpty = (value) => typeof value === "string" && value.trim() !== "";

const LINK = "^https://[^/\\s]+(/\\S*)?$";

const DATE = "^\\d{4}-\\d{2}-\\d{2}$";

const TAG = "^[a-z][a-z0-9-]*:\\S+$";

const text = { type: "string", minLength: 1 };

/** The JSON Schema for a contract 1.x snapshot (ADR 0002). Published as catalog-snapshot.schema.json. */
export const SNAPSHOT_SCHEMA = {
  $schema: "https://json-schema.org/draft/2020-12/schema",
  $id: "https://raw.githubusercontent.com/jamiemitchellconsultants/pencils-down/catalog-contract-v1.0.0/installer/assets/catalog-contract/1.0.0/catalog-snapshot.schema.json",
  title: "Pencils Down catalog snapshot, contract 1.0.0",
  type: "object",
  required: ["contractVersion", "name", "revision", "vocabulary", "entries"],
  properties: {
    contractVersion: { type: "string", pattern: "^1\\.\\d+\\.\\d+$" },
    name: text,
    revision: text,
    contact: text,
    vocabulary: { type: "object" },
    entries: {
      type: "array",
      items: {
        type: "object",
        required: ["id", "title", "summary", "kind", "strength", "link", "applicability"],
        properties: {
          id: text,
          title: text,
          summary: text,
          kind: text,
          strength: { type: "string", enum: STRENGTHS },
          link: { type: "string", pattern: LINK },
          applicability: { type: "array", items: { type: "string", pattern: TAG } },
          concerns: { type: "array", uniqueItems: true, items: { type: "string", enum: CONCERNS } },
          alternatives: { type: "array", items: text },
          domain: {
            type: "object",
            properties: { name: text, authority: text, contact: text },
          },
          agentConsiderations: { type: "array", items: text },
          status: { type: "string", enum: STATUSES },
          sunset: { type: "string", pattern: DATE },
          sources: { type: "array" },
        },
      },
    },
  },
};

/** The JSON Schema keywords the interpreter understands; the schema may use no others. */
export const SCHEMA_KEYWORDS = [
  "$schema",
  "$id",
  "title",
  "description",
  "type",
  "properties",
  "required",
  "items",
  "enum",
  "const",
  "pattern",
  "minLength",
  "uniqueItems",
];

function hasType(value, type) {
  if (type === "object") return isObject(value);
  if (type === "array") return Array.isArray(value);
  if (type === "integer") return Number.isInteger(value);
  if (type === "null") return value === null;
  return typeof value === type;
}

const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

const child = (path, key) => (path === "" ? key : `${path}.${key}`);

/**
 * Validates a value against a schema written in the SCHEMA_KEYWORDS subset.
 * @returns {{path: string, message: string}[]} Every error, with a path such as `entries[3].link`.
 */
export function validateSchema(value, schema, path = "") {
  const errors = [];
  const report = (message, at = path) => errors.push({ path: at, message });
  if (schema.type !== undefined && !hasType(value, schema.type)) {
    report(`must be of type ${schema.type}`);
    return errors;
  }
  if (Object.hasOwn(schema, "const") && !same(value, schema.const)) report(`must be ${JSON.stringify(schema.const)}`);
  if (schema.enum !== undefined && !schema.enum.some((option) => same(option, value))) {
    report(`must be one of ${schema.enum.join(", ")}`);
  }
  if (typeof value === "string") {
    if (schema.minLength !== undefined && [...value].length < schema.minLength) {
      report(`must have at least ${schema.minLength} characters`);
    }
    if (schema.pattern !== undefined && !new RegExp(schema.pattern, "u").test(value)) {
      report(`must match ${schema.pattern}`);
    }
  }
  if (Array.isArray(value)) {
    if (schema.uniqueItems && new Set(value.map((item) => JSON.stringify(item))).size !== value.length) {
      report("must not repeat items");
    }
    if (schema.items !== undefined) {
      value.forEach((item, i) => errors.push(...validateSchema(item, schema.items, `${path}[${i}]`)));
    }
  }
  if (isObject(value)) {
    for (const key of schema.required ?? []) if (!Object.hasOwn(value, key)) report("is required", child(path, key));
    for (const [key, sub] of Object.entries(schema.properties ?? {})) {
      if (Object.hasOwn(value, key)) errors.push(...validateSchema(value[key], sub, child(path, key)));
    }
  }
  return errors;
}

/**
 * Reads the major number of a snapshot's contract version.
 * @returns {number|null} Null when there is no version of the form N.N.N.
 */
export function contractMajor(snapshot) {
  const match = /^(\d+)\.\d+\.\d+$/.exec(isObject(snapshot) && typeof snapshot.contractVersion === "string" ? snapshot.contractVersion : "");
  return match ? Number(match[1]) : null;
}

function toFinding({ path, message }, snapshot) {
  const match = /^entries\[(\d+)\](?:\.(.+))?$/.exec(path);
  if (!match) return { entry: null, field: path, message };
  const entry = snapshot.entries[Number(match[1])];
  const id = isObject(entry) && nonEmpty(entry.id) ? entry.id : `entries[${match[1]}]`;
  return { entry: id, field: match[2] ?? "(entry)", message };
}

/**
 * The contract check (B41, B42): the schema, then duplicate ids and missing alternatives as
 * errors, then missing SHOULD fields as warnings. An unsupported major is reported alone.
 * @returns {{errors: Finding[], warnings: Finding[]}} Finding is {entry: string|null, field: string, message: string}.
 */
export function checkSnapshot(snapshot) {
  const errors = [];
  const warnings = [];
  const major = contractMajor(snapshot);
  if (major !== null && major !== SUPPORTED_MAJOR) {
    errors.push({
      entry: null,
      field: "contractVersion",
      message: `contract major ${major} is not supported; this check supports major ${SUPPORTED_MAJOR}`,
    });
    return { errors, warnings };
  }
  for (const error of validateSchema(snapshot, SNAPSHOT_SCHEMA)) errors.push(toFinding(error, snapshot));
  const entries = isObject(snapshot) && Array.isArray(snapshot.entries) ? snapshot.entries.filter(isObject) : [];
  const seen = new Set();
  for (const entry of entries) {
    if (!nonEmpty(entry.id)) continue;
    if (seen.has(entry.id)) errors.push({ entry: entry.id, field: "id", message: "is used by more than one entry" });
    seen.add(entry.id);
  }
  for (const entry of entries) {
    const id = nonEmpty(entry.id) ? entry.id : "(no id)";
    const alternatives = Array.isArray(entry.alternatives) ? entry.alternatives : [];
    for (const alternative of alternatives) {
      if (typeof alternative === "string" && !seen.has(alternative)) {
        errors.push({ entry: id, field: "alternatives", message: `names ${alternative}, which the snapshot does not hold` });
      }
    }
    for (const field of ["concerns", "domain", "agentConsiderations"]) {
      if (!Object.hasOwn(entry, field)) warnings.push({ entry: id, field, message: "is missing (SHOULD)" });
    }
    if (["discouraged", "prohibited"].includes(entry.strength) && alternatives.length === 0) {
      warnings.push({ entry: id, field: "alternatives", message: `a ${entry.strength} entry should name an alternative (SHOULD)` });
    }
  }
  return { errors, warnings };
}

/**
 * Formats a check result as lines, errors first, ending with a count line.
 * @returns {string[]}
 */
export function formatCheck({ errors, warnings }) {
  const line = (kind, { entry, field, message }) => `${kind} ${entry ?? "snapshot"} ${field}: ${message}`;
  return [
    ...errors.map((finding) => line("error", finding)),
    ...warnings.map((finding) => line("warning", finding)),
    `check: ${errors.length} errors, ${warnings.length} warnings`,
  ];
}

/**
 * Runs the contract check on a snapshot file and prints its findings.
 * @param {string} file - An absolute path.
 * @param {(line: string) => void} out
 * @returns {number} 0 when it passes, 2 when it has errors, 1 when the file cannot be read.
 */
export function runCatalogCheck(file, out) {
  let snapshot;
  try {
    snapshot = JSON.parse(readFileSync(file, "utf8"));
  } catch (error) {
    out(`check: cannot read ${file}: ${error.code === "ENOENT" ? "no such file" : error.message}`);
    return 1;
  }
  const result = checkSnapshot(snapshot);
  for (const line of formatCheck(result)) out(line);
  return result.errors.length > 0 ? 2 : 0;
}
