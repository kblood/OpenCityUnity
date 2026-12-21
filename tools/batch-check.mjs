#!/usr/bin/env node
// batch-check: the one shared check of several lane branches merged together, before they go to main (coordinator, 2026-12-22).
//
//   git switch -c land/<n> origin/main; git merge --no-ff origin/lane/a; git merge --no-ff origin/lane/b; ...
//   node tools/batch-check.mjs --base=origin/main [--build] [--dry-run] [--json]
//
// Every lane has proved its own change on its own base, so what is left to prove is where changes meet. For each merge
// between --base and HEAD: the PlayMode classes that the branch's change needs (tools/tests-for.mjs) AND that something
// which came in since the branch left main needs too. A merge that is not simply its two sides (a resolved conflict) and a commit
// made straight on the batch are nobody's proven work: all their tests run. Then, once each: the tool tests and dotnet projects
// that are met the same way, the whole EditMode suite (which compiles everything; no PlayMode after a compile error), those
// PlayMode classes, and with --build the IL2CPP build. A failed test is named with the branches that touch it.
// Run it again after a fix or a dropped branch: what passed on the same files is not run again (tools/unity-run.mjs), and a
// failure on the same files gets its one flake rerun. Exit 0 = the batch may land.
import { spawn } from 'node:child_process';
import { existsSync, readFileSync, readdirSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { changeOf, filterOf, git, readGraph, select } from './tests-for.mjs';

const say = message => console.error(`[batch-check] ${message}`);

/** The merges and own commits from `base` to `head`, oldest first: { name, own: {from,to,paths}, incoming, resolved: [paths] } or { name, direct }. */
export function readParts(root, base, head = 'HEAD', run = git) {
  const out = args => run(root, args).trim();
  const diff = (from, to) => ({ from, to, paths: run(root, ['diff', '--name-only', '--no-renames', '-z', from, to]).split('\0').filter(Boolean) });
  const list = out(['rev-list', '--first-parent', '--reverse', '--parents', `${base}..${head}`]).split('\n').filter(Boolean).map(l => l.split(' '));
  return list.map(([sha, first, ...others]) => {
    const subject = out(['log', '-1', '--format=%s', sha]);
    if (!others.length) return { name: `${sha.slice(0, 8)} ${subject}`, direct: diff(first, sha) };
    if (others.length > 1) throw new Error(`${sha.slice(0, 8)} merges ${others.length} branches at once: merge them one by one`);
    const fork = out(['merge-base', first, others[0]]);
    const resolved = run(root, ['diff-tree', '--cc', '--name-only', '--no-commit-id', '-r', '-z', sha]).split('\0').filter(Boolean);
    return { name: /['/]lane\/([\w.-]+)|lane\/([\w.-]+)/.exec(subject)?.slice(1).find(Boolean) ?? `${others[0].slice(0, 8)}`, own: diff(fork, others[0]), incoming: diff(fork, first), resolved: { from: first, to: sha, paths: resolved } };
  });
}

/** Where two selections meet; a selection of everything meets all of the other. `all` only when both are everything. */
export function meet(a, b) {
  const both = (x, y) => [...x].filter(v => y.has(v));
  if (a.all && b.all) return { all: `${a.all}; and ${b.all}`, play: [], dotnet: both(a.dotnet, b.dotnet), node: a.node && b.node };
  const play = a.all ? [...b.play.keys()] : b.all ? [...a.play.keys()] : both(a.play.keys(), b.play);
  return { all: null, play, dotnet: both(a.dotnet, b.dotnet), node: a.node && b.node };
}

/** The batch's plan from its parts; `pick(range)` selects the tests of one change. */
export function planOf(parts, pick) {
  const plan = { all: null, play: new Map(), dotnet: new Set(), node: false, build: null, branches: new Map() };
  const take = (what, who) => {
    plan.all ??= what.all;
    for (const name of what.play) { if (!plan.play.has(name)) plan.play.set(name, new Set()); plan.play.get(name).add(who); }
    for (const d of what.dotnet) plan.dotnet.add(d);
    plan.node ||= what.node;
  };
  const whole = s => ({ all: s.all, play: [...s.play.keys()], dotnet: s.dotnet, node: s.node });
  for (const part of parts) {
    if (part.direct) { const s = pick(part.direct); plan.build ??= s.build; plan.branches.set(part.name, s); take(whole(s), `${part.name} (made on the batch)`); continue; }
    const own = pick(part.own), incoming = pick(part.incoming);
    plan.build ??= own.build;
    plan.branches.set(part.name, own);
    take(meet(own, incoming), part.name);
    if (part.resolved.paths.length) take(whole(pick(part.resolved)), `${part.name} (conflict resolved in ${part.resolved.paths.length} file(s))`);
  }
  return plan;
}

/** The branches whose change needs this test class: who to ask, or to leave out. */
export const suspects = (plan, testClass) => [...plan.branches].filter(([, s]) => s.all || s.play.has(testClass) || s.far.has(testClass)).map(([name]) => name);

const UNITY = ['tools/unity-run.mjs', '--min-free-gb=40', '--timeout-min=120', '--lane=batch'];

export function commandsOf(plan, { build = false } = {}) {
  const out = [];
  if (plan.node) out.push({ id: 'tools', argv: ['--test', '--test-concurrency=3', 'tools/tests/*.test.mjs'] });
  for (const d of plan.dotnet) out.push({ id: `dotnet ${d}`, argv: ['tools/unity-run.mjs', '--', 'dotnet', 'test', `tools/dotnet/${d}/${d}.csproj`] });
  out.push({ id: 'EditMode', argv: [...UNITY, '--', '-runTests', '-testPlatform', 'EditMode'] });
  const filter = plan.all ? null : filterOf(plan.play.keys());
  if (plan.all || plan.play.size) out.push({ id: 'PlayMode', argv: [...UNITY, '--', '-runTests', '-testPlatform', 'PlayMode', ...(filter ? ['-testFilter', filter] : [])] });
  if (build && plan.build) out.push({ id: 'build', argv: [...UNITY, '--', '-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/win64'] });
  return out;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const options = {};
  for (const arg of process.argv.slice(2)) { const [key, value = true] = arg.replace(/^--/, '').split(/=(.*)/s); options[key] = value; }
  const root = resolve(git(process.cwd(), ['rev-parse', '--show-toplevel']).trim());
  const base = options.base ?? 'origin/main';
  if (!options['dry-run'] && !options.json && git(root, ['status', '--porcelain', '--untracked-files=no']).trim()) { say('commit first: the check is of the merged HEAD'); process.exit(2); }
  const parts = readParts(root, base);
  if (!parts.length) { say(`HEAD holds nothing that ${base} has not`); process.exit(0); }
  const graph = readGraph(root);
  const plan = planOf(parts, range => { const change = changeOf(root, range); return select({ ...change, graph }); });
  const commands = commandsOf(plan, { build: options.build === true });
  if (options.json) { console.log(JSON.stringify({ base, all: plan.all, play: Object.fromEntries([...plan.play].map(([k, v]) => [k, [...v]])), dotnet: [...plan.dotnet], node: plan.node, build: plan.build, commands }, null, 2)); process.exit(0); }
  console.log(`${parts.length} part(s) since ${base}: ${parts.map(p => p.name).join(', ')}`);
  if (plan.all) console.log(`PlayMode: the whole suite, because ${plan.all}`);
  else console.log(plan.play.size ? 'PlayMode, where changes meet:' : 'PlayMode: none, no two changes meet in a test');
  if (!plan.all) for (const [name, who] of [...plan.play].sort((a, b) => a[0].localeCompare(b[0]))) console.log(`  ${name.padEnd(28)} ${[...who].join(', ')}`);
  if (plan.build && !options.build) console.log(`Build: not asked for (--build); player code changed (${plan.build})`);
  for (const c of commands) console.log(`${options['dry-run'] ? 'would run' : 'to run'}: node ${c.argv.join(' ')}`);
  if (options['dry-run']) process.exit(0);
  const failed = [];
  for (const { id, argv } of commands) {
    say(`${id} ...`);
    const begun = Date.now(), known = new Set(records(root));
    const code = await new Promise(done => { const child = spawn(process.execPath, argv, { cwd: root, stdio: 'inherit', windowsHide: true }); child.on('error', () => done(127)); child.on('close', c => done(c ?? 1)); });
    say(`${id}: ${code === 0 ? 'passed' : `FAILED (exit ${code})`}, ${((Date.now() - begun) / 60000).toFixed(1)} min`);
    if (code === 0) continue;
    failed.push(id);
    const job = records(root).filter(j => !known.has(j)).at(-1);
    const xml = job ? join(root, 'test-results', 'unity-run', job, 'results.xml') : null;
    const cases = xml && existsSync(xml) ? [...readFileSync(xml, 'utf8').matchAll(/<test-case\b[^>]*?classname="([^"]*)"[^>]*?result="Failed"/g)].map(m => m[1].split('.').at(-1)) : [];
    for (const name of new Set(cases)) say(`  ${name}: touched by ${suspects(plan, name).join(', ') || 'no branch directly'}`);
    if (id === 'EditMode' && !cases.length) { say('no test ran (a compile error?): the rest is not started'); break; }
  }
  say(failed.length ? `NOT ready: ${failed.join(', ')}. Fix or drop a branch and run this again; what passed is not run again` : `ready to land: git push origin HEAD:main`);
  process.exitCode = failed.length ? 1 : 0;
}

function records(root) {
  const dir = join(root, 'test-results', 'unity-run');
  return existsSync(dir) ? readdirSync(dir, { withFileTypes: true }).filter(e => e.isDirectory()).map(e => e.name) : [];
}
