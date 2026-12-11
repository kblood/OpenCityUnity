// Editor launcher marker, the slot guard and the Package Manager retry (tools/launcher-version.mjs, tools/unity-run.mjs).
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { LAUNCHER_VERSION, checkoutVersion, launcherProblem, slotGuardHook, versionIn } from '../launcher-version.mjs';
import { ensureSlotGuard, upmConnection } from '../unity-run.mjs';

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
  assert.equal(launcherProblem({ here: 'h', origin: null }), null, 'unknown origin (offline, no ref) is not a refusal');
  assert.match(launcherProblem({ here: 'h', origin: LAUNCHER_VERSION + 1 }), /REFUSED.*rebase this checkout/);
  assert.match(launcherProblem({ here: 'h', root: 'lane', rootVersion: 1, origin: LAUNCHER_VERSION }), /REFUSED.*\(lane\).*v1/);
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
