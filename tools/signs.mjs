#!/usr/bin/env node
// Lane world-signs: writes Assets/OpenCity/Session/Resources/OpenCitySigns/signs.json from the pinned city export (CityExport~):
// every board in the city that should carry lettering, with the words that go on it. WorldSigns (OpenCity.Session) reads it and
// letters each board with GameSystems.Signage (placement on the board's street face, fitting, distance culling).
//
//  - Not the storefront fascias: the city's own sign faces (LookKit, the browser's sign atlas OpenCityLook/Signs/signs.png)
//    letter all 13 already (since a43bee7); lettering them again only doubled them, and past this lettering's range the city's
//    showed through (lane world-signs, MINIMAL far shot 2026-12-21). The same atlas names the gas stations, the grocer, the
//    parking garages and the apartment blocks.
//  - The police stations: each station body (52 x 10.8 x 24, #c8ccd0) carries a blue band (52 x 1.2, #1d3f7a) and an entrance board
//    (3.6 x 1.8) with a white stripe across its lower part; the band gets the station's name, the board "POLICE" on the part above
//    the stripe. The downtown station (block downtown.b1_1, the one PoliceStation uses) is Wren Police Station; the others are
//    named for their district. Fictional names; no insignia.
//
// Not here (no data): street name signs (the export's streets are ids such as "arterial.ew", no names) and hospitals (spawn points on
// the sidewalk, no building). The dealer's lot sign and booth band and the garage name boards are built by their hosts in code.
//
//   node tools/signs.mjs            write it
//   node tools/signs.mjs --check    exit 1 when the committed file differs from what the export gives
import { readFileSync, writeFileSync, existsSync, mkdirSync, readdirSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const EXPORT = join(ROOT, CITY_EXPORT_DIR);
const OUT = join(ROOT, 'Assets/OpenCity/Session/Resources/OpenCitySigns/signs.json');
const read = p => JSON.parse(readFileSync(p, 'utf8'));
const round = v => Math.round(v * 1000) / 1000;
const hex = c => '#' + c.toString(16).padStart(6, '0');
const fail = msg => { console.error(`signs: ${msg}`); process.exit(1); };

const STATION_NAMES = { downtown: 'Wren Police Station', midrise: 'Midrise Police Station', suburb: 'Suburb Police Station', corridor: 'Corridor Police Station' };
const BODY = 0xc8ccd0, BLUE = 0x1d3f7a;

if (!existsSync(join(EXPORT, 'anchors.json'))) { console.error(`signs: no city export in ${CITY_EXPORT_DIR} (node tools/fetch-opencity.mjs)`); process.exit(2); }
const lock = read(join(EXPORT, 'city.lock.json'));

function boxesOf(tile) {
  const s = tile.binary.sections.boxes;
  if (!s) return [];
  const bin = readFileSync(join(EXPORT, 'tiles', tile.binary.file));
  const out = [];
  for (let i = 0; i < s.count; i++) {
    const o = s.offset + i * s.stride, v = [];
    for (let k = 0; k < 11; k++) v.push(bin.readDoubleLE(o + k * 8));
    const [x, y, z, width, height, depth, yaw] = v;
    out.push({ x, y, z, width, height, depth, yaw, colour: v[8] });
  }
  return out;
}
const boxJson = b => ({ x: round(b.x), y: round(b.y), z: round(b.z), width: round(b.width), height: round(b.height), depth: round(b.depth), yaw: round(b.yaw) });
const near = (a, b, e) => Math.abs(a - b) <= e;

const signs = [];
const tiles = readdirSync(join(EXPORT, 'tiles')).filter(f => f.endsWith('.json')).sort();
for (const file of tiles) {
  const tile = read(join(EXPORT, 'tiles', file));
  const boxes = boxesOf(tile);
  for (const b of boxes) {
    // police station bodies: their band and entrance board
    if (b.colour === BODY && near(b.width, 52, 0.01) && near(b.height, 10.8, 0.01) && near(b.depth, 24, 0.01)) {
      const blues = boxes.filter(o => o.colour === BLUE && near(o.x, b.x, 0.1) && Math.abs(o.z - b.z) < 20);
      const band = blues.find(o => near(o.width, 52, 0.01) && near(o.height, 1.2, 0.01));
      const board = blues.find(o => near(o.width, 3.6, 0.01) && near(o.height, 1.8, 0.01));
      if (!band || !board) fail(`police station body at (${round(b.x)}, ${round(b.z)}) in ${file} has no band or entrance board`);
      const district = b.x > 0 ? (b.z > 0 ? 'downtown' : 'suburb') : (b.z > 0 ? 'midrise' : 'corridor');
      const inside = [round(b.x), round(b.z)];
      signs.push({ id: `station-band:${tile.key}`, kind: 'station-band', text: STATION_NAMES[district], colour: hex(BLUE), site: `${district} police station`,
        box: boxJson(band), inside });
      // the board's white stripe (0.3 m, its centre 0.45 m below the board's) covers its lower part: letter the part above it
      const top = board.y + board.height / 2, stripeTop = board.y - 0.45 + 0.15;
      signs.push({ id: `station-entrance:${tile.key}`, kind: 'station-entrance', text: 'POLICE', colour: hex(BLUE), site: `${district} police station`,
        box: { ...boxJson(board), y: round((top + stripeTop) / 2), height: round(top - stripeTop) }, inside });
    }
  }
}
if (!signs.some(s => s.kind === 'station-band' && s.text === STATION_NAMES.downtown)) fail('no downtown police station');

const text = JSON.stringify({
  schema: 'opencity-unity.signs.v1',
  note: 'Written by tools/signs.mjs from the city export. JS frame (x east, z south, yaw about +y from +z). box: the board (centre, size, yaw); inside: a point inside the building, so the lettered face is the board face away from it.',
  exportSha256: lock.exportSha256 ?? null,
  signs,
}, null, 2) + '\n';
if (process.argv.includes('--check')) {
  const same = existsSync(OUT) && readFileSync(OUT, 'utf8') === text;
  console.log(`signs: ${same ? 'matches the export' : 'differs from the export (node tools/signs.mjs)'}`);
  process.exit(same ? 0 : 1);
}
mkdirSync(dirname(OUT), { recursive: true });
writeFileSync(OUT, text);
console.log(`signs: ${signs.length} boards (${signs.map(s => s.text).join(', ')}) -> ${OUT}`);
