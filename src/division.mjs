import { readFileSync } from 'node:fs';
import { join } from 'node:path';

const githubLogin = /^[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})$/;
const keys = new Set(['namespace', 'stewards', 'usageKinds']);

const isAbsoluteIri = (value) => {
  try { new URL(value); return true; } catch { return false; }
};

/**
 * Validates division.json.
 * @param {unknown} value The parsed division.json.
 * @returns {{namespace: string, stewards: string[], usageKinds?: string[]}} The division settings; usageKinds only when
 *   the stewards set it (feature #441, ADR 0064).
 * @throws {Error} When a key is unknown or a value is malformed.
 */
export function validateDivision(value) {
  if (!value || typeof value !== 'object' || Array.isArray(value)) throw new Error('division.json must be a JSON object');
  for (const key of Object.keys(value)) if (!keys.has(key)) throw new Error(`division.json has unknown key ${key}`);
  const { namespace, stewards, usageKinds } = value;
  let url;
  try { url = new URL(namespace); } catch { throw new Error('division.json namespace must be an absolute https IRI ending in # or /'); }
  if (url.protocol !== 'https:' || !/[#/]$/.test(namespace)) throw new Error('division.json namespace must be an absolute https IRI ending in # or /');
  if (!Array.isArray(stewards) || stewards.length === 0 || !stewards.every((login) => typeof login === 'string' && githubLogin.test(login))) {
    throw new Error('division.json stewards must be a non-empty list of GitHub logins');
  }
  if (new Set(stewards.map((login) => login.toLowerCase())).size !== stewards.length) throw new Error('division.json stewards must be distinct');
  if (usageKinds !== undefined && !(Array.isArray(usageKinds) && usageKinds.length > 0
    && usageKinds.every((kind) => typeof kind === 'string' && isAbsoluteIri(kind)) && new Set(usageKinds).size === usageKinds.length)) {
    throw new Error('division.json usageKinds must be a non-empty list of distinct absolute kind IRIs');
  }
  return { namespace, stewards: [...stewards], ...(usageKinds === undefined ? {} : { usageKinds: [...usageKinds] }) };
}

/**
 * Reads and validates a division's division.json.
 * @param {string} root The division repository root.
 * @returns {{namespace: string, stewards: string[], usageKinds?: string[]}} The division settings.
 * @throws {Error} When the file is missing, is not JSON, or is invalid.
 */
export function loadDivision(root) {
  return validateDivision(JSON.parse(readFileSync(join(root, 'division.json'), 'utf8')));
}
