// N3 reads some statements that other RDF tools refuse. One of them in dist/graphs.nq would make the whole file unreadable
// for every source, so a graph that has one is invalid on its own (feature #478, B18).
import { isIPv6 } from 'node:net';

const SCHEME = /^[A-Za-z][A-Za-z0-9+.-]*:/;
// RFC 3987 leaves out controls, delimiters, non-characters and the specials; private use characters may only be in a query.
const FORBIDDEN = /[\u0000-\u0020\u007f-\u009f<>"{}|^`\\\ufff0-\uffff\u{e0000}-\u{e0fff}\p{Noncharacter_Code_Point}]/u;
const PRIVATE_USE = /\p{Private_Use}/u;
const BAD_ESCAPE = /%(?![0-9A-Fa-f]{2})/;
const AUTHORITY = /^[A-Za-z][A-Za-z0-9+.-]*:\/\/([^/?#]*)/;
const HOST = /^(?:[^@[\]]*@)?(?:\[([^[\]]*)\]|[^:@[\]]*)(?::[0-9]*)?$/;
const LANGUAGE = /^(?:[A-Za-z]{2,8}|[ixIX](?=-))(?:-[A-Za-z0-9]{1,8})*$/;

/** Whether an IRI is absolute and has only the characters RFC 3987 allows where they are. */
function validIri(iri) {
  if (!SCHEME.test(iri) || FORBIDDEN.test(iri) || BAD_ESCAPE.test(iri)) return false;
  if (PRIVATE_USE.test(iri.replace(/^([^?#]*)\?[^#]*/, '$1'))) return false;
  const authority = AUTHORITY.exec(iri);
  if (authority) {
    const host = HOST.exec(authority[1]);
    if (!host || (host[1] !== undefined && !isIPv6(host[1]))) return false;
  }
  // Square brackets belong only in an IPv6 host, and a fragment starts only once.
  return !/[[\]]/.test(iri.slice(authority?.[0].length ?? 0)) && iri.split('#').length <= 2;
}

function termProblem(term) {
  if (term.termType === 'NamedNode') return validIri(term.value) ? null : `<${term.value}> is not a valid absolute IRI`;
  if (term.termType === 'Literal') {
    if (term.language && !LANGUAGE.test(term.language)) return `@${term.language} is not a valid language tag`;
    return termProblem(term.datatype);
  }
  return term.termType === 'BlankNode' ? null : 'a triple term is not supported';
}

/** The first problem in a file's statements, or null when every RDF tool can read them. */
export function statementProblem(quads) {
  for (const item of quads) {
    const problem = termProblem(item.subject) ?? termProblem(item.predicate) ?? termProblem(item.object);
    if (problem) return problem;
  }
  return null;
}
