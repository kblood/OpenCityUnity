#!/usr/bin/env node
// play-smoke: the only way to start the play-session smoke (the player refuses one that did not come through here).
//
// The owner's rule (2026-12-22): the end-to-end smokes run once per game version, by the coordinator
// (tools/version-run.mjs). A lane that changed something the player sees may look at its own leg once, on HIGH.
//
//   node tools/play-smoke.mjs --legs=dealer            one leg (or a few of your own) of the newest build in Builds/
//   node tools/play-smoke.mjs --group=shops            the one group that holds your leg
//     [--build=Builds/win64-<sha10>.zip] [--lane=<name>] [--machine=<name>] [--out=test-results/smoke/<x>] [--dry-run]
//   node tools/play-smoke.mjs --counts                 looks and version runs per lane, minutes, refusals
//   node tools/play-smoke.mjs --list                   the groups and their legs
//
// Refused (exit 2, nothing started) unless --version-run is given: more than one group, a tier other than HIGH, and the
// same legs again on the same code (a fault you fixed is new code, a flake is an open issue). A job that never gave a
// result (the farm lost it) does not count. The ledger is machine-wide: ~/.opencity/play-smoke/ledger.jsonl.
import { execFileSync, spawn } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { appendFileSync, existsSync, mkdirSync, readFileSync, readdirSync, statSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { sourceHash } from './lib/test-records.mjs';

const HERE = resolve(fileURLToPath(new URL('../', import.meta.url)));
const GPU_RUN = process.env.OPENCITY_GPU_RUN ?? 'C:/Devstuff/GameDev/temp/opencity-broker/scripts/gpu-run.mjs';
const LEDGER = process.env.OPENCITY_SMOKE_LEDGER ?? join(homedir(), '.opencity', 'play-smoke', 'ledger.jsonl');
const LEGS_MAX = 5;
const say = message => console.error(`[play-smoke] ${message}`);

/** The groups and legs of PlaySessionRoute.Groups: [{ name, legs }]. */
export function groupsOf(source) {
  const from = source.indexOf('string[] Keys)[] Groups');
  const block = source.slice(from, source.indexOf('};', from));
  const groups = [...block.matchAll(/\(\s*"([\w-]+)",\s*new\[\]\s*\{([^}]*)\}\s*\)/g)].map(m => ({ name: m[1], legs: [...m[2].matchAll(/"([\w-]+)"/g)].map(l => l[1]) }));
  if (from < 0 || !groups.length) throw new Error('no groups found in PlaySessionRoute.cs');
  return groups;
}

export function readGroups(root = HERE) {
  return groupsOf(readFileSync(join(root, 'Assets/OpenCity/Session/PlaySessionRoute.cs'), 'utf8'));
}

/** One spelling for the same run, so that an order or a repeat of legs is no way round the repeat rule. */
export function runName({ legs = [], groups = [] }) {
  return legs.length ? `legs:${[...new Set(legs)].sort().join(',')}` : `group:${[...groups].sort().join(',')}`;
}

/** Why this run is refused, or null. `ledger` are the entries so far, `code` names the code of the build. */
export function refusal({ legs = [], groups = [], tier = 'HIGH', versionRun = false, code, ledger = [], known }) {
  const once = 'the end-to-end smokes run once per game version (node tools/version-run.mjs, by the coordinator)';
  if (legs.length && groups.length) return 'give --legs or --group, not both';
  if (!legs.length && !groups.length) return `say which leg is yours: --legs=<leg> (node tools/play-smoke.mjs --list); ${once}`;
  const names = new Set(known.map(g => g.name)), all = new Set(known.flatMap(g => g.legs));
  const wrong = [...legs.filter(l => !all.has(l)), ...groups.filter(g => g !== 'all' && !names.has(g))];
  if (wrong.length) return `unknown: ${wrong.join(', ')} (node tools/play-smoke.mjs --list)`;
  if (versionRun) return null;
  if (groups.length > 1 || groups.includes('all')) return `several groups: ${once}; look at your own leg only: --legs=<leg>`;
  if (new Set(legs).size > LEGS_MAX) return `${legs.length} legs is a smoke, not a look at your own (at most ${LEGS_MAX}); ${once}`;
  if (tier !== 'HIGH') return `tier ${tier}: a lane looks on HIGH only; ${once}`;
  const name = runName({ legs, groups });
  const before = ledger.find(e => e.kind === 'run' && e.code === code && e.run === name && e.tier === tier && e.result);
  if (before) {
    return `${name} already ran on this code (${before.lane}, ${new Date(before.time).toISOString().slice(0, 16)}, exit ${before.exit}, ${before.out}); `
      + 'look again only after fixing a fault it showed; a flake goes under open issues';
  }
  return null;
}

