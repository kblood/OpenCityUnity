// The traffic cars (tools/traffic/export-cars.mjs): the committed meshes are the ones the full models were built into, the lock covers
// every car and level, and the OCCAR1 writer gives what the Unity reader expects. Panels: CarCoverage in the dotnet and EditMode tests.
import assert from 'node:assert/strict';
import { cpSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { CARS, LOCK, occar, PARTS, REFERENCE, verify } from '../traffic/export-cars.mjs';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
const read = path => JSON.parse(readFileSync(join(ROOT, path), 'utf8'));

test('the committed car meshes and references are the locked ones', () => assert.deepEqual(verify(), []));

test('the lock has every car of the catalogue at both levels, inside its triangle budget', () => {
  const lock = read(LOCK), parts = read(PARTS);
  const catalogue = /Models = \{([^}]*)\}/.exec(readFileSync(join(ROOT, 'Assets/OpenCity/Traffic/Runtime/Core/CarCatalog.cs'), 'utf8'))[1].match(/\w+/g);
  assert.deepEqual(Object.keys(lock.cars).sort(), [...catalogue].sort());
  assert.deepEqual(Object.keys(parts.cars).sort(), [...catalogue].sort());
  const files = Object.values(lock.cars).flatMap(car => Object.keys(car.files));
  for (const dir of [CARS, REFERENCE]) for (const name of readdirSync(join(ROOT, dir)).filter(n => /\.(bytes|bin)$/.test(n))) assert.ok(files.includes(`${dir}/${name}`), `${name} is not locked`);
  for (const car of catalogue) for (const level of ['near', 'far']) {
    const b = readFileSync(join(ROOT, CARS, `${car}.${level}.bytes`)), tris = b.readUInt32LE(12) / 3;
    assert.ok(level === 'near' ? tris > 6000 && tris <= 12060 : tris > 1200 && tris <= 2060, `${car}.${level} has ${tris} triangles`);
  }
});

test('a changed, missing or unlocked file is reported', t => {
  const dir = mkdtempSync(join(tmpdir(), 'ocu-cars-'));
  t.after(() => rmSync(dir, { recursive: true, force: true }));
  for (const path of [CARS, REFERENCE, LOCK, PARTS]) cpSync(join(ROOT, path), join(dir, path), { recursive: true });
  assert.deepEqual(verify(dir), []);
  const near = join(dir, CARS, 'halden_suv.near.bytes'), bytes = readFileSync(near);
  bytes[bytes.length - 1] ^= 1;
  writeFileSync(near, bytes);
  rmSync(join(dir, CARS, 'mote_hatch.far.bytes'));
  const lock = JSON.parse(readFileSync(join(dir, LOCK), 'utf8'));
  delete lock.cars.vireo_coupe;
  writeFileSync(join(dir, LOCK), JSON.stringify(lock));
  const problems = verify(dir);
  assert.equal(problems.length, 3, problems.join('\n'));
  assert.ok(dirname(near) && problems.some(p => p.includes('halden_suv.near')) && problems.some(p => p.includes('mote_hatch.far')) && problems.some(p => p.includes('vireo_coupe')));
});

test('an OCCAR1 file has the header, 25 bytes a vertex and 16-bit indices', () => {
  const b = occar({ positions: [-1, 0, -2, 1, 0, -2, 0, 1.5, 2], normals: [0, 0, 1, 0, 0, 1, 0, 0, 1], part: [0, 4, 10], index: [0, 1, 2] });
  assert.equal(b.length, 32 + 3 * 25 + 3 * 2);
  assert.equal(b.toString('latin1', 0, 6), 'OCCAR1');
  assert.deepEqual([b.readUInt32LE(8), b.readUInt32LE(12)], [3, 3]);
  assert.deepEqual([16, 20, 24, 28].map(o => b.readFloatLE(o)), [4, 2, 1.5, -2], 'length, width, height, rear bumper');
  assert.deepEqual([0, 1, 2].map(i => b[32 + i * 25 + 24]), [0, 4, 10]);
  assert.throws(() => occar({ positions: new Float32Array(65536 * 3), normals: new Float32Array(65536 * 3), part: new Uint8Array(65536), index: [] }), /16-bit/);
});
