import assert from 'node:assert/strict';
import { execFileSync, spawnSync } from 'node:child_process';
import { EventEmitter } from 'node:events';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, renameSync, rmSync, rmdirSync, symlinkSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { externalProjectPath, externalUnityRun, normalizeUnityArgs, withExternalProjectSlot } from '../unity-run.mjs';

let sequence = 0;
function fixture() {
  const root = mkdtempSync(join(tmpdir(), 'unity-external-integration-'));
  const project = join(root, 'project'), slotsRoot = join(root, 'slots');
  for (const p of ['Assets', 'Packages', 'ProjectSettings']) mkdirSync(join(project, p), { recursive: true });
  mkdirSync(join(slotsRoot, 's1', 'Library'), { recursive: true });
  writeFileSync(join(project, 'Packages', 'manifest.json'), '{}');
  writeFileSync(join(project, 'ProjectSettings', 'ProjectVersion.txt'), 'm_EditorVersion: 6000.3.27f1');
  writeFileSync(join(slotsRoot, 's1', 'Library', 'KEEP'), 'warm import');
  const script = join(root, 'fake-editor.mjs');
  writeFileSync(script, `import fs from 'node:fs'; import path from 'node:path';
const args=process.argv.slice(2), get=k=>args[args.indexOf(k)+1], project=get('-projectPath');
fs.mkdirSync(path.join(project,'Temp'),{recursive:true});fs.writeFileSync(path.join(project,'Temp','UnityLockfile'),'own editor');
fs.writeFileSync(get('-logFile'),'fake editor log');fs.writeFileSync(get('-upmLogFile'),'fake UPM log');
if(args.includes('-testResults'))fs.writeFileSync(get('-testResults'),'<test-run result="Passed"/>');
if(process.env.FAKE_BUILD==='1'){fs.mkdirSync(path.join(project,'Builds/win64'),{recursive:true});fs.writeFileSync(path.join(project,'Builds/win64/Fake.exe'),'test artifact only');}
fs.writeFileSync(path.join(project,'ready'),'ready');
if(process.env.FAKE_HANG==='1')setInterval(()=>{},1000);else process.exit(Number(process.env.FAKE_EXIT||0));`);
  const id = `ext${Date.now().toString(36)}${++sequence}`;
  const signalBus = new EventEmitter();
  const dependencies = { signalBus, editorLaunch: (_exe, args) => [process.execPath, [script, ...args], {}, 'test-process'] };
  const config = { project, root, slotsRoot, slots: 1, id, lane: 'tests', exe: process.execPath, free: 100,
    options: { 'timeout-min': 1 }, job: normalizeUnityArgs(['-runTests', '-testPlatform', 'EditMode']) };
  const run = async (env = {}, change = {}) => {
    const deps = { ...dependencies, editorLaunch: (_exe, args) => [process.execPath, [script, ...args], env, 'test-process'], ...change };
    const code = await externalUnityRun(config, deps);
    const record = JSON.parse(readFileSync(join(root, 'test-results', 'unity-run', `${id}.json`)));
    assert.equal(existsSync(join(slotsRoot, '.locks', 's1.held')), false);
    assert.equal(readFileSync(join(slotsRoot, 's1', 'Library', 'KEEP'), 'utf8'), 'warm import');
    return { code, record };
  };
  return { root, project, slotsRoot, id, config, dependencies, signalBus, run, cleanup: () => rmSync(root, { recursive: true, force: true }) };
}

test('external editor integration: pass/failure codes, output copy and own UnityLockfile cleanup', async () => {
  for (const expected of [0, 7]) {
    const f = fixture();
    try {
      const { code, record } = await f.run({ FAKE_EXIT: String(expected) });
      assert.equal(code, expected); assert.equal(record.editorExitCode, expected);
      assert.equal(record.removedOwnUnityLock, true);
      assert.equal(existsSync(join(f.project, 'Temp', 'UnityLockfile')), false);
      assert.match(readFileSync(join(f.root, 'test-results', 'unity-run', f.id, 'results.xml'), 'utf8'), /Passed/);
    } finally { f.cleanup(); }
  }
});

test('external editor rechecks UnityLockfile after stagger and preserves another editor lock', async () => {
  const f = fixture(); let launched = false;
  try {
    const lock = join(f.project, 'Temp', 'UnityLockfile');
    const { code, record } = await f.run({}, {
      stagger: async () => { mkdirSync(join(f.project, 'Temp'), { recursive: true }); writeFileSync(lock, 'other editor'); },
      editorLaunch: (...args) => { const launch = f.dependencies.editorLaunch(...args); return launch; },
      onStarted: () => { launched = true; },
    });
    assert.equal(code, 2); assert.equal(launched, false); assert.match(record.error, /while waiting to launch/);
    assert.equal(readFileSync(lock, 'utf8'), 'other editor');
  } finally { f.cleanup(); }
});