export function readLedger(file = LEDGER) {
  if (!existsSync(file)) return [];
  return readFileSync(file, 'utf8').split('\n').filter(Boolean).flatMap(line => { try { return [JSON.parse(line)]; } catch { return []; } });
}

/** Per lane: looks (runs outside a version run), version runs, refusals and minutes, most looks first. */
export function countsOf(ledger) {
  const lanes = new Map();
  for (const e of ledger) {
    const c = lanes.get(e.lane) ?? { lane: e.lane, looks: 0, version: 0, refused: 0, minutes: 0 };
    if (e.kind === 'refused') c.refused += 1;
    else if (e.kind === 'run') { if (e.versionRun) c.version += 1; else c.looks += 1; c.minutes += (e.seconds ?? 0) / 60; }
    lanes.set(e.lane, c);
  }
  return [...lanes.values()].map(c => ({ ...c, minutes: Math.round(c.minutes * 10) / 10 })).sort((a, b) => b.looks - a.looks || b.minutes - a.minutes);
}

export function playerArgs({ legs = [], groups = [], tier, out }) {
  return ['OpenCity.exe', '-screen-fullscreen', '0', '-screen-width', '2560', '-screen-height', '1440', '-force-d3d12', '-logFile', `${out}/player.log`, '--',
    '--smoke', 'play-session', `--tier=${tier}`, '--via=play-smoke', legs.length ? `--legs=${legs.join(',')}` : `--groups=${groups.join(',')}`, '--timeout', '1800', '--out', out];
}

const git = (root, args) => execFileSync('git', ['-C', root, ...args], { encoding: 'utf8', windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] }).trim();

/** The code a build was made of: its files, so that a rebuild of the same files is the same code; else the name's sha. */
function codeOf(root, build) {
  const sha = /-([0-9a-f]{7,40})\.zip$/.exec(build)?.[1];
  if (!sha) return basename(build);
  try { return sourceHash(root, sha); } catch { return sha; }
}

function newestBuild(root) {
  const dir = join(root, 'Builds');
  if (!existsSync(dir)) return null;
  return readdirSync(dir).filter(n => /^win64-.*\.zip$/.test(n)).map(n => join(dir, n)).sort((a, b) => statSync(b).mtimeMs - statSync(a).mtimeMs)[0] ?? null;
}

/** Seconds per leg and the first problem, from a results.json. */
export function summary(results) {
  const phases = Object.entries(results?.route?.meter?.phases ?? {});
  return { problem: results?.problem ?? results?.route?.problem ?? null, legs: phases.map(([name, p]) => [name, p.seconds ?? 0]).filter(([, s]) => s >= 0.5) };
}

