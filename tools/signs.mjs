#!/usr/bin/env node
// Lane world-signs: writes Assets/OpenCity/Session/Resources/OpenCitySigns/signs.json from the pinned city export (CityExport~):
// every board in the city that should carry lettering, with the words that go on it. WorldSigns (OpenCity.Session) reads it and
// letters each board with GameSystems.Signage (placement on the board's street face, fitting, distance culling).
//
//  - The storefront fascias: the export's sign boards (boxes 0.82 m high, 0.18 m deep, at 4.62 m) of the three storefront rows
//    (Wren Plaza Row, Ledger High Street, Wren Service Row). The export carries no unit names, so the names and accents are the
//    browser's (src/game/city/real-slots.js PLAZA and SERVICE_ROW, src/game/business/lots.js LOT_PLAN, copied below); a board is
//    matched to its unit by the door anchor under it (shop-<id>-door, respray, police-station), and its colour must be that
//    unit's accent (checked: a changed export fails here, not on screen). The row's site centre is the inside of the building.
//    The service row's police unit is lettered "Wren Police Annex": the station proper is the building across the street, and two
//    boards reading the same name a street apart read as a mistake.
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

// The browser's storefront units (OpenCity src/game/city/real-slots.js and src/game/business/lots.js): door anchor -> name, accent.
const UNITS = {
  'shop-armory-door': ['Latch & Lead', '#5b3e31'],
  'shop-barber-door': ['Brass Comb Barbers', '#2f5a6e'],
  'shop-market-door': ['Wren Corner Market', '#3f7a6c'],
  'shop-outfitter-door': ['Thread & Tack', '#5a4a6a'],
  'shop-burger-1-door': ['Gullet Burger', '#e0a23a'],
  'shop-diner-1-door': ['Marrow Diner', '#4a8f86'],
  'shop-bank-1-door': ['Quay Credit Bank', '#2f5f8f'],
  'shop-liquor-1-door': ['Cask & Crown Liquor', '#7a4a68'],
  'shop-pawn-1-door': ['Three Rings Pawn', '#8a7338'],
  'shop-volt-1-door': ['Volt & Wire', '#4a5f9a'],
  'shop-pizza-1-door': ['Slice Cellar', '#b8452f'],
  'respray': ['Slant Motor Works', '#346052'],
  'police-station': ['Wren Police Annex', '#325650'],
};
const STATION_NAMES = { downtown: 'Wren Police Station', midrise: 'Midrise Police Station', suburb: 'Suburb Police Station', corridor: 'Corridor Police Station' };
const BODY = 0xc8ccd0, BLUE = 0x1d3f7a;

if (!existsSync(join(EXPORT, 'anchors.json'))) { console.error(`signs: no city export in ${CITY_EXPORT_DIR} (node tools/fetch-opencity.mjs)`); process.exit(2); }
const lock = read(join(EXPORT, 'city.lock.json'));
const anchors = read(join(EXPORT, 'anchors.json')).anchors;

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
const seen = new Set();
const tiles = readdirSync(join(EXPORT, 'tiles')).filter(f => f.endsWith('.json')).sort();
for (const file of tiles) {
  const tile = read(join(EXPORT, 'tiles', file));
  const boxes = boxesOf(tile);
  const rows = (tile.sites ?? []).filter(s => s.archetype === 'storefront-row');
  for (const b of boxes) {
    // storefront fascia boards
    if (near(b.height, 0.82, 0.01) && near(b.depth, 0.18, 0.01)) {
      const row = rows.find(s => b.x >= s.bounds.min[0] - 0.5 && b.x <= s.bounds.max[0] + 0.5 && b.z >= s.bounds.min[1] - 3 && b.z <= s.bounds.max[1] + 3);
      if (!row) fail(`fascia board at (${round(b.x)}, ${round(b.z)}) in ${file} is in no storefront row`);
      const door = anchors.filter(a => UNITS[a.name])
        .filter(a => Math.abs(a.position[0] - b.x) <= b.width / 2 + 0.5 && Math.abs(a.position[2] - b.z) <= 3)
        .sort((p, q) => Math.abs(p.position[0] - b.x) - Math.abs(q.position[0] - b.x))[0];
      if (!door) fail(`fascia board at (${round(b.x)}, ${round(b.z)}) in ${file} has no unit door under it`);
      const [name, accent] = UNITS[door.name];
      if (hex(b.colour) !== accent) fail(`fascia board of ${door.name} is ${hex(b.colour)}, not the unit's accent ${accent}: the browser's units changed?`);
      if (seen.has(door.name)) fail(`two fascia boards for ${door.name}`);
      seen.add(door.name);
      const inside = [(row.bounds.min[0] + row.bounds.max[0]) / 2, (row.bounds.min[1] + row.bounds.max[1]) / 2];
      signs.push({ id: `fascia:${door.name.replace(/-door$/, '')}`, kind: 'fascia', text: name, colour: accent, site: row.name,
        box: boxJson(b), inside: inside.map(round), door: [round(door.position[0]), round(door.position[2])] });
    }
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
for (const name of Object.keys(UNITS)) if (!seen.has(name)) fail(`no fascia board for ${name}`);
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
