// The editor launcher's version: how tools/unity-run.mjs keeps the Unity editor off the user's desktop on this PC.
// unity-run refuses to start an editor when the marker of its own checkout, or of the lane checkout it snapshots, is
// older than origin/main's (fetched at most every few minutes, so the check is cheap; a checkout behind origin/main
// with the same marker runs); the editor slots refuse a snapshot without the private-desktop launcher too (the slot
// guard, below), and OpenCity's gpu-run refuses an editor step from a checkout whose marker is older than origin/main's.
//
// Bump LAUNCHER_VERSION in the same commit as any change to how the editor is started, hidden or placed on a desktop
// (tools/unity-run.mjs editorLaunch, tools/private-desktop.ps1). History:
//   1  every editor starts on a private desktop (293147f, b99dd0a); no marker yet
//   2  this marker; unity-run refuses a checkout whose marker is older than origin/main's; the slot guard (a
//      reference-transaction hook in every editor slot) refuses a snapshot without the private-desktop launcher, so a stale lane's old unity-run
//      cannot start an editor at all; one retry when the editor cannot reach the Package Manager; every child hidden
//
// The origin/main check fails closed (2026-12-11): when git cannot read origin/main's marker in time (a busy disk, a gc,
// a held lock), unity-run uses the last version it read from this repo (originMarker, cached in
// ~/.opencity/launcher-origin.json, the cache OpenCity's launchers use too) when that read is at most 30 min old
// (CACHE_MAX_AGE_MS) and, without one, refuses with a retry message. It never skips the check. The read is one git
// process capped at 4 s, and none at all while origin/main still names the commit read last (refShaFromFs). A checkout BEHIND origin/main whose marker equals origin/main's is accepted: the
// marker, not the commit, says how the editor is started.
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, renameSync, statSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, isAbsolute, join, resolve } from 'node:path';

export const LAUNCHER_VERSION = 2;
/**
 * The slot guard hook's own version (its header line "editor-slot guard v<n>"). ensureSlotGuard never replaces a newer
 * guard, so this only goes up. 2: refuses an old snapshot; 3: also puts back the files the refused checkout wrote.
 */
export const SLOT_GUARD_VERSION = 3;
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
  { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], timeout, windowsHide: true }).trim();

/**
 * How long the one git process that reads the marker may take (the ref, the marker and the private-desktop launcher in
 * one `git cat-file --batch`) before the cached version is used instead. Short on purpose (2026-12-11, focus guard
 * round 5): under full load three git calls of 10 s each kept a lane waiting half a minute before it failed closed.
 */
export const REF_TIMEOUT_MS = 4_000;
/**
 * How old a cached marker may be when git cannot read origin/main in time. Older, the check fails closed: a cached
 * version once let a launcher run while origin had moved on. A cache entry for the very commit origin/main names now
 * (read from the file system, no git) is exact at any age: a commit's files never change.
 */
export const CACHE_MAX_AGE_MS = 30 * 60_000;

/** Where the last marker read from each repo's origin is kept (OPENCITY_LAUNCHER_CACHE overrides it; tests use a temp file). */
export const originCacheFile = (env = process.env) => env.OPENCITY_LAUNCHER_CACHE || join(homedir(), '.opencity', 'launcher-origin.json');

/** The checkout's own git dir (a linked worktree's .git/worktrees/<name>), read from the file system. */
export function gitDir(root) {
  const dotGit = join(root, '.git');
  try {
    if (statSync(dotGit).isDirectory()) return resolve(dotGit);
    const gitdir = /^gitdir:\s*(.+)$/m.exec(readFileSync(dotGit, 'utf8'))?.[1]?.trim();
    return gitdir ? (isAbsolute(gitdir) ? resolve(gitdir) : resolve(root, gitdir)) : resolve(root);
  } catch { return resolve(root); }
}

/** The git common dir of the checkout at `root`, read from the file system (no git process): the cache key of its repo. */
export function commonDir(root) {
  const dir = gitDir(root);
  try {
    const common = existsSync(join(dir, 'commondir')) ? readFileSync(join(dir, 'commondir'), 'utf8').trim() : '.';
    return resolve(isAbsolute(common) ? common : join(dir, common));
  } catch { return dir; }
}

