// node --test tools/tests   (no Unity, no GPU)
import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { copyFileSync, cpSync, existsSync, mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { EDITOR_BACKGROUND_SCRIPT, PRIVATE_DESKTOP_SCRIPT, SlotSemaphore, argProblem, clearTree, defaultTimeoutMin, editorAffinity, editorAudioEnv, editorLaunch, freeGb, machineSlots, normalizeDotnetArgs, normalizeUnityArgs, seedSlot, unityRun } from '../unity-run.mjs';
import { readFileSync } from 'node:fs';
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
test('unity-run: default timeout gives builds room for a full shader recompile', () => {
  const env = {};
  const build = normalizeUnityArgs(['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/win64']);
  assert.equal(defaultTimeoutMin(build, { warm: true, env }), 180);
  assert.equal(defaultTimeoutMin(build, { warm: false, env }), 240);
  const tests = normalizeUnityArgs(['-runTests', '-testPlatform', 'EditMode']);
  assert.equal(defaultTimeoutMin(tests, { warm: true, env }), 60);
  assert.equal(defaultTimeoutMin(tests, { warm: false, env }), 120);
  assert.equal(defaultTimeoutMin(normalizeUnityArgs(['-executeMethod', 'OpenCity.EditorTools.Ci.Info']), { env }), 60);
  assert.equal(defaultTimeoutMin(build, { env: { UNITY_RUN_TIMEOUT_MIN: '90' } }), 90);
});
test("unity-run: the editor starts on a private desktop on Windows, never on the user's desktop without the opt-in", () => {
  const exe = 'C:/Unity/Editor/Unity.exe';
  const args = ['-batchmode', '-nographics', '-projectPath', 'C:/UnitySlots/s1', '-runTests', '-testPlatform', 'PlayMode'];
  const [file, fileArgs, env, where] = editorLaunch(exe, args, { platform: 'win32', env: {}, pidFile: 'C:/t/u.pid', exists: () => true });
  assert.equal(file, 'powershell.exe');
  assert.equal(where, 'private desktop');
  assert.equal(fileArgs.at(-1), EDITOR_BACKGROUND_SCRIPT);
  assert.match(readFileSync(EDITOR_BACKGROUND_SCRIPT, 'utf8'), /private-desktop\.ps1/);
  assert.deepEqual(JSON.parse(env.OPENCITY_DESKTOP_ARGV), [exe, ...args]);
  assert.equal(env.OPENCITY_DESKTOP_BREAKAWAY, '1', 'the shared licensing client must outlive the run');
  assert.equal(env.OPENCITY_DESKTOP_PIDFILE, 'C:/t/u.pid');
  assert.throws(() => editorLaunch(exe, args, { platform: 'win32', env: { UNITY_RUN_PRIVATE_DESKTOP: '0' }, exists: () => true }), /OPENCITY_ALLOW_VISIBLE=1/);
  assert.equal(editorLaunch(exe, args, { platform: 'win32', env: { UNITY_RUN_PRIVATE_DESKTOP: '0', OPENCITY_ALLOW_VISIBLE: '1' } })[3], 'USER DESKTOP');
  assert.throws(() => editorLaunch(exe, args, { platform: 'win32', env: {}, exists: () => false }), /missing/);
  assert.deepEqual(editorLaunch('/u/Unity', ['-batchmode'], { platform: 'linux', env: {} }), ['/u/Unity', ['-batchmode'], { OPENCITY_MUTE: '1' }, 'direct']);
  // Every editor is silent (AutomationMute.cs): a hidden PlayMode editor played game audio into the user's headset.
  assert.equal(env.OPENCITY_MUTE, '1');
  assert.equal(editorLaunch(exe, args, { platform: 'win32', env: { UNITY_RUN_PRIVATE_DESKTOP: '0', OPENCITY_ALLOW_VISIBLE: '1' } })[2].OPENCITY_MUTE, '1');
  assert.equal(editorLaunch(exe, args, { platform: 'win32', env: { OPENCITY_MUTE: '0' }, exists: () => true })[2].OPENCITY_MUTE, '0', 'an explicit opt-out is passed on');
  assert.deepEqual(editorAudioEnv({ OPENCITY_MUTE: 'yes' }), { OPENCITY_MUTE: '1' });
  // The launcher is OpenCity's scripts/lib/private-desktop.ps1, kept identical (desktop prefix, breakaway and pid file options).
  const text = readFileSync(PRIVATE_DESKTOP_SCRIPT, 'utf8');
  assert.match(text, /OPENCITY_DESKTOP_BREAKAWAY/);
  assert.match(text, /lpDesktop/);
});

test('unity-run: the editor leaves a quarter of the CPU threads free, and a child of its launcher inherits that', t => {
  assert.equal(editorAffinity({}, 16), '4095');
  assert.equal(editorAffinity({ UNITY_RUN_CPU_THREADS: '4' }, 16), '15');
  assert.equal(editorAffinity({ UNITY_RUN_CPU_THREADS: '0' }, 16), '');
  assert.equal(editorAffinity({ UNITY_RUN_CPU_THREADS: '16' }, 16), '');
  assert.equal(editorAffinity({}, 1), '');
  assert.equal(editorAffinity({}, 128), '');
  if (process.platform !== 'win32') return t.skip('Windows only');
  // The grandchild plays the editor: it writes its own limits to a file and exits 7.
  const dir = mkdtempSync(join(tmpdir(), 'ocu-background-'));
  try {
    const out = join(dir, 'limits.txt');
    const ps = `$p=[Diagnostics.Process]::GetCurrentProcess(); [IO.File]::WriteAllText('${out}', "$($p.PriorityClass) $($p.ProcessorAffinity)"); exit 7`;
    const [file, args, env] = editorLaunch('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', ps], { env: { UNITY_RUN_CPU_THREADS: '1' } });
    const run = spawnSync(file, args, { env: { ...process.env, ...env }, encoding: 'utf8', windowsHide: true, timeout: 120000 });
    assert.equal(run.status, 7, run.stderr);
    assert.equal(readFileSync(out, 'utf8'), `BelowNormal ${editorAffinity({ UNITY_RUN_CPU_THREADS: '1' }) || 1}`);
  } finally { rmSync(dir, { recursive: true, force: true }); }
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

test('slot semaphore: a preferred free slot goes first; tryHold never jumps a waiting ticket', () => {
  const dir = mkdtempSync(join(tmpdir(), 'unity-slots-'));
  const t = 1000;
  try {
    const a = new SlotSemaphore({ lockDir: dir, slots: 3, now: () => t, pid: 1, isAlive: () => true });
    const ta = a.ticket('a');
    assert.equal(a.tryTake(ta, 'a', 3), 3, 'prefer s3 while s1 and s2 are free');
    a.release(3);
    const b = new SlotSemaphore({ lockDir: dir, slots: 3, now: () => t, pid: 2, isAlive: () => true });
    b.ticket('b'); // waiting
    assert.equal(a.tryHold(2, 'seed'), false, 'a waiting job keeps the queue');
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('machine slot count: slots.json, else 3', () => {
  const dir = mkdtempSync(join(tmpdir(), 'unity-slots-'));
  try {
    assert.equal(machineSlots(dir), 3);
    writeFileSync(join(dir, 'slots.json'), JSON.stringify({ slots: 2 }));
    assert.equal(machineSlots(dir), 2);
    writeFileSync(join(dir, 'slots.json'), JSON.stringify({ slots: 9 }));
    assert.equal(machineSlots(dir), 3);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('seed slot: copies an unlocked warm slot, refuses a held donor, a held target and the free-space guard', () => {
  const root = mkdtempSync(join(tmpdir(), 'unity-seed-'));
  const copy = (from, to) => { cpSync(from, to, { recursive: true }); return 1; }; // robocopy: 1 = files copied
  const warm = i => { mkdirSync(join(root, `s${i}`, 'Library', 'ArtifactDB'), { recursive: true }); writeFileSync(join(root, `s${i}`, 'Library', 'big.bin'), Buffer.alloc(1024)); };
  const hold = (i, pid) => { mkdirSync(join(root, '.locks', `s${i}.held`), { recursive: true }); writeFileSync(join(root, '.locks', `s${i}.held`, 'owner.json'), JSON.stringify({ pid, time: Date.now() })); };
  const opts = { slotsRoot: root, target: 3, copy, pid: 7, isAlive: () => true, simulatedFree: 400 };
  try {
    assert.equal(seedSlot(opts).code, 2, 'no warm slot yet');
    warm(2);
    hold(2, 99);
    const held = seedSlot(opts);
    assert.equal(held.code, 2);
    assert.match(held.record.refused, /held/);
    assert.ok(!existsSync(join(root, 's3', 'Library')), 'nothing copied from a held slot');
    rmSync(join(root, '.locks', 's2.held'), { recursive: true });
    assert.equal(seedSlot({ ...opts, simulatedFree: 50 }).code, 2, 'the copy would go under 50 GB');
    hold(3, 99);
    assert.equal(seedSlot(opts).code, 2, 'target held');
    rmSync(join(root, '.locks', 's3.held'), { recursive: true });
    const done = seedSlot(opts);
    assert.equal(done.code, 0, JSON.stringify(done.record));
    assert.equal(done.record.donor, 's2');
    assert.ok(existsSync(join(root, 's3', 'Library', 'ArtifactDB')));
    assert.ok(!existsSync(join(root, '.locks', 's2.held')) && !existsSync(join(root, '.locks', 's3.held')), 'both locks released');
    assert.equal(seedSlot(opts).record.alreadyWarm, true);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('asset store check: paths, local manifest, GUID references, size cap', () => {
  assert.ok(isStorePath('Assets/AssetStore/Pub/Pack/a.fbx'));
  assert.ok(isStorePath('Assets/AssetStore.meta'));
  assert.ok(!isStorePath('Assets/OpenCity/a.mat'));
  assert.ok(isStorePath('Assets/Polyfoo/x.prefab', ['Assets/Polyfoo/']));
  assert.deepEqual([...guidsIn('m_Shader: {fileID: 4800000, guid: 0123456789abcdef0123456789abcdef, type: 3}')], ['0123456789abcdef0123456789abcdef']);

  const root = mkdtempSync(join(tmpdir(), 'asset-store-check-'));
  const git = (...args) => execFileSync('git', ['-C', root, ...args], { windowsHide: true, encoding: 'utf8' });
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
  const git = (...args) => spawnSync('git', ['-C', root, '-c', 'user.name=hook-test', '-c', 'user.email=hook-test@example.invalid', ...args], { windowsHide: true, encoding: 'utf8' });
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

test('unity-run: clearTree empties a slot test-results dir but keeps (and names) a file another process holds', () => {
  const dir = mkdtempSync(join(tmpdir(), 'unity-run-clear-'));
  try {
    mkdirSync(join(dir, 'unity-run', 'old'), { recursive: true });
    writeFileSync(join(dir, 'unity-run', 'old', 'editor.log'), 'held');
    writeFileSync(join(dir, 'unity-run', 'old.json'), '{}');
    const heldFile = join(dir, 'unity-run', 'old', 'editor.log');
    // Like Windows: neither the held file nor a folder above it can go.
    const rm = (path, options) => { if (heldFile.startsWith(path)) throw new Error('EBUSY'); rmSync(path, options); };
    assert.deepEqual(clearTree(dir, { rm }), [join('unity-run', 'old', 'editor.log')]);
    assert.equal(existsSync(join(dir, 'unity-run', 'old.json')), false);
    assert.equal(existsSync(join(dir, 'unity-run', 'old', 'editor.log')), true);
    assert.deepEqual(clearTree(join(dir, 'missing')), []);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
