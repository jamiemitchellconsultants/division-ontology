import {createHash} from 'node:crypto';
import {readAtCommit} from './git.mjs';
import {interpretSourceGraph} from './graph.mjs';
import {GRAPHS_FILE,collectedStatements,parseGraphs,readCited} from '../collected-graph-format.mjs';
import {declaredNamespace,parseDeclarationFile,validateDeclarations} from '../relationships.mjs';
// Registered sources must match sources.json exactly; granted sources have no manifest entry (ADR 0012),
// so their clone URL is derived from the repository id.
export function sourceInventory(catalog, manifest) {
  const configMap=new Map(manifest.sources.map(s=>[s.id,s]));
  const registered=catalog.sources.filter(s=>(s.origin??'registered')!=='granted'), granted=catalog.sources.filter(s=>s.origin==='granted');
  if (configMap.size!==manifest.sources.length || new Set(catalog.sources.map(s=>s.id)).size!==catalog.sources.length || registered.length!==configMap.size || registered.some(s=>!configMap.has(s.id)) || granted.some(s=>configMap.has(s.id))) throw new Error('catalog and source inventory mismatch');
  for (const s of granted) configMap.set(s.id,{id:s.id,url:`https://github.com/${s.id}`});
  return configMap;
}
function divisionNamespaceAt(divisionRoot,catalogCommit) {
  const raw=readAtCommit(divisionRoot,catalogCommit,'division.json');
  try { return raw ? (JSON.parse(raw).namespace ?? null) : null; } catch { return null; }
}
// B6, ADR 0056: a source's relationship name declaration for this division, {namespace}, {invalid:true} or null.
function relationshipNamesFor({source,configEntry,declaration,catalog,divisionNamespace}) {
  if (!divisionNamespace) return null;
  const options={coreNamespace:divisionNamespace,otherNamespaces:catalog.sources.filter(s=>s.id!==source.id).map(s=>s.namespace).filter(Boolean)};
  let result;
  if ((source.origin??'registered')!=='granted') {
    if (configEntry.relationshipNames===undefined) return null;
    result=validateDeclarations(configEntry.relationshipNames,{...options,file:`sources.json (${source.id})`});
  } else {
    if (declaration===null) return null;
    result=parseDeclarationFile(declaration,options);
  }
  if (result.problems.length) return {invalid:true};
  const namespace=declaredNamespace(result.declarations,divisionNamespace);
  return namespace ? {namespace} : null;
}
const UNAVAILABLE={'graph-not-enabled':'Source graph not enabled','graph-absent':'Source graph absent at pinned commit','graph-not-collected':'Source graph was not collected before the source became unreadable'};
function graphStateFor(source,statements,cited) {
  if (source.graph.status!=='available') {
    const {code,detail}=source.graph.reason;
    return {status:'unavailable',reason:UNAVAILABLE[code]??`Source graph is invalid: ${detail}`,nodes:new Map(),assertions:new Map(),evidence:new Map(),coverage:[]};
  }
  try { return interpretSourceGraph({quads:statements,evidenceSelectors:cited.evidenceSelectors,fileAt:path=>cited.files.get(path)}); }
  catch (error) { throw new Error(`${source.id}: collected graph in dist/graphs.nq is not valid: ${error.message}`,{cause:error}); }
}
/** Builds the snapshot of one division commit from the division repository alone (feature #478, ADR 0067). */
export function loadSnapshot({divisionRoot,catalogCommit}) {
  const raw=readAtCommit(divisionRoot,catalogCommit,'dist/catalog.json');
  const manifestRaw=readAtCommit(divisionRoot,catalogCommit,'sources.json');
  if (!raw || !manifestRaw) throw new Error('missing published catalog or sources');
  const catalog=JSON.parse(raw), manifest=JSON.parse(manifestRaw);
  if (!Array.isArray(catalog.sources) || !Array.isArray(manifest.sources)) throw new Error('invalid source inventory');
  const configMap=sourceInventory(catalog,manifest);
  const graphsRaw=readAtCommit(divisionRoot,catalogCommit,`dist/${GRAPHS_FILE}`);
  if (graphsRaw===null || catalog.sources.some(source=>!source.graph)) throw new Error(`division commit ${catalogCommit} was published before source graphs were collected; run the catalog sync, then use the commit it produces`);
  const graphs=parseGraphs(graphsRaw);
  const divisionNamespace=divisionNamespaceAt(divisionRoot,catalogCommit);
  const entries=[...catalog.sources].sort((a,b)=>a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
  const sources=new Map();
  for (const source of entries) {
    const configEntry=configMap.get(source.id), collected=collectedStatements(graphs,source.id,source.commit);
    if (source.graph.status==='available' && !collected) throw new Error(`${source.id}: collected graph is missing from dist/${GRAPHS_FILE}`);
    const cited=readCited(collected?.cited??[]);
    const relationshipNames=relationshipNamesFor({source,configEntry,declaration:cited.relationshipNames,catalog,divisionNamespace});
    sources.set(source.id,{id:source.id,commit:source.commit,retired:source.retired===true,url:configEntry.url,config:cited.evidenceSelectors?{sourceGraph:{evidence:cited.evidenceSelectors}}:{},relationshipNames,cited,graphState:graphStateFor(source,collected?.statements??[],cited)});
  }
  return {id:{catalogCommit,catalogSha256:createHash('sha256').update(raw).digest('hex'),sources:entries.map(({id,commit})=>({id,commit}))},catalog,sources};
}
