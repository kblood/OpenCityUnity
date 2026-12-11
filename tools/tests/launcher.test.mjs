// Editor launcher marker, the slot guard and the Package Manager retry (tools/launcher-version.mjs, tools/unity-run.mjs).
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { LAUNCHER_VERSION, SLOT_GUARD_VERSION, checkLauncher, checkoutVersion, launcherProblem, originMarker, slotGuardHook, versionIn } from '../launcher-version.mjs';
import { ensureSlotGuard, upmConnection } from '../unity-run.mjs';

// Marker reads of temp repos must not land in this PC's real cache (~/.opencity/launcher-origin.json).
process.env.OPENCITY_LAUNCHER_CACHE = join(tmpdir(), `ocu-launcher-test-cache-${process.pid}.json`);

const git = (cwd, args) => execFileSync('git', ['-C', cwd, ...args], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true }).trim();

test('launcher marker: versionIn, checkoutVersion and the stale-checkout refusal', () => {
  assert.equal(versionIn('// x\nexport const LAUNCHER_VERSION = 7;\n'), 7);
  assert.equal(versionIn('nothing here'), 0);
  const dir = mkdtempSync(join(tmpdir(), 'ocu-launcher-'));
  try {
    mkdirSync(join(dir, 'tools'));
    assert.equal(checkoutVersion(dir), 0);
    writeFileSync(join(dir, 'tools', 'private-desktop.ps1'), '');
    assert.equal(checkoutVersion(dir), 1, 'the private-desktop launcher without a marker is v1');
    writeFileSync(join(dir, 'tools', 'launcher-version.mjs'), 'export const LAUNCHER_VERSION = 5;\n');
    assert.equal(checkoutVersion(dir), 5);
  } finally { rmSync(dir, { recursive: true, force: true }); }
  assert.equal(launcherProblem({ here: 'h', origin: LAUNCHER_VERSION }), null);
  assert.equal(launcherProblem({ here: 'h', origin: null }), null, 'an origin that was not compared');
  assert.match(launcherProblem({ here: 'h', originUnknown: 'git took longer than 10 s' }), /REFUSED.*cannot tell whether origin\/main.*Retry in a minute/, 'fails closed');
  assert.match(launcherProblem({ here: 'h', origin: LAUNCHER_VERSION + 1 }), /REFUSED.*rebase this checkout/);
  assert.match(launcherProblem({ here: 'h', root: 'lane', rootVersion: 1, origin: LAUNCHER_VERSION }), /REFUSED.*\(lane\).*v1/);
});

