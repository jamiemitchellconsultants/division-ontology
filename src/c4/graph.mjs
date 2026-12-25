import {Parser, Store, DataFactory} from 'n3';
import {createHash} from 'node:crypto';
import {listAtCommit,readAtCommit,readBytesAtCommit} from './git.mjs';
import {statementProblem} from '../valid-statements.mjs';
const K='https://ontology-kit.dev/schema#', RDF='http://www.w3.org/1999/02/22-rdf-syntax-ns#', RDFS='http://www.w3.org/2000/01/rdf-schema#';
const XSD = 'http://www.w3.org/2001/XMLSchema#';
const EVIDENCE_ROLES = ['implementation', 'test', 'selected-document', 'ontology', 'deployment'];
const DESIGN_STATUSES = new Map([
  [K + 'behaviour', new Set([K + 'current', K + 'retired'])],
  [K + 'decision', new Set([K + 'proposed', K + 'accepted', K + 'superseded', K + 'deprecated'])],
]);
const DESIGN_SUCCESSORS = new Set([K + 'replaced-by', K + 'superseded-by']);
const n=DataFactory.namedNode;
export function matches(selector,path) {
  if (typeof selector!=='string' || selector.startsWith('/') || selector.split('/').includes('..')) throw new Error('invalid selector');
  let pattern='^';
  for(let i=0;i<selector.length;i++) { const c=selector[i]; if(c==='*') { if(selector[i+1]==='*') {i++; if(selector[i+1]==='/') {i++; pattern+='(?:.*/)?';} else pattern+='.*';} else pattern+='[^/]*'; } else if(c==='?') pattern+='[^/]'; else pattern+=c.replace(/[.*+?^${}()|[\]\\]/g,'\\$&'); }
  return new RegExp(pattern+'$').test(path);
}
export function coverageFor(graph,path) {
  const found=graph.coverage.filter(c=>matches(c.selector,path)).sort((a,b)=>b.priority-a.priority);
  if (!found.length) return {status:'unknown',reason:'No matching coverage selector'};
  if(found[1]?.priority===found[0].priority && found[1].status!==found[0].status) throw new Error('conflicting coverage priority');
  const c=found[0]; return {status:c.status,reason:c.reason,coverageIri:c.iri};
}
const unavailable=reason=>({status:'unavailable',reason,nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]});
/** The Ontology Kit's line count: LF bytes, plus one when a non-empty file does not end in LF (ADR 0060). */
export const kitLineCount=text=>text.split('\n').length-1+(text.length>0&&!text.endsWith('\n')?1:0);
const blobOf=bytes=>createHash('sha1').update(`blob ${bytes.length}\0`).update(bytes).digest('hex');
const utf8=new TextDecoder('utf-8',{fatal:true,ignoreBOM:true});
function textOf(bytes) {try {return utf8.decode(bytes);} catch {return null;}}
/** Reads one file at a commit once, with its blob id and line count; null when it is absent. text is null when it is not UTF-8. */
export function pinnedReader(checkout,commit) {
  const reads=new Map();
  return path=>{
    if(!reads.has(path)) {const bytes=readBytesAtCommit(checkout,commit,path), text=bytes&&textOf(bytes); reads.set(path,bytes&&{text,blobId:blobOf(bytes),lineCount:text===null?0:kitLineCount(text)});}
    return reads.get(path);
  };
}
/**
 * Loads a source's graph from an open checkout and verifies every citation against the whole file. Relative addresses are
 * resolved against baseIRI, the source's namespace, as they are in its ontology.
 */
export function loadSourceGraph({checkout,commit,config,baseIRI,read=pinnedReader(checkout,commit)}) {
  const cfg=config?.sourceGraph;
  if(!cfg?.enabled) return unavailable('Source graph not enabled');
  const entries=listAtCommit(checkout,commit,cfg.root);
  if(!entries.length) return unavailable('Source graph absent at pinned commit');
  const names=entries.filter(f=>f.endsWith('.ttl') && !f.endsWith('/graph-schema.ttl'));
  if(!names.length) throw new Error('present source graph has no Turtle data');
  // Read outside the parse guard, so a git failure is never reported as invalid Turtle (feature #441, ADR 0062).
  const files=names.map(file=>{const text=readAtCommit(checkout,commit,file); let quads; try {quads=new Parser({baseIRI}).parse(text);} catch(e) {throw new Error(`invalid Turtle in ${file}: ${e.message}`);} const problem=statementProblem(quads); if(problem) throw new Error(`${file}: ${problem}`); return {file,quads};});
  return {...interpretSourceGraph({quads:files.flatMap(f=>f.quads),evidenceSelectors:cfg.evidence,fileAt:read}),files};
}
/**
 * Validates graph statements and returns the in-memory graph (ADR 0067). fileAt gives a cited file's blobId and
 * lineCount: from the whole file when the graph is collected, and from dist/graphs.nq when a snapshot is built.
 */
