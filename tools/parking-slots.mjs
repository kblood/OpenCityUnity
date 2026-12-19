#!/usr/bin/env node
// Writes Assets/OpenCity/Session/Resources/OpenCityParking/parking-slots.json from the pinned city export (CityExport~): every
// place a parked car may stand (BACKLOG 30), worked out once here so the game only streams them.
//
//   kerb      the export's kerb parking strips (graph.json parking, 2.1-2.4 m wide, beside the outer lane), one car every 5.9 m,
//             heading with the lane's traffic, clear of junctions, crossings, bus stops (16 m before, 14 m after), hydrants
//             (2.3 m) and driveway mouths (the sidewalk ramp boxes);
//   driveway  one car on each house's drive (the 5.8 m garage ramp), nose to the street, in the lot between the kerb and the garage;
//   lot       perpendicular stalls (2.7 x 5.5, 7 m aisles, double-loaded) on the asphalt of the shops', motels' and flats' lots,
//             clear of the buildings, props and trees.
//
// It also lists the zones no car may touch, so the PlayMode test can check the slots and the live cars against them: each junction
// as a convex polygon (its crossings' kerb ends plus its stand-off box) and each crossing as a rectangle (the a-b walk line, 2 m
// either side). JS frame (x east, z south; yaw = atan2(dx, dz)). ParkedCars (OpenCity.Session) reads it at runtime.
//
//   node tools/parking-slots.mjs            write it
//   node tools/parking-slots.mjs --check    exit 1 when the committed file differs from what the export gives
import { readFileSync, writeFileSync, existsSync, mkdirSync, readdirSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const EXPORT = join(ROOT, CITY_EXPORT_DIR);
const OUT = join(ROOT, 'Assets/OpenCity/Session/Resources/OpenCityParking/parking-slots.json');
const read = p => JSON.parse(readFileSync(p, 'utf8'));
const r2 = v => Math.round(v * 100) / 100;
const r3 = v => Math.round(v * 1000) / 1000;

const CAR = { width: 1.9, length: 4.8 };     // the browser's CAR_SIZE
const PITCH = 5.9;                           // kerb slot pitch (a car and 1.1 m)
const HYDRANT = 2.3;                         // HYDRANT_CLEARANCE
const BUS = { before: 16, after: 14, reach: 4.5 };
const STALL = { pitch: 2.7, depth: 5.5, aisle: 7 };
const CROSSING_HALF = 2.0;                   // the zebra, either side of the a-b walk line
const ZONE_CLEAR = 1.5;                      // how far a slot keeps from a junction or crossing
const RAMP = 0xa9a69d, ASPHALT = 0x3a4044;
const LOT_ARCHETYPES = new Set(['supermarket-real', 'strip-centre-real', 'motel-real', 'apartment-real', 'lockup-row-real', 'garage-warehouse']);
const DISTRICTS = ['downtown', 'midrise', 'corridor', 'suburb'];
const KINDS = ['kerb', 'driveway', 'lot'];

if (!existsSync(join(EXPORT, 'graph.json'))) { console.error(`parking-slots: no city export in ${CITY_EXPORT_DIR} (node tools/fetch-opencity.mjs)`); process.exit(2); }
const lock = read(join(EXPORT, 'city.lock.json'));
const graph = read(join(EXPORT, 'graph.json'));
const anchors = read(join(EXPORT, 'anchors.json')).anchors;

// ---- geometry -------------------------------------------------------------------------------------------------------------
/** The four corners of a w x l rectangle centred on (x, z), its length along yaw. */
function rect(x, z, yaw, w, l) {
  const fx = Math.sin(yaw), fz = Math.cos(yaw), rx = fz, rz = -fx, hw = w / 2, hl = l / 2;
  return [[x + fx * hl + rx * hw, z + fz * hl + rz * hw], [x + fx * hl - rx * hw, z + fz * hl - rz * hw],
    [x - fx * hl - rx * hw, z - fz * hl - rz * hw], [x - fx * hl + rx * hw, z - fz * hl + rz * hw]];
}
/** Separating-axis test for two convex polygons ([[x, z], ...]), the second grown by pad metres. */
function overlaps(a, b, pad = 0) {
  for (const poly of [a, b]) {
    for (let i = 0; i < poly.length; i++) {
      const p = poly[i], q = poly[(i + 1) % poly.length];
      let nx = q[1] - p[1], nz = p[0] - q[0]; const len = Math.hypot(nx, nz); if (len < 1e-9) continue; nx /= len; nz /= len;
      let a0 = Infinity, a1 = -Infinity, b0 = Infinity, b1 = -Infinity;
      for (const v of a) { const d = v[0] * nx + v[1] * nz; a0 = Math.min(a0, d); a1 = Math.max(a1, d); }
      for (const v of b) { const d = v[0] * nx + v[1] * nz; b0 = Math.min(b0, d); b1 = Math.max(b1, d); }
      if (a1 < b0 - pad || b1 + pad < a0) return false;
    }
  }
  return true;
}
function hull(points) {
  const p = [...points].sort((a, b) => a[0] - b[0] || a[1] - b[1]);
  const cross = (o, a, b) => (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0]);
  const lower = [], upper = [];
  for (const v of p) { while (lower.length >= 2 && cross(lower.at(-2), lower.at(-1), v) <= 0) lower.pop(); lower.push(v); }
  for (const v of p.reverse()) { while (upper.length >= 2 && cross(upper.at(-2), upper.at(-1), v) <= 0) upper.pop(); upper.push(v); }
  return lower.slice(0, -1).concat(upper.slice(0, -1));
}

