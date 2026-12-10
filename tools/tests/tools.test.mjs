// node --test tools/tests   (no Unity, no GPU)
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { SlotSemaphore, argProblem, freeGb, normalizeDotnetArgs, normalizeUnityArgs, unityRun } from '../unity-run.mjs';
import { check, guidsIn, isStorePath } from '../check-asset-store.mjs';

test('unity-run allow-list: tests and Ci methods only', () => {
  assert.equal(normalizeUnityArgs(['-runTests', '-testPlatform', 'EditMode']).kind, 'tests');
  const build = normalizeUnityArgs(['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '-buildTarget', 'StandaloneWindows64', '--', '--out', 'Builds/win64', '--dev']);
  assert.equal(build.method, 'OpenCity.EditorTools.Ci.BuildWindows');
  assert.deepEqual(build.methodArgs, ['--out', 'Builds/win64', '--dev']);
  const refused = [
    [], ['-quit'], ['-runTests'], ['-runTests', '-testPlatform', 'Android'], ['-executeMethod', 'UnityEditor.EditorApplication.Exit'],
    ['-executeMethod', 'OpenCity.EditorTools.Other.Run'], ['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '-projectPath', 'x'],
    ['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', '../x'], ['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'C:/x'],
    ['-runTests', '-testPlatform', 'EditMode', '-executeMethod', 'OpenCity.EditorTools.Ci.Info'], ['-runTests', '-testPlatform', 'EditMode', '--', '--x'],
    ['-buildTarget', 'Android', '-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows'], ['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '$(id)'],
  ];
  for (const argv of refused) assert.throws(() => normalizeUnityArgs(argv), undefined, argv.join(' '));
  assert.equal(argProblem('Builds/win64'), null);
  assert.match(argProblem('/etc'), /absolute/);
});

test('unity-run free-space guard refuses under the limit (simulated)', async () => {
  assert.equal(freeGb('.', 12), 12);
  assert.ok(freeGb('.') > 0);
  const root = mkdtempSync(join(tmpdir(), 'unity-run-guard-'));
  try {
    const code = await unityRun(['-runTests', '-testPlatform', 'EditMode'], { root, options: { 'slots-root': join(root, 'slots'), 'simulate-free-gb': '49' } });
    assert.equal(code, 2);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('slot semaphore: FIFO tickets, two slots, dead holders and tickets are reaped', () => {
  const dir = mkdtempSync(join(tmpdir(), 'unity-slots-'));
  let t = 1000;
  const live = new Set([1, 2, 3]);
  const make = pid => new SlotSemaphore({ lockDir: dir, slots: 2, now: () => t, pid, isAlive: p => live.has(p) });
  try {
    const [a, b, c] = [make(1), make(2), make(3)];
    const ta = a.ticket('a'); t += 1;
    const tb = b.ticket('b'); t += 1;
    const tc = c.ticket('c'); t += 1;
    assert.equal(c.tryTake(tc, 'c'), null, 'third in line waits even though a slot is free');
    assert.equal(a.tryTake(ta, 'a'), 1);
    assert.equal(c.tryTake(tc, 'c'), null, 'rank 1 with one free slot left: b goes first');
    assert.equal(b.tryTake(tb, 'b'), 2);
    assert.equal(c.tryTake(tc, 'c'), null, 'both slots held');
    b.release(1); // not b's slot: ignored
    assert.equal(c.tryTake(tc, 'c'), null);
    live.delete(1); // a's process died: its slot frees up
    assert.equal(c.tryTake(tc, 'c'), 1);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('asset store check: paths, local manifest, GUID references, size cap', () => {
  assert.ok(isStorePath('Assets/AssetStore/Pub/Pack/a.fbx'));
  assert.ok(isStorePath('Assets/AssetStore.meta'));
  assert.ok(!isStorePath('Assets/OpenCity/a.mat'));
  assert.ok(isStorePath('Assets/Polyfoo/x.prefab', ['Assets/Polyfoo/']));
  assert.deepEqual([...guidsIn('m_Shader: {fileID: 4800000, guid: 0123456789abcdef0123456789abcdef, type: 3}')], ['0123456789abcdef0123456789abcdef']);

  const root = mkdtempSync(join(tmpdir(), 'asset-store-check-'));
  const git = (...args) => execFileSync('git', ['-C', root, ...args], { encoding: 'utf8' });
  try {
    git('init', '-q');
    mkdirSync(join(root, 'Assets', 'AssetStore', 'Pub'), { recursive: true });
    mkdirSync(join(root, 'Assets', 'OpenCity'), { recursive: true });
    writeFileSync(join(root, '.gitignore'), '/Assets/AssetStore/\n/Assets/AssetStore.meta\n');
    const store = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';
    writeFileSync(join(root, 'Assets', 'AssetStore', 'Pub', 'Rock.mat'), 'x');
    writeFileSync(join(root, 'Assets', 'AssetStore', 'Pub', 'Rock.mat.meta'), `fileFormatVersion: 2\nguid: ${store}\n`);
    writeFileSync(join(root, 'Assets', 'OpenCity', 'Clean.mat'), 'm_Shader: {fileID: 1, guid: bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb, type: 3}\n');
    git('add', '.');
    assert.deepEqual(check({ root }).problems, []);
    writeFileSync(join(root, 'Assets', 'OpenCity', 'Dirty.mat'), `m_Texture: {fileID: 2800000, guid: ${store}, type: 3}\n`);
    git('add', 'Assets/OpenCity/Dirty.mat');
    assert.match(check({ root }).problems.join('\n'), /Dirty\.mat references Assets\/AssetStore\/Pub\/Rock\.mat\.meta/);
    git('rm', '-q', '--cached', 'Assets/OpenCity/Dirty.mat');
    git('add', '-f', 'Assets/AssetStore/Pub/Rock.mat');
    assert.match(check({ root }).problems.join('\n'), /Asset Store content is tracked: Assets\/AssetStore\/Pub\/Rock\.mat/);
    git('rm', '-q', '--cached', 'Assets/AssetStore/Pub/Rock.mat');
    writeFileSync(join(root, 'big.bin'), Buffer.alloc(2 * 1024 * 1024));
    git('add', 'big.bin');
    assert.match(check({ root, maxMb: 1 }).problems.join('\n'), /big\.bin is 2\.0 MB/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('unity-run: dotnet test jobs only for test projects under tools/dotnet/', () => {
  const job = normalizeUnityArgs(['dotnet', 'test', 'tools/dotnet/OpenCity.Smoke.Tests/OpenCity.Smoke.Tests.csproj', '--filter', 'FullyQualifiedName~Smoke', '-c', 'Release']);
  assert.equal(job.kind, 'dotnet');
  assert.deepEqual(job.dotnet, ['test', 'tools/dotnet/OpenCity.Smoke.Tests/OpenCity.Smoke.Tests.csproj', '--filter', 'FullyQualifiedName~Smoke', '-c', 'Release']);
  assert.equal(normalizeDotnetArgs(['dotnet', 'test', '.\\tools\\dotnet\\A\\A.csproj']).project, 'tools/dotnet/A/A.csproj');
  const refused = [
    ['dotnet', 'build', 'tools/dotnet/A/A.csproj'], ['dotnet', 'test'], ['dotnet', 'test', 'A.csproj'], ['dotnet', 'test', 'tools/dotnet/../x/A.csproj'],
    ['dotnet', 'test', 'C:/x/tools/dotnet/A/A.csproj'], ['dotnet', 'test', 'tools/dotnet/A/A.csproj', '--logger', 'x'],
    ['dotnet', 'test', 'tools/dotnet/A/A.csproj', '-c', 'Weird'], ['dotnet', 'test', 'tools/dotnet/A/A.csproj', '--filter', '$(id)'],
    ['dotnet', 'run', 'tools/dotnet/A/A.csproj'],
  ];
  for (const argv of refused) assert.throws(() => normalizeUnityArgs(argv), undefined, argv.join(' '));
});

test('unity-run: --job names the record and must be a plain id', async () => {
  const root = mkdtempSync(join(tmpdir(), 'unity-run-job-'));
  try {
    const code = await unityRun(['dotnet', 'test', 'tools/dotnet/A/A.csproj'], { root, options: { 'slots-root': join(root, 'slots'), job: '../x' } });
    assert.equal(code, 2);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

// SLICE_PLAN U0 (7): the real hook, not only check(): a commit with a tracked file under Assets/AssetStore/ is refused.
test('pre-commit hook refuses a tracked dummy file under Assets/AssetStore/', () => {
  const tools = join(dirname(fileURLToPath(import.meta.url)), '..');
  const root = mkdtempSync(join(tmpdir(), 'asset-store-hook-'));
  const git = (...args) => spawnSync('git', ['-C', root, '-c', 'user.name=hook-test', '-c', 'user.email=hook-test@example.invalid', ...args], { encoding: 'utf8' });
  try {
    git('init', '-q');
    mkdirSync(join(root, 'tools', 'hooks'), { recursive: true });
    copyFileSync(join(tools, 'check-asset-store.mjs'), join(root, 'tools', 'check-asset-store.mjs'));
    copyFileSync(join(tools, 'hooks', 'pre-commit'), join(root, 'tools', 'hooks', 'pre-commit'));
    git('config', 'core.hooksPath', 'tools/hooks');
    writeFileSync(join(root, '.gitignore'), '/Assets/AssetStore/\n/Assets/AssetStore.meta\n');
    mkdirSync(join(root, 'Assets', 'AssetStore', 'Dummy'), { recursive: true });
    writeFileSync(join(root, 'Assets', 'AssetStore', 'Dummy', 'dummy.txt'), 'not ours to publish\n');
    git('add', '.gitignore', 'tools');
    assert.equal(git('commit', '-q', '-m', 'clean').status, 0, 'a clean commit passes the hook');
    assert.equal(git('add', '-f', 'Assets/AssetStore/Dummy/dummy.txt').status, 0);
    const refused = git('commit', '-q', '-m', 'dummy');
    assert.notEqual(refused.status, 0, 'the hook must refuse the commit');
    assert.match(refused.stderr + refused.stdout, /Asset Store content is tracked: Assets\/AssetStore\/Dummy\/dummy\.txt/);
    assert.equal(git('rev-list', '--count', 'HEAD').stdout.trim(), '1', 'no commit was made');
  } finally { rmSync(root, { recursive: true, force: true }); }
});