test('external output cleanup failures retain editor status and still copy diagnostics', async () => {
  for (const [hook, expected] of [['removeUnityLock', 7], ['removeProjectLock', 0], ['copyOutput', 7]]) {
    const f = fixture();
    try {
      const { code, record } = await f.run({ FAKE_EXIT: String(expected) }, { [hook]: () => { throw Object.assign(new Error('simulated cleanup EBUSY'), { code: 'EBUSY' }); } });
      assert.equal(code, expected); assert.equal(record.editorExitCode, expected);
      assert.ok(record.error || record.outputErrors?.length);
      assert.equal(readFileSync(join(f.root, 'test-results', 'unity-run', f.id, 'editor.log'), 'utf8'), 'fake editor log');
    } finally { f.cleanup(); }
  }
});

test('external archive failure preserves successful editor exit and diagnostics', async () => {
  const f = fixture();
  try {
    f.config.job = normalizeUnityArgs(['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/win64']);
    const { code, record } = await f.run({ FAKE_BUILD: '1' }, { zipPlayer: () => { throw new Error('simulated zip failure'); } });
    assert.equal(code, 0); assert.match(record.outputErrors[0].error, /zip failure/);
    assert.equal(readFileSync(join(f.root, 'test-results', 'unity-run', f.id, 'editor.log'), 'utf8'), 'fake editor log');
  } finally { f.cleanup(); }
});

test('external reused job id clears stale project output before the next editor starts', async () => {
  const f = fixture();
  try {
    await f.run(); const stale = join(f.project, 'test-results', 'unity-run', f.id, 'stale.xml'); writeFileSync(stale, 'obsolete');
    const homeStale = join(f.root, 'test-results', 'unity-run', f.id, 'home-stale.xml'); writeFileSync(homeStale, 'obsolete');
    const { code } = await f.run({}, { onStarted: () => { assert.equal(existsSync(stale), false); assert.equal(existsSync(homeStale), false); } });
    assert.equal(code, 0); assert.equal(existsSync(stale), false);
  } finally { f.cleanup(); }
});

test('external editor integration: timeout kills only the started fake process and releases the slot', async () => {
  const f = fixture();
  try {
    f.config.options['timeout-min'] = 0.1;
    const { code, record } = await f.run({ FAKE_HANG: '1' });
    assert.equal(code, 124); assert.equal(record.timedOut, true);
    assert.equal(existsSync(join(f.project, 'Temp', 'UnityLockfile')), false);
  } finally { f.cleanup(); }
});

test('external editor integration: SIGINT, cleanup and native case-insensitive same-path result handling', async () => {
  const f = fixture();
  let timer;
  try {
    // Same physical output directory through a different drive-letter spelling.
    f.config.root = process.platform === 'win32' ? f.project[0].toLowerCase() + f.project.slice(1) : f.project;
    const result = await externalUnityRun(f.config, { ...f.dependencies,
      editorLaunch: (_exe, args) => [process.execPath, [join(f.root, 'fake-editor.mjs'), ...args], { FAKE_HANG: '1' }, 'test-process'],
      onStarted: () => { timer = setInterval(() => { if (existsSync(join(f.project, 'ready'))) { clearInterval(timer); f.signalBus.emit('SIGINT'); } }, 50); },
    });
    assert.equal(result, 130);
    const record = JSON.parse(readFileSync(join(f.project, 'test-results', 'unity-run', `${f.id}.json`)));
    assert.equal(record.signal, 'SIGINT'); assert.equal(record.removedOwnUnityLock, true);
    assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
  } finally { clearInterval(timer); f.cleanup(); }
});

test('external editor integration: successful build is zipped and recorded', async () => {
  const f = fixture();
  try {
    f.config.job = normalizeUnityArgs(['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/win64']);
    const { code, record } = await f.run({ FAKE_BUILD: '1' });
    assert.equal(code, 0); assert.ok(record.build.zipBytes > 0);
    assert.ok(existsSync(record.build.zip));
  } finally { f.cleanup(); }
});

test('passing external editor can copy results to the same directory through drive-letter casing', async () => {
  const f = fixture();
  try {
    f.config.root = process.platform === 'win32' ? f.project[0].toLowerCase() + f.project.slice(1) : f.project;
    assert.equal(await externalUnityRun(f.config, f.dependencies), 0);
    assert.ok(existsSync(join(f.project, 'test-results', 'unity-run', f.id, 'results.xml')));
  } finally { f.cleanup(); }
});

