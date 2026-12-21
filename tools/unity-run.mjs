#!/usr/bin/env node
// unity-run: run one allow-listed Unity editor job (tests, a build, a Ci.* method) headless in a warm editor slot.
// Agents never start Unity.exe themselves; they call this (docs/SLICE_PLAN.md 4.4).
//
//   node tools/unity-run.mjs [options] -- -runTests -testPlatform EditMode [-testFilter X] [-testCategory X] [-assemblyNames X]
//   node tools/unity-run.mjs [options] -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows [-buildTarget StandaloneWindows64] -- --out Builds/win64 [--dev]
//   node tools/unity-run.mjs [options] -- dotnet test tools/dotnet/<Name>/<Name>.csproj [--filter X] [-c Debug|Release]
//
// A `dotnet test` job (engine-free C#, no editor, no licence) takes no slot: steps 1, 3 and 5 below run in a throwaway
// checkout under <slots root>/dotnet/<job>, deleted afterwards; its TRX results land in test-results/unity-run/<job>/.
// Per job:
//   1. Snapshots the lane checkout (tracked changes plus untracked files under 20 MB, never HEAD, the index or a branch)
//      into a commit, kept under the local ref refs/unity-run/<job> (nothing is pushed).
//   2. Takes a slot from a FIFO semaphore of N slots (default 3) under C:/UnitySlots/s1..sN. Lock files live in
//      <slots root>/.locks, whatever OPENCITY_LOCK_ROOT a lane has set: the slots belong to the machine, so every caller
//      (a lane, gpu-run, a farm runner) shares one semaphore. Refuses to start with less than 50 GB free there.
//   3. In the slot: git fetch the ref from the lane, checkout --force, git clean -ffdx keeping Library/, Logs/ and the
//      local-only content (Assets/AssetStore, Assets/OpenCity/Imported, Assets/StreamingAssets/Generated), the city import
//      output (Assets/OpenCity/Generated) and the fetched kits (Packages/com.gamesystems.*), so a warm Library survives.
//      Then the locked content (tools/locked-content.mjs: kits.lock.json, opencity.lock.json) is copied from the lane and
//      verified by sha256; a lane without it is refused (run tools/fetch-kits.mjs and tools/fetch-opencity.mjs first).
//   4. Runs Unity -batchmode -nographics -projectPath <slot> -logFile <...> plus the allow-listed argv. Only the pid it
//      started is ever stopped (Ctrl+C, the timeout). On Windows the editor runs on a private desktop
//      (tools/private-desktop.ps1, the same launcher as OpenCity's scripts/lib/private-desktop.ps1): even with
//      -batchmode -nographics a PlayMode run creates a hidden UnityContainerWndClass window, and on the user's desktop it
//      took the foreground and kept it (keystrokes went to an invisible window, 2026-12-11). On its own desktop nothing
//      the editor does can move the user's focus. UNITY_RUN_PRIVATE_DESKTOP=0 turns that off, only together with
//      OPENCITY_ALLOW_VISIBLE=1 (refused otherwise). There the editor and its shader compilers also run as background
//      work (tools/editor-background.ps1): below normal priority, on 3 of every 4 CPU threads, because a cold build
//      starved game runs on the same machine (2026-12-13). UNITY_RUN_CPU_THREADS=<n> sets the threads, 0 = all.
//      Every editor gets OPENCITY_MUTE=1 (editorAudioEnv): with -batchmode that keeps it silent (AutomationMute.cs), a hidden
//      PlayMode editor having played game audio into the user's headset (2026-12-15). OPENCITY_MUTE=0 opts a job out.
//   5. Copies the slot's test-results/ back into the lane's test-results/, zips a build made under Builds/ into the
//      lane's Builds/<name>-<sha10>.zip (gitignored), and writes test-results/unity-run/<job>.json (timings, slot,
//      warm or cold Library, exit code).
// Options:
//   --project=<dir>        external Unity project: hold a normal slot ticket, run in this directory, leave sN untouched.
//   --lane=<name>          names the job (default: branch or folder)
//   --job=<id>             the job id (default: a new one); the record is test-results/unity-run/<id>.json. The GPU farm
//                          passes its own job id so it can find the record and the build.
//   --slots=<n>            semaphore size (max 3; UNITY_RUN_SLOTS; default: "slots" in <slots root>/slots.json, else 3).
//                          The farm runner passes its config's unitySlots; a caller with fewer slots only uses s1..sN.
//   --prefer-slot=<n>      take slot n when it is free at our turn (any free slot otherwise); used to prove a new slot
//   --slots-root=<dir>     default C:/UnitySlots (UNITY_SLOTS_ROOT)
//   --min-free-gb=<n>      free-space guard (default 50; UNITY_RUN_MIN_FREE_GB)
//   --simulate-free-gb=<n> pretend the disk has this much free (to test the guard)
//   --timeout-min=<n>      stop the editor after this long (UNITY_RUN_TIMEOUT_MIN; default: 180 for a Build* method,
//                          240 when that build also starts on a cold Library, 60 for other jobs, 120 on a cold Library).
//                          A build after an OpenCityLook.hlsl change recompiles all 106 shaders and needed more than
//                          60 min on a warm slot, so the old 60-min default killed it (U5 follow-up, 2026-12-12).
//   --full                 also the tests of [Category("Full")] (whole grids, soaks: owner builds, tools/version-run.mjs). A
//                          test job without it leaves them out (-testCategory !Full, unless you give a -testCategory).
//   --again[=REASON]       run even when the same files already passed this job on this machine. Without it such a job
//                          starts no editor: a pass is kept 14 days under <slots root>/.passed (tools/lib/test-records.mjs),
//                          whichever lane made it; a pass of the whole suite covers every -testFilter; docs do not count
//                          as a change; a build is taken over by copying its zip. A --job of the farm always runs.
//                          A test job that failed may run once more on the same files, to tell a flake from a fault: only the failed
//                          tests run. Failed twice, it is refused until the code changes. Every test's result and seconds, with the
//                          commit: <slots root>/.passed/runs/<job>.json.
//   --measure-library      also record the slot's Library size (slow on a big Library)
//   --dry-run              check the argv and the guard, print the command, run nothing
//
//   node tools/unity-run.mjs --seed-slot=<n> [--from=<m>] [--min-free-gb=50]
//                          seeds slot n warm: robocopy /MIR of a warm slot (Library/ArtifactDB present) into
//                          <slots root>/s<n>, holding both slots' locks for the copy. It only takes a donor nobody
//                          holds, only when no job is waiting in the queue, and refuses when the copy would leave less
//                          than the free-space guard. Temp/, Logs/, Builds/ and test-results/ are not copied.
// Exit code: Unity's (0 pass; for -runTests 2 = test failures) or dotnet's, 2 = refused (allow-list, guard), 3 = slot/git
// failure, 4 = the tests passed but no test matched, or a PlayMode test without [Category("Full")] took over twice its 20 s on a
// PC that was not loaded.
// Tests over 20 s are listed after every PlayMode run.
import { execFileSync, spawn, spawnSync } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import {
  cpSync, existsSync, mkdirSync, readFileSync, readdirSync, realpathSync, rmSync, statSync, statfsSync, unlinkSync, writeFileSync,
} from 'node:fs';
import { availableParallelism, cpus, tmpdir } from 'node:os';
import { basename, dirname, isAbsolute, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { setTimeout as delay } from 'node:timers/promises';
import { syncLocked } from './locked-content.mjs';
import { FULL_CATEGORY, LOADED, PassLedger, TEST_BUDGET_FAIL, TEST_BUDGET_S, filterFor, gateKey, overBudget, sourceHash, testTimes } from './lib/test-records.mjs';
import { LAUNCHER_VERSION, checkLauncher, slotGuardHook } from './launcher-version.mjs';

const UNITY_VERSION_FALLBACK = '6000.3.27f1';
const SAFE_ARG = /^[\w@%+=:,./-]*$/;
// Kept by `git clean` in a slot: the warm Library, local-only content, locked content (re-verified by syncLocked) and the city
// import output (Assets/OpenCity/Generated, which the importer rebuilds when its stamp does not match the export).
const KEEP = ['Library', 'Logs', 'Assets/AssetStore', 'Assets/AssetStore.meta', 'Assets/OpenCity/Imported', 'Assets/StreamingAssets/Generated',
  'Assets/OpenCity/Generated', 'Assets/OpenCity/Generated.meta', 'Packages/com.gamesystems.*'];
const say = message => console.error(`[unity-run] ${message}`);
/** The launcher that runs one program on a private desktop of this session (argv in OPENCITY_DESKTOP_ARGV). */
export const PRIVATE_DESKTOP_SCRIPT = join(dirname(fileURLToPath(import.meta.url)), 'private-desktop.ps1');
/** Starts that launcher below normal priority and on editorAffinity's threads; the editor and its compilers inherit both. */
export const EDITOR_BACKGROUND_SCRIPT = join(dirname(PRIVATE_DESKTOP_SCRIPT), 'editor-background.ps1');
/** unity-run's own checkout (its launcher version is checked against origin/main before an editor starts). */
const HERE = resolve(fileURLToPath(new URL('../', import.meta.url)));

/** The editor's affinity mask: UNITY_RUN_CPU_THREADS, else 3 of every 4 threads. '' = no limit (0, all, over 62 threads). */
export function editorAffinity(env = process.env, threads = availableParallelism()) {
  const asked = /^\d+$/.test(env.UNITY_RUN_CPU_THREADS ?? '') ? Number(env.UNITY_RUN_CPU_THREADS) : Math.max(1, Math.floor(threads * 0.75));
  return asked === 0 || asked >= threads || threads > 62 ? '' : String(2n ** BigInt(asked) - 1n);
}

/**
 * The editor's audio switch: OPENCITY_MUTE=1 (Assets/OpenCity/Runtime/Audio/AutomationMute.cs mutes the editor and
 * PlayMode audio), because a hidden PlayMode editor played game audio into the user's headset (2026-12-15). A caller's
 * explicit OPENCITY_MUTE=0 (a job that must hear audio) is passed on as it is.
 */
export function editorAudioEnv(env = process.env) {
  return { OPENCITY_MUTE: /^(0|false|no)$/i.test(String(env.OPENCITY_MUTE ?? '').trim()) ? String(env.OPENCITY_MUTE).trim() : '1' };
}

/**
 * How unity-run starts the editor: [file, args, extra env, where]. Windows: on a private desktop through powershell and
 * tools/editor-background.ps1 + private-desktop.ps1 (only the editor in its kill-on-close job object: the Unity.Licensing.Client it may start is
 * shared by every editor and must outlive this run); the editor's pid lands in `pidFile`. Throws when the private desktop
 * is turned off without OPENCITY_ALLOW_VISIBLE=1 or the launcher is missing. Elsewhere: the editor as it is.
 */
export function editorLaunch(exe, args, { platform = process.platform, env = process.env, pidFile = null, script = PRIVATE_DESKTOP_SCRIPT, exists = existsSync } = {}) {
  const audio = editorAudioEnv(env);
  if (platform !== 'win32') return [exe, args, audio, 'direct'];
  if (env.UNITY_RUN_PRIVATE_DESKTOP === '0') {
    if (env.OPENCITY_ALLOW_VISIBLE !== '1') throw new Error("UNITY_RUN_PRIVATE_DESKTOP=0 starts the editor on the user's desktop (a PlayMode run took the foreground there); that needs OPENCITY_ALLOW_VISIBLE=1 too");
    return [exe, args, audio, 'USER DESKTOP'];
  }
  if (!exists(script)) throw new Error(`${script} is missing: the editor never starts on the user's desktop`);
  return ['powershell.exe', ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', EDITOR_BACKGROUND_SCRIPT], {
    ...audio, OPENCITY_EDITOR_AFFINITY: editorAffinity(env),
    OPENCITY_DESKTOP_ARGV: JSON.stringify([exe, ...args]), OPENCITY_DESKTOP_SHOW: 'hide', OPENCITY_DESKTOP_PREFIX: 'OpenCityUnityRun',
    OPENCITY_DESKTOP_BREAKAWAY: '1', ...(pidFile ? { OPENCITY_DESKTOP_PIDFILE: pidFile } : {}),
  }, 'private desktop'];
}

