import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, relative } from 'node:path';
import test from 'node:test';
import { externalProjectPath, normalizeUnityArgs, withExternalProjectSlot } from '../unity-run.mjs';

function fixture() {
  const root = mkdtempSync(join(tmpdir(), 'unity-external-'));
  const slotsRoot = join(root, 'slots'), project = join(root, 'project');
  mkdirSync(join(slotsRoot, 's1', 'Library'), { recursive: true });
  mkdirSync(join(project, 'Assets'), { recursive: true });
  mkdirSync(join(project, 'Packages')); mkdirSync(join(project, 'ProjectSettings'));
  writeFileSync(join(project, 'Packages', 'manifest.json'), '{"dependencies":{}}');
  writeFileSync(join(project, 'ProjectSettings', 'ProjectVersion.txt'), 'm_EditorVersion: 6000.3.27f1\n');
  writeFileSync(join(slotsRoot, 's1', 'Library', 'warm.bin'), 'KEEP THE WARM IMPORT');
  writeFileSync(join(slotsRoot, 's1', '.git'), 'KEEP THE CHECKOUT');
  const hashes = dir => {
    const result = {};
    const walk = path => { for (const e of readdirSync(path, { withFileTypes: true })) {
      const file = join(path, e.name); if (e.isDirectory()) walk(file);
      else result[relative(dir, file)] = createHash('sha256').update(readFileSync(file)).digest('hex');
    } }; walk(dir); return result;
  };
  return { root, slotsRoot, project, hashes, cleanup: () => rmSync(root, { recursive: true, force: true }) };
}

test('external project leases the common slot while leaving every sN byte untouched', async () => {
  const f = fixture();
  try {
    const before = f.hashes(join(f.slotsRoot, 's1'));
    const result = await withExternalProjectSlot({ ...f, slots: 1, id: 'external1' }, async ({ slot, project }) => {
      assert.equal(slot, 1); assert.equal(project.toLowerCase(), f.project.toLowerCase());
      assert.ok(existsSync(join(f.slotsRoot, '.locks', 's1.held', 'owner.json')));
      assert.ok(existsSync(join(project, '.unity-run-external.lock')));
      writeFileSync(join(project, 'own-test-output.txt'), 'output');
      return 17;
    });
    assert.equal(result, 17);
    assert.deepEqual(f.hashes(join(f.slotsRoot, 's1')), before);
    assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
    assert.equal(existsSync(join(f.project, '.unity-run-external.lock')), false);
  } finally { f.cleanup(); }
});

test('external project releases the slot AND its project lock when launch/work fails', async () => {
  const f = fixture();
  try {
    const before = f.hashes(join(f.slotsRoot, 's1'));
    await assert.rejects(withExternalProjectSlot({ ...f, slots: 1, id: 'external2' }, async () => {
      throw new Error('simulated spawn failure');
    }), /simulated spawn failure/);
    assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
    assert.equal(existsSync(join(f.project, '.unity-run-external.lock')), false);
    assert.deepEqual(f.hashes(join(f.slotsRoot, 's1')), before);
  } finally { f.cleanup(); }
});

test('busy project refusal still releases its acquired slot without removing the other job lock', async () => {
  const f = fixture();
  try {
    const lock = join(f.project, '.unity-run-external.lock'), data = JSON.stringify({ pid: process.pid, token: 'another-job' });
    writeFileSync(lock, data);
    await assert.rejects(withExternalProjectSlot({ ...f, slots: 1, id: 'external3' }, async () => assert.fail('must not launch')), /external job lock/);
    assert.equal(readFileSync(lock, 'utf8'), data);
    assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
  } finally { f.cleanup(); }
});

test('external mode rejects shared slot paths, missing project files, and open editors', () => {
  const f = fixture();
  try {
    assert.throws(() => externalProjectPath(join(f.slotsRoot, 's1'), f.slotsRoot), /outside the shared slots root/);
    assert.throws(() => externalProjectPath(f.root, f.slotsRoot), /missing Assets/);
    mkdirSync(join(f.project, 'Temp')); writeFileSync(join(f.project, 'Temp', 'UnityLockfile'), 'busy');
    assert.throws(() => externalProjectPath(f.project, f.slotsRoot), /Unity editor lock/);
  } finally { f.cleanup(); }
});

test('external mode retains the editor argument allow-list', () => {
  assert.throws(() => normalizeUnityArgs(['-projectPath', 'foreign', '-runTests', '-testPlatform', 'EditMode']), /not allowed/);
  assert.throws(() => normalizeUnityArgs(['-executeMethod', 'Unrestricted.Run']), /valid value/);
  assert.equal(normalizeUnityArgs(['-runTests', '-testPlatform', 'EditMode']).kind, 'tests');
});