test('busy Unity and external project locks both return 2 without launching or deleting another lock', async () => {
  for (const kind of ['unity', 'external']) {
    const f = fixture();
    try {
      mkdirSync(join(f.project, 'Temp'), { recursive: true });
      const lock = kind === 'unity' ? join(f.project, 'Temp', 'UnityLockfile') : join(f.project, '.unity-run-external.lock');
      const text = kind === 'unity' ? 'another editor' : JSON.stringify({ pid: process.pid, token: 'another job' });
      writeFileSync(lock, text);
      assert.equal(await externalUnityRun(f.config, { editorLaunch: () => assert.fail('must not launch') }), 2);
      assert.equal(readFileSync(lock, 'utf8'), text);
      assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
    } finally { f.cleanup(); }
  }
});

test('external lock unlink failure still releases the shared slot and reports the cleanup error', async () => {
  const f = fixture();
  try {
    await assert.rejects(withExternalProjectSlot({ ...f, slots: 1, removeLock: () => { throw new Error('test EACCES'); } }, async () => 0), /lock cleanup failed.*EACCES/);
    assert.equal(existsSync(join(f.slotsRoot, '.locks', 's1.held')), false);
  } finally { f.cleanup(); }
});

test('UNC project and slots-root spellings are refused before any access', () => {
  const f = fixture();
  try {
    for (const path of ['\\\\localhost\\C$\\UnitySlots\\s1', '//localhost/C$/UnitySlots/s1'])
      assert.throws(() => externalProjectPath(path, f.slotsRoot), /UNC paths are refused/);
    assert.throws(() => externalProjectPath(f.project, '\\\\localhost\\C$\\UnitySlots'), /UNC paths are refused/);
  } finally { f.cleanup(); }
});

test('directory junctions into slots are refused for the project and every writable project folder', { skip: process.platform !== 'win32' }, () => {
  const f = fixture();
  try {
    const alias = join(f.root, 'slot-alias'); symlinkSync(join(f.slotsRoot, 's1'), alias, 'junction');
    try { assert.throws(() => externalProjectPath(alias, f.slotsRoot), /outside the shared slots root/); }
    finally { rmdirSync(alias); }
    for (const name of ['Library', 'Assets', 'Packages', 'Temp', 'Builds', 'test-results', 'ProjectSettings']) {
      const dir = join(f.project, name), old = dir + '-saved';
      if (existsSync(dir)) renameSync(dir, old);
      symlinkSync(join(f.slotsRoot, 's1', 'Library'), dir, 'junction');
      try { assert.throws(() => externalProjectPath(f.project, f.slotsRoot), /outside the shared slots root/); }
      finally { rmdirSync(dir); if (existsSync(old)) renameSync(old, dir); }
    }
  } finally { f.cleanup(); }
});

test('Windows 8.3 spellings are refused in both project/root directions when available', { skip: process.platform !== 'win32' }, t => {
  const f = fixture();
  try {
    const script = 'Add-Type -TypeDefinition \'using System.Text; using System.Runtime.InteropServices; public class ShortPath { [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] public static extern uint GetShortPathName(string a,StringBuilder b,uint c); }\'; $b=New-Object System.Text.StringBuilder 4096; if([ShortPath]::GetShortPathName($env:UNITY_TEST_PATH,$b,4096) -gt 0){$b.ToString()}';
    const short = path => execFileSync('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', script],
      { windowsHide: true, encoding: 'utf8', env: { ...process.env, UNITY_TEST_PATH: path } }).trim();
    const a = short(join(f.slotsRoot, 's1')), b = short(f.slotsRoot);
    if (!a || !b || (!a.includes('~') && !b.includes('~'))) { t.skip('8.3 creation unavailable on fixture volume'); return; }
    assert.throws(() => externalProjectPath(a, f.slotsRoot), /outside the shared slots root/);
    assert.throws(() => externalProjectPath(join(f.slotsRoot, 's1'), b), /outside the shared slots root/);
  } finally { f.cleanup(); }
});

test('subst slot alias is refused and only the mapping created by this test is removed', { skip: process.platform !== 'win32' }, t => {
  const f = fixture(); let drive;
  try {
    drive = ['Z:', 'Y:', 'X:', 'W:'].find(d => !existsSync(d + '\\'));
    if (!drive) { t.skip('no unused fixture drive letter'); return; }
    const made = spawnSync('subst.exe', [drive, join(f.slotsRoot, 's1')], { windowsHide: true, encoding: 'utf8' });
    if (made.status !== 0) { drive = null; t.skip('subst unavailable'); return; }
    assert.throws(() => externalProjectPath(drive + '\\', f.slotsRoot), /outside the shared slots root/);
    assert.throws(() => externalProjectPath(join(f.slotsRoot, 's1'), drive + '\\'), /outside the shared slots root/);
  } finally { if (drive) { const undone = spawnSync('subst.exe', [drive, '/D'], { windowsHide: true }); assert.equal(undone.status, 0); } f.cleanup(); }
});
