import {createHash} from 'node:crypto';
import {readAtCommit,verifyCheckout} from './git.mjs';
import {loadSourceGraph} from './graph.mjs';
import {DECLARATION_PATH,declaredNamespace,parseDeclarationFile,validateDeclarations} from '../relationships.mjs';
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
function relationshipNamesFor({source,configEntry,checkout,catalog,divisionNamespace}) {
  if (!divisionNamespace) return null;
  const options={coreNamespace:divisionNamespace,otherNamespaces:catalog.sources.filter(s=>s.id!==source.id).map(s=>s.namespace).filter(Boolean)};
  let result;
  if ((source.origin??'registered')!=='granted') {
    if (configEntry.relationshipNames===undefined) return null;
    result=validateDeclarations(configEntry.relationshipNames,{...options,file:`sources.json (${source.id})`});
  } else {
    const text=readAtCommit(checkout,source.commit,DECLARATION_PATH);
    if (text===null) return null;
    result=parseDeclarationFile(text,options);
  }
  if (result.problems.length) return {invalid:true};
  const namespace=declaredNamespace(result.declarations,divisionNamespace);
  return namespace ? {namespace} : null;
}
export function loadSnapshot({divisionRoot,catalogCommit,checkouts}) {
  const raw=readAtCommit(divisionRoot,catalogCommit,'dist/catalog.json');
  const manifestRaw=readAtCommit(divisionRoot,catalogCommit,'sources.json');
  if (!raw || !manifestRaw) throw new Error('missing published catalog or sources');
  const catalog=JSON.parse(raw), manifest=JSON.parse(manifestRaw);
  if (!Array.isArray(catalog.sources) || !Array.isArray(manifest.sources)) throw new Error('invalid source inventory');
  const configMap=sourceInventory(catalog,manifest);
  const divisionNamespace=divisionNamespaceAt(divisionRoot,catalogCommit);
  const entries=[...catalog.sources].sort((a,b)=>a.id < b.id ? -1 : a.id > b.id ? 1 : 0);
  const sources=new Map();
  for (const source of entries) {
    const configEntry=configMap.get(source.id), checkout=checkouts?.get(source.id);
    verifyCheckout(checkout,configEntry.url,source.commit);
    const configRaw=readAtCommit(checkout,source.commit,'ontology.config.json');
    const config=configRaw ? JSON.parse(configRaw) : {};
    const relationshipNames=relationshipNamesFor({source,configEntry,checkout,catalog,divisionNamespace});
    sources.set(source.id,{id:source.id,commit:source.commit,checkout,config,relationshipNames,graphState:loadSourceGraph({checkout,commit:source.commit,config})});
  }
  return {id:{catalogCommit,catalogSha256:createHash('sha256').update(raw).digest('hex'),sources:entries.map(({id,commit})=>({id,commit}))},catalog,sources};
}
