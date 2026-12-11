#!/usr/bin/env node
// U2 look stub: Ledger Heights (the downtown district of the real-scale city) as one compact, gzipped JSON the Unity look
// kit builds a street scene from, until U1's importer places the city (docs/SLICE_PLAN.md 6, U2 "Until U1's importer
// lands"). It runs the browser build's own generator from an OpenCity checkout, so archetype ids, lots, storeys and
// every box are the browser's numbers, never re-derived:
//
//   node tools/look/look-stub.mjs --opencity <OpenCity checkout with src/vendor> [--out Assets/OpenCity/Look/Resources/OpenCityLook/Stub/ledger-heights.stub.bytes]
//   node tools/look/look-stub.mjs --opencity <dir> --check     rebuild in memory and compare with the committed stub (exit 1 on drift)
//
// Coordinates stay in the JS frame (right-handed, y up, metres, yaw = atan2(x, z)); the Unity reader converts once
// (negate x, yaw -> -yaw), the same rule as U1's city-export. Colours are 0xRRGGBB numbers. Each site carries its kit
// parts as flat number rows (field lists in FIELDS) so the file stays small.
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { gzipSync, gunzipSync } from 'node:zlib';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';

export const SCHEMA = 'opencity-unity.look-stub.v2';
const HERE = dirname(fileURLToPath(import.meta.url));
const ROOT = resolve(HERE, '..', '..');
const DEFAULT_OUT = 'Assets/OpenCity/Look/Resources/OpenCityLook/Stub/ledger-heights.stub.bytes';
/**
 * The slice: U1's 12 core tiles of Ledger Heights (tiles 0..3 x 0..2 of 192 m, -48..720 x -48..528; docs/evidence/u1),
 * which hold the downtown district, the arterials round it and the first suburb row south of it. The look route's anchors
 * are the core's.
 */
const AREA = [-48, -48, 720, 528];
/**
 * Everything else (sites, structures, the street layer: roads, slabs, flats, trees, props, lamps, poles, panes) also covers
 * U1's context ring: the 11 tiles round the core (ContextRing 1; the ring's bounding rectangle -240..720 x -240..720). Every
 * site whose lot stands in it is in the stub, so the stub's archetypes are the imported city's.
 */
const STREET_AREA = [-240, -240, 720, 720];

/**
 * Light kinds the look adds to the browser's LIGHT_KINDS (buildings/catalog.js), for the bus stop panes, whose levels
 * transit/shelter-view.js computes itself: the map and adverts are back-lit (0.18 + night x 1.1), the timetable shares the
 * pole's lamp (night x 0.35). Each is one always-open group.
 */
const LOOK_LIGHT_KINDS = Object.freeze({ 'shelter-backlit': { day: 0.18, night: 1.28, closed: 1 }, 'shelter-timetable': { day: 0, night: 0.35, closed: 1 } });

