import { collectSourceGraph } from '../../../src/collected-graphs.mjs';
import { projectSourceUsage } from '../../../src/usage.mjs';

/** Collects a source's graph from its checkout, then projects its usage, as the build does. */
export function projectUsage({ checkout, commit, log, ...options }) {
  return projectSourceUsage({ collected: collectSourceGraph({ id: 'example/booking', origin: 'registered', checkout, commit, log }), log, ...options });
}
