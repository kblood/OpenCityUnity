#!/usr/bin/env node
// Fetch the pinned OpenCity city export (opencity.city-export.v1, docs/SLICE_PLAN.md 5.1) into
// Assets/OpenCity/Imported/CityExport~/ and verify every file against opencity.lock.json. The folder name ends in "~", so
// Unity never imports the raw export; the editor importer (OpenCity.EditorTools.CityImport) reads it from disk.
//
//   node tools/fetch-opencity.mjs                      fetch what opencity.lock.json pins (no-op when the folder already matches)
//   node tools/fetch-opencity.mjs --check              verify only; exit 1 on a missing or different file
//   node tools/fetch-opencity.mjs --from <checkout>    export from a local OpenCity checkout (must give the pinned hash)
//   node tools/fetch-opencity.mjs --update --from <checkout>   re-pin to that checkout's HEAD (it must be clean and pushed)
//
// Without --from, the pinned commit is checked out under .cache/opencity/<commit> (shallow; OPENCITY_CACHE_DIR moves the
// cache, so several worktrees can share one), its npm packages are installed (`npm ci --ignore-scripts`: OpenCity's
// tools/sync.mjs imports es-module-lexer, and a checkout without node_modules cannot sync), `node tools/fetch-vendor.mjs` runs
// there once (slow: it fetches the vendored GameSystems extensions), then `node tools/city-export.mjs`. The export is
// deterministic, so the lock's sha256s are the check; a mismatch is refused, never patched over.
import { execFileSync, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR, lockedFiles, pruneLocked, sha256File, verifyLocked } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const REPO = 'https://github.com/kblood/OpenCity.git';
const LOCK = join(ROOT, 'opencity.lock.json');
const DEST = join(ROOT, CITY_EXPORT_DIR);
const say = m => console.log(`fetch-opencity: ${m}`);
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { windowsHide: true, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] }).trim();
const node = (cwd, ...args) => execFileSync(process.execPath, args, { windowsHide: true, cwd, stdio: 'inherit' });
const CACHE = process.env.OPENCITY_CACHE_DIR ? resolve(process.env.OPENCITY_CACHE_DIR) : join(ROOT, '.cache', 'opencity');

/** `npm ci` in a cached checkout that has a lockfile and no node_modules (stdin closed, so it can never wait on a prompt). */
function npmInstall(dir) {
  if (existsSync(join(dir, 'node_modules', '.package-lock.json')) || !existsSync(join(dir, 'package-lock.json'))) return;
  say(`installing OpenCity's npm packages in ${dir} (npm ci --ignore-scripts)`);
  const win = process.platform === 'win32';
  const result = spawnSync(win ? 'npm.cmd' : 'npm', ['ci', '--ignore-scripts', '--no-audit', '--no-fund', '--loglevel=error'],
    { windowsHide: true, cwd: dir, stdio: ['ignore', 'inherit', 'inherit'], shell: win, timeout: 15 * 60 * 1000 });
  if (result.status !== 0) throw new Error(`npm ci failed in ${dir} (${result.error?.message ?? `exit ${result.status}`})`);
}

function exportFrom(checkout) {
  node(checkout, 'tools/city-export.mjs', '--out', DEST);
  return JSON.parse(readFileSync(join(DEST, 'city.lock.json'), 'utf8'));
}

function cachedCheckout(commit) {
  const dir = join(CACHE, commit.slice(0, 12));
  mkdirSync(dir, { recursive: true });
  if (!existsSync(join(dir, '.git'))) { git(dir, 'init', '--quiet'); git(dir, 'remote', 'add', 'origin', REPO); }
  git(dir, 'config', 'core.autocrlf', 'false');
  if (!existsSync(join(dir, 'tools', 'city-export.mjs'))) {
    say(`checking out OpenCity ${commit.slice(0, 10)} under ${dir}`);
    git(dir, 'fetch', '--quiet', '--depth', '1', '--no-tags', 'origin', commit);
    git(dir, 'checkout', '--quiet', '--force', '--detach', 'FETCH_HEAD');
  }
  npmInstall(dir);
  if (!existsSync(join(dir, 'src', 'vendor', 'extensions', 'world-layout'))) {
    say('running fetch-vendor there (once per commit; it fetches the vendored GameSystems extensions)');
    node(dir, 'tools/fetch-vendor.mjs');
  }
  return dir;
}

