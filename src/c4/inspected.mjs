import {readAtCommit,verifyCheckout} from './git.mjs';
/**
 * Reads the whole files an architect inspected. The engine checks each one's blob id, so its source's checkout is
 * needed; nothing else a command does needs one (feature #478, ADR 0067).
 */
export function readInspectedFiles({snapshot,checkouts,wanted}) {
  const found=[];
  for (const {sourceId,path} of wanted) {
    const source=snapshot.sources.get(sourceId);
    if (!source) continue;
    const checkout=checkouts.get(sourceId);
    if (!checkout) throw new Error(`inspecting ${path} needs --checkout ${sourceId}=/absolute/path`);
    verifyCheckout(checkout,source.url,source.commit);
    const text=readAtCommit(checkout,source.commit,path);
    if (text!==null) found.push({sourceId,path,bytes:Buffer.from(text,'utf8')});
  }
  return found;
}