// ---- the tiles: props, trees, boxes, sites ------------------------------------------------------------------------------------
const props = [], trees = [], boxes = [], sites = [];
for (const name of readdirSync(join(EXPORT, 'tiles')).filter(n => n.endsWith('.json')).sort()) {
  const tile = read(join(EXPORT, 'tiles', name));
  props.push(...tile.props);
  sites.push(...tile.sites);
  const bin = readFileSync(join(EXPORT, 'tiles', tile.binary.file));
  const row = (sec, i) => { const out = []; for (let k = 0; k < sec.fields.length; k++) out.push(bin.readDoubleLE(sec.offset + i * sec.stride + k * 8)); return out; };
  const bs = tile.binary.sections.boxes;
  for (let i = 0; i < (bs?.count ?? 0); i++) {
    const [x, y, z, width, height, depth, yaw, pitch, colour, flags] = row(bs, i);
    boxes.push({ x, y, z, width, height, depth, yaw, pitch, colour, flags });
  }
  const ts = tile.binary.sections.trees;
  for (let i = 0; i < (ts?.count ?? 0); i++) { const [x, z] = row(ts, i); trees.push({ x, z }); }
}
const ramps = boxes.filter(b => b.colour === RAMP && Math.abs(b.height - 0.12) < 0.02);
const slabs = boxes.filter(b => b.colour === ASPHALT && b.height < 0.3);
// what a car may not stand in: anything solid up to roof height, and every roof, floor or canopy above (its footprint is a
// building's), so a stall never lands inside a shop whose walls are only thin facade boxes
const solids = boxes.filter(b => (b.height > 0.4 && b.y + b.height / 2 > 0.3 && b.y - b.height / 2 < 2.2) || (b.y > 2 && b.y < 40 && b.width * b.depth > 4));
// other ground surfaces laid over a lot's asphalt (paving, grass, a shop's apron): not parking
const surfaces = boxes.filter(b => b.colour !== ASPHALT && b.colour !== RAMP && b.height < 0.3 && b.y < 0.2 && b.width * b.depth > 4);
const boxPoly = b => rect(b.x, b.z, b.yaw, b.width, b.depth);
// a coarse grid over the solid boxes, so the lot fill stays quick
const CELL = 16, solidGrid = new Map();
for (const b of solids) {
  const reach = Math.hypot(b.width, b.depth) / 2 + 4;   // + a stall's reach, so the stall's own cell lists it
  for (let i = Math.floor((b.x - reach) / CELL); i <= Math.floor((b.x + reach) / CELL); i++)
    for (let j = Math.floor((b.z - reach) / CELL); j <= Math.floor((b.z + reach) / CELL); j++) {
      const k = `${i},${j}`; if (!solidGrid.has(k)) solidGrid.set(k, []); solidGrid.get(k).push(b);
    }
}
const solidNear = (x, z) => solidGrid.get(`${Math.floor(x / CELL)},${Math.floor(z / CELL)}`) ?? [];
const hydrants = props.filter(p => p.kind === 'hydrant');
const busStops = anchors.filter(a => /^bus-stop/.test(a.name));

