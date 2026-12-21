#!/usr/bin/env node
// tests-for: what a change needs before it lands, with a reason per line (lane test-diet).
//
//   node tools/tests-for.mjs [--base=origin/main] [--json]
//
// It reads the diff from the merge base with --base to the working tree (untracked files too) and prints the PlayMode
// classes, the node and dotnet tests, whether a player build is worth it, the smoke legs of the feature (for the one look
// a visible change may take), and the unity-run commands. EditMode always runs whole: under a minute once the editor is up.
//
// How PlayMode classes are found (Assets/OpenCity has two test assemblies and both reference every other assembly, so
// assembly dependencies alone select everything; they are used as the outer bound):
//   - a test class changed: that class; a test helper: the classes that use it;
//   - a C# file: which files name its types or extension methods, and which name those (NEAR steps), up to the tests; an
//     edge counts only when the user's assembly references the changed one;
//   - a file many others use (SHARED or more direct users) widens to every class that reaches it at any distance;
//   - an asset under Resources/: the C# files that name its folder or file, then as above;
//   - a kit in kits.lock.json: the C# files that use its namespace, then as above;
//   - the short MAP below, for what no name shows;
//   - anything else (a project setting, a package, an asset nobody names): every class. Never silently fewer: classes that are
//     only reached from further off are printed too, as left to the version run.
import { execFileSync } from 'node:child_process';
import { existsSync, readFileSync } from 'node:fs';
import { basename, dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readGroups } from './play-smoke.mjs';

const HERE = resolve(fileURLToPath(new URL('../', import.meta.url)));
/** Steps from a changed file to a test: 1 the test names its type, 2 through one file in between. */
export const NEAR = 2;
/** A file named directly by this many files is shared code. */
export const SHARED = 25;
const FILTER_MAX = 600;
const ROUTE = 'Assets/OpenCity/Session/PlaySessionRoute';

/**
 * What no name in the code shows. `play`: classes, [] none, 'all'; `node`/`dotnet`/`build` as flags. First match wins.
 * Every line says why.
 */
