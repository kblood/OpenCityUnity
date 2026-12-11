#!/usr/bin/env node
// Git merge driver for Unity YAML (scenes, prefabs, assets): Unity's UnityYAMLMerge, never on the user's desktop.
//
//   git config merge.unityyamlmerge.driver "node tools/unity-yaml-merge.mjs %O %B %A %A"
//
// UnityYAMLMerge shows a "UnityYAMLMerge Error" dialog when it cannot resolve a merge and finds no fallback merge tool.
// Run by an agent's git rebase that dialog took the user's foreground and sat there, with git waiting on it
// (2026-12-11). On Windows this runs it on a private desktop (tools/private-desktop.ps1: nothing there is ever drawn or
// takes the focus) with a time limit; a dialog then only means the merge failed, and git leaves the file conflicted for
// the lane to resolve. Exit: UnityYAMLMerge's exit code (0 merged), 1 on a conflict, a time-out or a missing tool.
//
// UNITY_YAML_MERGE=<path to UnityYAMLMerge(.exe)> overrides the tool (default: the editor of ProjectSettings/ProjectVersion.txt
// under the Unity Hub); UNITY_YAML_MERGE_TIMEOUT_S (default 60) is the limit.
import { spawnSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));

/** The UnityYAMLMerge of the project's editor, or null. */
export function mergeTool({ env = process.env, root = join(here, '..'), platform = process.platform, exists = existsSync } = {}) {
  if (env.UNITY_YAML_MERGE) return exists(env.UNITY_YAML_MERGE) ? env.UNITY_YAML_MERGE : null;
  let version = null;
  try { version = /m_EditorVersion:\s*(\S+)/.exec(readFileSync(join(root, 'ProjectSettings', 'ProjectVersion.txt'), 'utf8'))?.[1] ?? null; } catch { /* none */ }
  if (!version) return null;
  const candidates = platform === 'win32'
    ? [`C:/Program Files/Unity/Hub/Editor/${version}/Editor/Data/Tools/UnityYAMLMerge.exe`]
    : platform === 'darwin'
      ? [`/Applications/Unity/Hub/Editor/${version}/Unity.app/Contents/Tools/UnityYAMLMerge`]
      : [join(env.HOME ?? '', `Unity/Hub/Editor/${version}/Editor/Data/Tools/UnityYAMLMerge`)];
  return candidates.find(path => exists(path)) ?? null;
}

/** The command line that runs `tool` with `args` (on a private desktop on Windows). */
export function mergeCommand(tool, args, { platform = process.platform, env = process.env } = {}) {
  if (platform !== 'win32') return { file: tool, args, env };
  return {
    file: 'powershell.exe',
    args: ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', join(here, 'private-desktop.ps1')],
    env: { ...env, OPENCITY_DESKTOP_ARGV: JSON.stringify([tool, ...args]), OPENCITY_DESKTOP_PREFIX: 'OpenCityUnityMerge', OPENCITY_DESKTOP_SHOW: 'hide' },
  };
}

function main(argv) {
  if (argv.length < 3) { console.error('usage: node tools/unity-yaml-merge.mjs %O %B %A %A'); return 1; }
  const tool = mergeTool();
  if (!tool) { console.error('unity-yaml-merge: no UnityYAMLMerge found (set UNITY_YAML_MERGE); leaving the file conflicted'); return 1; }
  const command = mergeCommand(tool, ['merge', '-p', ...argv]);
  const timeout = Math.max(5, Number(process.env.UNITY_YAML_MERGE_TIMEOUT_S ?? 60)) * 1000;
  // stdin closed (no prompt can wait on it); windowsHide: no console window for PowerShell either.
  const result = spawnSync(command.file, command.args, { env: command.env, stdio: ['ignore', 'inherit', 'inherit'], windowsHide: true, timeout });
  if (result.error?.code === 'ETIMEDOUT' || result.signal) {
    console.error(`unity-yaml-merge: UnityYAMLMerge did not finish in ${timeout / 1000} s (a dialog on its private desktop); leaving the file conflicted`);
    return 1;
  }
  if (result.error) { console.error(`unity-yaml-merge: ${result.error.message}; leaving the file conflicted`); return 1; }
  return result.status ?? 1;
}

const same = (a, b) => resolve(a).toLowerCase() === resolve(b).toLowerCase();
if (process.argv[1] && same(fileURLToPath(import.meta.url), process.argv[1])) process.exit(main(process.argv.slice(2)));
