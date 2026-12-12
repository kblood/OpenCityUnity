#!/usr/bin/env node
// check-materials: every committed material renders with a Shader Graph of this repo (URP target) or with URP Lit
// (docs/SLICE_PLAN.md, lane U2 acceptance). Runs in CI and the pre-commit hook.
// Fails (exit 1) when a tracked .mat under Assets/ (Asset Store content excluded):
//   1. references a shader that is neither URP Lit nor a tracked .shadergraph whose target is URP (UniversalTarget), or
//   2. references a .shadergraph that is not tracked (missing from the public repo), or
//   3. references a GameSystems kit graph (KIT_GRAPHS) that kits.lock.json does not pin, or whose fetched copy under
//      Packages/ has another GUID or no URP target (the kits are fetched, not committed: CI checks the pin only).
// The one exception is the sky: URP 17 has no Shader Graph skybox target, so skybox materials may use the built-in
// Skybox/Procedural shader; they are listed in SKY_EXCEPTIONS by path.
// Usage: node tools/check-materials.mjs [--root=<checkout>]
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

/** URP's Lit shader (Packages/com.unity.render-pipelines.universal/Shaders/Lit.shader). */
export const URP_LIT = '933532a4fcc9baf4fa0491de14d08ed7';
/** URP's Unlit shader (mission markers: flat emissive rings). */
export const URP_UNLIT = '650dd9526735d5b46b79224bc6e94025';
/** Built-in Skybox/Procedural, by reference: {fileID: 106, guid: 0000000000000000f000000000000000, type: 0}. */
export const BUILTIN_SKYBOX = /m_Shader:\s*\{fileID:\s*106,\s*guid:\s*0{16}f0{15},\s*type:\s*0\}/;
export const SKY_EXCEPTIONS = ['Assets/OpenCity/Art/Bootstrap/Sky.mat', 'Assets/OpenCity/Look/Settings/Sky.mat'];
/**
 * Shader Graphs of the GameSystems kits (fetched into Packages/<package>/ by tools/fetch-kits.mjs and pinned by sha256 in
 * kits.lock.json), by GUID: their .meta files carry fixed GUIDs.
 */
export const KIT_GRAPHS = {
  '6606f5fbe7d0485e9b989b20a42f237e': { package: 'com.gamesystems.weather', path: 'Runtime/Unity/Shaders/SG_Precipitation.shadergraph' },
};
const SHADER_REF = /m_Shader:\s*\{fileID:\s*(-?\d+),\s*guid:\s*([0-9a-f]{32}),\s*type:\s*(\d)\}/;

/**
 * Problems for a set of files: `files` maps repo path to text for the tracked .mat files, .shadergraph files and their
 * .meta files (plus any fetched kit graph under Packages/); `lock` is kits.lock.json, parsed.
 */
export function checkMaterials(files, lock = null) {
  const problems = [];
  const graphs = new Map(); // guid -> { path, urp }
  for (const [path, text] of files) {
    if (!path.endsWith('.shadergraph.meta')) continue;
    const guid = /^guid:\s*([0-9a-f]{32})/m.exec(text)?.[1];
    const graphPath = path.slice(0, -'.meta'.length);
    const graph = files.get(graphPath);
    if (guid) graphs.set(guid, { path: graphPath, tracked: graph !== undefined, urp: graph !== undefined && graph.includes('UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget') });
  }
  for (const [path, text] of files) {
    if (!path.endsWith('.mat')) continue;
    if (path.startsWith('Assets/AssetStore/')) continue;
    if (SKY_EXCEPTIONS.includes(path) && BUILTIN_SKYBOX.test(text)) continue;
    const ref = SHADER_REF.exec(text);
    if (!ref) { problems.push(`${path}: no shader reference`); continue; }
    const guid = ref[2];
    if (guid === URP_LIT || guid === URP_UNLIT) continue;
    const kit = KIT_GRAPHS[guid];
    if (kit) {
      const pinned = lock?.packages?.[kit.package]?.files ?? {};
      if (!pinned[kit.path] || !pinned[`${kit.path}.meta`]) { problems.push(`${path}: ${kit.package}/${kit.path} is not pinned by kits.lock.json`); continue; }
      const fetched = `Packages/${kit.package}/${kit.path}`;
      const meta = files.get(`${fetched}.meta`), graph = files.get(fetched);
      if (meta !== undefined && /^guid:\s*([0-9a-f]{32})/m.exec(meta)?.[1] !== guid) problems.push(`${path}: ${fetched}.meta has another GUID than ${guid}`);
      else if (graph !== undefined && !graph.includes('UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget')) problems.push(`${path}: ${fetched} has no URP target`);
      continue;
    }
    const graph = graphs.get(guid);
    if (!graph) { problems.push(`${path}: shader ${guid} is neither URP Lit nor a Shader Graph of this repo`); continue; }
    if (!graph.tracked) { problems.push(`${path}: ${graph.path} is not committed`); continue; }
    if (!graph.urp) problems.push(`${path}: ${graph.path} has no URP target`);
  }
  return problems;
}

export function check({ root }) {
  const tracked = execFileSync('git', ['-C', root, 'ls-files', '-z', '--', 'Assets'], { windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 28 })
    .split('\0').filter(p => p.endsWith('.mat') || p.endsWith('.shadergraph') || p.endsWith('.shadergraph.meta'));
  const files = new Map();
  for (const p of tracked) {
    const abs = resolve(root, p);
    // The pre-commit hook sees the index; a staged file deleted from disk is read from the index instead.
    files.set(p, existsSync(abs) ? readFileSync(abs, 'utf8') : execFileSync('git', ['-C', root, 'show', `:${p}`], { windowsHide: true, encoding: 'utf8' }));
  }
  for (const kit of Object.values(KIT_GRAPHS)) {
    for (const p of [`Packages/${kit.package}/${kit.path}`, `Packages/${kit.package}/${kit.path}.meta`]) {
      const abs = resolve(root, p);
      if (existsSync(abs)) files.set(p, readFileSync(abs, 'utf8'));
    }
  }
  const lockFile = resolve(root, 'kits.lock.json');
  const lock = existsSync(lockFile) ? JSON.parse(readFileSync(lockFile, 'utf8')) : null;
  return { problems: checkMaterials(files, lock), materials: tracked.filter(p => p.endsWith('.mat')).length };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const rootArg = process.argv.find(a => a.startsWith('--root='));
  const root = rootArg ? resolve(rootArg.slice(7)) : resolve(fileURLToPath(import.meta.url), '..', '..');
  const { problems, materials } = check({ root });
  if (problems.length) {
    console.error(`check-materials: ${problems.length} problem(s)\n  ${problems.join('\n  ')}`);
    process.exit(1);
  }
  console.log(`check-materials: ${materials} material(s), all Shader Graph (URP) or URP Lit`);
}