/** Did the editor reach the Package Manager? { seconds, failed, line } from its log ("[Package Manager] ... IPC stream"). */
export function upmConnection(text) {
  const ok = /\[Package Manager\] Connected to IPC stream "[^"]*" after ([\d.]+) seconds/.exec(text);
  if (ok) return { seconds: Number(ok[1]), failed: false, line: ok[0] };
  const bad = /\[Package Manager\] (Could not connect to IPC stream "[^"]*" after ([\d.]+) seconds|Could not establish a connection with the Unity Package Manager[^\r\n]*)/.exec(text);
  return bad ? { seconds: bad[2] ? -Number(bad[2]) : null, failed: true, line: bad[1] } : { seconds: null, failed: false, line: null };
}

/**
 * Installs the slot guard (tools/launcher-version.mjs slotGuardHook) as <slots root>/.guard/hooks/reference-transaction
 * and points every existing slot's core.hooksPath at it, so a slot refuses to check out a snapshot whose unity-run would
 * start the editor on the user's desktop, whichever unity-run (old or new) asks. Never downgrades a newer guard.
 * Returns the slots it set up.
 */
export function ensureSlotGuard(slotsRoot, { slots = 3, only = null, hook = slotGuardHook(), runGit = git } = {}) {
  const dir = join(slotsRoot, '.guard', 'hooks');
  const file = join(dir, 'reference-transaction');
  const versionOf = text => Number(/editor-slot guard v(\d+)/.exec(String(text ?? ''))?.[1] ?? 0);
  let current = null;
  try { current = readFileSync(file, 'utf8'); } catch { /* none yet */ }
  if (current !== hook && versionOf(current) <= versionOf(hook)) {
    // A temp name of this process's own: two unity-runs starting together each write and rename their own copy.
    const temp = `${file}.${process.pid}.new`;
    mkdirSync(dir, { recursive: true });
    writeFileSync(temp, hook, { mode: 0o755 });
    try { cpSync(temp, file); } finally { rmSync(temp, { force: true }); }
  }
  const hooksPath = dir.split('\\').join('/');
  const done = [];
  const failed = [];
  for (let i = 1; i <= Math.max(3, slots); i += 1) {
    if (only !== null && i !== only) continue;
    const slot = join(slotsRoot, `s${i}`);
    if (!existsSync(join(slot, '.git'))) continue;
    // Another unity-run may be writing the same config (.git/config.lock): retry, and never let one slot stop the rest.
    for (let attempt = 1; ; attempt += 1) {
      try {
        let set = '';
        try { set = runGit(slot, ['config', '--local', '--get', 'core.hooksPath']); } catch { /* unset */ }
        if (set !== hooksPath) runGit(slot, ['config', '--local', 'core.hooksPath', hooksPath]);
        done.push(`s${i}`);
        break;
      } catch (error) {
        if (attempt >= 5) { failed.push(`s${i}: ${String(error.message).split('\n')[0]}`); break; }
        Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 100 * attempt);
      }
    }
  }
  if (failed.length) throw new Error(`slot guard not set on ${failed.join('; ')}`);
  return done;
}

