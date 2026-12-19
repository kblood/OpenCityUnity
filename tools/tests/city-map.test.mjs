// node --test tools/tests   (no Unity, no GPU)
import assert from 'node:assert/strict';
import test from 'node:test';
import { MARGIN, buildCityMap } from '../city-map.mjs';

const layout = {
  bounds: { minX: -100, minZ: -50, maxX: 100, maxZ: 50 },
  document: { land: [{ poly: [[-120, -70], [120, -70], [120, 70], [-120, 70]] }], water: [{ poly: [[90, 40], [100, 40], [100, 50]] }, { poly: [] }] },
  districts: [{ id: 'downtown', polygon: [[0, 0], [100, 0], [100, 50], [0, 50]] }, { id: 'old-port-2', polygon: [[-100, -50], [0, -50], [0, 0]] }],
  streets: [{ id: 'arterial.ew', class: 'arterial', line: [[-100, 0], [100, 0]] }, { id: 'downtown.v1.0', class: 'downtown', line: [[50, 0], [50, 50]] }],
  roadSurfaces: [[-100, -10.654, 100, 10.654], [44.25, 0, 55.75, 50]],
  alleys: [{ rect: [10, 20, 14, 40] }],
};
const anchors = { anchors: [
  { name: 'shop-bank-1-door', position: [12.345, 0, 30.111] },
  { name: 'shop-armory-door', position: [20, 0, 40] },
  { name: 'shop-bank-1', position: [0, 0, 0] },
  { name: 'police-station', position: [5, 0, 5] },
] };
const districts = { districts: [{ id: 'downtown', name: 'Ledger Heights' }] };

test('city-map: bounds with a margin, land and water, named districts, roads with their class, alleys and shop doors', () => {
  const map = buildCityMap({ layout, anchors, districts, exportSha256: 'abc' });
  assert.equal(map.schema, 'opencity-unity.city-map.v1');
  assert.equal(map.exportSha256, 'abc');
  assert.deepEqual(map.rect, [-100 - MARGIN, -50 - MARGIN, 100 + MARGIN, 50 + MARGIN]);
  assert.equal(map.land.length, 1);
  assert.equal(map.water.length, 1, 'a water polygon with no points is left out');
  assert.deepEqual(map.districts.map(d => [d.id, d.name]), [['downtown', 'Ledger Heights'], ['old-port-2', 'Old Port']]);
  assert.deepEqual(map.roads, [
    { id: 'arterial.ew', class: 'arterial', rect: [-100, -10.65, 100, 10.65] },
    { id: 'downtown.v1.0', class: 'downtown', rect: [44.25, 0, 55.75, 50] },
  ]);
  assert.deepEqual(map.alleys, [[10, 20, 14, 40]]);
  assert.deepEqual(map.shops, [{ id: 'bank-1', name: 'Bank', x: 12.35, z: 30.11 }, { id: 'armory', name: 'Armory', x: 20, z: 40 }]);
});

test('city-map: road surfaces that are not parallel to the streets are refused', () => {
  assert.throws(() => buildCityMap({ layout: { ...layout, roadSurfaces: layout.roadSurfaces.slice(0, 1) }, anchors, districts }), /differ in length/);
  assert.throws(() => buildCityMap({ layout: { ...layout, roadSurfaces: [...layout.roadSurfaces].reverse() }, anchors, districts }), /not on street/);
});
