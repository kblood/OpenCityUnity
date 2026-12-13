// JS reference for lane U6: OpenCity's real traffic system (src/systems/traffic, the scheduler, the traffic-signals kit at the commit
// OpenCity's vendor.lock.json pins) run on the PINNED CITY EXPORT's lane graph (Assets/OpenCity/Imported/CityExport~/graph.json), the
// graph the Unity client drives. Same counts as real-traffic-sim.mjs plus conflicts and a stuck-car monitor, per seed and tier, and a
// long soak. The sources are read from git objects (nothing is checked out). The scheduler runs on a fixed clock so a run is deterministic.
//
//   node tools/traffic/traffic-reference.mjs <OpenCity repo> <GameSystems repo> [--out docs/evidence/u6/js-reference.json]
//        [--seeds 7,1704,20261210] [--seconds 240] [--soak 600] [--ref origin/master]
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
if (!openCity || !gameSystems) { console.error('usage: node tools/traffic/traffic-reference.mjs <OpenCity repo> <GameSystems repo> [options]'); process.exit(2); }
const ref = opts.ref ?? 'origin/master';
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { encoding: 'utf8', maxBuffer: 1 << 28 });
const list = (dir, r, folder) => git(dir, 'ls-tree', '--name-only', `${r}:${folder}`).split('\n').filter(n => n.endsWith('.js') || n.endsWith('.mjs'));

const openCityCommit = git(openCity, 'rev-parse', `${ref}^{commit}`).trim();
const gameSystemsCommit = JSON.parse(git(openCity, 'show', `${openCityCommit}:vendor.lock.json`)).sources.GameSystems.commit;
const stage = mkdtempSync(join(tmpdir(), 'u6ref-'));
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
// The observer stands at the signalled junction nearest the player spawn (CityLaneGraph.NearestSignal): the busiest ground the slice has.
let nearest = null, best = Infinity;
for (const j of laneGraph.intersections) {
  if (j.mode !== 'signal') continue;
  const d = (j.x - spawn[0]) ** 2 + (j.z - spawn[2]) ** 2;
  if (d < best) { best = d; nearest = j; }
}
const observer = { x: nearest.x, z: nearest.z, junction: nearest.id };

function rng(seed) { let s = seed >>> 0; return () => { s = (Math.imul(s, 1664525) + 1013904223) >>> 0; return s / 2 ** 32; }; }
function pathsCross(a, b) {
  return a.segments.some(p => b.segments.some(q => {
    const d = (p.b.x - p.a.x) * (q.b.z - q.a.z) - (p.b.z - p.a.z) * (q.b.x - q.a.x);
    if (Math.abs(d) < 1e-9) return false;
    const t = ((q.a.x - p.a.x) * (q.b.z - q.a.z) - (q.a.z - p.a.z) * (q.b.x - q.a.x)) / d;
    const u = ((q.a.x - p.a.x) * (p.b.z - p.a.z) - (q.a.z - p.a.z) * (p.b.x - p.a.x)) / d;
    return t >= 0 && t <= 1 && u >= 0 && u <= 1;
  }));
}

