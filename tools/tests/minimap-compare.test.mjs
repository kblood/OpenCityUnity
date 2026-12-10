// tools/minimap-compare.mjs: the top-down overlay check against OpenCity's minimap raster (U1 acceptance).
import assert from 'node:assert/strict';
import test from 'node:test';
import { compare, decodePng, encodePng } from '../minimap-compare.mjs';

const W = 160, H = 120, PPM = 4;
const ROAD = [0x5f, 0x78, 0x82], BLOCK = [0x2e, 0x48, 0x50];
const U_ROAD = [100, 100, 103], U_PAVE = [250, 235, 215], U_GRASS = [160, 190, 125];

/** A cross of roads (x 60..80 px, y 40..60 px), shifted by (dx, dy) px; `paint` drops a pale patch on one kerb. */
function image(dx, dy, road, other, { paint = null, verge = null } = {}) {
  const rgb = Buffer.alloc(W * H * 3);
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    const isRoad = (x - dx >= 60 && x - dx < 80) || (y - dy >= 40 && y - dy < 60);
    let c = isRoad ? road : other;
    if (verge && !isRoad && y - dy >= 60 && y - dy < 64) c = verge;
    if (paint && isRoad && y - dy >= 40 && y - dy < 46 && x >= 100 && x < 106) c = paint;
    rgb.set(c, (y * W + x) * 3);
  }
  return { width: W, height: H, rgb };
}

const minimap = () => ({ ...image(0, 0, ROAD, BLOCK), roadColours: ['#5f7882'] });

test('PNG round trip', () => {
  const im = image(0, 0, ROAD, BLOCK);
  const back = decodePng(encodePng(W, H, im.rgb));
  assert.equal(back.width, W);
  assert.ok(back.rgb.equals(im.rgb));
});

test('an aligned capture passes with zero error, a grass verge is not road', () => {
  const { result } = compare({ unity: image(0, 0, U_ROAD, U_PAVE, { verge: U_GRASS }), minimap: minimap(), ppm: PPM });
  assert.equal(result.errorM.max, 0);
  assert.equal(result.missing, 0);
  assert.ok(result.pass);
});

test('a 1 m shift is measured as 1 m and fails the 0.5 m limit', () => {
  const { result } = compare({ unity: image(4, 0, U_ROAD, U_PAVE), minimap: minimap(), ppm: PPM });
  assert.equal(result.signedOffsetM.x, 1);
  assert.equal(result.signedOffsetM.z, 0);
  assert.ok(!result.pass);
});

test('paint on a kerb moves pixels, not the kerb run', () => {
  const { result } = compare({ unity: image(0, 0, U_ROAD, U_PAVE, { paint: [240, 225, 210] }), minimap: minimap(), ppm: PPM });
  assert.ok(result.withinLimitFraction < 1);
  assert.ok(result.pass);
});
