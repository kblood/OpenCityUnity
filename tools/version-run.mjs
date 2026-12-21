#!/usr/bin/env node
// version-run: everything, once per new game version, by the coordinator (owner's rule 2026-12-22): the full EditMode and
// PlayMode suites with their Full category, the IL2CPP release build, and every play-session group on HIGH and MINIMAL.
//
//   node tools/version-run.mjs            start, or go on where it stopped: what passed on these files is not run again
//   node tools/version-run.mjs --status   what passed, failed and is left, with minutes
//     [--only=editmode,smoke:police:HIGH] [--gpu-parallel=1] [--machine=<name>] [--dry-run]
//
// The suites and the build run side by side in the Unity slots; the smokes start when the build is there, one group per
// job (--gpu-parallel=2 when two farm machines are free). A failed step does not stop the others; fix it, commit, and run the
// command again. The state is kept per code (the files without docs and tools): a fix is new code, so the suites and the
// build run again. --keep-smokes=<code before> carries the passed smokes over, when you know the fix cannot touch them.
// State: ~/.opencity/version-run/<code>.json. Target 45 min.
import { execFileSync, spawn } from 'node:child_process';
import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { sourceHash } from './lib/test-records.mjs';
import { readGroups } from './play-smoke.mjs';

const HERE = resolve(fileURLToPath(new URL('../', import.meta.url)));
const STATE = process.env.OPENCITY_VERSION_RUN ?? join(homedir(), '.opencity', 'version-run');
const TARGET_MIN = 45;
const say = message => console.error(`[version-run] ${message}`);

/** Every step: { id, needs, lane } (lane 'unity' or 'gpu'). The dear groups first, so that the last job to end is a short one. */
export function stepsOf(groups, tiers = ['HIGH', 'MINIMAL']) {
  return [
    { id: 'build', lane: 'unity', needs: [] },
    { id: 'playmode', lane: 'unity', needs: [] },
    { id: 'editmode', lane: 'unity', needs: [] },
    ...tiers.flatMap(tier => groups.map(g => ({ id: `smoke:${g.name}:${tier}`, lane: 'gpu', needs: ['build'], group: g.name, tier }))),
  ];
}

/** The steps still to run: not passed, and asked for when `only` is given (a needed step comes along when it has not passed). */
export function pending(steps, state, only = null) {
  const left = steps.filter(s => state.steps[s.id]?.status !== 'passed');
  if (!only) return left;
  const want = new Set(only);
  for (const s of left) if (want.has(s.id)) for (const n of s.needs) want.add(n);
  return left.filter(s => want.has(s.id));
}

/**
 * Runs the steps, at most limits[lane] of a lane at once, each when its needs have passed; `run(step)` gives { ok, ...facts }.
 * A step whose need failed is left ('blocked'). `save` is called after every change, so a killed run loses only what ran.
 */
export async function runSteps(steps, state, { run, save = () => {}, limits = { unity: 3, gpu: 1 }, now = () => Date.now() }) {
  const waiting = [...steps], busy = new Map(), count = { unity: 0, gpu: 0 };
  const passed = id => state.steps[id]?.status === 'passed';
  const asked = new Set(steps.map(s => s.id));
  while (waiting.length || busy.size) {
    for (const step of [...waiting]) {
      const lost = step.needs.find(n => !passed(n) && !(asked.has(n) && (busy.has(n) || waiting.some(w => w.id === n))));
      if (lost) { waiting.splice(waiting.indexOf(step), 1); state.steps[step.id] = { status: 'blocked', by: lost }; save(); continue; }
      if (count[step.lane] >= limits[step.lane] || !step.needs.every(passed)) continue;
      waiting.splice(waiting.indexOf(step), 1);
      count[step.lane] += 1;
      const begun = now();
      state.steps[step.id] = { status: 'running', begun };
      save();
      busy.set(step.id, Promise.resolve().then(() => run(step)).catch(error => ({ ok: false, problem: error.message })).then(({ ok, ...facts }) => {
        state.steps[step.id] = { status: ok ? 'passed' : 'failed', minutes: Math.round((now() - begun) / 6000) / 10, ...facts };
        count[step.lane] -= 1;
        busy.delete(step.id);
        save();
      }));
    }
    if (busy.size) await Promise.race(busy.values());
  }
  return state;
}

export function statusText(steps, state) {
  const rows = steps.map(s => { const r = state.steps[s.id]; return `  ${(r?.status ?? 'to do').padEnd(8)} ${s.id.padEnd(28)} ${r?.minutes !== undefined ? `${r.minutes} min` : ''}${r?.problem ? `  ${r.problem}` : ''}${r?.by ? `  waits for ${r.by}` : ''}`.trimEnd(); });
  const passed = steps.filter(s => state.steps[s.id]?.status === 'passed').length;
  return `${rows.join('\n')}\n${passed} of ${steps.length} passed; ${Math.round((state.wallMinutes ?? 0) * 10) / 10} min so far (target ${TARGET_MIN})`;
}

