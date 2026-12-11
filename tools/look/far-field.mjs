#!/usr/bin/env node
// U2 far field: the browser's horizon (R4-1, src/game/city/far-field.js with GameSystems extensions/far-field) as one
// compact, gzipped JSON the Unity look draws past the imported tiles: the land and sea ring to 16 km, the city and region
// masses (one box or gable per volume, with their facade numbers), the night street lights, the aviation beacons and the
// game's own bay. It runs the browser build's own builders from an OpenCity checkout, so every number is the browser's:
//
//   node tools/look/far-field.mjs --opencity <OpenCity checkout with src/vendor> [--out <stub>]
//   node tools/look/far-field.mjs --opencity <dir> --check      rebuild in memory and compare with the committed stub
//
// Coordinates stay in the JS frame (right-handed, y up, metres, yaw about y as three.js turns it); the Unity reader negates
// x once. Kept JsonUtility-shaped (flat arrays, no dictionaries). Masses inside the imported tiles (U1's 12 core tiles and
// the context ring) are left out: the near city draws them.
import { createHash } from 'node:crypto';
import { execFileSync } from 'node:child_process';
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { gzipSync, gunzipSync } from 'node:zlib';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';

export const SCHEMA = 'opencity-unity.far-field.v1';
const HERE = dirname(fileURLToPath(import.meta.url));
const ROOT = resolve(HERE, '..', '..');
const DEFAULT_OUT = 'Assets/OpenCity/Look/Resources/OpenCityLook/Stub/far-field.stub.bytes';
/** U1's imported tiles: the core (look-stub.mjs AREA) and every city tile within one tile of it (CityImporter ContextRing 1). */
const CORE = [-48, -48, 720, 528];
const TILE = 192;
const TIERS = ['MINIMAL', 'LOW', 'MEDIUM', 'HIGH'];
/** Row layouts (one number per field). */
export const FIELDS = Object.freeze({
  // kind: 0 box, 1 gable (ridge along local x), 2 tree clump; tiers: bit i set when FAR_TIERS[TIERS[i]] keeps it
  // (tierMasses); flags: 1 beacon (an aviation light on its top), 2 offshore, 4 city (the playable city's own), 8 house.
  // Facade numbers (scheme -1: none, a plain mass in its colour, as the game's facade shader draws it): scheme (SCHEMES), layer and roof (LAYERS
  // index, -1 none), bay, storey, ground (the ground floor's height), window width, sill, head, lit (the lit-room share).
  masses: ['x', 'y0', 'z', 'width', 'height', 'depth', 'yaw', 'colour', 'kind', 'tiers', 'flags',
    'scheme', 'layer', 'roof', 'bay', 'storey', 'ground', 'window', 'sill', 'head', 'lit', 'seed'],
  // tone: LIGHT_TONES (0 sodium, 1 warm LED, 2 neutral LED, 3 aviation)
  lights: ['x', 'y', 'z', 'tone'],
});

const r1 = v => Math.round(v * 10) / 10;
const r2 = v => Math.round(v * 100) / 100;
const r3 = v => Math.round(v * 1000) / 1000;
const r4 = v => Math.round(v * 10000) / 10000;
const hex = c => (typeof c === 'number' ? c : parseInt(String(c ?? '#cfc8ba').replace('#', ''), 16));

function sourceOf(dir) {
  try {
    const commit = execFileSync('git', ['-C', dir, 'rev-parse', 'HEAD'], { windowsHide: true, encoding: 'utf8' }).trim();
    const dirty = execFileSync('git', ['-C', dir, 'status', '--porcelain', '--', 'src'], { windowsHide: true, encoding: 'utf8' }).trim() !== '';
    return { commit, dirty };
  } catch { return { commit: null, dirty: true }; }
}

