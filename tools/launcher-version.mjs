// The editor launcher's version: how tools/unity-run.mjs keeps the Unity editor off the user's desktop on this PC.
// unity-run refuses to start an editor when its own checkout, or the lane checkout it snapshots, is older than
// origin/main (fetched at most every few minutes, so the check is cheap); the editor slots refuse such a snapshot too
// (the slot guard, below), and OpenCity's gpu-run refuses an editor step from a checkout older than its origin/main.
//
// Bump LAUNCHER_VERSION in the same commit as any change to how the editor is started, hidden or placed on a desktop
// (tools/unity-run.mjs editorLaunch, tools/private-desktop.ps1). History:
//   1  every editor starts on a private desktop (293147f, b99dd0a); no marker yet
//   2  this marker; unity-run refuses a checkout older than origin/main; the slot guard (a reference-transaction hook in
//      every editor slot) refuses a snapshot without the private-desktop launcher, so a stale lane's old unity-run
//      cannot start an editor at all; one retry when the editor cannot reach the Package Manager; every child hidden
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';

export const LAUNCHER_VERSION = 2;
/** The oldest snapshot an editor slot checks out: 1 = has tools/private-desktop.ps1 (the editor on a private desktop). */
export const MIN_SLOT_LAUNCHER = 1;
/** Where the marker lives in an OpenCityUnity checkout. */
export const LAUNCHER_FILE = 'tools/launcher-version.mjs';

/** The version a copy of this file declares (0 when the text has no marker). */
export const versionIn = text => Number(/^export const LAUNCHER_VERSION = (\d+);/m.exec(String(text ?? ''))?.[1] ?? 0);

/** The launcher version of the checkout at `root`: its marker, else 1 with the private-desktop launcher, else 0. */
export function checkoutVersion(root) {
  const file = join(root, LAUNCHER_FILE);
  if (existsSync(file)) return versionIn(readFileSync(file, 'utf8'));
  return existsSync(join(root, 'tools', 'private-desktop.ps1')) ? 1 : 0;
}

const git = (root, args, timeout = 10_000) => execFileSync('git', ['-C', root, ...args],
  { encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout, windowsHide: true }).trim();

/** The marker on `ref` (as last fetched) of the repo at `root`, or null when unknown (no such ref). */
export function refVersion(root, ref = 'origin/main') {
  try { git(root, ['rev-parse', '--verify', '--quiet', `${ref}^{commit}`]); } catch { return null; }
  try { return versionIn(git(root, ['show', `${ref}:${LAUNCHER_FILE}`])); }
  catch { try { git(root, ['cat-file', '-e', `${ref}:tools/private-desktop.ps1`]); return 1; } catch { return 0; } }
}

/**
 * Fetches origin/main into the repo at `root` unless its FETCH_HEAD is younger than `maxAgeMs` (cheap: one small fetch
 * every few minutes per checkout). A failed fetch (offline) keeps the last-fetched origin/main. Returns true on a fetch.
 */
export function freshenOrigin(root, { maxAgeMs = 5 * 60_000, now = Date.now() } = {}) {
  try {
    const fetchHead = git(root, ['rev-parse', '--path-format=absolute', '--git-path', 'FETCH_HEAD']);
    if (existsSync(fetchHead) && now - statSync(fetchHead).mtimeMs < maxAgeMs) return false;
    git(root, ['fetch', '--quiet', '--no-tags', 'origin', 'main'], 30_000);
    return true;
  } catch { return false; }
}

/**
 * Why unity-run must not start an editor, or null. `here` is unity-run's own checkout, `root` the lane checkout it
 * snapshots; `origin` origin/main's marker (null: unknown, skipped).
 */
export function launcherProblem({ mine = LAUNCHER_VERSION, here, root = here, rootVersion = null, origin = null }) {
  const problems = [];
  const pull = where => `rebase ${where} on origin/main (git fetch && git rebase origin/main) and run its own tools/unity-run.mjs`;
  if (origin !== null && origin > mine) problems.push(`origin/main has editor launcher v${origin}, this unity-run (${here}) v${mine}: ${pull('this checkout')}`);
  if (rootVersion !== null && rootVersion < Math.max(mine, origin ?? 0)) {
    problems.push(`the checkout this job snapshots (${root}) has editor launcher v${rootVersion}, origin/main v${Math.max(mine, origin ?? 0)}: ${pull('that checkout')}`);
  }
  return problems.length ? `REFUSED (stale editor launcher, nothing was started): ${problems.join('; ')}` : null;
}

/** The check unity-run runs before an editor job: fetches origin/main when due, compares markers. */
export function checkLauncher({ here, root = here, fetch = true }) {
  if (fetch) freshenOrigin(here);
  return launcherProblem({ here, root, rootVersion: root && root !== here ? checkoutVersion(root) : null, origin: refVersion(here) });
}

/**
 * The slot guard: a git reference-transaction hook that every editor slot uses (core.hooksPath). Before a slot's HEAD
 * moves to a snapshot, the hook reads that snapshot's marker and aborts the checkout when it is under `min`, so an
 * out-of-date unity-run (which checks nothing itself) fails at "git checkout" in the slot, before any editor starts.
 */
export function slotGuardHook(min = MIN_SLOT_LAUNCHER) {
  return `#!/bin/sh
# OpenCityUnity editor-slot guard v${LAUNCHER_VERSION} (written by tools/unity-run.mjs; tools/launcher-version.mjs slotGuardHook).
# Refuses to move a slot's HEAD to a snapshot whose editor launcher is older than v${min}: such a unity-run starts the
# Unity editor on the user's desktop, where a PlayMode run took the foreground (2026-12-11).
[ "$1" = prepared ] || exit 0
min=${min}
while read -r old new ref; do
  [ "$ref" = HEAD ] || continue
  case "$new" in 0000000000000000000000000000000000000000|"") continue ;; esac
  v=0
  if git cat-file -e "$new:${LAUNCHER_FILE}" 2>/dev/null; then
    v=$(git cat-file -p "$new:${LAUNCHER_FILE}" | while IFS= read -r line; do
      case "$line" in "export const LAUNCHER_VERSION = "*) n=\${line#export const LAUNCHER_VERSION = }; echo "\${n%%;*}"; break ;; esac
    done)
    [ -n "$v" ] || v=0
  elif git cat-file -e "$new:tools/private-desktop.ps1" 2>/dev/null; then
    v=1
  fi
  if [ "$v" -lt "$min" ]; then
    echo "unity-run slot guard: REFUSED (nothing was started): this snapshot's tools/unity-run.mjs starts the Unity editor on the user's desktop (editor launcher v$v, the slots need v$min+). Rebase your OpenCityUnity worktree on origin/main and run its own tools/unity-run.mjs." >&2
    exit 1
  fi
done
exit 0
`;
}