// ---- the zones: junctions and crossings ------------------------------------------------------------------------------------
const walkNode = new Map(graph.walk.nodes.map(n => [n.id, n]));
const crossings = graph.walk.edges.filter(e => e.kind === 'crossing').map(e => {
  const a = walkNode.get(e.a), b = walkNode.get(e.b);
  const yaw = Math.atan2(b.x - a.x, b.z - a.z), len = Math.hypot(b.x - a.x, b.z - a.z);
  return { id: e.id, junction: e.junction ?? null, a: [a.x, a.z], b: [b.x, b.z],
    poly: rect((a.x + b.x) / 2, (a.z + b.z) / 2, yaw, CROSSING_HALF * 2, len) };
});
const junctions = graph.intersections.map(j => {
  const s = j.standoff ?? 4;
  const pts = [[j.x - s, j.z - s], [j.x + s, j.z - s], [j.x + s, j.z + s], [j.x - s, j.z + s]];
  for (const c of crossings) if (c.junction === j.id) pts.push(c.a, c.b);
  return { id: j.id, poly: hull(pts) };
});
const zonesNear = (x, z, reach) => [...junctions, ...crossings].filter(zn => zn.poly.some(p => Math.hypot(p[0] - x, p[1] - z) < reach + 40));

// ---- kerb slots -----------------------------------------------------------------------------------------------------------
const slots = [];
let dropped = { zone: 0 };
for (const strip of graph.parking) {
  const [p, q] = [strip.points[0], strip.points.at(-1)];
  const L = Math.hypot(q[0] - p[0], q[1] - p[1]); if (L < CAR.length) continue;
  const ux = (q[0] - p[0]) / L, uz = (q[1] - p[1]) / L, yaw = Math.atan2(ux, uz);
  const along = (x, z) => [(x - p[0]) * ux + (z - p[1]) * uz, (x - p[0]) * uz - (z - p[1]) * ux]; // [t, lateral]
  const blocked = [];
  for (const h of hydrants) { const [t, lat] = along(h.x, h.z); if (Math.abs(lat) < strip.width / 2 + 3 && t > -HYDRANT && t < L + HYDRANT) blocked.push([t - HYDRANT, t + HYDRANT]); }
  for (const s of busStops) { const [t, lat] = along(s.position[0], s.position[2]); if (Math.abs(lat) < strip.width / 2 + BUS.reach && t > -BUS.after && t < L + BUS.before) blocked.push([t - BUS.before, t + BUS.after]); }
  for (const r of ramps) {
    const [t, lat] = along(r.x, r.z); if (Math.abs(lat) > strip.width / 2 + 4 || t < -r.width || t > L + r.width) continue;
    const half = Math.abs(Math.sin(r.yaw - yaw)) > 0.7 ? r.depth / 2 : r.width / 2;   // the ramp's extent along the kerb
    blocked.push([t - half - 0.6, t + half + 0.6]);
  }
  for (const c of crossings) {   // where the strip's line meets the crossing's walk line
    const [ta, la] = along(...c.a), [tb, lb] = along(...c.b);
    if (Math.sign(la) === Math.sign(lb) && Math.min(Math.abs(la), Math.abs(lb)) > strip.width) continue;
    const t = la === lb ? ta : ta + (tb - ta) * (la / (la - lb));
    if (t > -10 && t < L + 10) blocked.push([t - CROSSING_HALF - ZONE_CLEAR, t + CROSSING_HALF + ZONE_CLEAR]);
  }
  blocked.sort((a, b) => a[0] - b[0]);
  const free = []; let cursor = 0;
  for (const [a, b] of blocked) { if (a > cursor) free.push([cursor, Math.min(a, L)]); cursor = Math.max(cursor, b); if (cursor >= L) break; }
  if (cursor < L) free.push([cursor, L]);
  const zones = zonesNear((p[0] + q[0]) / 2, (p[1] + q[1]) / 2, L / 2);
  for (const [a, b] of free) {
    const len = b - a, n = Math.floor((len + PITCH - CAR.length) / PITCH); if (n < 1) continue;
    const first = a + (len - ((n - 1) * PITCH + CAR.length)) / 2 + CAR.length / 2;
    for (let i = 0; i < n; i++) {
      const t = first + i * PITCH, x = p[0] + ux * t, z = p[1] + uz * t, foot = rect(x, z, yaw, CAR.width, CAR.length);
      if (zones.some(zn => overlaps(foot, zn.poly, ZONE_CLEAR))) { dropped.zone++; continue; }
      slots.push({ x, z, yaw, kind: 0, district: strip.district });
    }
  }
}
const kerbCount = slots.length;

