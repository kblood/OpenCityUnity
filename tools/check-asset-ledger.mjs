#!/usr/bin/env node
// check-asset-ledger: every committed asset under Assets/ has an entry in asset-ledger.json with a commercial-safe
// licence (docs/SLICE_PLAN.md 4.6: CC0, MIT, Apache or CC-BY with credit; never NC/ND). Runs in CI and the pre-commit hook.
// An asset is a tracked file under Assets/ (Asset Store content excluded) with one of ASSET_EXTENSIONS: textures,
// models, audio, video, fonts, binary data, materials, shaders and shader graphs. Code (.cs), metas and Unity settings are
// not assets here. A ledger entry covers exact paths, or every file under a folder when the path ends in "/".
// Explicit ledger paths outside Assets/ can also record the provenance of asset sources.
// Fails (exit 1) when:
//   1. an asset has no entry, or an entry's licence is not in the allow-list;
//   2. an entry pins a sha256 that the committed (staged) file no longer has;
//   3. an entry names a path that matches no tracked file (a stale entry).
// Usage: node tools/check-asset-ledger.mjs [--root=<checkout>]
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const LICENCES = ['CC0-1.0', 'MIT', 'Apache-2.0', 'CC-BY-4.0', 'OFL-1.1'];
export const ASSET_EXTENSIONS = /\.(png|jpe?g|tga|tiff?|exr|hdr|psd|webp|ktx2?|dds|fbx|obj|glb|gltf|blend|dae|wav|ogg|mp3|flac|aiff?|mp4|webm|ttf|otf|bytes|mat|shader|hlsl|cginc|shadergraph|shadersubgraph)$/i;

const covers = (entryPath, file) => entryPath.endsWith('/') ? file.startsWith(entryPath) : file === entryPath;

/** Problems for a ledger and the tracked files ({ path, sha256() } list). */
export function checkLedger(ledger, files) {
  const problems = [];
  const entries = ledger?.entries ?? [];
  if (!Array.isArray(entries)) return ['asset-ledger.json: entries must be an array'];
  entries.forEach((entry, i) => {
    const name = `entry ${i} (${(entry.paths ?? []).join(', ')})`;
    if (!Array.isArray(entry.paths) || entry.paths.length === 0) problems.push(`${name}: no paths`);
    if (!LICENCES.includes(entry.licence)) problems.push(`${name}: licence ${entry.licence ?? '(none)'} is not one of ${LICENCES.join(', ')}`);
    if (!entry.author || !entry.source) problems.push(`${name}: author and source are required`);
    for (const p of entry.paths ?? []) {
      if (!files.some(f => covers(p, f.path))) problems.push(`${name}: ${p} matches no tracked file (stale entry)`);
    }
    for (const [p, sha] of Object.entries(entry.sha256 ?? {})) {
      const file = files.find(f => f.path === p);
      if (!file) problems.push(`${name}: sha256 pinned for ${p}, which is not tracked`);
      else if (file.sha256() !== sha) problems.push(`${name}: ${p} changed (sha256 ${file.sha256()}, ledger ${sha}); update the entry with the new provenance`);
    }
  });
  for (const f of files) {
    if (!f.path.startsWith('Assets/') || f.path.startsWith('Assets/AssetStore/') || !ASSET_EXTENSIONS.test(f.path)) continue;
    if (!entries.some(e => (e.paths ?? []).some(p => covers(p, f.path)))) problems.push(`${f.path}: no entry in asset-ledger.json`);
  }
  return problems;
}

export function check({ root }) {
  const ledgerPath = resolve(root, 'asset-ledger.json');
  if (!existsSync(ledgerPath)) return { problems: ['asset-ledger.json missing'], assets: 0 };
  let ledger;
  try { ledger = JSON.parse(readFileSync(ledgerPath, 'utf8')); }
  catch (error) { return { problems: [`asset-ledger.json is not valid JSON: ${error.message}`], assets: 0 }; }
  const sourcePaths = Array.isArray(ledger.entries) ? ledger.entries.flatMap(entry =>
    Array.isArray(entry.paths) ? entry.paths.filter(path => typeof path === 'string' && !path.startsWith('Assets/')) : []
  ) : [];
  const pathspecs = [...new Set(sourcePaths)].map(path => `:(literal)${path}`);
  const tracked = execFileSync('git', ['-C', root, 'ls-files', '-z', '--', 'Assets', ...pathspecs], { windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 28 }).split('\0').filter(Boolean);
  // A pin is on the content git stores (the staged blob), not the checked-out file: a text file's line endings depend on the
  // clone's core.autocrlf, the blob's do not. The working file is the fallback only when git cannot show the blob.
  const files = tracked.map(path => ({
    path,
    sha256: () => {
      let data;
      try { data = execFileSync('git', ['-C', root, 'cat-file', 'blob', `:${path}`], { windowsHide: true, maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'ignore'] }); }
      catch { data = readFileSync(resolve(root, path)); }
      return createHash('sha256').update(data).digest('hex');
    },
  }));
  return { problems: checkLedger(ledger, files), assets: files.filter(f => f.path.startsWith('Assets/') && ASSET_EXTENSIONS.test(f.path) && !f.path.startsWith('Assets/AssetStore/')).length };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const rootArg = process.argv.find(a => a.startsWith('--root='));
  const root = rootArg ? resolve(rootArg.slice(7)) : resolve(fileURLToPath(import.meta.url), '..', '..');
  const { problems, assets } = check({ root });
  if (problems.length) {
    console.error(`check-asset-ledger: ${problems.length} problem(s)\n  ${problems.join('\n  ')}`);
    process.exit(1);
  }
  console.log(`check-asset-ledger: ${assets} asset(s), every one with a ledger entry`);
}
