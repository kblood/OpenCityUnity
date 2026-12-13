// node --test tools/tests   (no Unity, no GPU)
import assert from 'node:assert/strict';
import test from 'node:test';
import { NAMES_SINCE, buildDistricts } from '../mission-districts.mjs';

const layout = { districts: [
  { id: 'downtown', polygon: [[5.7, 5.7], [597.7, 5.7], [597.7, 505.7], [5.7, 505.7]] },
  { district: { id: 'midrise', polygon: [[-597.7, 5.7], [-5.7, 5.7], [-5.7, 525.7]] } },
] };

test('mission-districts: a browser DISTRICTS without the real world\'s names (the pinned export\'s) is refused with what to pass', () => {
  const legacy = { downtown: { name: 'Ledger Heights' }, suburbs: { name: 'Alderbank' }, park: { name: 'Mallowmere Park' } };
  assert.throws(() => buildDistricts({ layout, names: legacy, source: 'pinned 6a3255b9' }),
    error => error.message.includes('district midrise has no name') && error.message.includes(NAMES_SINCE) && error.message.includes('--ref origin/master'));
});

test('mission-districts: names joined to the layout\'s bounding boxes, nested { district } entries too', () => {
  const names = { downtown: { name: 'Ledger Heights' }, midrise: { name: 'Midrise' } };
  const built = buildDistricts({ layout, names });
  assert.equal(built.schema, 'opencity-unity.districts.v1');
  assert.deepEqual(built.districts, [
    { id: 'downtown', name: 'Ledger Heights', bounds: [5.7, 5.7, 597.7, 505.7] },
    { id: 'midrise', name: 'Midrise', bounds: [-597.7, 5.7, -5.7, 525.7] },
  ]);
});