// ---- driveway slots ---------------------------------------------------------------------------------------------------------
const inside = (s, x, z, pad = 0) => x >= s.bounds.min[0] - pad && x <= s.bounds.max[0] + pad && z >= s.bounds.min[1] - pad && z <= s.bounds.max[1] + pad;
const houses = sites.filter(s => s.archetype === 'house-real');
for (const r of ramps.filter(r => Math.abs(r.width - 5.8) < 0.05)) {
  const house = houses.find(s => inside(s, r.x, r.z, 6)); if (!house) continue;
  // the ramp's depth runs along (sin yaw, cos yaw); inward is the way to the lot's centre
  let nx = Math.sin(r.yaw), nz = Math.cos(r.yaw);
  if ((house.lot.x - r.x) * nx + (house.lot.z - r.z) * nz < 0) { nx = -nx; nz = -nz; }
  let edge = 0; while (edge < 8 && !inside(house, r.x + nx * edge, r.z + nz * edge)) edge += 0.05;
  const t = edge + 0.5 + CAR.length / 2, x = r.x + nx * t, z = r.z + nz * t, yaw = Math.atan2(-nx, -nz);
  const foot = rect(x, z, yaw, CAR.width, CAR.length);
  if (!foot.every(([cx, cz]) => inside(house, cx, cz))) continue;
  if (solidNear(x, z).some(b => overlaps(foot, boxPoly(b), 0.2))) continue;
  slots.push({ x, z, yaw, kind: 1, district: house.district });
}
const drivewayCount = slots.length - kerbCount;

