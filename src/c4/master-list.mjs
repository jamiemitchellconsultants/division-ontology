import { createHash } from 'node:crypto';
import { readAtCommit } from './git.mjs';
import { validateForPackaging } from '../relationships.mjs';

export const MASTER_LIST_PATH = 'relationships/master-list.json';

// Reads the division's relationship master list at the catalog commit (ADRs 0053, 0057).
// Only the real list is packaged: the test list never reaches the impact engine (B22).
export function loadMasterList({ divisionRoot, catalogCommit }) {
  const raw = readAtCommit(divisionRoot, catalogCommit, MASTER_LIST_PATH);
  if (raw === null) return null;
  validateForPackaging(raw);
  const bytes = Buffer.from(raw, 'utf8');
  return { bytes, identity: { status: 'listed', catalogCommit, sha256: createHash('sha256').update(bytes).digest('hex') } };
}
