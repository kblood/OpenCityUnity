// Locked content: files the repo does not commit but pins by sha256, so a slot or a throwaway checkout can be given exactly
// the lane's copy (docs/SLICE_PLAN.md 4.2: fetched files are verified before any editor start).
//
//   kits.lock.json       GameSystems Unity kits (embedded packages under Packages/<name>/), fetched by tools/fetch-kits.mjs
//   opencity.lock.json   the OpenCity city export (Assets/OpenCity/Imported/CityExport~/), fetched by tools/fetch-opencity.mjs
//   vehicles.lock.json   the slice car models (Assets/OpenCity/Imported/Vehicles/Resources/CarModels/), fetched by tools/fetch-vehicles.mjs
//
// `lockedFiles(root)` lists every pinned file as { path, sha256, lock }, paths relative to the project root with forward slashes.
import { createHash } from 'node:crypto';
import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { dirname, join, relative, sep } from 'node:path';

export const CITY_EXPORT_DIR = 'Assets/OpenCity/Imported/CityExport~';
export const VEHICLES_DIR = 'Assets/OpenCity/Imported/Vehicles/Resources/CarModels';
export const sha256File = file => createHash('sha256').update(readFileSync(file)).digest('hex');
const readJson = file => JSON.parse(readFileSync(file, 'utf8'));

export function lockedFiles(root) {
  const out = [];
  const kits = join(root, 'kits.lock.json');
  if (existsSync(kits)) {
    const lock = readJson(kits);
    for (const [name, pkg] of Object.entries(lock.packages ?? {})) {
      for (const [rel, sha] of Object.entries(pkg.files ?? {})) out.push({ path: `Packages/${name}/${rel}`, sha256: sha, lock: 'kits.lock.json' });
    }
  }
  const city = join(root, 'opencity.lock.json');
  if (existsSync(city)) {
    const lock = readJson(city);
    for (const [rel, sha] of Object.entries(lock.export?.files ?? {})) out.push({ path: `${CITY_EXPORT_DIR}/${rel}`, sha256: sha, lock: 'opencity.lock.json' });
  }
  const vehicles = join(root, 'vehicles.lock.json');
  if (existsSync(vehicles)) {
    const lock = readJson(vehicles);
    for (const [rel, sha] of Object.entries(lock.files ?? {})) out.push({ path: `${VEHICLES_DIR}/${rel}`, sha256: sha, lock: 'vehicles.lock.json' });
  }
  return out;
}

/** The folders that hold only locked files (each kit package, the city export): anything else in them is stale. */
export function lockedDirs(root) {
  const dirs = [];
  const kits = join(root, 'kits.lock.json');
  if (existsSync(kits)) for (const name of Object.keys(readJson(kits).packages ?? {})) dirs.push(`Packages/${name}`);
  if (existsSync(join(root, 'opencity.lock.json'))) dirs.push(CITY_EXPORT_DIR);
  if (existsSync(join(root, 'vehicles.lock.json'))) dirs.push(VEHICLES_DIR);
  return dirs;
}

/**
 * Deletes files under the locked folders of `root` that no lock lists. Returns the paths removed. With `strayKits` (slots only,
 * from syncLocked) it also removes whole Packages/com.gamesystems.* folders the lock does not name: another lane's kit left in a
 * shared slot. Never on a lane checkout: `fetch-kits --update <ref> <name>` writes a lock of the named kits only, and a kit copied
 * in by hand before it is pinned must survive an unrelated city or vehicle fetch.
 */
export function pruneLocked(root, files = lockedFiles(root), { strayKits = false } = {}) {
  const want = new Set(files.map(f => f.path));
  const removed = [];
  const walk = dir => {
    if (!existsSync(dir)) return;
    for (const e of readdirSync(dir, { withFileTypes: true })) {
      const abs = join(dir, e.name);
      if (e.isDirectory()) walk(abs);
      else {
        const rel = relative(root, abs).split(sep).join('/');
        // Unity's own .meta beside a locked asset (the car models are imported in place) is kept with it.
        if (rel.endsWith('.meta') && want.has(rel.slice(0, -5))) continue;
        if (!want.has(rel)) { rmSync(abs, { force: true }); removed.push(rel); }
      }
    }
  };
  for (const d of lockedDirs(root)) walk(join(root, d));
  // A kit folder no lock names (another lane's kit left in a shared slot, whose `git clean` keeps Packages/com.gamesystems.*)
  // would still compile into this lane's project: remove it whole. No kit package is committed, so all of them come from a lock.
  if (strayKits && existsSync(join(root, 'kits.lock.json'))) {
    const kits = new Set(Object.keys(readJson(join(root, 'kits.lock.json')).packages ?? {}));
    const packages = join(root, 'Packages');
    if (existsSync(packages)) for (const e of readdirSync(packages, { withFileTypes: true })) {
      if (!e.isDirectory() || !e.name.startsWith('com.gamesystems.') || kits.has(e.name)) continue;
      rmSync(join(packages, e.name), { recursive: true, force: true });
      removed.push(`Packages/${e.name}/`);
    }
  }
  return removed;
}

/** The locked files that are missing or differ under `root`: [{ path, lock, problem }]. */
export function verifyLocked(root, files = lockedFiles(root)) {
  const bad = [];
  for (const f of files) {
    const abs = join(root, f.path);
    if (!existsSync(abs)) bad.push({ ...f, problem: 'missing' });
    else if (sha256File(abs) !== f.sha256) bad.push({ ...f, problem: 'sha256 differs' });
  }
  return bad;
}

/**
 * Gives `dest` (a slot or a throwaway checkout of the same snapshot) the locked files of `dest`'s own lock files, copied from
 * the lane checkout `from`. Files already right in `dest` are kept (a warm slot keeps its copy). Throws when the lane itself
 * lacks a file or holds a different one: run the fetch tools there first. Returns { copied, kept }.
 */
export function syncLocked(from, dest) {
  const files = lockedFiles(dest);
  let copied = 0, kept = 0;
  const laneBad = verifyLocked(from, files);
  for (const f of files) {
    const target = join(dest, f.path);
    if (existsSync(target) && sha256File(target) === f.sha256) { kept++; continue; }
    const problem = laneBad.find(b => b.path === f.path);
    if (problem) throw new Error(`locked file ${f.path} is ${problem.problem} in the lane checkout (${f.lock}); run node tools/${f.lock === 'kits.lock.json' ? 'fetch-kits' : f.lock === 'vehicles.lock.json' ? 'fetch-vehicles' : 'fetch-opencity'}.mjs there first`);
    mkdirSync(dirname(target), { recursive: true });
    copyFileSync(join(from, f.path), target);
    copied++;
  }
  const pruned = pruneLocked(dest, files, { strayKits: true }).length;
  return { copied, kept, pruned, files: files.length };
}