test('launcher marker: a slow or failed read of origin/main uses the last version read, else refuses', () => {
  const dir = mkdtempSync(join(tmpdir(), 'ocu-origin-'));
  const cacheFile = join(dir, 'cache.json');
  const slow = () => { const error = new Error('spawnSync git ETIMEDOUT'); error.code = 'ETIMEDOUT'; throw error; };
  const noRef = () => { const error = new Error('git'); error.status = 1; throw error; };
  try {
    const none = originMarker(dir, 'origin/main', { cacheFile, read: slow });
    assert.equal(none.source, 'unknown');
    assert.match(none.problem, /took longer than 4 s.*no earlier read/);
    assert.match(originMarker(dir, 'origin/main', { cacheFile, read: noRef }).problem, /there is no origin\/main/);
    const t0 = Date.now();
    assert.deepEqual(originMarker(dir, 'origin/main', { cacheFile, read: () => 2, now: t0 }), { version: 2, source: 'git', problem: null, latest: null });
    const cached = originMarker(dir, 'origin/main', { cacheFile, read: slow, now: t0 + 29 * 60_000 });
    assert.deepEqual([cached.version, cached.source], [2, 'cache']);
    assert.match(cached.problem, /read from it 29 min ago, v2/);
    // Bounded: a read older than 30 min no longer stands in (fails closed).
    const old = originMarker(dir, 'origin/main', { cacheFile, read: slow, now: t0 + 31 * 60_000 });
    assert.deepEqual([old.version, old.source], [null, 'unknown']);
    assert.match(old.problem, /is 31 min old, more than 30 min/);
    // The same commit as the cached read: exact at any age, and no git at all.
    const sha = 'a'.repeat(40);
    const read = () => ({ version: 3, sha, committed: 1000 });
    originMarker(dir, 'origin/main', { cacheFile, read, now: t0, refSha: () => sha, repo: 'kblood/opencityunity' });
    const exact = originMarker(dir, 'origin/main', { cacheFile, read: () => { throw new Error('no git expected'); }, now: t0 + 86400_000, refSha: () => sha, repo: 'kblood/opencityunity' });
    assert.deepEqual([exact.version, exact.source], [3, 'exact']);
    // Moved on: the ref names another commit, git is slow, the cache is too old: refused.
    assert.equal(originMarker(dir, 'origin/main', { cacheFile, read: slow, now: t0 + 86400_000, refSha: () => 'b'.repeat(40) }).source, 'unknown');
    // latest: a newer commit read in another clone of the same repo wins over this checkout's older origin/main.
    const other = mkdtempSync(join(tmpdir(), 'ocu-origin-b-'));
    try {
      originMarker(other, 'origin/main', { cacheFile, read: () => ({ version: LAUNCHER_VERSION + 1, sha: 'c'.repeat(40), committed: 5000 }), now: t0, repo: 'kblood/opencityunity' });
      const behind = originMarker(dir, 'origin/main', { cacheFile, read: () => ({ version: LAUNCHER_VERSION, sha: 'd'.repeat(40), committed: 2000 }), now: t0, repo: 'kblood/opencityunity' });
      assert.equal(behind.latest.version, LAUNCHER_VERSION + 1, 'an older commit never replaces the newest seen');
      assert.match(checkLauncher({ here: dir, fetch: false, marker: () => behind, log: () => {} }), /REFUSED.*origin\/main had editor launcher v\d+.*git fetch/);
    } finally { rmSync(other, { recursive: true, force: true }); }
    // checkLauncher: unknown refuses, a cached version is compared like a fresh one.
    const unknown = () => ({ version: null, source: 'unknown', problem: 'slow' });
    assert.match(checkLauncher({ here: dir, fetch: false, marker: unknown, log: () => {} }), /REFUSED \(stale editor launcher, nothing was started\): cannot tell/);
    const logged = [];
    assert.equal(checkLauncher({ here: dir, fetch: false, marker: () => ({ version: LAUNCHER_VERSION, source: 'cache', problem: 'slow; v' }), log: m => logged.push(m) }), null);
    assert.match(logged[0], /warning: slow/);
    assert.match(checkLauncher({ here: dir, fetch: false, marker: () => ({ version: LAUNCHER_VERSION + 1, source: 'cache', problem: 'slow' }), log: () => {} }), /REFUSED.*rebase this checkout/);
    // A real repo: its own origin/main, read by git.
    git(dir, ['init', '--quiet']);
    mkdirSync(join(dir, 'tools'));
    writeFileSync(join(dir, 'tools', 'launcher-version.mjs'), 'export const LAUNCHER_VERSION = 4;\n');
    git(dir, ['add', '-A']);
    git(dir, ['-c', 'user.name=t', '-c', 'user.email=t@example.invalid', 'commit', '--quiet', '-m', 'x']);
    git(dir, ['update-ref', 'refs/remotes/origin/main', 'HEAD']);
    const real = originMarker(dir, 'origin/main', { cacheFile: join(dir, 'cache2.json') });
    assert.deepEqual([real.version, real.source], [4, 'git']);
    assert.deepEqual([originMarker(dir, 'origin/main', { cacheFile: join(dir, 'cache2.json') }).source], ['exact'], 'unchanged ref: no git');
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('upmConnection reads the Package Manager connect line, a failure included', () => {
  assert.deepEqual(upmConnection('x\n[Package Manager] Connected to IPC stream "Upm-1" after 0.4 seconds.\n').seconds, 0.4);
  const bad = upmConnection('[Package Manager] Could not connect to IPC stream "Upm-9" after 30 seconds.\n');
  assert.equal(bad.failed, true);
  assert.equal(bad.seconds, -30);
  assert.equal(upmConnection('[Package Manager] Could not establish a connection with the Unity Package Manager local server process.').failed, true);
  assert.deepEqual(upmConnection('no package manager here'), { seconds: null, failed: false, line: null });
});

test('slot guard: a slot refuses to check out a snapshot without the private-desktop launcher', () => {
  const root = mkdtempSync(join(tmpdir(), 'ocu-slots-'));
  try {
    const slot = join(root, 's1');
    mkdirSync(join(slot, 'tools'), { recursive: true });
    git(slot, ['init', '--quiet']);
    const commit = (message) => {
      git(slot, ['add', '-A']);
      git(slot, ['-c', 'user.name=t', '-c', 'user.email=t@example.invalid', 'commit', '--quiet', '--allow-empty', '-m', message]);
      return git(slot, ['rev-parse', 'HEAD']);
    };
    writeFileSync(join(slot, 'tools', 'unity-run.mjs'), '// old\n');
    const stale = commit('stale: no private desktop');
    writeFileSync(join(slot, 'tools', 'private-desktop.ps1'), '# launcher\n');
    const v1 = commit('v1: private desktop, no marker');
    writeFileSync(join(slot, 'tools', 'launcher-version.mjs'), `export const LAUNCHER_VERSION = ${LAUNCHER_VERSION};\n`);
    const current = commit('current marker');

    assert.deepEqual(ensureSlotGuard(root, { slots: 1 }), ['s1']);
    const hook = join(root, '.guard', 'hooks', 'reference-transaction');
    assert.equal(readFileSync(hook, 'utf8'), slotGuardHook());
    assert.equal(git(slot, ['config', '--local', '--get', 'core.hooksPath']), join(root, '.guard', 'hooks').split('\\').join('/'));

    assert.throws(() => git(slot, ['checkout', '--quiet', '--force', '--detach', stale]), /slot guard: REFUSED/);
    assert.equal(git(slot, ['rev-parse', 'HEAD']), current, 'HEAD did not move');
    // The files the refused checkout wrote (it deleted the launcher and the marker) are back: the slot is clean.
    assert.equal(git(slot, ['status', '--porcelain', '--untracked-files=all']), '', 'the refused checkout left the slot clean');
    assert.equal(readFileSync(join(slot, 'tools', 'launcher-version.mjs'), 'utf8').replace(/\r/g, ''), `export const LAUNCHER_VERSION = ${LAUNCHER_VERSION};\n`);
    // An untracked file of the slot that the refused checkout did not touch stays.
    writeFileSync(join(slot, 'keep.txt'), 'mine\n');
    assert.throws(() => git(slot, ['checkout', '--quiet', '--force', '--detach', stale]), /slot guard: REFUSED/);
    assert.equal(git(slot, ['status', '--porcelain']), '?? keep.txt');
    rmSync(join(slot, 'keep.txt'));
    git(slot, ['checkout', '--quiet', '--force', '--detach', v1]);
    assert.equal(git(slot, ['rev-parse', 'HEAD']), v1);
    git(slot, ['checkout', '--quiet', '--force', '--detach', current]);

    // A busy config (another unity-run writing it) is retried; `only` touches the one slot a job holds.
    let busy = 2;
    const calls = [];
    const flaky = (cwd, args) => {
      calls.push(args.join(' '));
      if (args.includes('--get')) throw new Error('unset');
      if (busy-- > 0) throw new Error('could not lock config file .git/config');
      return '';
    };
    assert.deepEqual(ensureSlotGuard(root, { slots: 1, only: 1, runGit: flaky }), ['s1']);
    assert.equal(calls.filter(call => !call.includes('--get')).length, 3);
    assert.throws(() => ensureSlotGuard(root, { slots: 1, runGit: (cwd, args) => { throw new Error('locked'); } }), /slot guard not set on s1/);

    // A slot with no HEAD yet: a refused first checkout leaves no files behind.
    const fresh = join(root, 's2');
    mkdirSync(fresh);
    git(fresh, ['init', '--quiet']);
    git(fresh, ['config', 'core.hooksPath', join(root, '.guard', 'hooks').split('\\').join('/')]);
    git(fresh, ['fetch', '--quiet', slot, stale]);
    assert.throws(() => git(fresh, ['checkout', '--quiet', '--force', '--detach', stale]), /slot guard: REFUSED/);
    assert.equal(git(fresh, ['status', '--porcelain', '--untracked-files=all']), '');
    assert.match(readFileSync(hook, 'utf8'), new RegExp(`editor-slot guard v${SLOT_GUARD_VERSION} `));

    // A newer guard written by a newer unity-run is never downgraded.
    writeFileSync(hook, '#!/bin/sh\n# editor-slot guard v99\nexit 0\n');
    ensureSlotGuard(root, { slots: 1 });
    assert.match(readFileSync(hook, 'utf8'), /guard v99/);
  } finally { rmSync(root, { recursive: true, force: true }); }
});

test('unity-yaml-merge: the project editor tool, run on a private desktop on Windows only', async () => {
  const { mergeTool, mergeCommand } = await import('../unity-yaml-merge.mjs');
  const root = mkdtempSync(join(tmpdir(), 'ocu-merge-'));
  try {
    mkdirSync(join(root, 'ProjectSettings'));
    writeFileSync(join(root, 'ProjectSettings', 'ProjectVersion.txt'), 'm_EditorVersion: 6000.3.27f1\n');
    const tool = mergeTool({ env: {}, root, platform: 'win32', exists: () => true });
    assert.equal(tool, 'C:/Program Files/Unity/Hub/Editor/6000.3.27f1/Editor/Data/Tools/UnityYAMLMerge.exe');
    assert.equal(mergeTool({ env: {}, root, platform: 'win32', exists: () => false }), null);
    assert.equal(mergeTool({ env: { UNITY_YAML_MERGE: 'X' }, root, exists: path => path === 'X' }), 'X');
    const win = mergeCommand(tool, ['merge', '-p', 'o', 'b', 'a', 'a'], { platform: 'win32', env: {} });
    assert.equal(win.file, 'powershell.exe');
    assert.match(win.args.at(-1), /private-desktop\.ps1$/);
    assert.deepEqual(JSON.parse(win.env.OPENCITY_DESKTOP_ARGV), [tool, 'merge', '-p', 'o', 'b', 'a', 'a']);
    assert.equal(mergeCommand('/u/merge', ['x'], { platform: 'linux', env: {} }).file, '/u/merge');
  } finally { rmSync(root, { recursive: true, force: true }); }
});
