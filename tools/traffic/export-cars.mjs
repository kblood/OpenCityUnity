#!/usr/bin/env node
// Traffic car meshes for the Unity client. Builds each car's two levels straight from its full model (GameSystems
// export/vehicles/<model>.glb) with the shell of the GameSystems LOD kit (tools/lod/lib/shell.mjs): one closed mesh with one
// material and a part id per vertex, every triangle facing out, held to the full model in nine views with back faces culled. A level
// that lost a panel is not written. car-parts.json says which material is which part and how many triangles a level may have.
//
//   node tools/traffic/export-cars.mjs --gs <GameSystems checkout> [--car <model>]   build and lock (about 45 s a car; run npm ci in <gs>/tools/lod first)
//   node tools/traffic/export-cars.mjs --check                                       the committed files are the locked ones; exit 1 if not
//
// Writes Assets/OpenCity/Traffic/Resources/OpenCityTraffic/Cars/<model>.near.bytes and .far.bytes, tools/traffic/reference/<model>.coverage.bin
// (what the full model shows in the nine views: the dotnet and EditMode tests hold the committed and the imported mesh to it) and
// cars.lock.json (the GameSystems commit, the full models' sha256, every output's sha256 and size).
//
// The files before this one came from a Blender script over OpenCity's *_lod2.glb. Those had already lost the Halden's rear doors and
// the Mote's rims, its single-sided output hid every panel that relied on a double-sided material, and its Decimate pass tore the
// far meshes along their split vertices (docs/evidence/traffic-look/README.md).
//
// OCCAR1 file (little endian): "OCCAR1\0\0" | u32 vertices | u32 indices | f32 length, width, height, rear bumper z | vertices x
// { f32 x, y, z (OpenCity frame: right-handed, y up, +z forward), f32 nx, ny, nz, u8 part } | u16 indices (counter-clockwise from the
// front). The Unity reader (TrafficMeshes) negates x and flips the winding.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
export const CARS = 'Assets/OpenCity/Traffic/Resources/OpenCityTraffic/Cars', REFERENCE = 'tools/traffic/reference', LOCK = 'tools/traffic/cars.lock.json', PARTS = 'tools/traffic/car-parts.json';
const sha256 = bytes => createHash('sha256').update(bytes).digest('hex');
const git = (dir, ...args) => execFileSync('git', ['-C', dir, ...args], { windowsHide: true, encoding: 'utf8' }).trim();

/** A shell level as an OCCAR1 file. */
export function occar({ positions, normals, part, index }) {
  const nv = part.length, ni = index.length, lo = [Infinity, Infinity, Infinity], hi = [-Infinity, -Infinity, -Infinity];
  if (nv > 65535) throw new Error(`${nv} vertices do not fit 16-bit indices`);
  for (let i = 0; i < positions.length; i++) { lo[i % 3] = Math.min(lo[i % 3], positions[i]); hi[i % 3] = Math.max(hi[i % 3], positions[i]); }
  const b = Buffer.alloc(32 + nv * 25 + ni * 2);
  b.write('OCCAR1', 0, 'latin1'); b.writeUInt32LE(nv, 8); b.writeUInt32LE(ni, 12);
  [hi[2] - lo[2], hi[0] - lo[0], hi[1], lo[2]].forEach((v, k) => b.writeFloatLE(v, 16 + k * 4));
  let o = 32;
  for (let i = 0; i < nv; i++) {
    for (let k = 0; k < 3; k++) { b.writeFloatLE(positions[i * 3 + k], o + k * 4); b.writeFloatLE(normals[i * 3 + k], o + 12 + k * 4); }
    b[o + 24] = part[i]; o += 25;
  }
  for (const i of index) o = b.writeUInt16LE(i, o);
  return b;
}

/**
 * The level without its triangles of no area (as float32, the dotnet CarMeshNormalsAreFinite measure): the kit's decimation can fold
 * a thin strip flat (the Tolvan's far cab-back rib, 52 triangles, kit 0.6.1), and their vertices then carry zero normals, which URP's
 * normalize() turns into NaN (lane U6's white blob). They cover nothing, so the coverage holds. The vertices no triangle uses any more
 * go too (the EditMode test holds every vertex's normal to unit length). A level without any is returned as it is.
 */
export function dropFlat(level) {
  const p = Float32Array.from(level.positions), keep = [];
  for (let t = 0; t < level.index.length; t += 3) {
    const a = level.index[t] * 3, b = level.index[t + 1] * 3, c = level.index[t + 2] * 3;
    const ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2];
    const cx = uy * vz - uz * vy, cy = uz * vx - ux * vz, cz = ux * vy - uy * vx;
    if (cx * cx + cy * cy + cz * cz >= 1e-20) keep.push(level.index[t], level.index[t + 1], level.index[t + 2]);
  }
  if (keep.length === level.index.length) return level;
  const map = new Int32Array(level.part.length).fill(-1), positions = [], normals = [], part = [];
  const index = keep.map(v => {
    if (map[v] < 0) {
      map[v] = part.length;
      positions.push(level.positions[v * 3], level.positions[v * 3 + 1], level.positions[v * 3 + 2]);
      normals.push(level.normals[v * 3], level.normals[v * 3 + 1], level.normals[v * 3 + 2]);
      part.push(level.part[v]);
    }
    return map[v];
  });
  return { ...level, positions, normals, part, index, triangles: index.length / 3, vertices: part.length };
}

