/**
 * A cited file as snapshots carry it (feature #478, ADR 0067): the source file's line count, with the original text on
 * every collected line and nothing on the others. It is not the source file, so its blob id does not match.
 */
export function citedExtract(source, path) {
  const file = source.cited.files.get(path);
  if (!file) throw new Error(`${source.id}: no lines of ${path} were collected`);
  const lines = new Array(file.lineCount).fill('');
  const place = (startLine, text) => text.split('\n').forEach((line, index) => { lines[startLine - 1 + index] = line; });
  if (file.pageHeader !== null) place(1, file.pageHeader);
  for (const { iri, path: cited, startLine } of source.graphState.evidence.values()) {
    if (cited === path) place(startLine, source.cited.evidence.get(iri).citedText);
  }
  for (const binding of source.cited.bindings) if (binding.path === path) place(binding.startLine, binding.citedText);
  return Buffer.from(`${lines.join('\n')}\n`, 'utf8');
}