/** Row layouts (one number per field). */
export const FIELDS = Object.freeze({
  boxes: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'pitch', 'colour', 'flags', 'layer', 'roof', 'seed', 'wear', 'scheme'],
  // light (glass, details, lit, signs, pools): the item's light group + 1 (0: none, never lit); level: its share of the group.
  glass: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'colour', 'kind', 'roomWidth', 'roomHeight', 'sill', 'depthRoom', 'lit', 'seed', 'flags', 'level', 'light'],
  details: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'pitch', 'colour', 'cover', 'light'],
  lit: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'colour', 'level', 'light'],
  // u0, v0, u1, v1: the sign face's rectangle in the sign atlas (signAtlas; v up, as the browser's flipY texture).
  signs: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'colour', 'background', 'text', 'lit', 'u0', 'v0', 'u1', 'v1', 'light'],
  doors: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'kind', 'colour', 'glass'],
  // A downlight's soft disc (view.js pools): width across, depth along; surface 0 floor (faces up), 1 ceiling (faces down),
  // 2 wall (upright, facing yaw, depth running up the wall).
  pools: ['x', 'y', 'z', 'width', 'depth', 'yaw', 'surface', 'colour', 'light', 'level'],
  // Light groups (one row each, indexed from 0; an item's `light` is index + 1): kind (lightKinds index), the business hours
  // (open, close; 0-24, close below open crosses midnight) and mode: 0 always trading, 1 trading by the hours, 2 an owned
  // property's light (on only for its owner: the look has none, so it counts as shut).
  groups: ['kind', 'open', 'close', 'mode'],
  // Bus stop panes (transit/shelter.js): a quad facing yaw, y its centre. kind: 0 glass, 1 map, 2 advert, 3 flag, 4 timetable;
  // cell: its drawing in paneAtlas (-1 for glass); light: its light group + 1 (0 none).
  panes: ['x', 'y', 'z', 'width', 'height', 'yaw', 'kind', 'cell', 'light'],
  roads: ['x0', 'z0', 'x1', 'z1', 'class'],
  slabs: ['x0', 'z0', 'x1', 'z1', 'kind', 'colour'],
  flats: ['x', 'y', 'z', 'width', 'depth', 'colour', 'kind'],
  trees: ['x', 'z', 'scale', 'yaw', 'species', 'crown', 'wide', 'trunk', 'trunkHeight', 'tint', 'kit'],
  props: ['kind', 'x', 'y', 'z', 'yaw'],
  lamps: ['x', 'z', 'yaw', 'bulbX', 'bulbY', 'bulbZ'],
  poles: ['x', 'z', 'yaw', 'dx', 'dz'],
  structures: ['x', 'y', 'z', 'width', 'height', 'depth', 'yaw', 'pitch', 'colour', 'flags', 'layer', 'roof', 'seed', 'wear', 'scheme'],
});
// boxes.flags: 1 solid, 2 hidden (collider only). boxes.layer / roof: the facade layer of the sides and of the top face (LAYERS
// index, -1 plain colour), with its seed, wear and scheme (SCHEMES: 0 none, 6 coping): exactly what the browser's tile batch
// gets (kitSite for a site with a facade spec, structureFacade for the B9 shells and every other structure).
// glass.kind: -1 clear see-through glass, else the room kind (ROOM_KINDS index); glass.flags: facades params FLAGS.
// flats.kind: 0 paint, 1 verge or tree pit, 2 apron. slabs.kind: 0 block, 1 edge band, 2 median; slabs.colour: the district's
// pavement (tile-build.js draws every island piece in it). trees.tint: the leaf tint of a kit tree (street-trees.js), trees.kit:
// 1 when the browser draws the tree as a real model (EZ-Tree), 0 for its box-and-icosphere fallback (crown colour). doors.kind: 0 hinge, 1 slide, 2 roller.
export const PROP_KINDS = Object.freeze(['lamp', 'hydrant', 'bin', 'bench']);
export const ROAD_CLASSES = Object.freeze(['arterial', 'downtown', 'collector', 'local', 'alley']);

