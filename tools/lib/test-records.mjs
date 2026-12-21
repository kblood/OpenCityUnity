// What a Unity test run proved, kept machine-wide so that no lane proves it twice (lane test-diet).
//   gateKey       names a run by what decides its result: the tree without the files no editor job reads, the platform
//                 and the argv. The kits, city export and car models are in the tree as locks with sha256.
//   PassLedger    one small JSON per run under <slots root>/.passed/ (kept 14 days): what passed is not run again on the same
//                 files; what failed gets one rerun, of the failed tests alone, to tell a flake from a fault. Next to it, runs/<job>.json
//                 has every test's result and seconds with the commit; it outlives the lane's worktree.
//   testTimes / overBudget   the durations in a results.xml, and the PlayMode tests past the budget.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { existsSync, mkdirSync, readFileSync, readdirSync, renameSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

/** A PlayMode test may take this long (s) by default; a slower one carries [Category("Full")] and its reason. */
export const TEST_BUDGET_S = 20;
/** Past this many budgets the run fails, when the PC was not loaded; otherwise it is only listed: the same test took 32 s on a quiet PC and 1038 s on a busy one. */
export const TEST_BUDGET_FAIL = 2;
/** From this share of busy processor time on, a slow test says more about the PC than about the test. */
export const LOADED = 0.8;
export const FULL_CATEGORY = 'Full';
const KEEP_DAYS = 14;

/** Files that no editor test and no build reads: a change in them alone leaves an earlier pass standing. */
export const NOT_READ = [/^docs\//, /^[^/]+\.md$/, /^\.github\//, /^tools\/tests\//, /^tools\/lib\//, /^tools\/(unity-run|play-smoke|version-run|tests-for)\.mjs$/];

/** The hash of a commit's files, leaving out NOT_READ. */
export function sourceHash(root, commit, { lsTree = defaultLsTree } = {}) {
  const hash = createHash('sha256');
  for (const line of lsTree(root, commit)) {
    const path = line.slice(line.indexOf('\t') + 1);
    if (!NOT_READ.some(re => re.test(path))) hash.update(line).update('\n');
  }
  return hash.digest('hex').slice(0, 24);
}

function defaultLsTree(root, commit) {
  return execFileSync('git', ['-C', root, 'ls-tree', '-r', '-z', commit], { encoding: 'utf8', windowsHide: true, maxBuffer: 1 << 28 }).split('\0').filter(Boolean);
}

export function gateKey({ source, platform, argv }) {
  return createHash('sha256').update(JSON.stringify([source, platform, argv])).digest('hex').slice(0, 24);
}

export class PassLedger {
  constructor(dir, { now = () => Date.now() } = {}) { this.dir = dir; this.now = now; }

  file(key) { return join(this.dir, `${key}.json`); }

  /** The pass under `key`, or null (none, too old, or its results are gone: `needs` is a file that must still exist). */
  find(key) {
    let entry = null;
    try { entry = JSON.parse(readFileSync(this.file(key), 'utf8')); } catch { return null; }
    if (!entry || this.now() - entry.time > KEEP_DAYS * 86400_000) return null;
    return entry.failed || (entry.needs && !existsSync(entry.needs)) ? null : entry;
  }

  /** The failed run under `key`: { failed: [test names], runs }, or null. */
  failure(key) {
    let entry = null;
    try { entry = JSON.parse(readFileSync(this.file(key), 'utf8')); } catch { return null; }
    return entry?.failed && this.now() - entry.time <= KEEP_DAYS * 86400_000 ? entry : null;
  }

  /** Every test of a run, for later: which commit, which result, how long. */
  record(job, entry) {
    const dir = join(this.dir, 'runs');
    mkdirSync(dir, { recursive: true });
    writeFileSync(join(dir, `${job}.json`), JSON.stringify({ job, time: this.now(), ...entry }));
    this.sweep(dir);
  }

  add(key, entry) {
    mkdirSync(this.dir, { recursive: true });
    const tmp = join(this.dir, `.${key}.${process.pid}.tmp`);
    writeFileSync(tmp, JSON.stringify({ ...entry, key, time: this.now() }, null, 2));
    renameSync(tmp, this.file(key));
    this.sweep(this.dir);
  }

  sweep(dir) {
    for (const name of readdirSync(dir)) {
      const file = join(dir, name);
      try { const s = statSync(file); if (s.isFile() && this.now() - s.mtimeMs > KEEP_DAYS * 86400_000) rmSync(file, { force: true }); } catch { /* another run took it */ }
    }
  }
}

/** A -testFilter (regex) for exactly these tests; null when it gets too long. unity-run's argv allows no quotes or brackets, so they become ".*". */
export function filterFor(names, max = 600) {
  const text = [...new Set(names.map(n => n.replace(/[^\w.]+/g, '.*').replace(/(\.\*)+$/, '')))].join('|');
  return text && text.length <= max ? text : null;
}

const unescape = text => text.replaceAll('&quot;', '"').replaceAll('&lt;', '<').replaceAll('&gt;', '>').replaceAll('&apos;', "'").replaceAll('&amp;', '&');

/** Every test case of an NUnit results.xml: { name, seconds, result, full }. */
export function testTimes(xml) {
  const out = [];
  const fixtures = []; // Category("Full") on the class or method covers its cases
  const tag = /<(test-suite|test-case)\b([^>]*?)(\/?)>|<\/(test-suite|test-case)>|<property name="Category" value="([^"]*)"/g;
  for (let m; (m = tag.exec(xml));) {
    if (m[5] !== undefined) { if (m[5] === FULL_CATEGORY && fixtures.length) fixtures.at(-1).full = true; continue; }
    if (m[4]) { const done = fixtures.pop(); if (done?.test) out.push({ name: done.name, seconds: done.seconds, result: done.result, full: fixtures.some(f => f.full) || done.full === true }); continue; }
    const attr = name => unescape(new RegExp(`\\b${name}="([^"]*)"`).exec(m[2])?.[1] ?? '');
    const node = { test: m[1] === 'test-case', name: attr('fullname'), seconds: Number(attr('duration') || 0), result: attr('result'), full: false };
    if (m[3]) { if (node.test) out.push({ name: node.name, seconds: node.seconds, result: node.result, full: fixtures.some(f => f.full) }); } else fixtures.push(node);
  }
  return out;
}

/** The tests past the budget without the Full category, slowest first; `fail` when one is past TEST_BUDGET_FAIL budgets. */
export function overBudget(tests, budget = TEST_BUDGET_S) {
  const slow = tests.filter(t => !t.full && t.seconds > budget).sort((a, b) => b.seconds - a.seconds);
  return { slow, fail: slow.some(t => t.seconds > budget * TEST_BUDGET_FAIL) };
}
