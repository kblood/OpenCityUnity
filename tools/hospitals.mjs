#!/usr/bin/env node
// Writes Assets/OpenCity/Session/Resources/OpenCityHospitals/hospitals.json from the pinned city export (CityExport~): the four
// hospitals of the browser's real city (src/game/city/real-city.js), recomputed from the export's sidewalks the way the browser
// picks them: a spawn every 70 m along each sidewalk segment from 25 m in (and 25 m short of its end), in graph order; the first
// spawn in each quarter of the city is a hospital, in the order downtown (x > 0, z > 0), midrise (x < 0, z > 0), corridor
// (x < 0, z < 0), suburb (x > 0, z < 0). hospital-1 must be the export's own "hospital-1" anchor (checked). Hospitals (OpenCity.Session)
// reads the file at runtime: a downed player comes to at the nearest one (BACKLOG 14).
//
//   node tools/hospitals.mjs            write it
//   node tools/hospitals.mjs --check    exit 1 when the committed file differs from what the export gives
import { readFileSync, writeFileSync, existsSync, mkdirSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const EXPORT = join(ROOT, CITY_EXPORT_DIR);
const OUT = join(ROOT, 'Assets/OpenCity/Session/Resources/OpenCityHospitals/hospitals.json');
const read = p => JSON.parse(readFileSync(p, 'utf8'));
const round = v => Math.round(v * 1000) / 1000;

if (!existsSync(join(EXPORT, 'anchors.json'))) { console.error(`hospitals: no city export in ${CITY_EXPORT_DIR} (node tools/fetch-opencity.mjs)`); process.exit(2); }
const lock = read(join(EXPORT, 'city.lock.json'));
const anchor = read(join(EXPORT, 'anchors.json')).anchors.find(a => a.name === 'hospital-1');
if (!anchor) { console.error('hospitals: the export has no hospital-1 anchor'); process.exit(2); }
const curb = anchor.position[1];
const spawns = [];
for (const walk of read(join(EXPORT, 'graph.json')).sidewalks ?? []) {
  const pts = walk.points;
  for (let i = 1; i < pts.length; i++) {
    const [p, q] = [pts[i - 1], pts[i]], l = Math.hypot(q[0] - p[0], q[1] - p[1]);
    for (let d = 25; d < l - 25; d += 70) {
      const t = d / l;
      spawns.push({ position: [p[0] + (q[0] - p[0]) * t, curb, p[1] + (q[1] - p[1]) * t], yaw: Math.atan2(q[0] - p[0], q[1] - p[1]), walk: walk.id });
    }
  }
}
const quarter = { downtown: (x, z) => x > 0 && z > 0, midrise: (x, z) => x < 0 && z > 0, corridor: (x, z) => x < 0 && z < 0, suburb: (x, z) => x > 0 && z < 0 };
const hospitals = ['downtown', 'midrise', 'corridor', 'suburb']
  .map(q => [q, spawns.find(s => quarter[q](s.position[0], s.position[2]))]).filter(([, s]) => s)
  .map(([q, s], i) => ({ id: `hospital-${i + 1}`, district: q, position: s.position.map(round), yaw: round(s.yaw), walk: s.walk }));
const first = hospitals[0];
if (!first || Math.hypot(first.position[0] - anchor.position[0], first.position[2] - anchor.position[2]) > 0.05) {
  console.error(`hospitals: hospital-1 ${first ? first.position.join(', ') : '(none)'} is not the export's anchor ${anchor.position.join(', ')}: the browser's rule changed?`);
  process.exit(1);
}
const text = JSON.stringify({
  schema: 'opencity-unity.hospitals.v1',
  note: 'Written by tools/hospitals.mjs from the city export. JS frame. The browser\'s four hospitals (real-city.js): the first sidewalk spawn in each quarter; hospital-1 is the export\'s anchor.',
  exportSha256: lock.exportSha256 ?? null,
  anchor: { name: anchor.name, position: anchor.position, yaw: anchor.yaw },
  hospitals,
}, null, 2) + '\n';
if (process.argv.includes('--check')) {
  const same = existsSync(OUT) && readFileSync(OUT, 'utf8') === text;
  console.log(`hospitals: ${same ? 'matches the export' : 'differs from the export (node tools/hospitals.mjs)'}`);
  process.exit(same ? 0 : 1);
}
mkdirSync(dirname(OUT), { recursive: true });
writeFileSync(OUT, text);
console.log(`hospitals: ${hospitals.map(h => `${h.id} (${h.position[0]}, ${h.position[2]})`).join(', ')} -> ${OUT}`);