/** What is wrong with the committed files against the lock; empty when nothing is. */
export function verify(root = ROOT) {
  const lock = JSON.parse(readFileSync(join(root, LOCK), 'utf8')), parts = JSON.parse(readFileSync(join(root, PARTS), 'utf8')), problems = [];
  for (const car of Object.keys(parts.cars)) if (!lock.cars[car]) problems.push(`${car} is in car-parts.json but not locked`);
  if (lock.parts !== sha256(JSON.stringify(parts))) problems.push('car-parts.json changed since the cars were built');
  for (const car of Object.values(lock.cars)) for (const [path, want] of Object.entries(car.files)) {
    if (!existsSync(join(root, path))) problems.push(`${path} is missing`);
    else if (sha256(readFileSync(join(root, path))) !== want.sha256) problems.push(`${path} is not the locked file`);
  }
  return problems;
}

async function build(gs, only) {
  if (!existsSync(join(gs, 'tools/lod/node_modules'))) throw new Error(`run npm ci in ${join(gs, 'tools/lod')} first`);
  const { buildShell, KIT_VERSION, packReference, getIO } = await import(pathToFileURL(join(gs, 'tools/lod/index.mjs')).href);
  const dirty = git(gs, 'status', '--porcelain', '--', 'tools/lod', 'export/vehicles');
  if (dirty) throw new Error(`commit the GameSystems checkout first, the lock pins its commit:\n${dirty}`);
  const commit = git(gs, 'rev-parse', 'HEAD'), spec = JSON.parse(readFileSync(join(ROOT, PARTS), 'utf8')), old = existsSync(join(ROOT, LOCK)) ? JSON.parse(readFileSync(join(ROOT, LOCK), 'utf8')) : { cars: {} };
  if (only && !spec.cars[only]) throw new Error(`car-parts.json has no ${only}`);
  const lock = { comment: 'Written by tools/traffic/export-cars.mjs: the traffic car meshes and what they were built from.', repo: 'https://github.com/kblood/GameSystems.git', commit, kit: KIT_VERSION, parts: sha256(JSON.stringify(spec)), cars: {} };
  const { cars, comment, ...shared } = spec;
  let failed = false;
  for (const [car, own] of Object.entries(cars)) {
    if (only && car !== only) { if (old.cars[car]) lock.cars[car] = old.cars[car]; continue; }
    const source = `export/vehicles/${car}.glb`, glb = readFileSync(join(gs, source));
    const { levels, reference, report } = await buildShell(await (await getIO()).readBinary(glb), { ...shared, ...own });
    const entry = lock.cars[car] = { source, sha256: sha256(glb), triangles: report.source.triangles, files: {} };
    const put = (path, bytes, facts) => { mkdirSync(join(ROOT, path, '..'), { recursive: true }); writeFileSync(join(ROOT, path), bytes); entry.files[path] = { sha256: sha256(bytes), bytes: bytes.length, ...facts }; };
    for (const built of levels) {
      const l = dropFlat(built), c = l.coverage;
      if (l !== built) console.log(`${car}.${l.name}: dropped ${built.triangles - l.triangles} triangles of no area`);
      console.log(`${car}.${l.name}: ${l.triangles} triangles, ${l.vertices} vertices; ${l.ok ? 'ok' : 'LOST'}: ${c.lostPct} % of the worst view, largest piece ${c.largestCm2} cm2, see-through ${c.throughCm2} cm2`);
      if (!l.ok) { failed = true; continue; }
      put(`${CARS}/${car}.${l.name}.bytes`, occar(l), { triangles: l.triangles, vertices: l.vertices, lostPct: c.lostPct, largestCm2: c.largestCm2, throughCm2: c.throughCm2 });
    }
    put(`${REFERENCE}/${car}.coverage.bin`, packReference(reference));
  }
  if (failed) throw new Error('a level lost part of the car; nothing is locked');
  writeFileSync(join(ROOT, LOCK), JSON.stringify(lock, null, 1) + '\n');
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const arg = name => { const i = process.argv.indexOf(name); return i < 0 ? null : process.argv[i + 1]; };
  try {
    if (process.argv.includes('--check')) { const problems = verify(); for (const p of problems) console.error(p); console.log(problems.length ? `${problems.length} problem(s)` : 'the traffic cars are the locked ones'); process.exitCode = problems.length ? 1 : 0; }
    else if (arg('--gs')) await build(resolve(arg('--gs')), arg('--car'));
    else { console.error('usage: export-cars.mjs --gs <GameSystems checkout> [--car <model>] | --check'); process.exitCode = 1; }
  } catch (error) { console.error(error.message); process.exitCode = 1; }
}