// ---- lot stalls ----------------------------------------------------------------------------------------------------------
const obstacles = [...props.map(p => [p.x, p.z]), ...trees.map(t => [t.x, t.z])];
for (const site of sites.filter(s => LOT_ARCHETYPES.has(s.archetype))) {
  const slab = slabs.find(b => inside(site, b.x, b.z) && b.width * b.depth > 0.5 * site.footprint.width * site.footprint.depth);
  if (!slab) continue;
  const slabPoly = boxPoly(slab);
  const fx = Math.sin(site.lot.yaw), fz = Math.cos(site.lot.yaw), rx = fz, rz = -fx;    // f: towards the street
  const W = site.footprint.width, D = site.footprint.depth, cx = site.lot.x, cz = site.lot.z;
  const at = (d, w) => [cx + fx * (D / 2 - d) + rx * w, cz + fz * (D / 2 - d) + rz * w];  // d metres in from the street edge, w across
  const rows = [];
  for (let d = 1 + STALL.aisle; d + 2 * STALL.depth <= D - 1; d += 2 * STALL.depth + STALL.aisle) {
    rows.push({ d: d + STALL.depth / 2, nose: +1 });                   // nose towards the aisle on the street side
    rows.push({ d: d + STALL.depth * 1.5, nose: -1 });                 // nose towards the aisle behind
  }
  const near = obstacles.filter(([x, z]) => inside(site, x, z, 2));
  for (const row of rows) {
    for (let w = -W / 2 + 1 + STALL.pitch / 2; w <= W / 2 - 1 - STALL.pitch / 2; w += STALL.pitch) {
      const [x, z] = at(row.d, w), yaw = Math.atan2(fx * row.nose, fz * row.nose);
      const stall = rect(x, z, yaw, STALL.pitch - 0.2, STALL.depth);
      if (!stall.every(([sx, sz]) => inside(site, sx, sz, -0.5))) continue;
      if (!overlaps(stall, slabPoly, -0.3)) continue;
      if (!stall.every(([sx, sz]) => overlaps([[sx, sz]], slabPoly, -0.1))) continue;   // wholly on the asphalt
      if (solidNear(x, z).some(b => overlaps(stall, boxPoly(b), 0.3))) continue;
      if (surfaces.some(b => Math.abs(b.x - x) < 80 && Math.abs(b.z - z) < 80 && overlaps(stall, boxPoly(b), -0.2))) continue;
      if (near.some(([ox, oz]) => Math.hypot(ox - x, oz - z) < 3.2)) continue;
      if (ramps.some(r => Math.hypot(r.x - x, r.z - z) < 7)) continue;
      slots.push({ x, z, yaw, kind: 2, district: site.district });
    }
  }
}
const lotCount = slots.length - kerbCount - drivewayCount;

// ---- out ---------------------------------------------------------------------------------------------------------------------
for (const s of slots) if (!DISTRICTS.includes(s.district)) throw new Error(`parking-slots: unknown district ${s.district}`);
// flat number arrays (one slot, junction or crossing per line), so Unity's JsonUtility reads it straight into float[]
const zone = z => `{"id":${JSON.stringify(z.id)},"poly":[${z.poly.flat().map(r2).join(',')}]}`;
const text = [
  '{',
  `"schema": "opencity-unity.parking-slots.v1",`,
  `"note": ${JSON.stringify('Written by tools/parking-slots.mjs from the city export. JS frame (x east, z south, yaw = atan2(dx, dz), the heading of the car). slots: five numbers a slot, x, z, yaw, kind (index into kinds), district (index into districts). junctions (convex, the kerb ends of their crossings and the stand-off box) and crossings (the walk line, 2 m either side): polygons x0, z0, x1, z1...; no parked car may touch either.')},`,
  `"exportSha256": ${JSON.stringify(lock.exportSha256 ?? null)},`,
  `"car": [${CAR.width}, ${CAR.length}],`,
  `"kinds": ${JSON.stringify(KINDS)},`,
  `"districts": ${JSON.stringify(DISTRICTS)},`,
  `"kerb": ${kerbCount}, "driveway": ${drivewayCount}, "lot": ${lotCount},`,
  `"slots": [`,
  slots.map(s => [r2(s.x), r2(s.z), r3(s.yaw), s.kind, DISTRICTS.indexOf(s.district)].join(',')).join(',\n'),
  `],`,
  `"junctions": [`,
  junctions.map(zone).join(',\n'),
  `],`,
  `"crossings": [`,
  crossings.map(zone).join(',\n'),
  `]`,
  '}',
].join('\n') + '\n';
JSON.parse(text);
if (process.argv.includes('--check')) {
  const same = existsSync(OUT) && readFileSync(OUT, 'utf8') === text;
  console.log(`parking-slots: ${same ? 'matches the export' : 'differs from the export (node tools/parking-slots.mjs)'}`);
  process.exit(same ? 0 : 1);
}
mkdirSync(dirname(OUT), { recursive: true });
writeFileSync(OUT, text);
console.log(`parking-slots: ${kerbCount} kerb, ${drivewayCount} driveway, ${lotCount} lot (${dropped.zone} kerb slots dropped at a junction or crossing) -> ${OUT}`);
