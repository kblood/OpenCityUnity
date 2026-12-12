// JS reference for the U6 drive's red wait: how long the browser's actuated signal keeps a group red at the observer junction
// (the signalled junction nearest the player spawn, the one traffic-drive crosses). OpenCity's traffic system and scheduler and the
// traffic-signals kit are read from git objects as in traffic-reference.mjs and run on the pinned city export's lane graph, per tier
// and seed, without a player car. A red is timed from the end of the group's green (its clearance included in the green, as
// TrafficDriveRoute's drive.redLengthS) to its next green.
//
//   node tools/traffic/red-reference.mjs <OpenCity repo> <GameSystems repo> [--group x] [--seeds 7,1704,20261210] [--seconds 240]
//        [--ref origin/master] [--out docs/evidence/u6/js-red-reference.json]
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const positional = [], opts = {};
for (let i = 2; i < process.argv.length; i++) {
  const a = process.argv[i];
  if (a.startsWith('--')) opts[a.slice(2)] = process.argv[++i]; else positional.push(a);
}
const [openCity, gameSystems] = positional;
if (!openCity || !gameSystems) { console.error('usage: node tools/traffic/red-reference.mjs <OpenCity repo> <GameSystems repo> [options]'); process.exit(2); }
const ref = opts.ref ?? 'origin/master';
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { encoding: 'utf8', maxBuffer: 1 << 28 });
const list = (dir, r, folder) => git(dir, 'ls-tree', '--name-only', `${r}:${folder}`).split('\n').filter(n => n.endsWith('.js') || n.endsWith('.mjs'));

const openCityCommit = git(openCity, 'rev-parse', `${ref}^{commit}`).trim();
const gameSystemsCommit = JSON.parse(git(openCity, 'show', `${openCityCommit}:vendor.lock.json`)).sources.GameSystems.commit;
const stage = mkdtempSync(join(tmpdir(), 'u6red-'));
const put = (target, text) => { mkdirSync(dirname(join(stage, target)), { recursive: true }); writeFileSync(join(stage, target), text); };
for (const folder of ['src/systems/traffic', 'src/systems/scheduler']) for (const n of list(openCity, openCityCommit, folder)) put(`${folder}/${n}`, git(openCity, 'show', `${openCityCommit}:${folder}/${n}`));
for (const folder of ['extensions/traffic-signals', 'extensions/world-layout']) for (const n of list(gameSystems, gameSystemsCommit, folder)) put(`src/vendor/${folder}/${n}`, git(gameSystems, 'show', `${gameSystemsCommit}:${folder}/${n}`));
put('package.json', '{"type":"module"}');
const load = rel => import(pathToFileURL(join(stage, rel)).href);
const { createTrafficSystem } = await load('src/systems/traffic/index.js');
const { createSimulationScheduler } = await load('src/systems/scheduler/index.js');

const exportDir = join(root, 'Assets/OpenCity/Imported/CityExport~');
const g = JSON.parse(readFileSync(join(exportDir, 'graph.json'), 'utf8'));
const laneGraph = { nodes: g.nodes, intersections: g.intersections, edges: g.lanes };
const spawn = JSON.parse(readFileSync(join(exportDir, 'layout.json'), 'utf8')).spawns.player.position;
let nearest = null, best = Infinity;
for (const j of laneGraph.intersections) {
  if (j.mode !== 'signal') continue;
  const d = (j.x - spawn[0]) ** 2 + (j.z - spawn[2]) ** 2;
  if (d < best) { best = d; nearest = j; }
}
const observer = { x: nearest.x, z: nearest.z, junction: nearest.id };
const group = opts.group ?? 'x';
function rng(seed) { let s = seed >>> 0; return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s / 2 ** 32; }; }

function run({ seconds, seed, tier }) {
  const scheduler = createSimulationScheduler({ clock: () => 0 });
  const traffic = createTrafficSystem({ graph: laneGraph, scheduler, random: rng(seed), parallelSpacing: 0, groupedJunctions: true, signalControl: 'actuated',
    adapter: { visible: pose => Math.hypot(pose.x - observer.x, pose.z - observer.z) < 60 } });
  traffic.setQuality(tier);
  const reds = [];
  let wasGreen = null, redFrom = null;
  for (let step = 0; step <= seconds * 20; step++) {
    const now = step / 20;
    scheduler.tick(now, { active: true, observer, ambient: true, density: 1 });
    const green = traffic.phase(observer.junction).green === group;
    if (wasGreen === true && !green) redFrom = now;
    if (wasGreen === false && green && redFrom !== null) { reds.push(Math.round((now - redFrom) * 100) / 100); redFrom = null; }
    wasGreen = green;
  }
  traffic.dispose();
  scheduler.dispose();
  const sorted = [...reds].sort((a, b) => a - b);
  return { reds: reds.length, min: sorted[0] ?? null, median: sorted[Math.floor(sorted.length / 2)] ?? null, max: sorted.at(-1) ?? null, all: reds };
}

const seeds = (opts.seeds ?? '7,1704,20261210').split(',').map(Number);
const seconds = Number(opts.seconds ?? 240);
const out = { source: { openCity: openCityCommit, gameSystems: gameSystemsCommit, generator: 'tools/traffic/red-reference.mjs' }, junction: observer.junction, group, seconds, tiers: {} };
for (const tier of ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']) {
  out.tiers[tier] = {};
  for (const seed of seeds) {
    const r = run({ seconds, seed, tier });
    out.tiers[tier][seed] = r;
    console.log(`${tier} seed ${seed}: ${r.reds} reds of group ${group}, min ${r.min} median ${r.median} max ${r.max} s`);
  }
}
rmSync(stage, { recursive: true, force: true });
const file = resolve(root, opts.out ?? 'docs/evidence/u6/js-red-reference.json');
mkdirSync(dirname(file), { recursive: true });
writeFileSync(file, JSON.stringify(out, null, 1) + '\n');
console.log('wrote ' + file);