const colour = c => (typeof c === 'string' && /^#[0-9a-f]{6}$/i.test(c) ? parseInt(c.slice(1), 16) : -1);
const r3 = v => Math.round(v * 1000) / 1000;
const r4 = v => Math.round(v * 10000) / 10000;
const inArea = (x, z, a = AREA) => x >= a[0] && x <= a[2] && z >= a[1] && z <= a[3];
// The street layer is cut into tiles half-open ([x0, x1) like LookStub.Clip), so an item on the far edge belongs to no tile.
const inStreets = (x, z) => x >= STREET_AREA[0] && x < STREET_AREA[2] && z >= STREET_AREA[1] && z < STREET_AREA[3];
const clip = ([x0, z0, x1, z1]) => {
  const r = [Math.max(x0, STREET_AREA[0]), Math.max(z0, STREET_AREA[1]), Math.min(x1, STREET_AREA[2]), Math.min(z1, STREET_AREA[3])];
  return r[2] - r[0] > 1e-6 && r[3] - r[1] > 1e-6 ? r : null;
};
export const PANE_KINDS = Object.freeze(['glass', 'map', 'advert', 'flag', 'timetable']);
export const POOL_SURFACES = Object.freeze(['floor', 'ceiling', 'wall']);
const flat = (rows, fields) => rows.flatMap(row => { if (row.length !== fields.length) throw new Error(`row of ${row.length}, want ${fields.length}`); return row; });

function commitOf(dir) {
  try {
    const commit = execFileSync('git', ['-C', dir, 'rev-parse', 'HEAD'], { windowsHide: true, encoding: 'utf8' }).trim();
    const dirty = execFileSync('git', ['-C', dir, 'status', '--porcelain', '--', 'src'], { windowsHide: true, encoding: 'utf8' }).trim() !== '';
    return { commit, dirty };
  } catch { return { commit: null, dirty: true }; }
}

export async function buildStub(opencity) {
  const load = file => import(pathToFileURL(join(opencity, file)).href);
  const { generateRealCity, REAL_SEED, CURB } = await load('src/game/city/real-city.js');
  const { realStreetProps, realSignalPoles } = await load('src/game/city/real-props.js');
  const { kitSite } = await load('src/vendor/extensions/facades/kit.js');
  const { LAYERS, ROOM_KINDS, STYLES } = await load('src/vendor/extensions/facades/materials.js');
  const { FLAGS } = await load('src/vendor/extensions/facades/params.js');
  const { SCHEMES } = await load('src/vendor/extensions/facades/materials.js');
  const { structureFacade } = await load('src/game/city/facades.js');
  const { DISTRICTS } = await load('src/game/city/districts.js');
  const { layoutAtlas, signKey } = await load('src/vendor/extensions/buildings/signs.js');
  const { LIGHT_KINDS } = await load('src/vendor/extensions/buildings/catalog.js');
  const { stopPanes } = await load('src/game/transit/structures.js');
  const CONCRETE = '#b7b1a2';   // tile-build.js: a block outside any district
  /** real-city.js structureOf: a kit box as the city structure the tile batch draws. */
  const structureOf = (b, solid, hidden, facade) => ({ x: b.at[0], y: b.at[1], z: b.at[2], width: b.size[0], height: b.size[1], depth: b.size[2], color: b.color,
    yaw: b.yaw ?? 0, pitch: b.pitch ?? 0, solid, hidden, b9: true, ...(facade !== undefined ? { facade } : {}) });
  const facadeRow = spec => spec ? [LAYERS.indexOf(spec.layer), spec.roof ? LAYERS.indexOf(spec.roof) : -1, r4(spec.seed), r3(spec.wear), SCHEMES[spec.scheme]] : [-1, -1, 0, 0, 0];
  const city = generateRealCity({ seed: REAL_SEED });

  // ---- sites ---------------------------------------------------------------------------------------------------------------
  const texts = [], textId = t => { let i = texts.indexOf(t); if (i < 0) { i = texts.length; texts.push(t); } return i; };
  const siteKeys = new Set();
  const key = (x, y, z, w, h, d) => [x, y, z, w, h, d].map(v => Math.round(v * 100)).join(',');
  const areaSites = city.sites.filter(s => inArea(s.lot.x, s.lot.z) || inStreets(s.lot.x, s.lot.z));
  // The browser's sign atlas packing (buildings/signs.js; 4096 x 1024 as game/buildings/view.js gives the whole city) over the stub's signs:
  // tools/look/build_signs.py paints it, the kit maps each face to its rectangle.
  const atlas = layoutAtlas(areaSites.flatMap(s => s.signs), { width: 4096, maxHeight: 1024 });
  if (atlas.overflow.length) throw new Error(`sign atlas overflow: ${atlas.overflow.length} faces`);
  const r6 = v => Math.round(v * 1e6) / 1e6;
  const signAtlas = { width: atlas.width, height: atlas.height, pixelsPerMetre: atlas.pixelsPerMetre, panelAlpha: 0.5,
    entries: [...atlas.entries.values()].map(({ x, y, w, h, sign }) => ({ x, y, w, h, style: sign.style, background: sign.background, color: sign.color, text: sign.text })) };
  // Light groups: every light def of the stub's sites (game/buildings runtime: kind, its business's hours or its property), then
  // the look's two shelter groups. An item's `light` column is its group's index + 1.
  const lightKinds = [...Object.entries(LIGHT_KINDS), ...Object.entries(LOOK_LIGHT_KINDS)].map(([name, r]) => ({ name, day: r.day, night: r.night, closed: r.closed }));
  const kindOf = name => { const i = lightKinds.findIndex(k => k.name === name); if (i < 0) throw new Error(`light kind ${name}?`); return i; };
  const groups = [], groupIds = [], groupIndex = new Map();
  const addGroup = (id, row) => { if (groupIndex.has(id)) throw new Error(`duplicate light group ${id}`); groupIndex.set(id, groups.length); groupIds.push(id); groups.push(row); };
  for (const site of areaSites) for (const def of site.lights ?? []) {
    const business = def.business ? (site.businesses ?? []).find(b => b.id === def.business) : null;
    const hours = business?.hours;
    const row = def.property ? [kindOf(def.kind ?? 'interior'), 0, 0, 2]
      : hours && !hours.always ? [kindOf(def.kind ?? 'interior'), r3(hours.open), r3(hours.close), 1] : [kindOf(def.kind ?? 'interior'), 0, 0, 0];
    addGroup(def.id, row);
  }
  addGroup('look:shelter-backlit', [kindOf('shelter-backlit'), 0, 0, 0]);
  addGroup('look:shelter-timetable', [kindOf('shelter-timetable'), 0, 0, 0]);
  // half-precision vertex channels carry the group: exact integers up to 2048
  if (groups.length >= 2047) throw new Error(`${groups.length} light groups: the kit packs a group in a half (2048 max)`);
  const lightOf = id => { if (!id) return 0; const i = groupIndex.get(id); if (i === undefined) throw new Error(`light ${id} has no group`); return i + 1; };
  // game/buildings/view.js cellLight: the light group of the lit cell a point stands in (cells carry the lot's yaw), for the details' night fill.
  const cellLight = (cells, [x, y, z]) => cells.find(cell => {
    const c = Math.cos(cell.yaw ?? 0), s = Math.sin(cell.yaw ?? 0), dx = x - cell.center[0], dz = z - cell.center[2];
    return Math.abs(dx * c - dz * s) <= cell.size[0] / 2 + 0.05 && Math.abs(dx * s + dz * c) <= cell.size[2] / 2 + 0.05
      && Math.abs(y - cell.center[1]) <= cell.size[1] / 2 + 0.05;
  })?.light ?? null;

  const sites = areaSites.map(site => {
    const kit = kitSite(site);
    const litCells = (site.cells ?? []).filter(cell => cell.light);
    const wall = kit.boxes.find(Boolean) ?? null;
    const facades = site.facade ? kit.boxes : null;
    const boxes = site.boxes.map((b, i) => {
      siteKeys.add(key(...b.at, ...b.size));
      const solid = b.solid !== false, hidden = b.hidden === true;
      const spec = hidden ? null : structureFacade(structureOf(b, solid, hidden, facades ? facades[i] : undefined));
      return [...b.at.map(r3), ...b.size.map(r3), r4(b.yaw ?? 0), r4(b.pitch ?? 0), colour(b.color), (solid ? 1 : 0) | (hidden ? 2 : 0), ...facadeRow(spec)];
    });
    const glass = site.glass.map((p, i) => {
      siteKeys.add(key(...p.at, p.size[0], p.size[1], Math.max(p.size[2], 0.08)));
      const s = kit.panes[i];
      const kind = s ? ROOM_KINDS.indexOf(s.room) : -1;
      return [...p.at.map(r3), ...p.size.map(r3), r4(p.yaw ?? 0), colour(p.color), kind,
        r3(s?.bay ?? 0), r3(s?.storey ?? 0), r3(s?.ground ?? 0), r3(s?.parapet ?? 0), r3(s?.lit ?? 0), r4(s?.seed ?? 0), s?.flags ?? 0, r3(p.level ?? 1), lightOf(p.light)];
    });
    const details = site.details.map(d => { if (d.solid) siteKeys.add(key(...d.at, ...d.size));
      return [...d.at.map(r3), ...d.size.map(r3), r4(d.yaw ?? 0), r4(d.pitch ?? 0), colour(d.color), d.cover ? 1 : 0, litCells.length ? lightOf(cellLight(litCells, d.at)) : 0]; });
    const lit = (site.lit ?? []).map(l => [...l.at.map(r3), ...l.size.map(r3), r4(l.yaw ?? 0), colour(l.color), r3(l.level ?? 1), lightOf(l.light)]);
    const signs = site.signs.map(s => [...s.at.map(r3), ...s.size.map(r3), r4(s.yaw ?? 0), colour(s.color), colour(s.background), textId(s.text ?? ''), s.light ? 1 : 0,
      ...(atlas.entries.get(signKey(s))?.uv ?? [0, 0, 0, 0]).map(r6), lightOf(s.light)]);
    const doors = site.doors.map(d => [...d.at.map(r3), ...d.size.map(r3), r4(d.yaw ?? 0), d.kind === 'slide' ? 1 : d.kind === 'roller' ? 2 : 0, colour(d.color ?? '#7d878c'), d.glass ? 1 : 0]);
    const pools = (site.pools ?? []).map(p => [...p.at.map(r3), r3(p.size[0]), r3(p.size[2]), r4(p.yaw ?? 0), POOL_SURFACES.indexOf(p.surface ?? 'floor'), colour(p.color ?? '#ffffff'),
      lightOf(p.light), r3(p.level ?? 1)]);
    if (pools.some(p => p[6] < 0)) throw new Error(`${site.id}: pool surface?`);
    const spec = site.facade ?? null;
    return {
      id: site.id, archetype: site.archetype, name: site.name, block: site.site.block, role: site.site.role ?? null,
      lot: { x: r3(site.lot.x), y: r3(site.lot.y), z: r3(site.lot.z), yaw: r4(site.lot.yaw ?? 0) },
      bounds: { min: site.bounds.min.map(r3), max: site.bounds.max.map(r3) }, height: r3(site.height),
      style: spec?.style ?? null, palette: spec?.palette ?? null,
      storeys: (spec?.storeys ?? []).map(s => ({ use: s.use, y: r3(s.y), height: r3(s.height) })),
      wall: wall ? { layer: LAYERS.indexOf(wall.layer), seed: r4(wall.seed), wear: r3(wall.wear) } : null,
      roof: wall?.roof ? LAYERS.indexOf(wall.roof) : -1,
      enterable: site.enterable ?? null,
      counts: { boxes: boxes.length, glass: glass.length, details: details.length, lit: lit.length, signs: signs.length, doors: doors.length, pools: pools.length },
      boxes: flat(boxes, FIELDS.boxes), glass: flat(glass, FIELDS.glass), details: flat(details, FIELDS.details), lit: flat(lit, FIELDS.lit),
      signs: flat(signs, FIELDS.signs), doors: flat(doors, FIELDS.doors), pools: flat(pools, FIELDS.pools),
    };
  });

  // ---- streets ---------------------------------------------------------------------------------------------------------------
  const roads = [];
  city.roadSurfaces.forEach((r, i) => { const c = clip(r); if (c) roads.push([...c.map(r3), ROAD_CLASSES.indexOf(city.streets[i].class)]); });
  for (const a of city.alleys ?? []) { const c = clip(a.rect); if (c) roads.push([...c.map(r3), ROAD_CLASSES.indexOf('alley')]); }
  const slabs = [], flats = [], trees = [];
  for (const block of city.blocks.concat(city.tiles.flatMap(t => t.blocks)).filter((b, i, all) => all.indexOf(b) === i)) {
    const kind = block.face ? 0 : block.id.startsWith('median.') ? 2 : block.id.startsWith('edge.') ? 1 : -1;
    if (kind >= 0) for (const p of block.islandPieces ?? []) { const c = clip(p); if (c && inStreets((p[0] + p[2]) / 2, (p[1] + p[3]) / 2)) slabs.push([...p.map(r3), kind, colour(DISTRICTS[block.district]?.pavement ?? CONCRETE)]); }
    for (const p of block.props ?? []) {
      if (!(p.height <= 0.08) || !inStreets(p.x, p.z)) continue;
      flats.push([r3(p.x), r3(p.y), r3(p.z), r3(p.width), r3(p.depth), colour(p.color), block.id.startsWith('paint.') ? 0 : block.id.startsWith('street.') ? 1 : 2]);
    }
    for (const t of block.trees ?? []) if (inStreets(t.x, t.z)) trees.push([r3(t.x), r3(t.z), r3(t.s), r4(t.yaw ?? 0), t.species === 'conifer' ? 1 : 0, colour(t.crown), r3(t.wide ?? 1), r3(t.trunk ?? 0.3), r3(t.trunkH ?? 3),
      colour(t.tint ?? '#ffffff'), t.kit ? 1 : 0]);
  }
  const { props: allProps, lamps: allLamps } = realStreetProps(city);
  const props = allProps.filter(p => inStreets(p.x, p.z)).map(p => [PROP_KINDS.indexOf(p.kind), r3(p.x), r3(p.y ?? 0), r3(p.z), r4(p.yaw ?? 0)]);
  const lamps = allLamps.filter(l => inStreets(l.x, l.z)).map(l => [r3(l.x), r3(l.z), r4(l.yaw), ...l.bulb.map(r3)]);
  const poles = realSignalPoles(city).filter(p => inStreets(p.x, p.z)).map(p => [r3(p.x), r3(p.z), r4(p.yaw), p.dx, p.dz]);
  // A site whose lot stands outside the stub can still reach into it (the midrise rows just west of the ring): its parts are
  // its own tile's, never structures here.
  const areaSet = new Set(areaSites);
  for (const site of city.sites) if (!areaSet.has(site)) {
    for (const b of site.boxes) siteKeys.add(key(...b.at, ...b.size));
    for (const p of site.glass) siteKeys.add(key(...p.at, p.size[0], p.size[1], Math.max(p.size[2], 0.08)));
    for (const d of site.details) if (d.solid) siteKeys.add(key(...d.at, ...d.size));
  }
  // Everything else that stands in the area and is not part of a site: the stations, bus shelters, bollards.
  const structures = city.tiles.flatMap(t => t.structures).filter(s => (inArea(s.x, s.z) || inStreets(s.x, s.z)) && !siteKeys.has(key(s.x, s.y, s.z, s.width, s.height, s.depth)))
    .map(s => [r3(s.x), r3(s.y), r3(s.z), r3(s.width), r3(s.height), r3(s.depth), r4(s.yaw ?? 0), r4(s.pitch ?? 0), colour(s.color), (s.solid ? 1 : 0) | (s.hidden ? 2 : 0),
      ...facadeRow(s.hidden ? null : structureFacade(s))]);
  // Bus stop panes (transit/structures.js stopPanes over the whole city, as the browser feeds transit/shelter-view.js): the view
  // hands out maps and adverts by a serial over every pane (n % 2 maps, n % 6 adverts), so the serial runs over the full list.
  const paneCells = [], paneCellIndex = new Map();
  const cellOf = (key, cell) => { if (!paneCellIndex.has(key)) { paneCellIndex.set(key, paneCells.length); paneCells.push(cell); } return paneCellIndex.get(key); };
  const panes = [];
  stopPanes(city.transitData, { curb: CURB }).forEach((pane, n) => {
    if (!inStreets(pane.x, pane.z)) return;
    const kind = PANE_KINDS.indexOf(pane.kind);
    if (kind < 0) throw new Error(`pane kind ${pane.kind}?`);
    const lines = (pane.row?.lines ?? []).map(line => ({ id: line.id, color: line.color }));
    const cell = pane.kind === 'map' ? cellOf(`map:${n % 2}`, { kind: 'map', seed: n % 2 })
      : pane.kind === 'advert' ? cellOf(`advert:${n % 6}`, { kind: 'advert', seed: n % 6 })
        : pane.kind === 'flag' ? cellOf(`flag:${pane.row?.stop}:${lines.map(l => l.id).join(',')}`, { kind: 'flag', stop: pane.row?.stop ?? '', lines })
          : pane.kind === 'timetable' ? cellOf('timetable', { kind: 'timetable' }) : -1;
    const light = pane.kind === 'map' || pane.kind === 'advert' ? lightOf('look:shelter-backlit') : pane.kind === 'timetable' ? lightOf('look:shelter-timetable') : 0;
    panes.push([r3(pane.x), r3(pane.y), r3(pane.z), r3(pane.width), r3(pane.height), r4(pane.yaw), kind, cell, light]);
  });
  // transit/shelter-view.js: 8 columns of 128 x 176 px cells, painted by tools/look/build_signs.py (panes.png).
  const paneAtlas = { columns: 8, cellWidth: 128, cellHeight: 176, rows: Math.max(1, Math.ceil(paneCells.length / 8)), cells: paneCells };
  const anchors = Object.values(city.anchors).filter(a => inArea(a.position[0], a.position[2]))
    .map(a => ({ name: a.name, kind: a.kind, position: a.position.map(r3), yaw: r4(a.yaw ?? 0) }))
    .sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));

  const archetypes = [...new Set(sites.map(s => s.archetype))].sort();
  const stub = {
    schema: SCHEMA, area: AREA, streetArea: STREET_AREA, curb: CURB, seed: REAL_SEED,
    frame: { handedness: 'right', up: 'y', units: 'metres', yaw: 'atan2(x, z); 0 faces +z', unity: 'negate x, yaw -> -yaw' },
    fields: FIELDS, propKinds: PROP_KINDS, roadClasses: ROAD_CLASSES, layers: LAYERS, roomKinds: ROOM_KINDS, flags: FLAGS, schemes: SCHEMES,
    styles: Object.fromEntries(Object.entries(STYLES).map(([k, v]) => [k, v.layer])),
    paneKinds: PANE_KINDS, poolSurfaces: POOL_SURFACES,
    archetypes, texts, signAtlas, paneAtlas, lightKinds, groupIds,
    counts: { sites: sites.length, roads: roads.length, slabs: slabs.length, flats: flats.length, trees: trees.length, props: props.length,
      lamps: lamps.length, poles: poles.length, structures: structures.length, anchors: anchors.length, groups: groups.length, panes: panes.length },
    anchors, sites, groups: flat(groups, FIELDS.groups), panes: flat(panes, FIELDS.panes),
    roads: flat(roads, FIELDS.roads), slabs: flat(slabs, FIELDS.slabs), flats: flat(flats, FIELDS.flats), trees: flat(trees, FIELDS.trees),
    props: flat(props, FIELDS.props), lamps: flat(lamps, FIELDS.lamps), poles: flat(poles, FIELDS.poles), structures: flat(structures, FIELDS.structures),
  };
  const json = JSON.stringify(stub);
  return { stub, json, sha256: createHash('sha256').update(json).digest('hex') };
}

