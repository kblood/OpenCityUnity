#!/usr/bin/env node
// check-asset-store: the public repo never contains Unity Asset Store content, or a reference to it (ASSET_STORE.md).
// Runs as the pre-commit hook (tools/hooks/pre-commit) and in CI. It reads what git would commit (the index), not the
// working tree, so a staged file is caught even if it was deleted from disk afterwards.
// Fails (exit 1) when:
//   1. a tracked path is under Assets/AssetStore/ (or is Assets/AssetStore.meta);
//   2. a tracked path is listed in the local, untracked asset-store.local.json ({ "paths": ["Assets/SomePublisher/", ...] })
//      for packages that insist on their own top-level folder;
//   3. a tracked text asset (.unity .prefab .asset .mat .controller .anim .meta ...) references a GUID that belongs to
//      Asset Store content on this machine (the .meta files under Assets/AssetStore/ and the listed paths), so the
//      public project would build with missing references;
//   4. a tracked file is over --max-mb (default 5 MB; docs/SLICE_PLAN.md 4.2).
// Usage: node tools/check-asset-store.mjs [--max-mb=5] [--root=<checkout>]
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const STORE = 'Assets/AssetStore';
const TEXT_ASSET = /\.(unity|prefab|asset|mat|controller|overrideController|anim|playable|mask|meta|lighting|preset|spriteatlas|terrainlayer|renderTexture|physicMaterial|physicsMaterial|shadergraph|shadersubgraph|vfx|asmdef|asmref|inputactions)$/;

export function isStorePath(path, localPaths = []) {
  const p = path.replace(/\\/g, '/');
  if (p === `${STORE}.meta` || p.startsWith(`${STORE}/`)) return true;
  return localPaths.some(prefix => {
    const q = prefix.replace(/\\/g, '/').replace(/\/+$/, '');
    return p === q || p === `${q}.meta` || p.startsWith(`${q}/`);
  });
}

/** GUIDs referenced by a Unity YAML/meta text (guid: <32 hex>). */
export const guidsIn = text => new Set([...String(text).matchAll(/guid:\s*([0-9a-f]{32})/g)].map(m => m[1]));

function localStoreGuids(root, localPaths) {
  const guids = new Map();
  const walk = dir => {
    let entries = [];
    try { entries = readdirSync(dir, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = join(dir, e.name);
      if (e.isDirectory()) walk(p);
      else if (e.name.endsWith('.meta')) {
        const match = /^guid:\s*([0-9a-f]{32})/m.exec(readFileSync(p, 'utf8'));
        if (match) guids.set(match[1], p.slice(root.length + 1).replace(/\\/g, '/'));
      }
    }
  };
  for (const base of [STORE, ...localPaths]) {
    const abs = join(root, base);
    if (existsSync(abs)) walk(abs);
    if (existsSync(`${abs.replace(/[\\/]+$/, '')}.meta`)) {
      const match = /^guid:\s*([0-9a-f]{32})/m.exec(readFileSync(`${abs.replace(/[\\/]+$/, '')}.meta`, 'utf8'));
      if (match) guids.set(match[1], `${base}.meta`);
    }
  }
  return guids;
}

export function check({ root, maxMb = 5 }) {
  const problems = [];
  const git = (args, input) => execFileSync('git', ['-C', root, ...args], { windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 30, input });
  let localPaths = [];
  const manifest = join(root, 'asset-store.local.json');
  if (existsSync(manifest)) {
    try { localPaths = JSON.parse(readFileSync(manifest, 'utf8')).paths ?? []; }
    catch (error) { problems.push(`asset-store.local.json is not valid JSON: ${error.message}`); }
  }
  // Index entries: "<mode> <blob> <stage>\t<path>"
  const entries = git(['ls-files', '-s', '-z']).split('\0').filter(Boolean).map(line => {
    const [meta, path] = line.split('\t');
    const [, blob] = meta.split(' ');
    return { blob, path };
  });
  for (const { path } of entries) {
    if (isStorePath(path, localPaths)) problems.push(`Asset Store content is tracked: ${path} (git rm --cached it; see ASSET_STORE.md)`);
  }
  // Sizes of every blob in one batch call.
  const sizes = git(['cat-file', '--batch-check=%(objectname) %(objectsize)'], entries.map(e => e.blob).join('\n') + '\n')
    .split('\n').filter(Boolean).map(line => Number(line.split(' ')[1]));
  entries.forEach((entry, i) => {
    if (sizes[i] > maxMb * 1024 * 1024) problems.push(`${entry.path} is ${(sizes[i] / 1048576).toFixed(1)} MB, over the ${maxMb} MB cap (Release asset + assets.lock.json instead)`);
  });
  const storeGuids = localStoreGuids(root, localPaths);
  if (storeGuids.size) {
    for (const { blob, path } of entries) {
      if (!TEXT_ASSET.test(path) || isStorePath(path, localPaths)) continue;
      const text = git(['cat-file', 'blob', blob]);
      for (const guid of guidsIn(text)) {
        if (storeGuids.has(guid) && !(path.endsWith('.meta') && text.startsWith(`fileFormatVersion: 2\nguid: ${guid}`))) {
          problems.push(`${path} references ${storeGuids.get(guid)} (guid ${guid}), which is local Asset Store content`);
        }
      }
    }
  }
  return { problems, tracked: entries.length, storeGuids: storeGuids.size };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const opts = Object.fromEntries(process.argv.slice(2).map(a => a.replace(/^--/, '').split('=')));
  let root = opts.root ? resolve(opts.root) : null;
  if (!root) root = resolve(execFileSync('git', ['rev-parse', '--show-toplevel'], { windowsHide: true, encoding: 'utf8' }).trim());
  const { problems, tracked, storeGuids } = check({ root, maxMb: Number(opts['max-mb'] ?? 5) });
  if (problems.length) {
    console.error(`check-asset-store: FAILED (${problems.length})`);
    for (const p of problems) console.error(`  - ${p}`);
    process.exitCode = 1;
  } else {
    console.error(`check-asset-store: ok (${tracked} tracked files, ${storeGuids} local Asset Store GUIDs checked)`);
  }
}