export async function buildFarField(opencity) {
  const load = file => import(pathToFileURL(join(opencity, file)).href);
  const { generateRealCity, REAL_SEED } = await load('src/game/city/real-city.js');
  const ff = await load('src/game/city/far-field.js');
  const rt = await load('src/vendor/extensions/far-field/runtime.js');
  const { LAYERS, SCHEMES } = await load('src/vendor/extensions/facades/materials.js');
  const { streetProps } = await load('src/game/props/layout.js');
  const city = generateRealCity({ seed: REAL_SEED });
  const macro = JSON.parse(readFileSync(join(opencity, 'docs/evidence/w0/world-macro.v1.json'), 'utf8'));

  // ---- the imported tiles (never drawn here) ------------------------------------------------------------------------------
  const near = city.tiles.filter(t => t.maxX > CORE[0] - TILE && t.minX < CORE[2] + TILE && t.maxZ > CORE[1] - TILE && t.minZ < CORE[3] + TILE);
  const nearIds = new Set(near.map(t => t.id));
  const inNear = (x, z) => near.some(t => x >= t.minX && x < t.maxX && z >= t.minZ && z < t.maxZ);

  // ---- masses and lights, as createCityFarField builds them -----------------------------------------------------------------
  const edge = city.cityEdge ?? 600, inner = edge + 30;
  const world = ff.macroWorld(macro, city);
  const ground = ff.groundHeight(world);
  const region = ff.regionContent(macro, world, [-edge - 40, -edge - 40, edge + 40, edge + 40], { ground: ff.drawnGround(ground, inner) });
  const masses = [...ff.cityMasses(city), ...region.masses].filter(m => !(m.group === 'city' && m.tile != null && nearIds.has(m.tile)));
  const kept = TIERS.map(t => new Set(rt.tierMasses(masses, rt.FAR_TIERS[t])));
  const massRows = [];
  for (const m of masses) {
    let tiers = 0;
    kept.forEach((set, i) => { if (set.has(m)) tiers |= 1 << i; });
    if (!tiers) continue;
    const f = m.facade;
    const kind = m.kind === 'gable' ? 1 : m.type === 'trees' ? 2 : 0;
    const flags = (m.beacon ? 1 : 0) | (m.offshore ? 2 : 0) | (m.group === 'city' ? 4 : 0) | (m.type === 'house' || m.type === 'roof' || /^house/.test(m.type ?? '') ? 8 : 0);
    massRows.push(r2(m.x), r2(m.y0), r2(m.z), r2(m.width), r2(Math.max(0.05, m.y1 - m.y0)), r2(m.depth), r4(m.yaw ?? 0), hex(m.color), kind, tiers, flags,
      f ? SCHEMES[f.scheme] ?? 0 : -1, f ? LAYERS.indexOf(f.layer) : -1, f?.roof ? LAYERS.indexOf(f.roof) : -1,
      r2(f?.bay ?? 0), r2(f?.storey ?? 0), r2(f?.ground ?? 0), r2(f?.window?.width ?? 0), r2(f?.window?.sill ?? 0), r2(f?.window?.head ?? 0),
      r3(f?.lit ?? 0), r4(f?.seed ?? 0));
  }
  const lightRows = [];
  const lamps = streetProps(city).lamps;
  lamps.forEach((lamp, i) => {
    const [x, y, z] = [lamp.bulb?.[0] ?? lamp.x, lamp.bulb?.[1] ?? 5.4, lamp.bulb?.[2] ?? lamp.z];
    if (inNear(x, z)) return; // the near city's own lamps and pools
    lightRows.push(r2(x), r2(y), r2(z), rt.lampTone(x, z, i));
  });
  const regionLights = region.lights;
  for (let i = 0; i < regionLights.length; i += 3) {
    const x = regionLights[i], z = regionLights[i + 2];
    lightRows.push(r2(x), r2(regionLights[i + 1]), r2(z), rt.lampTone(x, z, lamps.length + i / 3));
  }
  // The landmarks' own aviation lights (flat x, y, z); those on tall masses come from the mass rows' beacon flag per tier.
  for (let i = 0; i < region.beacons.length; i += 3) {
    lightRows.push(r2(region.beacons[i]), r2(region.beacons[i + 1]), r2(region.beacons[i + 2]), rt.LIGHT_TONES.aviation);
  }

  // ---- the land and sea ring --------------------------------------------------------------------------------------------------
  const nearSea = ff.nearSeaOf(city);
  const terrain = ff.horizonTerrain(world, ff.deepUnderNearSea(ground, world, nearSea), { inner });
  const n = terrain.positions.length / 3;
  const xz = new Array(n * 2), heights = new Array(n), colours = new Array(n * 3), water = new Array(n);
  for (let i = 0; i < n; i++) {
    xz[i * 2] = r1(terrain.positions[i * 3]); xz[i * 2 + 1] = r1(terrain.positions[i * 3 + 2]);
    heights[i] = r2(terrain.positions[i * 3 + 1]);
    for (let c = 0; c < 3; c++) colours[i * 3 + c] = r4(terrain.colors[i * 3 + c]);
    water[i] = terrain.water[i] ? 1 : 0;
  }

  // ---- the game's own bay (the water body the browser's water kit draws, at its level over its bed) -------------------------
  // A grid whose lines take every corner of the (axis-aligned) shore polygon besides a 16 m step, so each cell is wholly in or
  // out of the bay: inside[] per cell, depth[] (m under the surface) per grid point.
  const bay = city.water?.bodies?.find(b => b.id === 'bay');
  let bayOut = null;
  if (bay?.shape?.points?.length) {
    const pts = bay.shape.points;
    const lines = (vals, step) => {
      const lo = Math.min(...vals), hi = Math.max(...vals), set = new Set(vals.map(r2));
      for (let v = lo; v < hi; v += step) set.add(r2(v));
      return [...set].sort((a, b) => a - b);
    };
    const xs = lines(pts.map(p => p[0]), 16), zs = lines(pts.map(p => p[1]), 16);
    const within = (x, z) => {
      let inside = false;
      for (let i = 0, j = pts.length - 1; i < pts.length; j = i++) {
        const [xi, zi] = pts[i], [xj, zj] = pts[j];
        if ((zi > z) !== (zj > z) && x < ((xj - xi) * (z - zi)) / (zj - zi) + xi) inside = !inside;
      }
      return inside;
    };
    const depth = [], inside = [];
    for (const z of zs) for (const x of xs) depth.push(r2(Math.max(0, bay.level - (bay.bed?.height?.(x, z) ?? bay.level - 20))));
    for (let j = 0; j + 1 < zs.length; j++) for (let i = 0; i + 1 < xs.length; i++) inside.push(within((xs[i] + xs[i + 1]) / 2, (zs[j] + zs[j + 1]) / 2) ? 1 : 0);
    bayOut = { level: bay.level, points: pts.flatMap(p => [r2(p[0]), r2(p[1])]), xs, zs, depth, inside };
  }

  const tiers = TIERS.map(t => {
    const s = rt.FAR_TIERS[t];
    return { name: t, far: s.far, aerial: s.aerial, thin: s.thin, lights: s.lights, sea: s.sea, city: Number.isFinite(s.city) ? s.city : 0, region: s.region };
  });
  return {
    schema: SCHEMA,
    source: { repo: 'https://github.com/kblood/OpenCity.git', ...sourceOf(opencity) },
    seaLevel: ff.SEA_LEVEL,
    // ringGrid({ inner, outer, rings, segments }): vertex i = r * segments + s; two triangles per cell (a b c, b d c with
    // b = s + 1 wrapped, c / d one ring out), wound up in the JS frame. colours linear rgb; water 1 under the sea.
    ring: { inner, outer: 16000, rings: 84, segments: 320, xz, heights, colours, water },
    sea: { rect: nearSea?.rect ?? null, band: nearSea?.band ?? 0, shallowShare: r4(ff.shelfShareOf(city)), deep: '#0b3442', shallow: '#3fb7a6' },
    bay: bayOut,
    nearTiles: near.flatMap(t => [t.minX, t.minZ, t.maxX, t.maxZ]),
    tiers,
    layers: LAYERS,
    fields: FIELDS,
    masses: massRows,
    lights: lightRows,
  };
}

