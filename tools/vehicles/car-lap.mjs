// U5: the drive-loop smoke's route, from the browser build's own city data, so the Unity car-drive smoke
// (Assets/OpenCity/Vehicles/Runtime/CarDriveRoute.cs) and the browser reference (tools/vehicles/browser-lap.mjs) drive the
// same points. It runs inside an OpenCity checkout (it imports the real-city generator and the lap helpers from there):
//   cp tools/vehicles/car-lap.mjs <OpenCity>/scripts/u5-car-lap.mjs
//   node <OpenCity>/scripts/u5-car-lap.mjs --out <OpenCityUnity>/Assets/OpenCity/Vehicles/Resources/CarLaps/downtown.json
// The lap: a right-turn lap round a downtown block (src/game/city/spots.js laneLap, as scripts/driving-smoke.mjs), starting on
// the lane nearest the downtown district's centre, 1.25 m in from the centre on lanes with parked cars beside them (the line the
// browser's traffic and its driving smoke keep to). The wall run: from a spot on the lap, straight on into the nearest building
// ahead (spots.js buildingAhead with the game's own colliders), with at least WALL_RUNUP m to reach 30 mph first.
// Points are in the JS frame ([x, z]; Unity x = -JS x).
import { writeFileSync } from 'node:fs';
import { parseArgs } from 'node:util';
import { execFileSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { REAL_FRAME, generateRealCity } from '../src/game/city/real-city.js';
import { buildingAhead, colliderBoxes, laneLap } from '../src/game/city/spots.js';
import { districtParking, parkedCars } from '../src/game/vehicles/parking.js';
import { kerbSlots, lotSlots } from '../src/game/parking/city-slots.js';
import { solidPosts } from '../src/game/props/layout.js';

const options = parseArgs({ options: { out: { type: 'string' }, district: { type: 'string', default: 'downtown' } } }).values;
const WALL_RUNUP = 45;
const city = generateRealCity();
const d = REAL_FRAME.districts.find(x => x.id === options.district);
if (!d) throw new Error(`no district ${options.district}`);
const xs = d.polygon.map(p => p[0]), zs = d.polygon.map(p => p[1]);
const cx = (Math.min(...xs) + Math.max(...xs)) / 2, cz = (Math.min(...zs) + Math.max(...zs)) / 2;

const { nodes, edges } = city.laneGraph;
const node = new Map(nodes.map(n => [n.id, n]));
// the lane whose middle is nearest the centre, at least 40 m long (room to start)
const lanes = edges.filter(e => e.kind === 'lane').map(e => {
  const a = node.get(e.from), b = node.get(e.to), length = Math.hypot(b.x - a.x, b.z - a.z);
  return { e, a, b, length, d: Math.hypot((a.x + b.x) / 2 - cx, (a.z + b.z) / 2 - cz) };
}).filter(l => l.length > 40).sort((p, q) => p.d - q.d);
const parkedPool = parkedCars(city);
const curbLanes = new Set([...parkedPool, ...districtParking(city, parkedPool.length + 1), ...kerbSlots(city), ...lotSlots(city)]
  .map(entry => entry.lane).filter(Boolean));
const offset = lane => curbLanes.has(lane.id) ? -1.25 : 0;

let lap = null, start = null;
for (const l of lanes) {
  const yaw = Math.atan2(l.b.x - l.a.x, l.b.z - l.a.z);
  const t = 8 / l.length, lateral = offset(l.e);
  const along = yaw, dx = -Math.cos(along) * lateral, dz = Math.sin(along) * lateral;
  const position = [l.a.x + (l.b.x - l.a.x) * t + dx, 0, l.a.z + (l.b.z - l.a.z) * t + dz];
  try { lap = laneLap(city, position, yaw, { offset }); start = { position, yaw, lane: l.e.id }; break; } catch { /* next lane */ }
}
if (!lap) throw new Error('no lap near the district centre');

// the wall run: along each leg of the lap, the first spot with a building straight ahead and WALL_RUNUP m of clear road before it
const obstacles = [...colliderBoxes(city), ...solidPosts(city)];
const points = [[start.position[0], start.position[2]], ...lap.points];
let wall = null;
for (let k = 0; k + 1 < points.length && !wall; k++) {
  const [ex, ez] = points[k], [px, pz] = points[k + 1];
  const leg = Math.hypot(px - ex, pz - ez), yaw = Math.atan2(px - ex, pz - ez);
  for (let ahead = 0; ahead < leg - 6 && !wall; ahead += 4) {
    const from = [ex + (px - ex) * ahead / leg, 0, ez + (pz - ez) * ahead / leg];
    let b = null;
    try { b = buildingAhead(city, from, { boxes: obstacles, yaw, min: WALL_RUNUP + 6, max: 90, cone: 0.35 }); } catch { b = null; }
    if (!b || !b.wall) continue;
    const runYaw = Math.atan2(b.wall[0] - from[0], b.wall[1] - from[2]);
    wall = { from, yaw: runYaw, wall: b.wall, building: { x: b.x, z: b.z, width: b.width, depth: b.depth, height: b.height, site: b.site },
      distance: Math.hypot(b.wall[0] - from[0], b.wall[1] - from[2]), leg: k };
  }
}
if (!wall) throw new Error('no building ahead with room for the wall run');

let commit = 'unknown';
try { commit = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: fileURLToPath(new URL('../', import.meta.url)), encoding: 'utf8' }).trim(); } catch { /* not a checkout */ }
const result = {
  schema: 'opencity-unity.car-lap.v1', district: options.district, source: { repo: 'kblood/OpenCity', commit, world: 'real' },
  frame: 'JS ([x, z]; Unity x = -JS x)', start, points: lap.points, metres: lap.metres, lanes: lap.lanes,
  driver: { limitMps: 8, cornerMps: 5, cornerError: 0.36, steerDeadband: 0.065, passRadius: 3.2, lookAhead: 4.2, lookPerMps: 0.21, brakeOver: 0.9 },
  wall: { ...wall, targetMps: 13.4112 },
};
const json = JSON.stringify(result, (k, v) => typeof v === 'number' ? Math.round(v * 1000) / 1000 : v, 2) + '\n';
if (options.out) writeFileSync(options.out, json); else process.stdout.write(json);
console.error(`lap ${lap.metres.toFixed(1)} m, ${lap.points.length} points from lane ${start.lane}; wall run ${wall.distance.toFixed(1)} m from leg ${wall.leg}`);