function start(argv, { cwd, log }) {
  return new Promise(done => {
    let tail = '';
    const child = spawn(process.execPath, argv, { cwd, stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });
    const take = data => { tail = (tail + data).slice(-20000); };
    child.stdout.on('data', take); child.stderr.on('data', take);
    child.on('error', error => done({ code: 127, tail: error.message }));
    child.on('close', code => { mkdirSync(dirname(log), { recursive: true }); writeFileSync(log, tail); done({ code: code ?? 1, tail }); });
  });
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const options = {};
  for (const arg of process.argv.slice(2)) { const [key, value = true] = arg.replace(/^--/, '').split(/=(.*)/s); options[key] = value; }
  const git = args => execFileSync('git', args, { encoding: 'utf8', windowsHide: true }).trim();
  let root = HERE;
  try { root = resolve(git(['rev-parse', '--show-toplevel'])); } catch { /* not in git */ }
  const dirty = git(['-C', root, 'status', '--porcelain', '--untracked-files=no']);
  if (dirty && !options.status && !options['dry-run']) { say('commit first: a version run is of a commit'); process.exit(2); }
  const commit = git(['-C', root, 'rev-parse', 'HEAD']);
  const code = sourceHash(root, commit), file = join(STATE, `${code}.json`);
  const state = existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')) : { code, commit, steps: {}, wallMinutes: 0 };
  if (options['keep-smokes']) {
    const before = JSON.parse(readFileSync(join(STATE, `${basename(String(options['keep-smokes']), '.json')}.json`), 'utf8'));
    for (const [id, r] of Object.entries(before.steps)) if (id.startsWith('smoke:') && r.status === 'passed' && !state.steps[id]) state.steps[id] = { ...r, keptFrom: before.commit };
  }
  const steps = stepsOf(readGroups(root));
  const only = options.only ? String(options.only).split(',') : null;
  const unknown = only?.filter(id => !steps.some(s => s.id === id)) ?? [];
  if (unknown.length) { say(`unknown step ${unknown.join(', ')}; steps: ${steps.map(s => s.id).join(', ')}`); process.exit(2); }
  const todo = pending(steps, state, only);
  if (options.status || options['dry-run']) { console.log(`version run of ${commit.slice(0, 10)} (state ${file})\n${statusText(steps, state)}`); if (options['dry-run']) console.log(`would run: ${todo.map(s => s.id).join(', ') || 'nothing'}`); process.exit(0); }
  const begun = Date.now(), wall0 = state.wallMinutes ?? 0;
  const save = () => { state.wallMinutes = wall0 + (Date.now() - begun) / 60000; mkdirSync(STATE, { recursive: true }); writeFileSync(`${file}.tmp`, JSON.stringify(state, null, 2)); renameSync(`${file}.tmp`, file); };
  const unity = ['tools/unity-run.mjs', '--min-free-gb=40', '--timeout-min=120', '--full', '--lane=version-run', '--'];
  const run = async step => {
    say(`${step.id}: started`);
    const log = join(root, 'test-results', 'version-run', `${step.id.replaceAll(':', '-')}.log`);
    const argv = step.id === 'build' ? [...unity, '-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/win64']
      : step.lane === 'unity' ? [...unity, '-runTests', '-testPlatform', step.id === 'editmode' ? 'EditMode' : 'PlayMode']
        : ['tools/play-smoke.mjs', '--version-run', '--lane=version-run', `--group=${step.group}`, `--tier=${step.tier}`, `--build=${state.steps.build.build}`, ...(options.machine ? [`--machine=${options.machine}`] : [])];
    const { code: exit, tail } = await start(argv, { cwd: root, log });
    const facts = { ok: exit === 0, exit, log };
    if (step.id === 'build') facts.build = /build (?:.*zipped to )?(\S+\.zip)/.exec(tail)?.[1] ?? null;
    if (step.id === 'build' && !facts.build) facts.ok = false;
    if (!facts.ok) facts.problem = tail.split(/\r?\n/).filter(l => /FAILED|REFUSED|refused|exit \d+:|error CS|failed/.test(l)).at(-1)?.slice(0, 300) ?? `exit ${exit}`;
    say(`${step.id}: ${facts.ok ? 'passed' : `FAILED, ${facts.problem}`}`);
    return facts;
  };
  await runSteps(todo, state, { run, save, limits: { unity: 3, gpu: Math.max(1, Number(options['gpu-parallel'] ?? 1)) } });
  save();
  console.log(statusText(steps, state));
  const bad = steps.filter(s => state.steps[s.id]?.status !== 'passed');
  if (bad.length) say('fix what failed and run the same command again: what passed on this code is not run again');
  process.exitCode = bad.length && !only ? 1 : todo.some(s => state.steps[s.id]?.status !== 'passed') ? 1 : 0;
}
