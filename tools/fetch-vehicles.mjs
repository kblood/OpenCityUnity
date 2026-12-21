#!/usr/bin/env node
// Lane U5: the cars (Mote, Vireo, Halden; lane car-models: Linden, Skarv, Tolvan) from GameSystems export/vehicles, pinned by sha256 in vehicles.lock.json.
// The models are fetched, their bumpers split out as the browser's sync does, into
// Assets/OpenCity/Imported/Vehicles/Resources/CarModels/<id>.glb (gitignored: 5-16 MB each, over
// the repo's 5 MB per-file cap) and imported by OpenCity.EditorTools.GlbImporter. The car data the game reads (the resolved
// chassis tuning, dimensions, lamp and wheel facts) is committed: --update writes Assets/OpenCity/Vehicles/Resources/CarData/<id>.json
// by running GameSystems' own extensions/vehicle/dynamics-tuning.js on each <id>.vehicle.json, so the numbers are the browser's.
//
//   node tools/fetch-vehicles.mjs                        fetch what vehicles.lock.json pins (no-op when the files already match)
//   node tools/fetch-vehicles.mjs --check                verify only; exit 1 on a missing or different file
//   node tools/fetch-vehicles.mjs --update <ref>         re-pin to a GameSystems commit or tag and rewrite the car data
//   --from <dir>                                          read from a local GameSystems clone that has the commit (no network)
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { VEHICLES_DIR, lockedFiles, pruneLocked, sha256File, verifyLocked } from './locked-content.mjs';
import { splitVehicle } from './vehicles/rig/split.mjs';
import { vehicleSplitRules } from './vehicles/rig/models.mjs';
// Display names as the browser's catalog (src/game/vehicles/catalog.js) shows them; not every vehicle.json carries one.
const NAMES = { mote_hatch: 'Mote Hatch', vireo_coupe: 'Vireo Coupé', halden_suv: 'Halden SUV', linden_saloon: 'Linden Saloon',
  skarv_gt: 'Skarv GT', tolvan_box: 'Tolvan Box Truck' };
// The browser's per-model engine gain (src/game/vehicles/catalog.js ENGINE_GAIN); every other car plays at 1.
const ENGINE_GAIN = { linden_saloon: 0.55 };

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const REPO = 'https://github.com/kblood/GameSystems.git';
const LOCK = join(ROOT, 'vehicles.lock.json');
const DATA_DIR = join(ROOT, 'Assets/OpenCity/Vehicles/Resources/CarData');
export const SLICE_CARS = ['mote_hatch', 'vireo_coupe', 'halden_suv', 'linden_saloon', 'skarv_gt', 'tolvan_box'];
const say = m => console.log(`fetch-vehicles: ${m}`);
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { windowsHide: true, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], maxBuffer: 1 << 26 }).trim();

