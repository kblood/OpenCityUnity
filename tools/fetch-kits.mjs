#!/usr/bin/env node
// Fetch the pinned GameSystems Unity kits into Packages/<name>/ (embedded packages, gitignored), verified by sha256 against
// kits.lock.json. GameSystems is too large for a Unity git-URL dependency (it clones the whole repository), so this takes a
// shallow, blob-filtered, sparse checkout of unity/Packages/<name> only (GameSystems unity/README.md).
//
//   node tools/fetch-kits.mjs                          fetch what kits.lock.json pins (no-op when Packages/ already matches)
//   node tools/fetch-kits.mjs --check                  verify only; exit 1 on a missing or different file
//   node tools/fetch-kits.mjs --update <ref> [name..]  re-pin to a GameSystems commit or tag (default packages: the locked set)
//   --from <dir>                                        read from a local GameSystems clone that has the commit (no network)
//
// Unity picks up every package folder under Packages/ as an embedded package; the kits carry their own stable-GUID .meta files.
import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { join, relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';
import { lockedFiles, pruneLocked, sha256File, verifyLocked } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const REPO = 'https://github.com/kblood/GameSystems.git';
const LOCK = join(ROOT, 'kits.lock.json');
const say = m => console.log(`fetch-kits: ${m}`);
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { windowsHide: true, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 26 }).trim();

/** A checkout of `ref` with only unity/Packages/<names> materialised. Returns { dir, commit }. */
function checkout(ref, names, from) {
  const dir = join(ROOT, '.cache', 'gamesystems');
  mkdirSync(dir, { recursive: true });
  if (!existsSync(join(dir, '.git'))) { git(dir, 'init', '--quiet'); git(dir, 'remote', 'add', 'origin', from ? resolve(from) : REPO); }
  else git(dir, 'remote', 'set-url', 'origin', from ? resolve(from) : REPO);
  git(dir, 'config', 'core.autocrlf', 'false'); // the exact blob bytes, so the sha256 pins match on every machine
  git(dir, 'sparse-checkout', 'set', '--no-cone', ...names.map(n => `/unity/Packages/${n}/`));
  const isSha = /^[0-9a-f]{40}$/.test(ref);
  const refspec = isSha ? ref : ref.startsWith('refs/') ? ref : `refs/tags/${ref}`;
  try { git(dir, 'fetch', '--quiet', '--depth', '1', '--filter=blob:none', '--no-tags', 'origin', refspec); }
  catch (error) {
    if (isSha || ref.startsWith('refs/')) throw error;
    git(dir, 'fetch', '--quiet', '--depth', '1', '--filter=blob:none', '--no-tags', 'origin', `refs/heads/${ref}`);
  }
  git(dir, 'checkout', '--quiet', '--force', '--detach', 'FETCH_HEAD');
  return { dir, commit: git(dir, 'rev-parse', 'HEAD') };
}

const listFiles = dir => {
  const out = [];
  const walk = d => { for (const e of readdirSync(d, { withFileTypes: true })) { const p = join(d, e.name); if (e.isDirectory()) walk(p); else out.push(relative(dir, p).split(sep).join('/')); } };
  walk(dir);
  return out.sort();
};

function install(src, names) {
  for (const name of names) {
    const from = join(src, 'unity', 'Packages', name);
    if (!existsSync(join(from, 'package.json'))) throw new Error(`GameSystems has no unity/Packages/${name}/package.json at that commit`);
    const to = join(ROOT, 'Packages', name);
    rmSync(to, { recursive: true, force: true });
    cpSync(from, to, { recursive: true });
  }
}

async function main() {
  const argv = process.argv.slice(2);
  const opt = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
  const from = opt('--from');
  if (argv.includes('--update')) {
    const ref = opt('--update');
    const old = existsSync(LOCK) ? JSON.parse(readFileSync(LOCK, 'utf8')) : { packages: {} };
    const rest = argv.slice(argv.indexOf('--update') + 2).filter(a => !a.startsWith('--') && a !== from);
    const names = rest.length ? rest : Object.keys(old.packages);
    if (!ref || !names.length) throw new Error('--update <commit|tag> <package> [...]');
    const { dir, commit } = checkout(ref, names, from);
    install(dir, names);
    const packages = {};
    for (const name of names) {
      const pkgDir = join(ROOT, 'Packages', name);
      const version = JSON.parse(readFileSync(join(pkgDir, 'package.json'), 'utf8')).version;
      packages[name] = { version, tag: `${name}/v${version}`, files: Object.fromEntries(listFiles(pkgDir).map(f => [f, sha256File(join(pkgDir, f))])) };
    }
    const lock = { schema: 'opencity-unity.kits-lock.v1', note: 'Written by tools/fetch-kits.mjs --update. Packages/<name>/ is fetched, never committed.',
      repo: REPO, commit, packages };
    writeFileSync(LOCK, `${JSON.stringify(lock, null, 2)}\n`);
    say(`pinned ${names.join(', ')} at ${commit}`);
    return;
  }
  if (!existsSync(LOCK)) { say('no kits.lock.json'); return; }
  const lock = JSON.parse(readFileSync(LOCK, 'utf8'));
  const files = lockedFiles(ROOT).filter(f => f.lock === 'kits.lock.json');
  let bad = verifyLocked(ROOT, files);
  if (argv.includes('--check')) {
    for (const b of bad) console.error(`fetch-kits: ${b.path}: ${b.problem}`);
    process.exitCode = bad.length ? 1 : 0;
    if (!bad.length) say(`${files.length} files match ${lock.commit.slice(0, 10)}`);
    return;
  }
  if (bad.length) {
    const names = [...new Set(bad.map(b => b.path.split('/')[1]))];
    say(`fetching ${names.join(', ')} at ${lock.commit.slice(0, 10)}`);
    const { dir, commit } = checkout(lock.commit, names, from);
    if (commit !== lock.commit) throw new Error(`fetched ${commit}, the lock pins ${lock.commit}`);
    install(dir, names);
    bad = verifyLocked(ROOT, files);
    if (bad.length) throw new Error(`after fetching, ${bad.length} file(s) still differ from kits.lock.json: ${bad.slice(0, 5).map(b => b.path).join(', ')}`);
  }
  const pruned = pruneLocked(ROOT).filter(p => p.startsWith('Packages/'));
  say(`${Object.keys(lock.packages).join(', ')} at ${lock.commit.slice(0, 10)}: ${files.length} files verified${pruned.length ? `, ${pruned.length} stale removed` : ''}`);
}

await main();