/** Why `arg` is refused, or null: no parent dirs, no absolute paths, no shell syntax (same rule as the GPU farm). */
export function argProblem(arg) {
  if (typeof arg !== 'string') return 'not a string';
  if (arg.length > 300) return 'too long';
  if (!SAFE_ARG.test(arg)) return `characters outside [\\w@%+=:,./-] in ${JSON.stringify(arg)}`;
  if (arg.split(/[=,:]/).some(part => part.split('/').includes('..'))) return `parent directory in ${arg}`;
  if (/(^|[=,])\//.test(arg) || /(^|[=,])[A-Za-z]:/.test(arg)) return `absolute path in ${arg}`;
  return null;
}

const DOTNET_PROJECT = /^tools\/dotnet\/[A-Za-z0-9][\w.-]*\/[A-Za-z0-9][\w.-]*\.csproj$/;

/**
 * `dotnet test <project> [--filter X] [-c|--configuration Debug|Release]` for an engine-free test project under
 * tools/dotnet/. Returns { kind: 'dotnet', project, dotnet: [...] } or throws.
 */
export function normalizeDotnetArgs(argv) {
  const [exe, verb, project, ...rest] = argv;
  if (exe !== 'dotnet' || verb !== 'test') throw new Error('only `dotnet test <project>` runs');
  const path = String(project ?? '').replace(/\\/g, '/').replace(/^\.\//, '');
  if (!DOTNET_PROJECT.test(path) || path.split('/').includes('..')) throw new Error(`not an allowed test project: ${project ?? '(none)'} (tools/dotnet/<Name>/<Name>.csproj)`);
  const out = { kind: 'dotnet', project: path, dotnet: ['test', path] };
  for (let i = 0; i < rest.length; i += 1) {
    const word = rest[i];
    const value = rest[i + 1];
    if (word === '--filter' && typeof value === 'string' && /^[\w.=~!|&()-]{1,200}$/.test(value)) out.dotnet.push(word, value);
    else if ((word === '-c' || word === '--configuration') && ['Debug', 'Release'].includes(value)) out.dotnet.push('-c', value);
    else throw new Error(`dotnet test option not allowed: ${word}${value === undefined ? '' : ` ${value}`} (only --filter X, -c Debug|Release)`);
    i += 1;
  }
  return out;
}

/**
 * Checks a Unity argv against the allow-list. Returns { kind: 'tests'|'method', platform?, method?, unity: [...],
 * methodArgs: [...] } or throws. unity-run adds -batchmode, -nographics, -projectPath, -logFile, -testResults itself.
 * An argv starting with `dotnet` goes to normalizeDotnetArgs.
 */
export function normalizeUnityArgs(argv) {
  if (!Array.isArray(argv) || !argv.length) throw new Error('no Unity arguments');
  if (argv[0] === 'dotnet') return normalizeDotnetArgs(argv);
  const cut = argv.indexOf('--');
  const head = cut < 0 ? argv : argv.slice(0, cut);
  const methodArgs = cut < 0 ? [] : argv.slice(cut + 1);
  const out = { kind: null, unity: [], methodArgs };
  const takeValue = (i, name, test) => {
    const value = head[i + 1];
    if (value === undefined || !test(value)) throw new Error(`${name} needs a valid value (got ${value ?? 'nothing'})`);
    return value;
  };
  for (let i = 0; i < head.length; i += 1) {
    const word = head[i];
    switch (word) {
      case '-runTests':
        out.kind = out.kind === 'method' ? fail('-runTests and -executeMethod in one job') : 'tests';
        out.unity.push(word);
        break;
      case '-testPlatform': {
        const value = takeValue(i, word, v => ['EditMode', 'PlayMode', 'StandaloneWindows64'].includes(v));
        out.platform = value;
        out.unity.push(word, value);
        i += 1;
        break;
      }
      case '-testFilter': case '-testCategory': case '-assemblyNames': {
        const value = takeValue(i, word, v => (word === '-testCategory' ? /^!?[\w.;:|*+-]{1,200}$/ : /^[\w.;:|*+-]{1,600}$/).test(v));
        out.unity.push(word, value);
        i += 1;
        break;
      }
      case '-executeMethod': {
        const value = takeValue(i, word, v => /^OpenCity\.EditorTools\.Ci\.[A-Z]\w{0,60}$/.test(v));
        out.kind = out.kind === 'tests' ? fail('-runTests and -executeMethod in one job') : 'method';
        out.method = value;
        out.unity.push(word, value);
        i += 1;
        break;
      }
      case '-buildTarget': {
        const value = takeValue(i, word, v => ['StandaloneWindows64', 'StandaloneLinux64'].includes(v));
        out.unity.push(word, value);
        i += 1;
        break;
      }
      default:
        throw new Error(`Unity option not allowed: ${word} (only -runTests, -testPlatform, -testFilter, -testCategory, -assemblyNames, -executeMethod OpenCity.EditorTools.Ci.*, -buildTarget)`);
    }
  }
  if (!out.kind) throw new Error('nothing to run: give -runTests or -executeMethod OpenCity.EditorTools.Ci.<Name>');
  if (out.kind === 'tests' && !out.platform) throw new Error('-runTests needs -testPlatform EditMode or PlayMode');
  if (out.kind === 'tests' && methodArgs.length) throw new Error('arguments after -- are for -executeMethod only');
  for (const arg of methodArgs) { const problem = argProblem(arg); if (problem) throw new Error(problem); }
  return out;
  function fail(message) { throw new Error(message); }
}

/** A test job without --full leaves the Full category out, unless the argv names a category itself. */
export function leaveOutFull(job, full) {
  if (job.kind === 'tests' && !full && !job.unity.includes('-testCategory')) job.unity.push('-testCategory', `!${FULL_CATEGORY}`);
  return job;
}

/**
 * The argvs whose pass proves this job too, itself first: the same without its -testFilter, and the whole suite. Null for a
 * job that is never skipped (an import, a profile). A build is only covered by the same build.
 */
export function coveredBy(job) {
  if (job.kind === 'method') return /\.Build[A-Za-z]*$/.test(job.method) ? [[...job.unity, '--', ...job.methodArgs]] : null;
  if (job.kind !== 'tests') return null;
  const without = (argv, name) => { const i = argv.indexOf(name); return i < 0 ? argv : [...argv.slice(0, i), ...argv.slice(i + 2)]; };
  const unfiltered = without(job.unity, '-testFilter');
  const list = [job.unity, unfiltered, without(unfiltered, '-testCategory')];
  return list.filter((argv, i) => list.findIndex(a => a.join(' ') === argv.join(' ')) === i);
}

/** The share of processor time in use between two os.cpus() readings. */
export function busyShare(before, after) {
  const sum = (cpus, f) => cpus.reduce((a, c) => a + f(c.times), 0);
  const all = t => t.user + t.nice + t.sys + t.idle + t.irq;
  const total = sum(after, all) - sum(before, all);
  return total > 0 ? 1 - (sum(after, t => t.idle) - sum(before, t => t.idle)) / total : 0;
}

/**
 * What a test job may do after `failure` (PassLedger.failure) on the same files: null when it never failed; { refuse } after the
 * second time; else { rerun: the job with only the failed tests }.
 */
export function afterFailure(job, failure) {
  if (!failure) return null;
  if (failure.runs >= 2) return { refuse: `failed twice on these files, so it is a fault and no flake (${failure.failed.slice(0, 5).join(', ')}${failure.failed.length > 5 ? `, ${failure.failed.length - 5} more` : ''}; job ${failure.job}): change the code, or --again=REASON` };
  const filter = filterFor(failure.failed);
  if (!filter) return { rerun: job };
  const i = job.unity.indexOf('-testFilter');
  return { rerun: { ...job, unity: i < 0 ? [...job.unity, '-testFilter', filter] : job.unity.with(i + 1, filter) } };
}

/** What a finished test run says beyond Unity's exit code: no test matched, or tests past the budget. */
export function judgeTests({ platform, tests, busy = 0 }) {
  if (!tests.length) return { problem: 'no test matched: check the -testFilter (a test of the Full category needs --full)', slow: [] };
  if (platform !== 'PlayMode') return { problem: null, slow: [] };
  const { slow, fail } = overBudget(tests);
  return { slow, problem: fail && busy < LOADED ? `a PlayMode test took over ${TEST_BUDGET_S * TEST_BUDGET_FAIL} s (the budget is ${TEST_BUDGET_S} s): make it faster, or mark it [Category("${FULL_CATEGORY}")] with the reason and leave a fast case` : null };
}

/** The free space at `dir` in GB, or `simulated` when given. */
/**
 * The editor timeout (minutes) when --timeout-min is not given: UNITY_RUN_TIMEOUT_MIN, else 180 for a Build* method (a
 * build after a shader-include change recompiles every shader variant: more than 60 min even on a warm Library), 240 when
 * the build starts on a cold Library, 60 for other jobs and 120 for them on a cold Library.
 */
export function defaultTimeoutMin(job, { warm = true, env = process.env } = {}) {
  const fromEnv = Number(env.UNITY_RUN_TIMEOUT_MIN);
  if (Number.isFinite(fromEnv) && fromEnv > 0) return fromEnv;
  const build = job.kind === 'method' && /\.Build[A-Za-z]*$/.test(job.method ?? '');
  if (build) return warm ? 180 : 240;
  return warm ? 60 : 120;
}

export function freeGb(dir, simulated = null) {
  if (simulated !== null && simulated !== undefined && simulated !== '') return Number(simulated);
  const fs = statfsSync(dir);
  return (Number(fs.bavail) * Number(fs.bsize)) / 1024 ** 3;
}

const alive = pid => { try { process.kill(pid, 0); return true; } catch (error) { return error.code === 'EPERM'; } };
const readJson = file => { try { return JSON.parse(readFileSync(file, 'utf8')); } catch { return null; } };

/**
 * FIFO slot semaphore. Waiters write tickets (named by time and pid, so they sort in arrival order) and refresh them;
 * a ticket whose process died or that went 60 s without a refresh is reaped. The waiter at rank r may take a free
 * slot when r < (number of free slots). A slot is held by an exclusively created directory with owner.json inside.
 */
export class SlotSemaphore {
  constructor({ lockDir, slots = 3, now = () => Date.now(), pid = process.pid, isAlive = alive }) {
    Object.assign(this, { lockDir, slots, now, pid, isAlive });
    this.ticketDir = join(lockDir, 'tickets');
    mkdirSync(this.ticketDir, { recursive: true });
  }

  slotDir(index) { return join(this.lockDir, `s${index}.held`); }

  owner(index) { return readJson(join(this.slotDir(index), 'owner.json')); }

  /** Frees slots whose holder died; drops dead or stale tickets. */
  reap() {
    for (let i = 1; i <= this.slots; i += 1) {
      const dir = this.slotDir(i);
      if (!existsSync(dir)) continue;
      const owner = this.owner(i);
      const age = this.now() - (owner?.time ?? statSync(dir).mtimeMs);
      if ((owner?.pid && !this.isAlive(owner.pid)) || (!owner && age > 30_000)) rmSync(dir, { recursive: true, force: true });
    }
    for (const name of readdirSync(this.ticketDir)) {
      const file = join(this.ticketDir, name);
      const ticket = readJson(file);
      let mtime = 0;
      try { mtime = statSync(file).mtimeMs; } catch { continue; }
      if (!ticket || (ticket.pid && !this.isAlive(ticket.pid)) || this.now() - mtime > 60_000) rmSync(file, { force: true });
    }
  }

  ticket(job) {
    const name = `${String(this.now()).padStart(15, '0')}-${String(this.pid).padStart(8, '0')}-${randomUUID().slice(0, 6)}.json`;
    writeFileSync(join(this.ticketDir, name), JSON.stringify({ pid: this.pid, job, time: this.now() }));
    return name;
  }

  freeSlots() {
    const free = [];
    for (let i = 1; i <= this.slots; i += 1) if (!existsSync(this.slotDir(i))) free.push(i);
    return free;
  }

  /** One attempt: returns the slot index taken, or null (not our turn, or lost a race). `prefer` goes first if free. */
  tryTake(ticketName, job, prefer = null) {
    this.reap();
    const tickets = readdirSync(this.ticketDir).sort();
    const rank = tickets.indexOf(ticketName);
    if (rank < 0) { writeFileSync(join(this.ticketDir, ticketName), JSON.stringify({ pid: this.pid, job, time: this.now() })); return null; }
    const free = this.freeSlots().sort((x, y) => (y === prefer) - (x === prefer));
    if (rank >= free.length) {
      writeFileSync(join(this.ticketDir, ticketName), JSON.stringify({ pid: this.pid, job, time: this.now() })); // refresh
      return null;
    }
    for (const index of free) {
      try { mkdirSync(this.slotDir(index)); }
      catch (error) { if (error.code === 'EEXIST') continue; throw error; }
      writeFileSync(join(this.slotDir(index), 'owner.json'), JSON.stringify({ pid: this.pid, job, time: this.now() }));
      rmSync(join(this.ticketDir, ticketName), { force: true });
      return index;
    }
    return null;
  }

  async acquire(job, { pollMs = 1000, timeoutMs = 6 * 3600_000, onWait, prefer = null } = {}) {
    const name = this.ticket(job);
    const deadline = this.now() + timeoutMs;
    let said = false;
    try {
      for (;;) {
        const index = this.tryTake(name, job, prefer);
        if (index) return index;
        if (!said) { onWait?.(); said = true; }
        if (this.now() > deadline) throw new Error('timed out waiting for a Unity slot');
        await delay(pollMs);
      }
    } finally { rmSync(join(this.ticketDir, name), { force: true }); }
  }

  /** Takes slot `index` now, outside the queue, only if nobody holds it and no ticket waits. Returns true when held. */
  tryHold(index, job) {
    this.reap();
    if (readdirSync(this.ticketDir).length) return false;
    try { mkdirSync(this.slotDir(index)); }
    catch (error) { if (error.code === 'EEXIST') return false; throw error; }
    writeFileSync(join(this.slotDir(index), 'owner.json'), JSON.stringify({ pid: this.pid, job, time: this.now() }));
    return true;
  }

  release(index) {
    const owner = this.owner(index);
    if (owner && owner.pid !== this.pid) return; // never free a slot someone else holds
    rmSync(this.slotDir(index), { recursive: true, force: true });
  }

  /** Editors start at least `gapMs` apart (a floating licence was lost when several started at once). */
  async stagger(gapMs = 15_000) {
    const file = join(this.lockDir, 'last-start.json');
    for (;;) {
      const last = readJson(file)?.time ?? 0;
      const wait = last + gapMs - this.now();
      if (wait <= 0) break;
      await delay(Math.min(wait, 5000));
    }
    writeFileSync(file, JSON.stringify({ time: this.now(), pid: this.pid }));
  }
}

function parseArgs(argv) {
  const split = argv.indexOf('--');
  const options = {};
  for (const arg of split < 0 ? argv : argv.slice(0, split)) {
    const [key, value = true] = arg.replace(/^--/, '').split(/=(.*)/s);
    options[key] = value;
  }
  return { options, command: split < 0 ? [] : argv.slice(split + 1) };
}

/**
 * Deletes everything under `dir` that can be deleted; returns the paths (relative to `dir`) that could not be, such as
 * files another process holds open. Never throws.
 */
export function clearTree(dir, { rm = rmSync } = {}) {
  const held = [];
  const walk = rel => {
    let entries;
    try { entries = readdirSync(join(dir, rel), { withFileTypes: true }); } catch { return; }
    for (const entry of entries) {
      const child = rel ? join(rel, entry.name) : entry.name;
      if (entry.isDirectory()) {
        walk(child);
        try { rm(join(dir, child), { recursive: true, force: true }); } catch { /* holds a held file */ }
      } else {
        try { rm(join(dir, child), { force: true }); } catch { held.push(child); }
      }
    }
  };
  walk('');
  return held;
}

const git = (cwd, args, options = {}) => execFileSync('git', ['-C', cwd, ...args], { windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 28, stdio: ['pipe', 'pipe', 'pipe'], ...options }).trim();

/** Commits the lane's working tree to refs/unity-run/<job> without touching HEAD, the index or a branch. */
function snapshot(root, job) {
  const head = git(root, ['rev-parse', 'HEAD']);
  const index = join(tmpdir(), `unity-run-index-${process.pid}-${randomUUID().slice(0, 8)}`);
  const env = { ...process.env, GIT_INDEX_FILE: index };
  try {
    git(root, ['read-tree', 'HEAD'], { env });
    git(root, ['add', '-u'], { env });
    const untracked = git(root, ['ls-files', '--others', '--exclude-standard', '-z'], { env }).split('\0').filter(Boolean).filter(rel => {
      if (/(^|\/)(\.env[^/]*|.*secret.*|.*credential.*|.*\.pem|.*\.key|.*\.local\.[^/]*|.*\.log)$/i.test(rel)) return false;
      try { return statSync(join(root, rel)).size <= 20 * 1024 * 1024; } catch { return false; }
    });
    if (untracked.length) git(root, ['add', '--pathspec-from-file=-', '--pathspec-file-nul'], { env, input: untracked.join('\0') });
    const tree = git(root, ['write-tree'], { env });
    const dirty = tree !== git(root, ['rev-parse', 'HEAD^{tree}']);
    const sha = dirty ? git(root, ['commit-tree', tree, '-p', head, '-m', `unity-run snapshot ${job} of ${head.slice(0, 10)}`]) : head;
    const ref = `refs/unity-run/${job}`;
    git(root, ['update-ref', ref, sha]);
    return { ref, sha, head, dirty };
  } finally { rmSync(index, { force: true }); }
}

function unityExe(root) {
  if (process.env.UNITY_EDITOR) return process.env.UNITY_EDITOR;
  let version = UNITY_VERSION_FALLBACK;
  try { version = /m_EditorVersion:\s*(\S+)/.exec(readFileSync(join(root, 'ProjectSettings', 'ProjectVersion.txt'), 'utf8'))[1]; } catch { /* fallback */ }
  return process.platform === 'win32' ? `C:/Program Files/Unity/Hub/Editor/${version}/Editor/Unity.exe` : `${process.env.HOME}/Unity/Hub/Editor/${version}/Editor/Unity`;
}

function dirBytes(dir) {
  let total = 0;
  const walk = d => {
    let entries = [];
    try { entries = readdirSync(d, { withFileTypes: true }); } catch { return; }
    for (const e of entries) {
      const p = join(d, e.name);
      if (e.isDirectory()) walk(p);
      else { try { total += statSync(p).size; } catch { /* gone */ } }
    }
  };
  walk(dir);
  return total;
}

/**
 * Zips the shippable player in `buildDir` (IL2CPP's *_BackUpThisFolder_ButDontShipItWithYourGame, about 1 GB of
 * generated C++, and *_DoNotShip stay out). Uses Windows' own bsdtar: Git Bash puts GNU tar first on PATH, and GNU tar
 * neither writes zips nor takes `C:` paths. Returns spawnSync's result plus `playerBytes`.
 */
export function zipPlayer(buildDir, zip) {
  const tarExe = process.platform === 'win32' ? join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'tar.exe') : 'tar';
  const shipped = readdirSync(buildDir).filter(name => !/_DoNotShip$|_ButDontShipItWithYourGame$/.test(name));
  const playerBytes = shipped.reduce((sum, name) => {
    const path = join(buildDir, name);
    return sum + (statSync(path).isDirectory() ? dirBytes(path) : statSync(path).size);
  }, 0);
  const result = spawnSync(tarExe, ['-a', '-c', '-f', zip, '-C', buildDir, ...shipped], { stdio: 'inherit', windowsHide: true });
  return { ...result, playerBytes };
}

/** Stops the pid we started and its children, nothing else. */
function killTree(pid) {
  if (!pid) return;
  if (process.platform === 'win32') spawnSync('taskkill', ['/pid', String(pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true, timeout: 20_000 });
  else { try { process.kill(-pid, 'SIGKILL'); } catch { try { process.kill(pid, 'SIGKILL'); } catch { /* gone */ } } }
}

/**
 * A `dotnet test` job: the snapshot in a throwaway checkout (no slot, no editor), TRX results copied home, the checkout
 * deleted. Returns dotnet's exit code (3 when the checkout failed).
 */
async function dotnetJob({ job, id, root, slotsRoot, snap, record, writeRecord, timeoutMin }) {
  const requested = Date.now();
  const dir = join(slotsRoot, 'dotnet', id);
  let code = 3;
  let child = null;
  const onSignal = signal => { say(`${signal}: stopping dotnet pid ${child?.pid ?? '-'}`); killTree(child?.pid); };
  const signals = ['SIGINT', 'SIGTERM', 'SIGHUP', ...(process.platform === 'win32' ? ['SIGBREAK'] : [])];
  for (const signal of signals) process.on(signal, onSignal);
  try {
    mkdirSync(dir, { recursive: true });
    git(dir, ['init', '--quiet']);
    git(dir, ['fetch', '--quiet', '--no-tags', root, snap.ref]);
    if (git(dir, ['rev-parse', 'FETCH_HEAD']) !== snap.sha) throw new Error('fetched the wrong commit');
    git(dir, ['checkout', '--quiet', '--force', '--detach', snap.sha]);
    record.locked = syncLocked(root, dir);
    const out = join(dir, 'test-results', 'unity-run', id);
    mkdirSync(out, { recursive: true });
    const args = [...job.dotnet, '--nologo', '--logger', 'trx;LogFileName=results.trx', '--results-directory', out];
    record.dotnet = ['dotnet', ...args.map(arg => arg.split(dir).join('<checkout>'))].join(' ');
    say(`running dotnet ${job.dotnet.join(' ')}`);
    const started = Date.now();
    child = spawn('dotnet', args, { cwd: dir, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true, detached: process.platform !== 'win32' });
    record.dotnetPid = child.pid;
    writeRecord();
    const lines = [];
    const keep = chunk => { for (const line of String(chunk).split(/\r?\n/)) if (line.trim()) lines.push(line); if (lines.length > 400) lines.splice(0, lines.length - 400); };
    child.stdout.on('data', keep);
    child.stderr.on('data', keep);
    const timer = setTimeout(() => { say(`timeout after ${timeoutMin} min; stopping dotnet pid ${child.pid}`); record.timedOut = true; killTree(child.pid); }, timeoutMin * 60_000);
    code = await new Promise(done => {
      child.on('error', error => { say(`cannot start dotnet: ${error.message}`); done(127); });
      child.on('close', (status, signal) => done(status ?? (signal ? 1 : 0)));
    });
    clearTimeout(timer);
    record.exitCode = code;
    record.dotnetS = Math.round((Date.now() - started) / 100) / 10;
    const summary = lines.filter(line => /Passed!|Failed!|error|Total tests|Failed /.test(line)).slice(-15);
    record.summary = summary.map(line => line.split(dir).join('<checkout>').trim());
    writeFileSync(join(out, 'dotnet.log'), `${lines.join('\n').split(dir).join('<checkout>')}\n`);
    if (summary.length) console.error(summary.map(line => `  | ${line.trim()}`).join('\n'));
    cpSync(join(dir, 'test-results'), join(root, 'test-results'), { recursive: true });
  } catch (error) {
    say(`failed: ${error.message.split('\n')[0]}`);
    record.error = error.message;
    code = code || 3;
  } finally {
    for (const signal of signals) process.off(signal, onSignal);
    try { git(root, ['update-ref', '-d', snap.ref]); } catch { /* gone */ }
    rmSync(dir, { recursive: true, force: true, maxRetries: 5 });
    record.totalS = Math.round((Date.now() - requested) / 100) / 10;
    writeRecord();
  }
  say(`job ${id} exit ${code}: dotnet ${record.dotnetS ?? '-'} s; record test-results/unity-run/${id}.json`);
  return code;
}

/** The machine's slot count: `slots` in <slots root>/slots.json, else 3 (owner decision 2026-12-10). */
export function machineSlots(slotsRoot) {
  const n = Number(readJson(join(slotsRoot, 'slots.json'))?.slots);
  return Number.isInteger(n) && n >= 1 ? Math.min(3, n) : 3;
}

const WARM = dir => existsSync(join(dir, 'Library', 'ArtifactDB'));
const SEED_SKIP = ['Temp', 'Logs', 'Builds', 'test-results'];

/** robocopy /MIR `from` to `to` (skipping SEED_SKIP); returns its exit code (0-7 = success, 8+ = failure). */
function robocopyMirror(from, to) {
  const exe = join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'robocopy.exe');
  const args = [from, to, '/MIR', '/XD', ...SEED_SKIP.map(name => join(from, name)), '/R:1', '/W:1', '/MT:8', '/NFL', '/NDL', '/NJH', '/NP'];
  return spawnSync(exe, args, { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true, encoding: 'utf8', maxBuffer: 1 << 26 }).status ?? 16;
}

/**
 * Seeds slot `target` warm from a warm slot nobody holds (both locks held for the copy). Returns { code, record }:
 * 0 seeded (or already warm), 2 refused (target held, no free warm donor, a job waiting, free-space guard), 3 copy failed.
 */
export function seedSlot({ slotsRoot, target, from = null, minFree = 50, simulatedFree = null, copy = robocopyMirror, pid = process.pid, isAlive = alive }) {
  const slots = Math.max(3, target);
  const sem = new SlotSemaphore({ lockDir: join(slotsRoot, '.locks'), slots, pid, isAlive });
  const targetDir = join(slotsRoot, `s${target}`);
  const record = { target: `s${target}`, freeGbBefore: Math.round(freeGb(slotsRoot, simulatedFree) * 10) / 10 };
  if (!sem.tryHold(target, `seed-s${target}`)) return { code: 2, record: { ...record, refused: `s${target} is held or a job is waiting` } };
  let donor = null;
  try {
    if (WARM(targetDir)) return { code: 0, record: { ...record, alreadyWarm: true } };
    const candidates = (from ? [Number(from)] : Array.from({ length: slots }, (_, i) => i + 1))
      .filter(i => i !== target && WARM(join(slotsRoot, `s${i}`)))
      .sort((a, b) => statSync(join(slotsRoot, `s${b}`, 'Library', 'ArtifactDB')).mtimeMs - statSync(join(slotsRoot, `s${a}`, 'Library', 'ArtifactDB')).mtimeMs);
    record.candidates = candidates.map(i => `s${i}`);
    donor = candidates.find(i => sem.tryHold(i, `seed-s${target}-from-s${i}`)) ?? null;
    if (!donor) return { code: 2, record: { ...record, refused: candidates.length ? 'every warm slot is held (or a job is waiting)' : 'no warm slot to copy' } };
    const donorDir = join(slotsRoot, `s${donor}`);
    const bytes = dirBytes(donorDir) - SEED_SKIP.reduce((sum, name) => sum + dirBytes(join(donorDir, name)), 0);
    Object.assign(record, { donor: `s${donor}`, donorSha: (() => { try { return git(donorDir, ['rev-parse', 'HEAD']).slice(0, 10); } catch { return null; } })(), bytes });
    const after = freeGb(slotsRoot, simulatedFree) - bytes / 1024 ** 3;
    if (!(after >= minFree)) return { code: 2, record: { ...record, refused: `the copy would leave ${after.toFixed(1)} GB free, under the ${minFree} GB guard` } };
    const started = Date.now();
    const status = copy(donorDir, targetDir);
    record.copyS = Math.round((Date.now() - started) / 100) / 10;
    record.robocopyExit = status;
    if (status >= 8) return { code: 3, record: { ...record, refused: `robocopy exit ${status}` } };
    record.warm = WARM(targetDir);
    record.freeGbAfter = Math.round(freeGb(slotsRoot, simulatedFree === null ? null : simulatedFree - bytes / 1024 ** 3) * 10) / 10;
    return { code: record.warm ? 0 : 3, record };
  } finally {
    if (donor) sem.release(donor);
    sem.release(target);
  }
}

const busyProject = message => Object.assign(new Error(message), { code: 'PROJECT_BUSY' });
const unc = path => /^(?:\\\\|\/\/)/.test(path);
const nativePath = path => {
  let native = realpathSync.native(resolve(path));
  if (native.startsWith('\\\\?\\') && /^[A-Za-z]:[\\/]/.test(native.slice(4))) native = native.slice(4);
  if (unc(native)) throw new Error('UNC paths are refused, including resolved directory links');
  return native;
};
const sameNativePath = (a, b) => {
  const normalize = path => process.platform === 'win32' ? nativePath(path).toLowerCase() : nativePath(path);
  return normalize(a) === normalize(b);
};

/** Native Windows paths AND filesystem identities cover 8.3, subst and local directory links. */
function outsideSlots(path, slotsRoot) {
  const dir = nativePath(path), slots = nativePath(slotsRoot);
  const key = path => { const s = statSync(path, { bigint: true }); return `${s.dev}:${s.ino}`; };
  const forbidden = [slots, ...[1, 2, 3].map(n => join(slots, `s${n}`)).filter(existsSync)].map(key);
  let parent = dir;
  for (;;) {
    if (forbidden.includes(key(parent))) throw new Error('--project and its linked folders must be outside the shared slots root');
    const next = dirname(parent); if (next === parent) break; parent = next;
  }
  const normalize = p => process.platform === 'win32' ? p.toLowerCase() : p;
  const rel = relative(normalize(slots), normalize(dir));
  if (!rel || (!rel.startsWith(`..${process.platform === 'win32' ? '\\' : '/'}`) && rel !== '..' && !isAbsolute(rel)))
    throw new Error('--project must be outside the shared slots root');
  return dir;
}

export function externalProjectPath(project, slotsRoot) {
  if (typeof project !== 'string' || !project.trim()) throw new Error('--project needs a Unity project directory');
  if (unc(project) || unc(slotsRoot)) throw new Error('--project and --slots-root must use local paths; UNC paths are refused');
  const dir = outsideSlots(project, slotsRoot);
  for (const child of ['Library', 'Assets', 'Packages', 'ProjectSettings', 'UserSettings', 'Logs', 'Temp', 'Builds', 'test-results'])
    if (existsSync(join(dir, child))) outsideSlots(join(dir, child), slotsRoot);
  for (const file of ['Assets', 'Packages/manifest.json', 'ProjectSettings/ProjectVersion.txt']) {
    if (!existsSync(join(dir, file))) throw new Error(`--project is missing ${file}`);
  }
  if (existsSync(join(dir, 'Temp', 'UnityLockfile'))) throw busyProject('--project already has a Unity editor lock');
  return dir;
}

/** A normal FIFO slot lease for an external project; never opens or changes s1..sN. */
export async function withExternalProjectSlot({ project, slotsRoot, slots, id, prefer = null, onWait = null, removeLock = unlinkSync }, run) {
  const dir = externalProjectPath(project, slotsRoot);
  const sem = new SlotSemaphore({ lockDir: join(slotsRoot, '.locks'), slots });
  const slot = await sem.acquire(id, { prefer, onWait });
  const token = randomUUID(), lock = join(dir, '.unity-run-external.lock');
  let owned = false;
  try {
    externalProjectPath(dir, slotsRoot);
    // Two different slots must not run the same external project concurrently.
    if (existsSync(lock)) {
      const owner = readJson(lock);
      const state = Number.isInteger(owner?.pid) && owner.pid > 0 && !alive(owner.pid) ? 'stale' : 'active or malformed';
      throw busyProject(`--project already has an external job lock (${state}); inspect it before removing it`);
    }
    writeFileSync(lock, JSON.stringify({ pid: process.pid, token, job: id }), { flag: 'wx' });
    owned = true;
    // The project may have become busy while this caller waited in the slot queue.
    if (existsSync(join(dir, 'Temp', 'UnityLockfile'))) throw busyProject('--project already has a Unity editor lock');
    return await run({ slot, project: dir, sem });
  } finally {
    try { if (owned && readJson(lock)?.token === token) removeLock(lock); }
    catch (error) { throw new Error(`external project lock cleanup failed: ${error.message}`); }
    finally { sem.release(slot); }
  }
}

export async function externalUnityRun({ project, root, slotsRoot, slots, job, id, lane, exe, options, free }, dependencies = {}) {
  const signalBus = dependencies.signalBus ?? process;
  const record = { job: id, lane, mode: 'external-project', project, launcher: LAUNCHER_VERSION,
    command: [...job.unity, ...(job.methodArgs.length ? ['--', ...job.methodArgs] : [])], freeGb: Math.round(free) };
  const home = join(root, 'test-results', 'unity-run');
  const writeRecord = () => { mkdirSync(home, { recursive: true }); writeFileSync(join(home, `${id}.json`), JSON.stringify(record, null, 2)); };
  const requested = Date.now();
  let code = 3;
  try {
    code = await withExternalProjectSlot({ project, slotsRoot, slots, id,
      prefer: options['prefer-slot'] === undefined ? null : Number(options['prefer-slot']),
      removeLock: dependencies.removeProjectLock ?? unlinkSync,
      onWait: () => say(`waiting for one of ${slots} Unity slots (FIFO; external project)`) }, async ({ slot, project: dir, sem }) => {
      record.slot = `s${slot}`; record.waitedS = Math.round((Date.now() - requested) / 1000);
      record.warmLibrary = existsSync(join(dir, 'Library', 'ArtifactDB'));
      const out = join(dir, 'test-results', 'unity-run', id);
      // Reusing a job id must not copy stale logs/XML. Refuse linked output directories.
      if (existsSync(out)) {
        const expected = join(nativePath(dirname(out)), id);
        const actual = nativePath(out);
        if ((process.platform === 'win32' ? actual.toLowerCase() !== expected.toLowerCase() : actual !== expected)
          || !resolve(out).startsWith(resolve(dir) + (process.platform === 'win32' ? '\\' : '/'))) throw new Error('linked or escaping external job output directory');
        rmSync(out, { recursive: true, force: true });
      }
      mkdirSync(out, { recursive: true });
      const homeOut = join(home, id);
      if (existsSync(homeOut) && !sameNativePath(out, homeOut)) {
        const expected = join(nativePath(home), id), actual = nativePath(homeOut);
        if ((process.platform === 'win32' ? actual.toLowerCase() !== expected.toLowerCase() : actual !== expected)
          || !resolve(homeOut).startsWith(resolve(home) + (process.platform === 'win32' ? '\\' : '/'))) throw new Error('linked or escaping home job output directory');
        rmSync(homeOut, { recursive: true, force: true });
      }
      const unityLock = join(dir, 'Temp', 'UnityLockfile');
      let lockAbsentAtStart = false;
      const outputIssue = (stage, error) => {
        (record.outputErrors ??= []).push({ stage, error: error.message });
        say(`external project ${stage} failed (editor exit preserved): ${error.message}`);
      };
      const args = ['-batchmode', '-nographics', '-projectPath', dir, '-logFile', join(out, 'editor.log'),
        '-upmLogFile', join(out, 'upm.log'), ...job.unity];
      if (job.kind === 'tests') args.push('-testResults', join(out, 'results.xml')); else args.push('-quit');
      if (job.methodArgs.length) args.push('--', ...job.methodArgs);
      const pidFile = join(tmpdir(), `unity-run-${id}.pid`);
      let child = null;
      const signals = ['SIGINT', 'SIGTERM', 'SIGHUP', ...(process.platform === 'win32' ? ['SIGBREAK'] : [])];
      const stop = signal => { record.signal = signal; killTree(child?.pid); };
      const handlers = new Map(signals.map(signal => [signal, () => stop(signal)]));
      for (const [signal, handler] of handlers) signalBus.on(signal, handler);
      const started = Date.now();
      let editorCode = 3;
      try {
        const [file, fileArgs, env, where] = (dependencies.editorLaunch ?? editorLaunch)(exe, args, { pidFile });
        await (dependencies.stagger ?? (() => sem.stagger()))();
        if (record.signal) throw new Error(`cancelled before editor start (${record.signal})`);
        if (existsSync(unityLock)) throw busyProject('--project acquired a Unity editor lock while waiting to launch');
        lockAbsentAtStart = true;
        say(`slot s${slot} leased; external project ${dir} (${where}); s${slot} checkout untouched`);
        child = spawn(file, fileArgs, { cwd: dir, stdio: 'ignore', windowsHide: true,
          detached: process.platform !== 'win32', env: { ...process.env, ...env } });
        record.launcherPid = child.pid; record.desktop = where;
        if (where !== 'private desktop') record.unityPid = child.pid;
        dependencies.onStarted?.(child.pid);
        writeFileSync(join(sem.slotDir(slot), 'owner.json'), JSON.stringify({ pid: process.pid, unityPid: child.pid, job: id, time: Date.now() }));
        writeRecord();
        const timeoutMin = Number(options['timeout-min'] ?? defaultTimeoutMin(job, { warm: record.warmLibrary }));
        const timer = setTimeout(() => { record.timedOut = true; killTree(child?.pid); }, timeoutMin * 60_000);
        try {
          editorCode = await new Promise(done => {
            child.once('error', error => { record.error = error.message; done(127); });
            child.once('exit', (status, signal) => done(status ?? (signal ? 1 : 0)));
          });
          record.editorExitCode = editorCode;
          return record.timedOut ? 124 : record.signal ? 130 : editorCode;
        } finally { clearTimeout(timer); }
      } finally {
        record.editorS = Math.round((Date.now() - started) / 100) / 10;
        try { record.unityPid = Number(readFileSync(pidFile, 'utf8')); } catch { /* never started */ }
        rmSync(pidFile, { force: true });
        for (const [signal, handler] of handlers) signalBus.off(signal, handler);
        if (lockAbsentAtStart && record.unityPid > 0 && !alive(record.unityPid) && existsSync(unityLock)) {
          try { (dependencies.removeUnityLock ?? unlinkSync)(unityLock); record.removedOwnUnityLock = true; }
          catch (error) { outputIssue('UnityLockfile cleanup', error); }
        }
        // Copy only THIS job's output, not stale output from the external project.
        try {
          mkdirSync(join(home, id), { recursive: true });
          if (!sameNativePath(out, join(home, id))) (dependencies.copyOutput ?? cpSync)(out, join(home, id), { recursive: true });
        } catch (error) {
          outputIssue('output copy', error);
          // A failed bulk copy should not prevent the individual diagnostic logs reaching home.
          for (const name of ['editor.log', 'upm.log', 'results.xml']) try {
            if (existsSync(join(out, name))) cpSync(join(out, name), join(home, id, name));
          } catch (fallbackError) { outputIssue('diagnostic copy', fallbackError); }
        }
        const outArg = job.methodArgs.indexOf('--out');
        const buildRel = outArg >= 0 ? job.methodArgs[outArg + 1] : job.methodArgs.find(a => a.startsWith('--out='))?.slice(6);
        if (editorCode === 0 && !record.timedOut && !record.signal && buildRel && /^Builds\//.test(buildRel) && existsSync(join(dir, buildRel))) {
          try {
            const zipDir = join(root, 'Builds'); mkdirSync(zipDir, { recursive: true });
            const zip = join(zipDir, `${basename(buildRel)}-${id}.zip`);
            const result = (dependencies.zipPlayer ?? zipPlayer)(join(dir, buildRel), zip);
            if (result.status !== 0) throw new Error(`could not zip external build (tar exit ${result.status})`);
            record.build = { dir: buildRel, zip, name: basename(zip), zipBytes: statSync(zip).size, playerBytes: result.playerBytes };
          } catch (error) { outputIssue('build zip', error); }
        }
      }
    });
  } catch (error) {
    code = error.code === 'PROJECT_BUSY' ? 2 : record.timedOut ? 124 : record.signal ? 130 : record.editorExitCode ?? 3;
    record.error = error.message; say(`external project failed: ${error.message}`);
  }
  finally { record.exitCode = code; record.totalS = Math.round((Date.now() - requested) / 100) / 10; writeRecord(); }
  say(`job ${id} exit ${code}; record test-results/unity-run/${id}.json`);
  return code;
}

export async function unityRun(command, { root, options = {} }) {
  let job;
  try { job = leaveOutFull(normalizeUnityArgs(command), options.full || options.project !== undefined); }
  catch (error) { say(`refused: ${error.message}`); return 2; }
  const slotsRoot = resolve(options['slots-root'] ?? process.env.UNITY_SLOTS_ROOT ?? (process.platform === 'win32' ? 'C:/UnitySlots' : join(process.env.HOME, 'UnitySlots')));
  if (options.project !== undefined && (unc(String(options.project)) || unc(slotsRoot))) {
    say('refused: --project and --slots-root must use local paths; UNC paths are refused'); return 2;
  }
  const slots = Math.min(3, Math.max(1, Number(options.slots ?? process.env.UNITY_RUN_SLOTS ?? machineSlots(slotsRoot))));
  const minFree = Number(options['min-free-gb'] ?? process.env.UNITY_RUN_MIN_FREE_GB ?? 50);
  mkdirSync(slotsRoot, { recursive: true });
  const free = freeGb(slotsRoot, options['simulate-free-gb']);
  if (!(free >= minFree)) {
    say(`refused: ${free.toFixed(1)} GB free at ${slotsRoot}, under the ${minFree} GB guard${options['simulate-free-gb'] ? ' (simulated)' : ''}`);
    return 2;
  }
  let external = null;
  try {
    if (options.project !== undefined) {
      if (job.kind === 'dotnet') throw new Error('--project applies to editor jobs, not dotnet');
      external = externalProjectPath(options.project, slotsRoot);
      if (!(freeGb(external, options['simulate-free-gb']) >= minFree)) throw new Error('--project volume is under the free-space guard');
    }
  } catch (error) { say(`refused: ${error.message}`); return 2; }
  const exe = unityExe(external ?? root);
  if (job.kind !== 'dotnet' && !existsSync(exe)) { say(`refused: no Unity editor at ${exe} (set UNITY_EDITOR)`); return 2; }
  if (job.kind !== 'dotnet') {
    try { editorLaunch(exe, []); } catch (error) { say(`refused: ${error.message}`); return 2; }
    // A stale unity-run (this one, or the lane checkout it snapshots) must not start an editor: origin/main is fetched
    // when its last fetch is older than 5 min, and its marker compared (tools/launcher-version.mjs).
    const stale = checkLauncher({ here: HERE, root, fetch: !options['dry-run'] });
    if (stale) { say(stale); return 2; }
    if (!external) try { ensureSlotGuard(slotsRoot, { slots }); } catch (error) { say(`warning: slot guard not installed: ${error.message.split('\n')[0]}`); }
  }

  const lane = String(options.lane ?? (() => {
    try { return git(root, ['branch', '--show-current']) || basename(root); } catch { return basename(root); }
  })()).replace(/[^\w.-]+/g, '-').slice(0, 40) || 'lane';
  if (options.job !== undefined && !/^[a-z0-9]{6,32}$/.test(String(options.job))) { say(`refused: --job=${options.job} (6-32 of [a-z0-9])`); return 2; }
  const id = options.job ? String(options.job) : `u${Date.now().toString(36)}${randomUUID().slice(0, 4)}`;
  if (external) {
    if (options['dry-run']) { say(`dry run: lease a normal slot; run ${exe} ${job.unity.join(' ')} in ${external}; shared slot checkouts untouched`); return 0; }
    return externalUnityRun({ project: external, root, slotsRoot, slots, job, id, lane, exe, options, free });
  }
  const jobName = `${lane}-${id}`;
  const lockDir = join(slotsRoot, '.locks'); // machine-wide, never per lane (OPENCITY_LOCK_ROOT differs between lanes)
  const sem = new SlotSemaphore({ lockDir, slots });
  const record = { job: id, lane, root, launcher: LAUNCHER_VERSION, command, kind: job.kind, method: job.method ?? null, platform: job.platform ?? null, freeGb: Math.round(free) };
  const recordDir = join(root, 'test-results', 'unity-run');
  const writeRecord = () => { mkdirSync(recordDir, { recursive: true }); writeFileSync(join(recordDir, `${id}.json`), JSON.stringify(record, null, 2)); };

  let snap;
  try { snap = snapshot(root, id); }
  catch (error) { say(`snapshot failed: ${error.message.split('\n')[0]}`); return 3; }
  Object.assign(record, { sha: snap.sha, head: snap.head, dirty: snap.dirty });
  const what = job.kind === 'tests' ? `${job.platform} tests` : job.kind === 'dotnet' ? `dotnet test ${job.project}` : job.method;
  say(`job ${id}: ${what} at ${snap.sha.slice(0, 10)}${snap.dirty ? ' (snapshot of uncommitted work)' : ''}`);

  const passed = new PassLedger(join(slotsRoot, '.passed'));
  const covers = coveredBy(job);
  const source = covers ? sourceHash(root, snap.sha) : null;
  const keyOf = argv => gateKey({ source, platform: job.platform ?? 'build', argv });
  if (covers && !options.again && !options.job) {
    const pass = covers.map(argv => passed.find(keyOf(argv))).find(Boolean);
    if (pass) {
      const own = pass.build ? join(root, 'Builds', pass.build.name) : null;
      say(`already passed on these files: job ${pass.job} (lane ${pass.lane}, ${new Date(pass.time).toISOString().slice(0, 16)}, ${pass.editorS} s)${own ? `; build ${own}` : `; ${pass.command.join(' ')}`}. Nothing started; --again runs it anyway`);
      if (!options['dry-run']) {
        if (own && !existsSync(own)) { mkdirSync(dirname(own), { recursive: true }); cpSync(pass.build.zip, own); }
        Object.assign(record, { exitCode: 0, editorS: 0, totalS: 0, passedBy: pass.job, ...(own ? { build: { ...pass.build, zip: own } } : {}) });
        writeRecord();
      }
      git(root, ['update-ref', '-d', snap.ref]);
      return 0;
    }
  }

  const failure = job.kind === 'tests' && !options.again && !options.job ? passed.failure(keyOf(covers[0])) : null;
  const next = afterFailure(job, failure);
  if (next?.refuse) {
    say(`refused: ${next.refuse}`);
    git(root, ['update-ref', '-d', snap.ref]);
    return 2;
  }
  if (next) {
    job = next.rerun;
    say(`the one flake rerun after job ${failure.job}: only the ${failure.failed.length} failed test(s)`);
  }

  if (options['dry-run']) {
    say(job.kind === 'dotnet' ? `dry run: would run dotnet ${job.dotnet.join(' ')} in a checkout under ${join(slotsRoot, 'dotnet')}`
      : `dry run: would run ${exe} ${job.unity.join(' ')}${job.methodArgs.length ? ` -- ${job.methodArgs.join(' ')}` : ''} in a slot under ${slotsRoot}`);
    git(root, ['update-ref', '-d', snap.ref]);
    return 0;
  }
  if (job.kind === 'dotnet') return dotnetJob({ job, id, root, slotsRoot, snap, record, writeRecord, timeoutMin: Number(options['timeout-min'] ?? 20) });

  const requested = Date.now();
  // The slot this checkout ran in last, when it is free: its files are nearly these, so little is imported again.
  const lastFile = n => join(lockDir, `last-s${n}.json`);
  const mine = Array.from({ length: slots }, (_, i) => i + 1).filter(n => readJson(lastFile(n))?.root === root).sort((a, b) => readJson(lastFile(b)).time - readJson(lastFile(a)).time)[0] ?? null;
  const prefer = options['prefer-slot'] === undefined ? mine : Number(options['prefer-slot']);
  const slot = await sem.acquire(id, { prefer, onWait: () => say(`waiting for one of ${slots} Unity slots (FIFO)`) });
  const slotDir = join(slotsRoot, `s${slot}`);
  let child = null;
  let code = 3;
  const onSignal = signal => { say(`${signal}: stopping Unity pid ${child?.pid ?? '-'}`); killTree(child?.pid); };
  const signals = ['SIGINT', 'SIGTERM', 'SIGHUP', ...(process.platform === 'win32' ? ['SIGBREAK'] : [])];
  for (const signal of signals) process.on(signal, onSignal);
  try {
    record.slot = `s${slot}`;
    record.waitedS = Math.round((Date.now() - requested) / 1000);
    say(`slot s${slot} (${slotDir})`);
    writeFileSync(lastFile(slot), JSON.stringify({ root, lane, time: Date.now() }));
    // 3. The slot checkout.
    const prepStart = Date.now();
    if (!existsSync(join(slotDir, '.git'))) {
      mkdirSync(slotDir, { recursive: true });
      git(slotsRoot, ['init', '--quiet', slotDir]);
    }
    // The slot this job holds always has the guard before its checkout (nobody else writes its config now).
    ensureSlotGuard(slotsRoot, { slots, only: slot });
    git(slotDir, ['fetch', '--quiet', '--no-tags', root, `${snap.ref}`]);
    const fetched = git(slotDir, ['rev-parse', 'FETCH_HEAD']);
    if (fetched !== snap.sha) throw new Error(`fetched ${fetched}, expected ${snap.sha}`);
    git(slotDir, ['checkout', '--quiet', '--force', '--detach', snap.sha]);
    // test-results/ is cleared apart from git clean: a process an earlier editor started (Unity.Licensing.Client, which
    // every editor on this PC shares and which outlives the editor) can hold that job's editor.log open, and one held file
    // made git clean fail the whole slot (u0hlbuild2, 2026-12-10). Held files stay and are never copied back.
    git(slotDir, ['clean', '-ffdxq', '-e', 'test-results', ...KEEP.flatMap(path => ['-e', path])]);
    const held = clearTree(join(slotDir, 'test-results'));
    if (held.length) say(`test-results: ${held.length} file(s) held open by another process stay in the slot (${held.slice(0, 3).join(', ')})`);
    // Locked content (kits.lock.json, opencity.lock.json) is gitignored, so the snapshot lacks it: copy the lane's verified files.
    record.locked = syncLocked(root, slotDir);
    if (record.locked.copied || record.locked.pruned) say(`locked content: ${record.locked.copied} copied, ${record.locked.pruned} stale removed, ${record.locked.kept} kept`);
    record.warmLibrary = existsSync(join(slotDir, 'Library', 'ArtifactDB'));
    record.prepS = Math.round((Date.now() - prepStart) / 100) / 10;
    // 4. Unity.
    const out = join(slotDir, 'test-results', 'unity-run', id);
    mkdirSync(out, { recursive: true });
    const logFile = join(out, 'editor.log');
    // -upmLogFile: each job keeps its own Package Manager log (the shared %LOCALAPPDATA%/Unity/Editor/upm.log is rewritten
    // by every editor start, so a failed connection could not be looked at afterwards).
    const args = ['-batchmode', '-nographics', '-projectPath', slotDir, '-logFile', logFile, '-upmLogFile', join(out, 'upm.log'), ...job.unity];
    if (job.kind === 'tests') args.push('-testResults', join(out, 'results.xml'));
    else args.push('-quit');
    if (job.methodArgs.length) args.push('--', ...job.methodArgs);
    const pidFile = join(tmpdir(), `unity-run-${id}.pid`);
    const upmRetries = Math.max(0, Number(options['upm-retries'] ?? process.env.UNITY_RUN_UPM_RETRIES ?? 1));
    const cpusBefore = cpus();
    let started = Date.now();
    let readyAt = null;
    for (let attempt = 1; ; attempt += 1) {
      rmSync(pidFile, { force: true });
      const [file, fileArgs, launchEnv, where] = editorLaunch(exe, args, { pidFile });
      await sem.stagger();
      say(`${record.warmLibrary ? 'warm' : 'COLD'} Library; starting Unity (${where})${attempt > 1 ? `, attempt ${attempt}` : ''}`);
      started = Date.now();
      // stdio stays 'ignore': a pipe would be inherited by the licensing client the editor may start, which outlives it.
      child = spawn(file, fileArgs, { cwd: slotDir, stdio: 'ignore', windowsHide: true, detached: process.platform !== 'win32', env: { ...process.env, ...launchEnv } });
      record.desktop = where;
      record.unityPid = child.pid;
      if (where === 'private desktop') record.launcherPid = child.pid;
      writeFileSync(join(sem.slotDir(slot), 'owner.json'), JSON.stringify({ pid: process.pid, unityPid: child.pid, job: id, time: Date.now() }));
      writeRecord();
      const timeoutMs = Number(options['timeout-min'] ?? defaultTimeoutMin(job, { warm: record.warmLibrary })) * 60_000;
      const timer = setTimeout(() => { say(`timeout after ${timeoutMs / 60_000} min; stopping Unity pid ${child.pid}`); record.timedOut = true; killTree(child.pid); }, timeoutMs);
      // Readiness: the first "[ci] start" (a Ci method began) or test-run line in the editor log.
      readyAt = null;
      const watch = setInterval(() => {
        if (record.launcherPid && record.unityPid === record.launcherPid) {
          try { const pid = Number(readFileSync(pidFile, 'utf8')); if (pid > 0) record.unityPid = pid; } catch { /* not started yet */ }
        }
        if (readyAt) return;
        try {
          const text = readFileSync(logFile, 'utf8');
          if (/\[ci\] start|Test run started|Executing IPrebuildSetup|RunStarted|Running tests/i.test(text)) readyAt = Date.now();
        } catch { /* not yet */ }
      }, 1000);
      code = await new Promise(done => {
        child.on('error', error => { say(`cannot start Unity: ${error.message}`); done(127); });
        child.on('exit', (status, signal) => done(status ?? (signal ? 1 : 0)));
      });
      clearTimeout(timer);
      clearInterval(watch);
      if (record.launcherPid && record.unityPid === record.launcherPid) {
        try { record.unityPid = Number(readFileSync(pidFile, 'utf8')) || record.unityPid; } catch { /* never started */ }
      }
      rmSync(pidFile, { force: true });
      // The editor gave up on the Package Manager before anything ran ("Could not connect to IPC stream ... after 30.0
      // seconds", exit 1): nothing in the slot changed, so start it again once (UNITY_RUN_UPM_RETRIES, default 1).
      let logText = '';
      try { logText = readFileSync(logFile, 'utf8'); } catch { /* no log */ }
      const upm = upmConnection(logText);
      record.upmConnectS = upm.seconds;
      if (code !== 0 && upm.failed && !record.timedOut && attempt <= upmRetries) {
        const kept = join(out, `editor-attempt${attempt}.log`);
        try { cpSync(logFile, kept); rmSync(logFile, { force: true }); } catch { /* keep going */ }
        try { cpSync(join(out, 'upm.log'), join(out, `upm-attempt${attempt}.log`)); } catch { /* none */ }
        (record.upmRetries ??= []).push({ attempt, exitCode: code, editorS: Math.round((Date.now() - started) / 100) / 10, log: basename(kept) });
        say(`the editor could not reach the Unity Package Manager (${upm.line}); starting it again (log kept as ${basename(kept)})`);
        writeRecord();
        continue;
      }
      break;
    }
    record.exitCode = code;
    record.busy = Math.round(busyShare(cpusBefore, cpus()) * 100) / 100;
    record.editorS = Math.round((Date.now() - started) / 100) / 10;
    record.readyS = readyAt ? Math.round((readyAt - started) / 100) / 10 : null;
    record.requestToReadyS = readyAt ? Math.round((readyAt - requested) / 100) / 10 : null;
    try {
      const text = readFileSync(logFile, 'utf8');
      const refresh = /Asset Pipeline Refresh \(id=[^)]*\): Total: ([\d.]+) seconds/.exec(text);
      if (refresh) record.firstRefreshS = Number(refresh[1]);
      const tail = text.split(/\r?\n/).filter(line => /\[ci\]|error CS|Build (Succeeded|Failed)|Test run|Exception/.test(line)).slice(-25);
      if (tail.length) console.error(tail.map(line => `  | ${line}`).join('\n'));
    } catch { /* no log */ }
    if (options['measure-library']) record.libraryBytes = dirBytes(join(slotDir, 'Library'));
    if (job.kind === 'tests' && existsSync(join(out, 'results.xml'))) {
      const tests = testTimes(readFileSync(join(out, 'results.xml'), 'utf8'));
      const failed = tests.filter(t => t.result === 'Failed').map(t => t.name);
      passed.record(id, { lane, sha: snap.sha, source, platform: job.platform, command, busy: record.busy, flakeRerunOf: failure?.job, tests: tests.map(t => [t.name, t.result, t.seconds]) });
      if (failed.length) {
        passed.add(keyOf(covers[0]), { job: id, lane, sha: snap.sha, failed, runs: (failure?.runs ?? 0) + 1 });
        for (const name of failed.slice(0, 20)) console.error(`  | failed: ${name}`);
      } else if (failure && code === 0) say(`flaky, no fault: passed on the rerun: ${failure.failed.join(', ')}. Report it once; do not run it again`);
    }
    if (job.kind === 'tests' && code === 0) {
      const { problem, slow } = judgeTests({ platform: job.platform, tests: testTimes(readFileSync(join(out, 'results.xml'), 'utf8')), busy: record.busy });
      if (slow.length) {
        say(`${slow.length} PlayMode test(s) over the ${TEST_BUDGET_S} s budget (processor ${Math.round(record.busy * 100)}% busy):`);
        for (const t of slow.slice(0, 20)) console.error(`  | ${t.seconds.toFixed(1)} s  ${t.name}`);
        record.overBudget = slow.map(t => ({ name: t.name, seconds: Math.round(t.seconds * 10) / 10 }));
      }
      if (problem) { say(`FAILED: ${problem}`); record.problem = problem; code = record.exitCode = 4; }
    }
    // 5. Results home.
    const slotResults = join(slotDir, 'test-results');
    const stale = new Set(held.map(rel => join(slotDir, 'test-results', rel)));
    if (existsSync(slotResults)) cpSync(slotResults, join(root, 'test-results'), { recursive: true, filter: src => !stale.has(src) });
    const outArg = job.methodArgs.indexOf('--out');
    const buildRel = outArg >= 0 ? job.methodArgs[outArg + 1] : job.methodArgs.find(a => a.startsWith('--out='))?.slice(6);
    if (code === 0 && buildRel && /^Builds\//.test(buildRel) && existsSync(join(slotDir, buildRel))) {
      const zipDir = join(root, 'Builds');
      mkdirSync(zipDir, { recursive: true });
      const zip = join(zipDir, `${basename(buildRel)}-${snap.sha.slice(0, 10)}.zip`);
      rmSync(zip, { force: true });
      const tar = zipPlayer(join(slotDir, buildRel), zip);
      if (tar.status === 0) {
        record.build = { dir: buildRel, folderBytes: dirBytes(join(slotDir, buildRel)), playerBytes: tar.playerBytes, zip, zipBytes: statSync(zip).size,
          name: basename(zip), report: readJson(join(slotDir, buildRel, 'build-record.json')) };
        say(`build ${buildRel}: player ${(tar.playerBytes / 1048576).toFixed(1)} MB (folder with the IL2CPP backup `
          + `${(record.build.folderBytes / 1048576).toFixed(1)} MB), zipped to ${zip} (${(record.build.zipBytes / 1048576).toFixed(1)} MB)`);
      } else say(`could not zip the build (tar exit ${tar.status})`);
    }
    if (code === 0 && covers && (job.kind === 'tests' || record.build)) {
      passed.add(keyOf(covers[0]), { job: id, lane, root, command, sha: snap.sha, editorS: record.editorS, build: record.build ?? null, needs: record.build?.zip ?? null });
    }
  } catch (error) {
    say(`failed: ${error.message.split('\n')[0]}`);
    record.error = error.message;
    code = code || 3;
  } finally {
    for (const signal of signals) process.off(signal, onSignal);
    sem.release(slot);
    try { git(root, ['update-ref', '-d', snap.ref]); } catch { /* gone */ }
    record.totalS = Math.round((Date.now() - requested) / 100) / 10;
    writeRecord();
  }
  say(`job ${id} exit ${code}: editor ${record.editorS ?? '-'} s (ready after ${record.readyS ?? '-'} s), ${record.warmLibrary ? 'warm' : 'cold'} slot s${slot}; record test-results/unity-run/${id}.json`);
  return code;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const { options, command } = parseArgs(process.argv.slice(2));
  if (options['seed-slot'] !== undefined) {
    const target = Number(options['seed-slot']);
    const slotsRoot = resolve(options['slots-root'] ?? process.env.UNITY_SLOTS_ROOT ?? (process.platform === 'win32' ? 'C:/UnitySlots' : join(process.env.HOME, 'UnitySlots')));
    if (process.platform !== 'win32' || !Number.isInteger(target) || target < 1 || target > 3 || (options.from !== undefined && !/^[1-3]$/.test(String(options.from)))) {
      say('refused: --seed-slot=<1..3> [--from=<1..3>] (Windows robocopy)');
      process.exitCode = 2;
    } else {
      const { code, record } = seedSlot({ slotsRoot, target, from: options.from ?? null, minFree: Number(options['min-free-gb'] ?? process.env.UNITY_RUN_MIN_FREE_GB ?? 50), simulatedFree: options['simulate-free-gb'] ?? null });
      say(`seed s${target}: ${record.refused ?? (record.alreadyWarm ? 'already warm' : `copied ${(record.bytes / 1024 ** 3).toFixed(2)} GB from ${record.donor} in ${record.copyS} s`)}`);
      console.log(JSON.stringify(record, null, 2));
      process.exitCode = code;
    }
  } else if (!command.length) {
    console.error('usage: node tools/unity-run.mjs [--project=<dir>] [--lane=x] [--slots=3] [--prefer-slot=n] [--min-free-gb=50] [--dry-run] -- -runTests -testPlatform EditMode | -executeMethod OpenCity.EditorTools.Ci.<Name> [-- args]\n'
      + '       node tools/unity-run.mjs --seed-slot=<n> [--from=<m>]   (seed a slot warm from an unlocked warm slot)');
    process.exitCode = 2;
  } else {
    let root = resolve(fileURLToPath(new URL('../', import.meta.url)));
    try { root = resolve(execFileSync('git', ['rev-parse', '--show-toplevel'], { windowsHide: true, encoding: 'utf8' }).trim()); } catch { /* not in git */ }
    process.exitCode = await unityRun(command, { root, options });
  }
}