export function interpretSourceGraph({quads,evidenceSelectors,fileAt}) {
  const store=new Store(quads);
  const objects=(subject,predicate)=>store.getObjects(n(subject),n(predicate),null);
  const one=(subject,predicate,type,optional=false)=>{const values=objects(subject,predicate); if(optional && !values.length) return undefined; if(values.length!==1 || values[0].termType!==type) throw new Error(`invalid ${predicate} on ${subject}`); return values[0].value;};
  const resources=type=>store.getSubjects(n(RDF+'type'),n(K+type),null).map(x=>{if(x.termType!=='NamedNode') throw new Error('graph resource must have named IRI'); return x.value;});
  const manifests = store.getSubjects(n(RDF + 'type'), n(K + 'SourceKnowledgeGraph'), null);
  if (manifests.length !== 1 || manifests[0].termType !== 'NamedNode') {
    throw new Error('invalid source graph manifest');
  }
  const [version, extraVersion] = objects(manifests[0].value, K + 'schemaVersion');
  // The bundled schema 1 fixtures encode the version as a plain literal.
  const validDatatype = version?.termType === 'Literal' &&
    (version.datatype.value === XSD + 'integer' ||
      (version.value === '1' && version.datatype.value === XSD + 'string'));
  if (!validDatatype || extraVersion || (version.value !== '1' && version.value !== '2')) {
    throw new Error('invalid graph schema version');
  }
  const schemaVersion = Number(version.value);
  const designStatusSubjects = store.getSubjects(n(K + 'designStatus'), null, null);
  if (schemaVersion === 1 && designStatusSubjects.length) {
    throw new Error(`designStatus requires graph schema version 2 on ${designStatusSubjects[0].value}`);
  }
  const nodes=new Map(), assertions=new Map(), evidence=new Map(), coverage=[];
  for(const iri of resources('GraphCoverage')) {
    const selector=one(iri,K+'pathSelector','Literal'), statusIri=one(iri,K+'status','NamedNode'), status=statusIri.startsWith(K)?statusIri.slice(K.length):'', priority=Number(one(iri,K+'priority','Literal')), reason=one(iri,K+'reason','Literal',true);
    if(!['covered','unknown','excluded'].includes(status) || !Number.isSafeInteger(priority) || (status!=='covered'&&!reason)) throw new Error('invalid graph coverage');
    matches(selector,''); coverage.push({iri,selector,status,priority,reason});
  }
  // Line counts are kept by path, beside the evidence, so the impact engine's evidence input is unchanged (feature #441).
  const lineCounts=new Map();
  const graph={status:'available',schemaVersion,nodes,assertions,evidence,coverage,lineCounts};
  for(const iri of resources('GraphEvidence')) {
    const path=one(iri,K+'path','Literal'), startLine=Number(one(iri,K+'startLine','Literal')), endLine=Number(one(iri,K+'endLine','Literal')), blobId=one(iri,K+'blobId','Literal'), roleIri=one(iri,K+'role','NamedNode');
    const role = EVIDENCE_ROLES.find(key =>
      roleIri === K + 'role-' + key || (schemaVersion === 1 && roleIri === K + key));
    if (!role) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
    const file=fileAt(path);
    if(!file) throw new Error(`evidence path missing: ${path} on ${iri}`);
    if(file.blobId!==blobId) throw new Error(`evidence blob mismatch: ${path} on ${iri}`);
    if(file.text===null) throw new Error(`evidence file is not UTF-8 text: ${path} on ${iri}`);
    if(!Number.isSafeInteger(startLine)||!Number.isSafeInteger(endLine)||startLine<1||endLine<startLine||endLine>file.lineCount) throw new Error(`invalid evidence line range: ${path} lines ${startLine}-${endLine} on ${iri}`);
    if(!Array.isArray(evidenceSelectors?.[role]) || !evidenceSelectors[role].some(selector=>matches(selector,path))) throw new Error(`evidence role selector mismatch on ${iri}: ${roleIri}`);
    // Evidence outside covered areas is kept, and reported as a gap (feature #478); conflicting coverage is refused.
    coverageFor(graph,path);
    evidence.set(iri,{iri,path,startLine,endLine,blobId,role});
    lineCounts.set(path,file.lineCount);
  }
  for (const iri of resources('GraphNode')) {
    const kind = one(iri, K + 'kind', 'NamedNode');
    const statuses = DESIGN_STATUSES.get(kind);
    const hasNodeEvidence = objects(iri, K + 'evidence').length > 0;
    if (schemaVersion === 1 && (statuses || hasNodeEvidence)) {
      throw new Error(`design records require graph schema version 2 on ${iri}`);
    }
    const node = { iri, kind, label: one(iri, RDFS + 'label', 'Literal'), denotes: one(iri, K + 'denotes', 'NamedNode', true) };
    if (statuses) {
      const designStatus = one(iri, K + 'designStatus', 'NamedNode');
      if (!statuses.has(designStatus)) throw new Error(`invalid designStatus ${designStatus} on ${iri}`);
      const evidenceIri = one(iri, K + 'evidence', 'NamedNode');
      if (evidence.get(evidenceIri)?.role !== 'selected-document') {
        throw new Error(`invalid selected-document evidence ${evidenceIri} on ${iri}`);
      }
      node.designStatus = designStatus;
      node.evidenceIris = [evidenceIri];
    } else if (hasNodeEvidence) {
      throw new Error(`node evidence requires a behaviour or decision on ${iri}`);
    }
    nodes.set(iri, node);
  }
  for (const subject of designStatusSubjects) {
    if (subject.termType !== 'NamedNode' || !DESIGN_STATUSES.has(nodes.get(subject.value)?.kind)) {
      throw new Error(`designStatus requires a behaviour or decision on ${subject.value}`);
    }
  }
  for(const iri of resources('GraphAssertion')) {
    const subject=one(iri,K+'subject','NamedNode'), object=one(iri,K+'object','NamedNode'), relationship=one(iri,K+'relationship','NamedNode'), basisIri=one(iri,K+'basis','NamedNode'), basis=basisIri.startsWith(K)?basisIri.slice(K.length):'', evidenceIris=objects(iri,K+'evidence').map(x=>{if(x.termType!=='NamedNode') throw new Error('invalid evidence reference');return x.value;}).sort();
    if (schemaVersion === 1 && DESIGN_SUCCESSORS.has(relationship)) {
      throw new Error(`design relationship ${relationship} requires graph schema version 2 on ${iri}`);
    }
    if(!nodes.has(subject)||!nodes.has(object)||!['direct','inferred'].includes(basis)||!evidenceIris.length||evidenceIris.some(x=>!evidence.has(x))) throw new Error('invalid graph assertion references');
    assertions.set(iri,{iri,subject,object,relationship,basis,evidenceIris});
  }
  return graph;
}
// One gap for each cited range outside covered areas. The workspace shows only a gap's code and reason, so the reason names the file, lines and area.
function uncoveredEvidence(sourceId,graph) {
 const gaps=new Map();
 for(const {path,startLine,endLine} of graph.evidence.values()) {
  const {status,reason,coverageIri}=coverageFor(graph,path);
  if(status==='covered') continue;
  gaps.set(JSON.stringify([path,startLine,endLine]),{code:'evidence-uncovered',sourceId,...(coverageIri?{coverageIri}:{}),reason:`${path} lines ${startLine}-${endLine} are cited from an area marked ${status}: ${reason}`});
 }
 return [...gaps.values()];
}
export function coverageGaps(snapshot) {
 const gaps=[];
 for(const source of snapshot.sources.values()) {
  const graph=source.graphState;
  if(source.retired) gaps.push({code:'source-retired',sourceId:source.id,reason:`Source is retired; its data is as last imported at commit ${source.commit}`});
  if(graph?.status!=='available') {gaps.push({code:'graph-unavailable',sourceId:source.id,reason:graph?.reason??'Graph unavailable'});continue;}
  for(const c of graph.coverage ?? []) if(c.status!=='covered') gaps.push({code:'coverage-'+c.status,sourceId:source.id,coverageIri:c.iri,selector:c.selector,reason:c.reason});
  gaps.push(...uncoveredEvidence(source.id,graph));
 }
 return gaps.sort((a,b)=>JSON.stringify(a)<JSON.stringify(b)?-1:JSON.stringify(a)>JSON.stringify(b)?1:0);
}
export function coverageInventory(snapshot) {
 const records=[];
 for(const source of snapshot.sources.values()) for(const entry of source.graphState?.coverage??[]) records.push({sourceId:source.id,...entry});
 return records.sort((a,b)=>JSON.stringify(a)<JSON.stringify(b)?-1:JSON.stringify(a)>JSON.stringify(b)?1:0);
}