export function encode(far) {
  return gzipSync(Buffer.from(JSON.stringify(far)), { level: 9, mtime: 0 });
}

async function main() {
  const { values } = parseArgs({ options: { opencity: { type: 'string' }, out: { type: 'string' }, check: { type: 'boolean' } } });
  if (!values.opencity) throw new Error('--opencity <checkout with src/vendor> is required');
  const far = await buildFarField(resolve(values.opencity));
  const bytes = encode(far);
  const out = resolve(ROOT, values.out ?? DEFAULT_OUT);
  const stats = `${far.masses.length / FIELDS.masses.length} masses, ${far.lights.length / FIELDS.lights.length} lights, ${far.ring.heights.length} ring vertices, ${far.nearTiles.length / 4} near tiles`;
  if (values.check) {
    let old;
    try { old = JSON.parse(gunzipSync(readFileSync(out)).toString('utf8')); } catch { old = null; }
    const same = old && JSON.stringify({ ...old, source: null }) === JSON.stringify({ ...far, source: null });
    console.log(same ? `far-field: up to date (${stats})` : `far-field: ${out} differs from a rebuild (${stats})`);
    process.exit(same ? 0 : 1);
  }
  mkdirSync(dirname(out), { recursive: true });
  writeFileSync(out, bytes);
  const sha = createHash('sha256').update(bytes).digest('hex');
  console.log(`far-field: ${out} (${(bytes.length / 1024).toFixed(0)} KB, sha256 ${sha}): ${stats}; source ${far.source.commit}${far.source.dirty ? ' (dirty)' : ''}`);
}

if (import.meta.url === pathToFileURL(process.argv[1]).href) await main();
