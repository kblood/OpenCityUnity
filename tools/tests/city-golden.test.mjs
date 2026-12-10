// The anchor golden (tools/city-golden.mjs): Unity x = -JS x, yaw = -JS yaw in degrees, tile-local about the tile centre.
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { buildGolden } from '../city-golden.mjs';
import { CITY_EXPORT_DIR } from '../locked-content.mjs';

test('city golden mirrors x, negates yaw and measures from the tile centre', () => {
  const root = mkdtempSync(join(tmpdir(), 'golden-'));
  try {
    const dir = join(root, CITY_EXPORT_DIR);
    mkdirSync(dir, { recursive: true });
    writeFileSync(join(dir, 'city.lock.json'), JSON.stringify({ exportSha256: 'abc' }));
    writeFileSync(join(dir, 'layout.json'), JSON.stringify({ grid: { tile: 192, tileAnchor: -48 }, tiles: [{ key: '1_0', i: 1, j: 0 }] }));
    const yaw = Math.PI / 2;
    writeFileSync(join(dir, 'anchors.json'), JSON.stringify({ anchors: [{ name: 'a', tile: '1_0', position: [200, 0.16, 10], yaw, ahead: [201, 0.16, 10] }] }));
    const g = buildGolden(root);
    assert.equal(g.exportSha256, 'abc');
    const [a] = g.anchors;
    assert.deepEqual(a.unity, [-200, 0.16, 10]);
    assert.deepEqual(a.tileRoot, [-240, 0, 48]);
    assert.deepEqual(a.local, [40, 0.16, -38]);
    assert.equal(a.yaw, -90);
    assert.deepEqual(a.forward, [-1, 0, 0]);
    assert.deepEqual(a.ahead, [-201, 0.16, 10]);
    assert.deepEqual([a.unity[0] + a.forward[0], a.unity[2] + a.forward[2]], [a.ahead[0], a.ahead[2]]);
  } finally { rmSync(root, { recursive: true, force: true }); }
});
