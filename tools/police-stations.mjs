#!/usr/bin/env node
// Writes Assets/OpenCity/Session/Resources/OpenCityPolice/stations.json from the pinned city export (CityExport~): the
// "police-station" anchor as the export has it and every station block (R7-7b: the blocks holding a police station or a rescue
// depot, with their face and extent). PoliceStation (OpenCity.Session) reads it at runtime and puts the busted respawn on the
// pavement in front of the real station building nearest the anchor, facing the street (the anchor itself is the economy's
// service-row spot across the street, inside a shop front).
//
//   node tools/police-stations.mjs            write it
//   node tools/police-stations.mjs --check    exit 1 when the committed file differs from what the export gives
import { readFileSync, readdirSync, writeFileSync, existsSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const EXPORT = join(ROOT, CITY_EXPORT_DIR);
const OUT = join(ROOT, 'Assets/OpenCity/Session/Resources/OpenCityPolice/stations.json');
const read = p => JSON.parse(readFileSync(p, 'utf8'));

if (!existsSync(join(EXPORT, 'anchors.json'))) { console.error(`police-stations: no city export in ${CITY_EXPORT_DIR} (node tools/fetch-opencity.mjs)`); process.exit(2); }
const lock = read(join(EXPORT, 'city.lock.json'));
const anchor = read(join(EXPORT, 'anchors.json')).anchors.find(a => a.name === 'police-station');
if (!anchor) { console.error('police-stations: the export has no police-station anchor'); process.exit(2); }
const stations = [];
for (const f of readdirSync(join(EXPORT, 'tiles')).filter(f => f.endsWith('.json')).sort()) {
  for (const b of read(join(EXPORT, 'tiles', f)).blocks ?? []) {
    if (b.station === true && !stations.some(s => s.block === b.id)) stations.push({ block: b.id, district: b.district, face: b.face, extent: b.extent });
  }
}
stations.sort((a, b) => a.block < b.block ? -1 : a.block > b.block ? 1 : 0);
const text = JSON.stringify({
  schema: 'opencity-unity.police-stations.v1',
  note: 'Written by tools/police-stations.mjs from the city export. JS frame. anchor: the export\'s police-station anchor; stations: the station blocks (face, extent).',
  exportSha256: lock.exportSha256 ?? null,
  anchor: { name: anchor.name, position: anchor.position, yaw: anchor.yaw },
  stations,
}, null, 2) + '\n';
if (process.argv.includes('--check')) {
  const same = existsSync(OUT) && readFileSync(OUT, 'utf8') === text;
  console.log(`police-stations: ${same ? 'matches the export' : 'differs from the export (node tools/police-stations.mjs)'}`);
  process.exit(same ? 0 : 1);
}
writeFileSync(OUT, text);
console.log(`police-stations: ${stations.length} station block(s), anchor at ${anchor.position.join(', ')} -> ${OUT}`);
