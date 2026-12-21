// Locked content (tools/locked-content.mjs): fetched kits and the city export, pinned by sha256 and copied into slots.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { CITY_EXPORT_DIR, lockedFiles, pruneLocked, pruneUnlockedKits, syncLocked, verifyLocked } from '../locked-content.mjs';
import { metaFor, stableGuid } from '../make-meta.mjs';

const sha = text => createHash('sha256').update(text).digest('hex');
const put = (root, rel, text) => { mkdirSync(dirname(join(root, rel)), { recursive: true }); writeFileSync(join(root, rel), text); };

function project() {
  const root = mkdtempSync(join(tmpdir(), 'locked-'));
  put(root, 'kits.lock.json', JSON.stringify({ commit: 'x', packages: { 'com.gamesystems.core': { files: { 'package.json': sha('{}'), 'Runtime/A.cs': sha('class A {}') } } } }));
  put(root, 'opencity.lock.json', JSON.stringify({ commit: 'y', export: { files: { 'layout.json': sha('L'), 'tiles/0_0.bin': sha('B') } } }));
  return root;
}

test('lockedFiles lists kit and export files under their project paths', () => {
  const root = project();
  try {
    const paths = lockedFiles(root).map(f => f.path).sort();
    assert.deepEqual(paths, [`${CITY_EXPORT_DIR}/layout.json`, `${CITY_EXPORT_DIR}/tiles/0_0.bin`, 'Packages/com.gamesystems.core/Runtime/A.cs', 'Packages/com.gamesystems.core/package.json']);
    assert.equal(verifyLocked(root).length, 4);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('syncLocked copies the lane files into a slot, keeps right ones, prunes stale ones and refuses a lane without them', () => {
  const lane = project(), slot = project();
  try {
    assert.throws(() => syncLocked(lane, slot), /fetch-kits|fetch-opencity/);
    put(lane, 'Packages/com.gamesystems.core/package.json', '{}');
    put(lane, 'Packages/com.gamesystems.core/Runtime/A.cs', 'class A {}');
    put(lane, `${CITY_EXPORT_DIR}/layout.json`, 'L');
    put(lane, `${CITY_EXPORT_DIR}/tiles/0_0.bin`, 'B');
    put(slot, `${CITY_EXPORT_DIR}/layout.json`, 'L');
    put(slot, `${CITY_EXPORT_DIR}/tiles/9_9.bin`, 'old');
    put(slot, 'Packages/com.gamesystems.core/Runtime/A.cs', 'class A { changed }');
    // a kit another lane's lock had (this lock does not): the whole folder goes, other packages stay
    put(slot, 'Packages/com.gamesystems.garages/Runtime/G.cs', 'class G {}');
    put(slot, 'Packages/com.example.local/package.json', '{}');
    const result = syncLocked(lane, slot);
    assert.deepEqual({ copied: result.copied, kept: result.kept, pruned: result.pruned }, { copied: 3, kept: 1, pruned: 2 });
    assert.ok(!existsSync(join(slot, 'Packages/com.gamesystems.garages')));
    assert.ok(existsSync(join(slot, 'Packages/com.example.local/package.json')));
    assert.equal(readFileSync(join(slot, 'Packages/com.gamesystems.core/Runtime/A.cs'), 'utf8'), 'class A {}');
    assert.ok(!existsSync(join(slot, `${CITY_EXPORT_DIR}/tiles/9_9.bin`)));
    assert.deepEqual(verifyLocked(slot), []);
    put(lane, `${CITY_EXPORT_DIR}/layout.json`, 'tampered');
    rmSync(join(slot, `${CITY_EXPORT_DIR}/layout.json`));
    assert.throws(() => syncLocked(lane, slot), /sha256 differs/);
    assert.deepEqual(pruneLocked(slot), []);
    assert.deepEqual(pruneUnlockedKits(slot), []);
  } finally { rmSync(lane, { recursive: true, force: true }); rmSync(slot, { recursive: true, force: true }); }
});

test('make-meta GUIDs are stable md5 of the project path, one format per asset kind', () => {
  assert.equal(stableGuid('Assets/OpenCity/Runtime/CityData/CityExport.cs'), createHash('md5').update('opencity-unity:Assets/OpenCity/Runtime/CityData/CityExport.cs').digest('hex'));
  assert.match(metaFor('Assets/X', true), /folderAsset: yes/);
  assert.match(metaFor('Assets/X.asmdef', false), /AssemblyDefinitionImporter/);
  assert.equal(metaFor('Assets/X.cs', false).split('\n').length, 3);
});