async function main() {
  const { values } = parseArgs({ options: { opencity: { type: 'string' }, out: { type: 'string' }, check: { type: 'boolean' } } });
  if (!values.opencity) { console.error('look-stub: --opencity <OpenCity checkout> is required'); process.exit(2); }
  const opencity = resolve(values.opencity);
  const out = resolve(ROOT, values.out ?? DEFAULT_OUT);
  const built = await buildStub(opencity);
  const source = { repo: 'https://github.com/kblood/OpenCity.git', ...commitOf(opencity), tool: 'tools/look/look-stub.mjs' };
  if (values.check) {
    const have = JSON.parse(gunzipSync(readFileSync(out)).toString('utf8'));
    const { source: _s, ...rest } = have;
    const same = JSON.stringify(rest) === built.json;
    console.log(same ? `look-stub: ${out} matches (${built.sha256.slice(0, 12)})` : `look-stub: ${out} DRIFTS from ${opencity} (rebuild with --opencity)`);
    process.exitCode = same ? 0 : 1;
    return;
  }
  const doc = JSON.stringify({ source, ...built.stub });
  mkdirSync(dirname(out), { recursive: true });
  const gz = gzipSync(Buffer.from(doc, 'utf8'), { level: 9, mtime: 0 });
  writeFileSync(out, gz);
  console.log(`look-stub: ${built.stub.counts.sites} sites (${built.stub.archetypes.join(', ')}), ${(doc.length / 1e6).toFixed(2)} MB json, ${(gz.length / 1e6).toFixed(2)} MB gz -> ${out}`);
  console.log(`look-stub: ${JSON.stringify(built.stub.counts)} from OpenCity ${source.commit?.slice(0, 10)}${source.dirty ? ' (dirty)' : ''}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main();