export const MAP = [
  { re: /^docs\/|^[^/]+\.md$|^\.github\/|^tools\/hooks\/|^asset-ledger\.json$/, play: [], why: 'documentation, CI or the ledger: no editor test reads it' },
  { re: /^tools\/character\/vehicle-clearance\//, play: ['CarEntryRunTests', 'CarEntryClearanceTests', 'CarEntrySkinTests'], node: true, why: 'makes the car-entry clips' },
  { re: /^Assets\/OpenCity\/Vehicles\/Runtime\/(CarOverlapProbe|SheetGrid)\.cs$/, play: ['CarOverlapProbeTests', 'CarEntryRunTests', 'CarEntryClearanceTests', 'CarEntrySkinTests'], build: true, why: 'the overlap meter: off (CarEntry.measureOverlap) in the game and in every other test' },
  { re: /^tools\/dotnet\/([^/]+)\//, play: [], dotnet: true, why: 'an engine-free test project' },
  { re: /^tools\/golden\//, play: [], node: true, why: 'golden data of EditMode and node tests' },
  { re: /^tools\//, play: [], node: true, why: 'a tool: node tests' },
  { re: /^Assets\/OpenCity\/Tests\/EditMode\//, play: [], why: 'EditMode runs whole' },
  { re: /^Assets\/OpenCity\/Editor\/(Ci|Audio)\//, play: [], build: true, why: 'editor-only build code: the build is its test' },
  { re: /^Assets\/OpenCity\/Look\/Shaders\/|\.(shader|shadergraph|hlsl)$/, play: [], build: true, look: true, why: 'a shader: tests draw nothing (-nographics); the build compiles it and a look shows it' },
];

export const strip = text => text.replace(/\/\*[\s\S]*?\*\//g, ' ').replace(/^(\s*)\/\/[^\n]*/gm, '$1').replace(/([;{},)\s])\/\/[^\n"]*$/gm, '$1');

const TOP_TYPE = /^ {0,4}(?:\[[^\n]*\]\s*)?(?:(?:public|internal|static|sealed|abstract|partial|readonly|unsafe|ref)\s+)*(?:class|struct|enum|interface|record)\s+([A-Z]\w*)/gm;
const EXTENSION = /\bstatic\s+[\w<>[\],.? ]+?\s+([A-Z]\w*)\s*(?:<[^>]*>)?\s*\(\s*this\s/g;

/** The reference graph of the C# files: who names whose types. `files`: Map path -> text; `assemblies`: Map path -> Set of paths' assemblies it may see. */
export class CodeGraph {
  constructor(files, { sees = () => true } = {}) {
    this.text = new Map([...files].map(([f, t]) => [f, strip(t)]));
    const owners = new Map();
    const own = (name, f) => { if (!owners.has(name)) owners.set(name, new Set()); owners.get(name).add(f); };
    for (const [f, t] of this.text) {
      for (const m of t.matchAll(TOP_TYPE)) own(m[1], f);
      for (const m of t.matchAll(EXTENSION)) own(m[1], f);
    }
    this.owners = owners;
    this.users = new Map([...this.text.keys()].map(f => [f, new Set()]));
    for (const [f, t] of this.text) for (const name of new Set(t.match(/\b[A-Z]\w*/g))) for (const g of owners.get(name) ?? []) if (g !== f && sees(f, g)) this.users.get(g).add(f);
  }

  isTest(f) { return /\/Tests\/PlayMode\/.*Tests\.cs$/.test(f); }

  /** Test files that reach `file` in at most `depth` steps: Map test -> the chain of files to it. */
  reach(file, depth = Infinity) {
    const seen = new Map([[file, [file]]]);
    let edge = [file];
    for (let d = 0; d < depth && edge.length; d += 1) {
      const next = [];
      for (const f of edge) for (const user of this.users.get(f) ?? []) {
        if (seen.has(user) || user.startsWith(ROUTE)) continue; // the smoke route is run by no test
        seen.set(user, [...seen.get(f), user]);
        if (!user.includes('/Tests/')) next.push(user);
        else if (!this.isTest(user)) next.push(user); // a test helper
      }
      edge = next;
    }
    return new Map([...seen].filter(([f]) => this.isTest(f)));
  }
}

/** The asmdef graph: sees(user, used) is false only when both assemblies are known and the user's does not reference the other. */
export function assemblySight(asmdefs) {
  const dirs = [...asmdefs].map(([path, json]) => ({ dir: `${dirname(path)}/`, name: json.name, refs: new Set(json.references ?? []) })).sort((a, b) => b.dir.length - a.dir.length);
  const of = file => dirs.find(d => file.startsWith(d.dir));
  return (user, used) => {
    const a = of(user), b = of(used);
    return !a || !b || a === b || [...a.refs].some(r => r.startsWith('GUID:')) || a.refs.has(b.name);
  };
}

/** The Resources path of an asset (no extension), or null: Assets/x/Resources/CarEntry/a.bytes -> CarEntry/a. */
export const resourceOf = path => /\/Resources\/(.+?)(?:\.\w+)?(?:\.meta)?$/.exec(path)?.[1] ?? null;

/** C# files that name a Resources asset: its full path, else its folders from the inside out, else its bare name. */
export function namersOf(resource, text) {
  const parts = resource.split('/');
  const tries = [resource, ...parts.slice(0, -1).map((_, i) => parts.slice(0, parts.length - 1 - i).join('/'))];
  for (const t of tries) {
    const found = [...text].filter(([f, s]) => !f.includes('/Tests/') && (s.includes(`"${t}"`) || s.includes(`"${t}/`))).map(([f]) => f);
    if (found.length) return found;
  }
  return [];
}

/**
 * The selection for a change. `changed`: [{ path, code? }] (code: false when only comments of a C# file changed);
 * `kits`: names of changed packages; `graph`, `testFiles`. Returns { all, play: Map class -> reasons, far: Map, node, dotnet, build, look, notes }.
 */
export function select({ changed, graph, kits = [], shared = SHARED, near = NEAR }) {
  const out = { all: null, play: new Map(), far: new Map(), node: false, dotnet: new Set(), build: null, look: false, notes: [] };
  const className = f => basename(f, '.cs');
  const add = (map, name, why) => { if (!map.has(name)) map.set(name, []); if (!map.get(name).includes(why)) map.get(name).push(why); };
  const chain = files => files.map(f => basename(f, '.cs')).join(' <- ');
  const code = (path, because = '') => {
    if (path.startsWith(ROUTE)) { out.notes.push(`${basename(path)}: the smoke route; its own leg is the check`); return; }
    const users = graph.users.get(path);
    if (!users) { out.all ??= `${path} is not in the code graph`; return; }
    const wide = users.size >= shared;
    const nearby = graph.reach(path, wide ? Infinity : near);
    for (const [test, files] of nearby) add(out.play, className(test), `${because}${chain(files)}${wide ? ` (shared: ${users.size} files use it)` : ''}`);
    if (!wide) for (const [test, files] of graph.reach(path)) if (!nearby.has(test)) add(out.far, className(test), chain(files));
    if (!nearby.size) out.notes.push(`${basename(path)}: no PlayMode test within ${near} steps`);
  };
  for (const { path, code: isCode = true } of changed) {
    if (path === 'kits.lock.json' || (path.endsWith('.meta') && changed.some(c => c.path === path.slice(0, -5)))) continue;
    if (path.endsWith('.cs') && !isCode) { out.notes.push(`${basename(path)}: only comments changed`); continue; }
    const rule = MAP.find(m => m.re.test(path));
    if (rule) {
      if (rule.play === 'all') out.all ??= `${path}: ${rule.why}`;
      else for (const name of rule.play) add(out.play, name, `${path}: ${rule.why}`);
      if (rule.node) out.node = true;
      if (rule.dotnet) out.dotnet.add(rule.re.exec(path)[1]);
      if (rule.build) out.build ??= `${path}: ${rule.why}`;
      if (rule.look) out.look = true;
      continue;
    }
    if (path.endsWith('.cs')) {
      if (graph.isTest(path)) { add(out.play, className(path), 'the test itself changed'); continue; }
      if (!path.includes('/Tests/') && !path.includes('/Editor/')) out.build ??= `${path}: player code`;
      code(path);
      continue;
    }
    if (path.startsWith('Assets/')) out.build ??= `${path}: in the player`;
    const resource = path.startsWith('Assets/') ? resourceOf(path) : null;
    const namers = resource ? namersOf(resource, graph.text) : [];
    if (namers.length) { for (const f of namers) code(f, `${resource} named by `); continue; }
    out.all ??= `${path}: nothing says who uses it`;
  }
  for (const kit of kits) {
    const names = kit.replace(/^com\./, '').split('.').map(p => p.replace(/-/g, '')).join('.');
    const users = [...graph.text].filter(([, s]) => s.toLowerCase().includes(names)).map(([f]) => f);
    out.build ??= `kit ${kit} changed`;
    if (!users.length) { out.all ??= `kit ${kit}: no file names its namespace`; continue; }
    for (const f of users) if (graph.isTest(f)) add(out.play, className(f), `uses kit ${kit}`); else if (!f.includes('/Tests/')) code(f, `kit ${kit} used by `);
  }
  for (const name of out.play.keys()) out.far.delete(name);
  return out;
}

/** A -testFilter for the classes (their names joined; a regex, so a longer name may come along), or null when it would be too long. */
export function filterOf(classes) {
  const text = [...classes].sort().join('|');
  return text.length <= FILTER_MAX ? text : null;
}

/** The legs whose code in the route changed: `route` Map path -> text, `lines` Map path -> changed line numbers. */
export function legsOf({ route, lines, known }) {
  const all = [...route.values()].join('\n');
  const keyOf = new Map([...all.matchAll(/!skip\.Contains\("([\w-]+)"\)\)\s*yield return (?:\w+\()?(\w+)/g)].map(m => [m[2], m[1]]));
  const legs = new Set();
  for (const [path, text] of route) {
    if (!lines.has(path)) continue;
    const rows = text.split('\n');
    for (const line of lines.get(path)) {
      for (let i = Math.min(line, rows.length) - 1; i >= 0; i -= 1) {
        const method = /^ {8,12}(?:static |async )?[\w<>[\],.]+ (\w+)\(/.exec(rows[i])?.[1];
        if (method) { if (keyOf.has(method)) legs.add(keyOf.get(method)); break; }
      }
    }
  }
  const names = new Set(known.flatMap(g => g.legs));
  return [...legs].filter(l => names.has(l));
}

// ---- the checkout ----

export const git = (root, args) => execFileSync('git', ['-C', root, ...args], { encoding: 'utf8', windowsHide: true, maxBuffer: 1 << 28, stdio: ['ignore', 'pipe', 'pipe'] });

/** What this checkout changed since it left `base`, uncommitted and new files too. */
export function readChange(root, base) {
  const from = git(root, ['merge-base', base, 'HEAD']).trim();
  const paths = git(root, ['diff', '--name-only', '--no-renames', '-z', from]).split('\0').concat(git(root, ['ls-files', '--others', '--exclude-standard', '-z']).split('\0')).filter(Boolean);
  return changeOf(root, { from, paths });
}

/** The texts of many `commit:path` in one git process (one each took 40 s for a batch on a busy PC). A missing one is not in the map. */
export function blobs(root, specs) {
  const out = new Map();
  if (!specs.length) return out;
  const data = execFileSync('git', ['-C', root, 'cat-file', '--batch'], { input: specs.join('\n') + '\n', windowsHide: true, maxBuffer: 1 << 29 });
  let at = 0;
  for (const spec of specs) {
    const end = data.indexOf(10, at), size = /^\w+ blob (\d+)$/.exec(data.toString('utf8', at, end))?.[1];
    at = end + 1;
    if (size === undefined) continue; // "<spec> missing"
    out.set(spec, data.toString('utf8', at, at + Number(size)));
    at += Number(size) + 1;
  }
  return out;
}

/** The change of `paths` between commit `from` and commit `to` (null: the files on disk). */
export function changeOf(root, { from, to = null, paths }) {
  const read = paths.filter(p => p.endsWith('.cs') || p === 'kits.lock.json');
  const old = blobs(root, read.flatMap(p => (to ? [`${from}:${p}`, `${to}:${p}`] : [`${from}:${p}`])));
  const show = (commit, path) => old.get(`${commit}:${path}`) ?? ''; // '': not there
  const now = path => { if (to) return show(to, path); try { return readFileSync(join(root, path), 'utf8'); } catch { return ''; } };
  const lines = new Map();
  const changed = [...new Set(paths)].map(path => {
    if (!path.endsWith('.cs')) return { path };
    const before = show(from, path), after = now(path);
    if (path.startsWith(ROUTE)) lines.set(path, before ? changedLines(git(root, ['diff', '-U0', '--no-renames', from, ...(to ? [to] : []), '--', path])) : after.split('\n').map((_, i) => i + 1));
    const same = text => strip(text).replace(/\s+/g, ' ');
    return { path, code: same(before) !== same(after), before };
  });
  let kits = [];
  if (changed.some(c => c.path === 'kits.lock.json')) kits = changedKits(show(from, 'kits.lock.json'), now('kits.lock.json'));
  return { from, changed, kits, lines };
}

export function changedLines(diff) {
  return [...diff.matchAll(/^@@ -\S+ \+(\d+)(?:,(\d+))? @@/gm)].flatMap(m => Array.from({ length: Math.max(1, Number(m[2] ?? 1)) }, (_, i) => Number(m[1]) + i));
}

/** The packages whose entry differs between two kits.lock.json texts. */
export function changedKits(before, after) {
  const entries = text => { const j = JSON.parse(text); const list = j.packages ?? j.kits ?? j; return new Map(Array.isArray(list) ? list.map(e => [e.name, JSON.stringify(e)]) : Object.entries(list).map(([k, v]) => [k, JSON.stringify(v)])); };
  const a = entries(before), b = entries(after);
  return [...new Set([...a.keys(), ...b.keys()])].filter(k => a.get(k) !== b.get(k));
}

export function readGraph(root, extra = []) {
  const list = git(root, ['ls-files', '-z', '--cached', '--others', '--exclude-standard', '--', 'Assets/OpenCity']).split('\0').filter(Boolean);
  const files = new Map(), asmdefs = new Map();
  for (const f of new Set(list)) {
    if (!existsSync(join(root, f))) continue;
    if (f.endsWith('.cs')) files.set(f, readFileSync(join(root, f), 'utf8'));
    else if (f.endsWith('.asmdef')) asmdefs.set(f, JSON.parse(readFileSync(join(root, f), 'utf8')));
  }
  for (const { path, before } of extra) if (path.endsWith('.cs') && !files.has(path) && before) files.set(path, before); // deleted: who used it
  return new CodeGraph(files, { sees: assemblySight(asmdefs) });
}

export function report({ selection: s, base, legs, total }) {
  const lines = [];
  const reasons = why => why.slice(0, 2).join('; ') + (why.length > 2 ? `; and ${why.length - 2} more` : '');
  lines.push('EditMode: all of it (it takes under a minute once the editor is up)');
  const run = args => `node tools/unity-run.mjs --min-free-gb=40 --timeout-min=120 -- ${args}`;
  let filter = null;
  if (s.all) lines.push(`PlayMode: every class, because ${s.all}`);
  else if (!s.play.size) lines.push('PlayMode: none');
  else {
    filter = filterOf(s.play.keys());
    lines.push(`PlayMode: ${s.play.size} of ${total} classes`);
    for (const [name, why] of [...s.play].sort((a, b) => a[0].localeCompare(b[0]))) lines.push(`  ${name.padEnd(28)} ${reasons(why)}`);
    if (!filter) lines.push('  (too many for one -testFilter: the whole suite)');
  }
  if (!s.all && s.far.size) lines.push(`Not selected, reached only from further off (the version run has them): ${[...s.far.keys()].sort().join(', ')}`);
  for (const note of s.notes) lines.push(`Note: ${note}`);
  lines.push(s.build ? `Build: one, because ${s.build}` : 'Build: none, no player code or content changed');
  if (legs.length) lines.push(`Look (only if the player sees the change; once, HIGH): node tools/play-smoke.mjs --legs=${legs.slice(0, 5).join(',')}`);
  else if (s.look) lines.push('Look: a leg that shows it (node tools/play-smoke.mjs --list)');
  lines.push('', 'Commands:');
  if (s.node) lines.push('  node --test --test-concurrency=3 tools/tests/*.test.mjs');
  for (const d of s.dotnet) lines.push(`  node tools/unity-run.mjs -- dotnet test tools/dotnet/${d}/${d}.csproj`);
  lines.push(`  ${run('-runTests -testPlatform EditMode')}`);
  if (s.all || (s.play.size && !filter)) lines.push(`  ${run('-runTests -testPlatform PlayMode')}`);
  else if (filter) lines.push(`  ${run(`-runTests -testPlatform PlayMode -testFilter '${filter}'`)}`);
  if (s.build) lines.push(`  ${run('-executeMethod OpenCity.EditorTools.Ci.BuildWindows -- --out Builds/win64')}`);
  return { text: lines.join('\n'), filter, base };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const argv = process.argv.slice(2), at = argv.indexOf('--base');
  const base = argv.find(a => a.startsWith('--base='))?.slice(7) ?? (at >= 0 ? argv[at + 1] : 'origin/main');
  let root = HERE;
  try { root = resolve(git(process.cwd(), ['rev-parse', '--show-toplevel']).trim()); } catch { /* not in git */ }
  const change = readChange(root, base);
  if (!change.changed.length) console.log(`nothing changed since ${base}: no tests`);
  else {
    const graph = readGraph(root, change.changed);
    const selection = select({ ...change, graph });
    const route = new Map([...graph.text.keys()].filter(f => f.startsWith(ROUTE)).map(f => [f, readFileSync(join(root, f), 'utf8').replaceAll('\r\n', '\n')]));
    const legs = legsOf({ route, lines: change.lines, known: readGroups(root) });
    const total = [...graph.text.keys()].filter(f => graph.isTest(f)).length;
    const out = report({ selection, base, legs, total });
    if (argv.includes('--json')) console.log(JSON.stringify({ base, all: selection.all, play: Object.fromEntries(selection.play), far: [...selection.far.keys()], node: selection.node, dotnet: [...selection.dotnet], build: selection.build, legs, filter: out.filter, notes: selection.notes }, null, 2));
    else console.log(`${change.changed.length} file(s) changed since ${base} (${change.from.slice(0, 10)})\n\n${out.text}`);
  }
}