/** The commit `ref` names, from the file system (a loose ref, else packed-refs): no git process. null when unreadable. */
export function refShaFromFs(root, ref) {
  const name = ref.startsWith('refs/') ? ref : `refs/remotes/${ref}`;
  const common = commonDir(root);
  try {
    const text = readFileSync(join(common, ...name.split('/')), 'utf8').trim();
    if (/^[0-9a-f]{40}$/.test(text)) return text;
  } catch { /* packed */ }
  try {
    for (const line of readFileSync(join(common, 'packed-refs'), 'utf8').split(/\r?\n/)) {
      if (line.endsWith(` ${name}`) && /^[0-9a-f]{40} /.test(line)) return line.slice(0, 40);
    }
  } catch { /* none */ }
  return null;
}

/** The repo's identity from its origin URL in .git/config (`owner/name`, lower case; no git process), or null. */
export function repoId(root) {
  try {
    const url = /\[remote "origin"\][^[]*?\burl\s*=\s*(\S+)/.exec(readFileSync(join(commonDir(root), 'config'), 'utf8'))?.[1];
    const match = url && /([^/:]+)\/([^/]+?)(?:\.git)?\/?$/.exec(url);
    return match ? `${match[1]}/${match[2]}`.toLowerCase() : null;
  } catch { return null; }
}

/** Several objects read by ONE git process (`git cat-file --batch`): { sha, type, text } per spec, null when missing. */
export function batchRead(root, specs, timeout) {
  const out = execFileSync('git', ['-C', root, 'cat-file', '--batch'], { windowsHide: true, input: `${specs.join('\n')}\n`, timeout,
    stdio: ['pipe', 'pipe', 'pipe'], maxBuffer: 1 << 24 });
  const results = [];
  let at = 0;
  for (let i = 0; i < specs.length; i += 1) {
    const end = out.indexOf(0x0a, at);
    if (end < 0) throw new Error(`git cat-file --batch: short output for ${specs[i]}`);
    const match = /^([0-9a-f]{40,64}) (\w+) (\d+)$/.exec(out.subarray(at, end).toString('utf8'));
    at = end + 1;
    if (!match) { results.push(null); continue; }
    const size = Number(match[3]);
    results.push({ sha: match[1], type: match[2], text: out.subarray(at, at + size).toString('utf8') });
    at += size + 1;
  }
  return results;
}

/** A commit object's committer time (ms), or 0. */
export const commitTime = text => Number(/^committer .* (\d+) [+-]\d{4}$/m.exec(String(text ?? ''))?.[1] ?? 0) * 1000;

/**
 * The marker on `ref`, read by ONE git process: { version, sha, committed }. No marker on that ref: v1 with the
 * private-desktop launcher, else 0. Throws when git fails, takes longer than `timeout`, or there is no such ref (status 1).
 */
export function readMarker(root, ref, timeout) {
  const [commit, marker, desktop] = batchRead(root, [ref, `${ref}:${LAUNCHER_FILE}`, `${ref}:tools/private-desktop.ps1`], timeout);
  if (!commit) throw Object.assign(new Error(`there is no ${ref}`), { status: 1 });
  return { version: marker ? versionIn(marker.text) : desktop ? 1 : 0, sha: commit.sha, committed: commitTime(commit.text) };
}

const readCache = file => { try { return JSON.parse(readFileSync(file, 'utf8')); } catch { return {}; } };
function writeCache(file, entries) {
  try {
    const cache = readCache(file);
    for (const [key, value] of Object.entries(entries)) cache[key] = value;
    mkdirSync(dirname(file), { recursive: true });
    const temp = `${file}.${process.pid}.tmp`;
    writeFileSync(temp, `${JSON.stringify(cache, null, 1)}\n`);
    renameSync(temp, file);
  } catch { /* a cache that cannot be written only costs the fallback */ }
}
const minutes = ms => `${Math.round(ms / 6000) / 10} min`;

/**
 * The marker on `ref` (as last fetched) of the repo at `root`, failing closed: { version, source, problem, latest }.
 * source 'exact' (origin/main still names the commit the cache was read from: no git), 'git' (read now with one git
 * process, and cached), 'cache' (git failed, found no such ref or took longer than `timeoutMs`, and the last read is at
 * most `maxAgeMs` old) or 'unknown' (none of that: version null; unity-run refuses then). `latest` is the newest marker
 * any checkout of the same GitHub repo on this PC read from `ref` (a clone that never fetches cannot hide a newer one).
 */
export function originMarker(root, ref = 'origin/main', { timeoutMs = REF_TIMEOUT_MS, maxAgeMs = CACHE_MAX_AGE_MS, cacheFile = originCacheFile(), now = Date.now(),
  read = readMarker, refSha = refShaFromFs, repo = repoId(root) } = {}) {
  const key = `${commonDir(root).split('\\').join('/').toLowerCase()}|${ref}|${LAUNCHER_FILE}`;
  const latestKey = repo ? `latest|${repo}|${ref}|${LAUNCHER_FILE}` : null;
  const cache = readCache(cacheFile);
  const cached = cache[key];
  let latest = latestKey ? cache[latestKey] ?? null : null;
  const sha = refSha(root, ref);
  if (sha && cached?.sha === sha && Number.isFinite(cached?.version)) return { version: cached.version, source: 'exact', problem: null, latest };
  let why;
  try {
    const got = read(root, ref, timeoutMs);
    const { version, sha: commit = null, committed = 0 } = typeof got === 'number' ? { version: got } : got;
    const entries = { [key]: { version, sha: commit, at: now } };
    if (latestKey && commit && (!latest || committed > (latest.committed ?? 0) || commit === latest.sha)) {
      latest = { version, sha: commit, committed, root: resolve(root), at: now };
      entries[latestKey] = latest;
    }
    writeCache(cacheFile, entries);
    return { version, source: 'git', problem: null, latest };
  } catch (error) {
    why = error?.code === 'ETIMEDOUT' || (error?.signal && error?.status == null)
      ? `git took longer than ${timeoutMs >= 1000 ? `${Math.round(timeoutMs / 1000)} s` : `${timeoutMs} ms`} to read ${ref}:${LAUNCHER_FILE}`
      : error?.status === 1 ? `there is no ${ref} in ${root} (never fetched?)`
        : `git could not read ${ref}:${LAUNCHER_FILE} (${String(error?.stderr ?? '').trim().split(/\r?\n/)[0] || error?.code || error?.message || 'unknown error'})`;
  }
  const age = now - (cached?.at ?? 0);
  if (Number.isFinite(cached?.version) && age <= maxAgeMs) {
    return { version: cached.version, source: 'cache', problem: `${why}; using the version read from it ${minutes(age)} ago, v${cached.version}`, latest };
  }
  const stale = Number.isFinite(cached?.version) ? `the last read of ${ref} (v${cached.version}) is ${minutes(age)} old, more than ${minutes(maxAgeMs)}`
    : `no earlier read of ${ref} is cached`;
  return { version: null, source: 'unknown', problem: `${why}, and ${stale}`, latest };
}

/** The marker on `ref` of the repo at `root` (from git, else the cache), or null when unknown. */
export function refVersion(root, ref = 'origin/main', options = {}) {
  return originMarker(root, ref, options).version;
}

/**
 * Fetches origin/main into the repo at `root` unless its FETCH_HEAD is younger than `maxAgeMs` (cheap: one small fetch
 * every few minutes per checkout). A failed fetch (offline) keeps the last-fetched origin/main. Returns true on a fetch.
 */
export function freshenOrigin(root, { maxAgeMs = 5 * 60_000, now = Date.now() } = {}) {
  try {
    const fetchHead = join(gitDir(root), 'FETCH_HEAD'); // from the file system: no git process when no fetch is due
    if (existsSync(fetchHead) && now - statSync(fetchHead).mtimeMs < maxAgeMs) return false;
    git(root, ['fetch', '--quiet', '--no-tags', 'origin', 'main'], 30_000);
    return true;
  } catch { return false; }
}

/**
 * Why unity-run must not start an editor, or null. `here` is unity-run's own checkout, `root` the lane checkout it
 * snapshots; `origin` origin/main's marker (null: not compared), `originUnknown` why it could not be read (refuses:
 * the check fails closed). Only the markers are compared: a checkout behind origin/main with the same marker runs.
 */
export function launcherProblem({ mine = LAUNCHER_VERSION, here, root = here, rootVersion = null, origin = null, originUnknown = null, latest = null }) {
  const problems = [];
  const pull = where => `rebase ${where} on origin/main (git fetch && git rebase origin/main) and run its own tools/unity-run.mjs`;
  // Another clone or worktree of this repo on this PC read a newer origin/main marker than this checkout's own origin/main.
  const newest = Number(latest?.version);
  if (Number.isFinite(newest) && newest > mine && newest > (origin ?? 0)) {
    problems.push(`origin/main had editor launcher v${newest} at ${String(latest.sha ?? '').slice(0, 10)}${latest.root ? ` (read in ${latest.root})` : ''}, `
      + `this unity-run (${here}) v${mine}, and this checkout's own origin/main is older: git fetch, then ${pull('this checkout')}`);
  }
  if (originUnknown) {
    problems.push(`cannot tell whether origin/main has a newer editor launcher: ${originUnknown}. Retry in a minute (git is slow `
      + `while the disk is busy or a git gc runs), or run git fetch in ${here} first`);
  }
  if (origin !== null && origin > mine) problems.push(`origin/main has editor launcher v${origin}, this unity-run (${here}) v${mine}: ${pull('this checkout')}`);
  if (rootVersion !== null && rootVersion < Math.max(mine, origin ?? 0)) {
    problems.push(`the checkout this job snapshots (${root}) has editor launcher v${rootVersion}, origin/main v${Math.max(mine, origin ?? 0)}: ${pull('that checkout')}`);
  }
  return problems.length ? `REFUSED (stale editor launcher, nothing was started): ${problems.join('; ')}` : null;
}

/** The check unity-run runs before an editor job: fetches origin/main when due, compares markers (fails closed). */
export function checkLauncher({ here, root = here, fetch = true, marker = originMarker, log = message => console.error(`[unity-run] ${message}`) }) {
  if (fetch) freshenOrigin(here);
  const origin = marker(here);
  if (origin.source === 'cache') log(`warning: ${origin.problem}`);
  return launcherProblem({ here, root, rootVersion: root && root !== here ? checkoutVersion(root) : null, origin: origin.version,
    originUnknown: origin.source === 'unknown' ? origin.problem : null, latest: origin.latest ?? null });
}

/**
 * The slot guard: a git reference-transaction hook that every editor slot uses (core.hooksPath). Before a slot's HEAD
 * moves to a snapshot, the hook reads that snapshot's marker and aborts the checkout when it is under `min`, so an
 * out-of-date unity-run (which checks nothing itself) fails at "git checkout" in the slot, before any editor starts.
 */
export function slotGuardHook(min = MIN_SLOT_LAUNCHER) {
  return `#!/bin/sh
# OpenCityUnity editor-slot guard v${SLOT_GUARD_VERSION} (written by tools/unity-run.mjs; tools/launcher-version.mjs slotGuardHook).
# Refuses to move a slot's HEAD to a snapshot whose editor launcher is older than v${min}: such a unity-run starts the
# Unity editor on the user's desktop, where a PlayMode run took the foreground (2026-12-11).
# git checkout writes the files and the index before it moves HEAD, and HEAD is what this hook refuses: on a refusal
# it puts back exactly the files that differ between the slot's HEAD and the refused snapshot (a refused checkout once
# left 543 changed files in a slot). Nothing else runs in the slot: the job that asked for the checkout holds it; with
# an editor's Temp/UnityLockfile present the files are left as they are (the next job's checkout --force cleans them).
[ "$1" = prepared ] || exit 0
min=${min}
restore() {
  top=$(git rev-parse --show-toplevel 2>/dev/null) || return 0
  if [ -e "$top/Temp/UnityLockfile" ]; then
    echo "unity-run slot guard: an editor lock file is in this slot (Temp/UnityLockfile): its files are left as the refused checkout wrote them" >&2
    return 0
  fi
  head=$(git rev-parse --verify -q HEAD 2>/dev/null)
  if [ -n "$head" ]; then
    git diff --quiet --no-renames "$head" "$1" -- 2>/dev/null && return 0
    git diff --name-only -z --no-renames "$head" "$1" -- | git restore --quiet --source="$head" --staged --worktree --pathspec-from-file=- --pathspec-file-nul
  else
    # A slot without a HEAD yet: remove what the refused checkout wrote.
    git ls-tree -r -z --name-only "$1" | git rm -q --cached --ignore-unmatch --pathspec-from-file=- --pathspec-file-nul >/dev/null 2>&1
    (cd "$top" && git ls-tree -r -z --name-only "$1" | xargs -0 rm -f --)
  fi
  echo "unity-run slot guard: the slot is back at \${head:-its empty state}: the files the refused checkout wrote were put back" >&2
}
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
    restore "$new"
    exit 1
  fi
done
exit 0
`;
}