function run({ seconds, seed, tier, density = 1 }) {
  const scheduler = createSimulationScheduler({ clock: () => 0 });
  const traffic = createTrafficSystem({ graph: laneGraph, scheduler, random: rng(seed), parallelSpacing: 0, groupedJunctions: true, signalControl: 'actuated',
    adapter: { visible: pose => Math.hypot(pose.x - observer.x, pose.z - observer.z) < 60 } });
  traffic.setQuality(tier);
  const byId = traffic.network.byId;
  const report = { entries: { signal: 0, stop: 0, yield: 0 }, redLight: 0, rolledStop: 0, stoppedAtStop: 0, turnOk: 0, turnBad: 0, conflicts: 0, maxCars: 0, nearMax: 0,
    stuckCars: 0, longestStandstill: 0 };
  const seen = new Set();
  const context = { active: true, observer, ambient: true, density };
  const last = new Map(), approachSpeed = new Map(), tracks = new Map();
  let nearSum = 0, nearSteps = 0;
  for (let step = 0; step <= seconds * 20; step++) {
    const now = step / 20;
    scheduler.tick(now, context);
    const inside = new Map();
    for (const car of traffic.cars) {
      const edge = byId.get(car.edge);
      if (edge.kind === 'connector') { if (!inside.has(edge.intersection)) inside.set(edge.intersection, []); inside.get(edge.intersection).push(car); }
    }
    let live = 0, near = 0;
    for (const car of traffic.cars) {
      live++;
      seen.add(car.id);
      if (Math.hypot(car.pose.x - observer.x, car.pose.z - observer.z) <= 58) near++;
      const edge = byId.get(car.edge);
      if (edge.kind === 'lane') {
        const room = edge.length - car.s;
        const slot = approachSpeed.get(car.id);
        if (room < 7) approachSpeed.set(car.id, Math.min(slot ?? Infinity, car.speed));
        const key = `${edge.class}:${edge.laneIndex}/${edge.lanes}`;
        void key;
      }
      const before = last.get(car.id);
      if (edge.kind === 'connector' && before !== edge.id && car.route[0] === edge.id) {
        const inter = traffic.network.intersections.get(edge.intersection);
        report.entries[inter.mode]++;
        if (inter.mode === 'signal') {
          const phase = traffic.phase(inter.id);
          const since = traffic.sinceGreen(inter.id, edge.group);
          const was = since !== null && since <= 2.4;
          if (phase.green !== edge.group && !was && car.role === 'civilian') report.redLight++;
        } else if (inter.mode === 'stop') {
          const slow = approachSpeed.get(car.id) ?? 99;
          if (slow > 1.5) report.rolledStop++; else report.stoppedAtStop++;
        }
        if ((edge.turn === 'left' && edge.fromLane !== 0) || (edge.turn === 'right' && edge.fromLane !== byId.get(edge.incoming).lanes - 1 && byId.get(edge.incoming).lanes > 1)) report.turnBad++;
        else report.turnOk++;
        approachSpeed.delete(car.id);
        const against = (inside.get(edge.intersection) ?? []).some(other => {
          if (other === car || other.edge === edge.id) return false;
          const o = byId.get(other.edge);
          return o.outgoing === edge.outgoing || pathsCross(o, edge);
        });
        if (against) report.conflicts++;
      }
      last.set(car.id, edge.id);
      if (car.role === 'civilian') {
        const t = tracks.get(car.id);
        if (!t) tracks.set(car.id, { x: car.pose.x, z: car.pose.z, since: now, flagged: false });
        else if (Math.hypot(car.pose.x - t.x, car.pose.z - t.z) > 1) { t.x = car.pose.x; t.z = car.pose.z; t.since = now; }
        else {
          const still = now - t.since;
          if (still > report.longestStandstill) report.longestStandstill = still;
          if (!t.flagged && still >= 180 && Math.hypot(car.pose.x - t.x, car.pose.z - t.z) <= 2) { t.flagged = true; report.stuckCars++; }
        }
      }
    }
    report.maxCars = Math.max(report.maxCars, live);
    report.nearMax = Math.max(report.nearMax, near);
    nearSum += near; nearSteps++;
  }
  report.carsSeen = seen.size;
  const stats = traffic.stats();
  report.recoveries = stats.recoveries;
  report.spawned = stats.spawned;
  report.completed = stats.completed;
  report.nearMean = Math.round(nearSum / nearSteps * 1000) / 1000;
  traffic.dispose();
  scheduler.dispose();
  return report;
}

const seeds = (opts.seeds ?? '7,1704,20261210').split(',').map(Number);
const seconds = Number(opts.seconds ?? 240), soak = Number(opts.soak ?? 600);
const out = { source: { openCity: openCityCommit, gameSystems: gameSystemsCommit, generator: 'tools/traffic/traffic-reference.mjs', graph: 'Assets/OpenCity/Imported/CityExport~/graph.json' },
  observer: [observer.x, observer.z], junction: observer.junction, seconds, tiers: {}, soak: null };
for (const tier of ['HIGH', 'MEDIUM', 'LOW', 'MINIMAL']) {
  out.tiers[tier] = {};
  for (const seed of seeds) {
    const r = run({ seconds, seed, tier });
    out.tiers[tier][seed] = r;
    console.log(`${tier} seed ${seed}: entries ${JSON.stringify(r.entries)} red ${r.redLight} conflicts ${r.conflicts} cars ${r.carsSeen} max ${r.maxCars} near ${r.nearMax}`);
  }
}
if (soak > 0) {
  const r = run({ seconds: soak, seed: 1704, tier: 'HIGH', density: 35 / 26 });
  out.soak = { seconds: soak, seed: 1704, tier: 'HIGH', density: 35 / 26, ...r };
  console.log(`soak ${soak} s: entries ${JSON.stringify(r.entries)} red ${r.redLight} conflicts ${r.conflicts} stuck ${r.stuckCars} recoveries ${r.recoveries} max ${r.maxCars} near ${r.nearMax}`);
}
rmSync(stage, { recursive: true, force: true });
const file = resolve(root, opts.out ?? 'docs/evidence/u6/js-reference.json');
mkdirSync(dirname(file), { recursive: true });
writeFileSync(file, JSON.stringify(out, null, 1) + '\n');
console.log('wrote ' + file);