/** A sparse checkout of `ref` with the slice cars' exports and the JS the tuning needs. Returns { dir, commit }. */
function checkout(ref, from) {
  const dir = join(ROOT, '.cache', 'gamesystems-vehicles');
  mkdirSync(dir, { recursive: true });
  if (!existsSync(join(dir, '.git'))) { git(dir, 'init', '--quiet'); git(dir, 'remote', 'add', 'origin', from ? resolve(from) : REPO); }
  else git(dir, 'remote', 'set-url', 'origin', from ? resolve(from) : REPO);
  git(dir, 'config', 'core.autocrlf', 'false');
  git(dir, 'sparse-checkout', 'set', '--no-cone', ...SLICE_CARS.map(id => `/export/vehicles/${id}.*`), '/extensions/vehicle/', '/extensions/host/');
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

// The GameSystems export fuses the bumpers into the body. The browser's sync (OpenCity tools/sync.mjs) splits them out into
// Bumper_Front and Bumper_Rear nodes before the game loads a model, so the damage rig can sag and drop them; the same split,
// byte for byte, runs here (tools/vehicles/rig, ported from OpenCity). vehicles.lock.json pins the split files.
function install(dir) {
  mkdirSync(join(ROOT, VEHICLES_DIR), { recursive: true });
  for (const id of SLICE_CARS) {
    const rules = vehicleSplitRules[id];
    if (!rules) throw new Error(`no vehicle split rules for ${id}`);
    const { buffer } = splitVehicle(readFileSync(join(dir, 'export/vehicles', `${id}.glb`)), rules);
    writeFileSync(join(ROOT, VEHICLES_DIR, `${id}.glb`), buffer);
  }
}

/** The car data the game reads: the resolved tuning (the browser's numbers) and the model facts the rig needs. */
async function writeData(dir, commit) {
  const { dynamicsTuning } = await import(pathToFileURL(join(dir, 'extensions/vehicle/dynamics-tuning.js')).href);
  mkdirSync(DATA_DIR, { recursive: true });
  for (const id of SLICE_CARS) {
    const vehicle = JSON.parse(readFileSync(join(dir, 'export/vehicles', `${id}.vehicle.json`), 'utf8'));
    const glb = join(dir, 'export/vehicles', `${id}.glb`);
    const data = {
      schema: 'opencity-unity.car-data.v1',
      note: 'Written by tools/fetch-vehicles.mjs --update from GameSystems export/vehicles (MIT): dynamics is dynamicsTuning(vehicle.json.dynamics).',
      id, name: NAMES[id] ?? vehicle.name ?? id, source: { repo: REPO, commit, vehicle: `export/vehicles/${id}.vehicle.json`, model: `export/vehicles/${id}.glb`,
        sha256: sha256File(glb) },
      dimensionsM: vehicle.dimensionsM, wheelRadiusM: vehicle.wheelRadiusM, wheelbaseM: vehicle.wheelbaseM,
      // the browser's ENGINE_GAIN (catalog.js); its truck sample for the Tolvan (sound/city.js) is not in the Unity client
      engineGain: ENGINE_GAIN[id] ?? 1,
      dynamics: dynamicsTuning(vehicle.dynamics),
    };
    writeFileSync(join(DATA_DIR, `${id}.json`), `${JSON.stringify(data, null, 2)}\n`);
  }
}

async function main() {
  const argv = process.argv.slice(2);
  const opt = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
  const from = opt('--from');
  if (argv.includes('--update')) {
    const ref = opt('--update');
    if (!ref) throw new Error('--update <commit|tag>');
    const { dir, commit } = checkout(ref, from);
    install(dir);
    await writeData(dir, commit);
    const files = Object.fromEntries(SLICE_CARS.map(id => [`${id}.glb`, sha256File(join(ROOT, VEHICLES_DIR, `${id}.glb`))]));
    const lock = { schema: 'opencity-unity.vehicles-lock.v1',
      note: `Written by tools/fetch-vehicles.mjs --update. ${VEHICLES_DIR}/ is fetched with the bumpers split out (tools/vehicles/rig), never committed; the car data in Assets/OpenCity/Vehicles/Resources/CarData is.`,
      repo: REPO, commit, files };
    writeFileSync(LOCK, `${JSON.stringify(lock, null, 2)}\n`);
    say(`pinned ${SLICE_CARS.join(', ')} at ${commit}`);
    return;
  }
  if (!existsSync(LOCK)) { say('no vehicles.lock.json'); return; }
  const lock = JSON.parse(readFileSync(LOCK, 'utf8'));
  const files = lockedFiles(ROOT).filter(f => f.lock === 'vehicles.lock.json');
  let bad = verifyLocked(ROOT, files);
  if (argv.includes('--check')) {
    for (const b of bad) console.error(`fetch-vehicles: ${b.path}: ${b.problem}`);
    process.exitCode = bad.length ? 1 : 0;
    if (!bad.length) say(`${files.length} files match ${lock.commit.slice(0, 10)}`);
    return;
  }
  if (bad.length) {
    say(`fetching ${bad.length} model(s) at ${lock.commit.slice(0, 10)}`);
    const { dir, commit } = checkout(lock.commit, from);
    if (commit !== lock.commit) throw new Error(`fetched ${commit}, the lock pins ${lock.commit}`);
    install(dir);
    bad = verifyLocked(ROOT, files);
    if (bad.length) throw new Error(`after fetching, ${bad.length} file(s) still differ from vehicles.lock.json: ${bad.map(b => b.path).join(', ')}`);
  }
  const pruned = pruneLocked(ROOT).filter(p => p.startsWith(VEHICLES_DIR));
  say(`${files.length} models at ${lock.commit.slice(0, 10)} verified${pruned.length ? `, ${pruned.length} stale removed` : ''}`);
}

await main();