async function main() {
  const argv = process.argv.slice(2);
  const opt = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
  const from = opt('--from') && resolve(opt('--from'));
  if (argv.includes('--update')) {
    if (!from) throw new Error('--update needs --from <OpenCity checkout>');
    const commit = git(from, 'rev-parse', 'HEAD');
    if (git(from, 'status', '--porcelain', '--', 'src', 'tools/city-export.mjs')) throw new Error(`${from} has uncommitted changes in src/ or the exporter`);
    try { git(from, 'merge-base', '--is-ancestor', commit, 'refs/remotes/origin/HEAD'); }
    catch {
      const remote = git(from, 'branch', '-r', '--contains', commit);
      if (!remote) throw new Error(`${commit} is not on any remote branch of ${from}: push it first`);
    }
    const cityLock = exportFrom(from);
    if (cityLock.generator.commit !== commit || cityLock.generator.dirty) throw new Error('the export did not record a clean generator commit');
    const files = { ...cityLock.files, 'city.lock.json': sha256File(join(DEST, 'city.lock.json')) };
    const lock = { schema: 'opencity-unity.opencity-lock.v1', note: 'Written by tools/fetch-opencity.mjs --update. The export is fetched into ' + CITY_EXPORT_DIR + ', never committed.',
      repo: REPO, commit, export: { schema: cityLock.schema, seed: cityLock.seed, world: cityLock.world, exportSha256: cityLock.exportSha256, counts: cityLock.counts,
        files: Object.fromEntries(Object.entries(files).sort(([a], [b]) => (a < b ? -1 : 1))) } };
    writeFileSync(LOCK, `${JSON.stringify(lock, null, 2)}\n`);
    say(`pinned OpenCity ${commit.slice(0, 10)}, export ${cityLock.exportSha256.slice(0, 16)} (${Object.keys(files).length} files)`);
    return;
  }
  if (!existsSync(LOCK)) { say('no opencity.lock.json'); return; }
  const lock = JSON.parse(readFileSync(LOCK, 'utf8'));
  const files = lockedFiles(ROOT).filter(f => f.lock === 'opencity.lock.json');
  let bad = verifyLocked(ROOT, files);
  if (argv.includes('--check')) {
    for (const b of bad.slice(0, 20)) console.error(`fetch-opencity: ${b.path}: ${b.problem}`);
    process.exitCode = bad.length ? 1 : 0;
    if (!bad.length) say(`${files.length} files match OpenCity ${lock.commit.slice(0, 10)} (export ${lock.export.exportSha256.slice(0, 16)})`);
    return;
  }
  if (bad.length) {
    const checkout = from ?? cachedCheckout(lock.commit);
    say(`exporting from ${checkout}`);
    const cityLock = exportFrom(checkout);
    if (cityLock.exportSha256 !== lock.export.exportSha256) {
      throw new Error(`the export hash ${cityLock.exportSha256} is not the pinned ${lock.export.exportSha256} (wrong checkout, or the generator is not deterministic)`);
    }
    bad = verifyLocked(ROOT, files);
    if (bad.length) throw new Error(`after exporting, ${bad.length} file(s) still differ from opencity.lock.json: ${bad.slice(0, 5).map(b => b.path).join(', ')}`);
  }
  const pruned = pruneLocked(ROOT).filter(p => p.startsWith(CITY_EXPORT_DIR));
  say(`OpenCity ${lock.commit.slice(0, 10)}: ${files.length} files verified, export ${lock.export.exportSha256.slice(0, 16)}${pruned.length ? `, ${pruned.length} stale removed` : ''}`);
}

await main();