export async function playSmoke(options, { root, ledgerFile = LEDGER, start = startJob } = {}) {
  const list = value => String(value ?? '').split(',').map(v => v.trim().toLowerCase()).filter(Boolean);
  const legs = list(options.legs), groups = list(options.group ?? options.groups);
  const tier = String(options.tier ?? 'HIGH').toUpperCase(), versionRun = Boolean(options['version-run']);
  const lane = String(options.lane ?? (() => { try { return git(root, ['branch', '--show-current']) || basename(root); } catch { return basename(root); } })()).replace(/^lane\//, '').replace(/[^\w.-]+/g, '-');
  const record = entry => { mkdirSync(dirname(ledgerFile), { recursive: true }); appendFileSync(ledgerFile, `${JSON.stringify({ time: Date.now(), lane, run: runName({ legs, groups }), tier, versionRun, ...entry })}\n`); };
  const build = options.build ? resolve(root, options.build) : newestBuild(root);
  const code = build ? codeOf(root, build) : 'no build';
  const why = refusal({ legs, groups, tier, versionRun, code, ledger: readLedger(ledgerFile), known: readGroups(root) });
  if (why) { say(`REFUSED: ${why}`); if (!options['dry-run']) record({ kind: 'refused', code, why }); return 2; }
  if (!build || !existsSync(build)) { say(`no player build${build ? ` at ${build}` : ' in Builds/'}: node tools/unity-run.mjs -- -executeMethod OpenCity.EditorTools.Ci.BuildWindows -- --out Builds/win64`); return 2; }
  const name = (legs.length ? legs : groups).join('-').slice(0, 40);
  const out = String(options.out ?? `test-results/smoke/${name}-${tier.toLowerCase()}-${/-([0-9a-f]{6})/.exec(basename(build))?.[1] ?? randomUUID().slice(0, 4)}`).replaceAll('\\', '/');
  const argv = [GPU_RUN, `--lane=${lane}`, '--timeout', '1800', `--tier=${tier}`, ...(options.machine ? [`--machine=${options.machine}`] : []),
    `--artifact=${relative(root, build).replaceAll('\\', '/')}`, '--', ...playerArgs({ legs, groups, tier, out })];
  say(`${versionRun ? 'version run' : 'a look'}: ${runName({ legs, groups })} on ${tier}, ${basename(build)}`);
  if (options['dry-run']) { say(`dry run: node ${argv.join(' ')}`); return 0; }
  const begun = Date.now();
  const exit = await start(argv, { cwd: root });
  let results = null;
  const file = join(root, out, 'results.json');
  try { if (statSync(file).mtimeMs >= begun - 1000) results = JSON.parse(readFileSync(file, 'utf8')); } catch { /* the job gave none */ }
  record({ kind: 'run', code, build: basename(build), exit, seconds: Math.round((Date.now() - begun) / 1000), out, result: Boolean(results) });
  const { problem, legs: times } = summary(results);
  if (times.length) say(`seconds per leg: ${times.map(([n, s]) => `${n} ${Math.round(s)}`).join(', ')}`);
  say(`exit ${exit}${problem ? `: ${problem}` : ''}; ${results ? `shots and results in ${out}` : 'no results.json came back (does not count as a look)'}`);
  const mine = countsOf(readLedger(ledgerFile)).find(c => c.lane === lane);
  if (mine) say(`${lane} so far: ${mine.looks} look(s), ${mine.version} version-run job(s), ${mine.refused} refused, ${mine.minutes} min`);
  return exit;
}

function startJob(argv, { cwd }) {
  return new Promise(done => {
    const child = spawn(process.execPath, argv, { cwd, stdio: 'inherit', windowsHide: true });
    child.on('error', error => { say(`cannot start gpu-run: ${error.message}`); done(127); });
    child.on('exit', (code, signal) => done(code ?? (signal ? 1 : 0)));
  });
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const options = {};
  for (const arg of process.argv.slice(2)) { const [key, value = true] = arg.replace(/^--/, '').split(/=(.*)/s); options[key] = value; }
  let root = HERE;
  try { root = resolve(git(process.cwd(), ['rev-parse', '--show-toplevel'])); } catch { /* not in git */ }
  if (options.counts) console.table(countsOf(readLedger()));
  else if (options.list) for (const g of readGroups(root)) console.log(`${g.name}: ${g.legs.join(', ')}`);
  else process.exitCode = await playSmoke(options, { root });
}
