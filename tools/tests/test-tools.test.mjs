// node --test tools/tests/test-tools.test.mjs   (no Unity, no GPU): tests-for, play-smoke, version-run, the pass ledger
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { PassLedger, filterFor, gateKey, overBudget, sourceHash, testTimes } from '../lib/test-records.mjs';
import { countsOf, groupsOf, playSmoke, playerArgs, readGroups, refusal, runName } from '../play-smoke.mjs';
import { commandsOf, meet, planOf, readParts, suspects } from '../batch-check.mjs';
import { CodeGraph, assemblySight, blobs, changeOf, changedKits, changedLines, filterOf, legsOf, readGraph, resourceOf, select } from '../tests-for.mjs';
import { afterFailure, busyShare, coveredBy, judgeTests, leaveOutFull, normalizeUnityArgs } from '../unity-run.mjs';
import { pending, runSteps, stepsOf } from '../version-run.mjs';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const temp = fn => async t => { const dir = mkdtempSync(join(tmpdir(), 'ocu-tools-')); try { await fn(dir, t); } finally { rmSync(dir, { recursive: true, force: true }); } };

// ---- tests-for ----

const A = 'Assets/OpenCity/';
const cs = (name, body = '') => `namespace X\n{\n    public class ${name}\n    {\n        ${body}\n    }\n}\n`;
const small = extra => new CodeGraph(new Map([
  [`${A}Session/Door.cs`, cs('Door')],
  [`${A}Session/Car.cs`, cs('Car', 'Door d; // Engine')],
  [`${A}Session/Town.cs`, cs('Town', 'Car c;')],
  [`${A}Vehicles/Engine.cs`, cs('Engine', 'object clip = Resources.Load("CarEntry/veh_" + 1);')],
  [`${A}Vehicles/Lonely.cs`, cs('Lonely')],
  [`${A}Radio/Tune.cs`, `using GameSystems.Radio;\n${cs('Tune')}`],
  [`${A}Tests/PlayMode/DoorTests.cs`, cs('DoorTests', 'Door d;')],
  [`${A}Tests/PlayMode/CarTests.cs`, cs('CarTests', 'Car d;')],
  [`${A}Tests/PlayMode/TownTests.cs`, cs('TownTests', 'Town d;')],
  [`${A}Tests/PlayMode/EngineTests.cs`, cs('EngineTests', 'Rig r;')],
  [`${A}Tests/PlayMode/Rig.cs`, cs('Rig', 'Engine e;')],
  [`${A}Tests/PlayMode/TuneTests.cs`, cs('TuneTests', 'Tune e;')],
  ...(extra ?? []),
]));
const pick = (changed, more = {}) => select({ changed: changed.map(c => (typeof c === 'string' ? { path: c } : c)), graph: small(more.extra), ...more });
const names = s => [...s.play.keys()].sort();

test('tests-for: a C# change selects the tests near it, says what it left out and why each is there', () => {
  const s = pick([`${A}Session/Door.cs`]);
  assert.deepEqual(names(s), ['CarTests', 'DoorTests']);
  assert.deepEqual(s.play.get('CarTests'), ['Door <- Car <- CarTests']);
  assert.deepEqual([...s.far.keys()], ['TownTests'], 'further off is named, not dropped in silence');
  assert.equal(s.all, null);
  assert.match(s.build, /player code/);
  assert.deepEqual(names(pick([`${A}Tests/PlayMode/Rig.cs`])), ['EngineTests'], 'a test helper selects its users');
  assert.deepEqual(names(pick([`${A}Tests/PlayMode/TownTests.cs`])), ['TownTests']);
});

test('tests-for: shared and unknown files widen the selection', () => {
  assert.deepEqual(names(pick([`${A}Session/Door.cs`], { shared: 2 })), ['CarTests', 'DoorTests', 'TownTests'], 'a file with many users takes every test that reaches it');
  for (const path of ['ProjectSettings/Physics.asset', 'Packages/manifest.json', `${A}Settings/Urp.asset`, `${A}Audio/Resources/Unheard/of.ogg`, 'Assets/New/thing.bin', `${A}Session/NotInTheGraph.cs`]) {
    assert.ok(pick([path]).all, `${path} runs everything`);
  }
  assert.ok(pick([`${A}Session/Door.cs`, 'ProjectSettings/Physics.asset']).all, 'one unknown file is enough');
  assert.ok(pick([], { kits: ['com.gamesystems.nobody'] }).all, 'a kit nobody names');
});

test('tests-for: resources and kits go through the code that names them; docs and comments need nothing', () => {
  assert.equal(resourceOf(`${A}Vehicles/Resources/CarEntry/veh_mote.bytes`), 'CarEntry/veh_mote');
  assert.deepEqual(names(pick([`${A}Vehicles/Resources/CarEntry/veh_mote.bytes`])), ['EngineTests']);
  assert.deepEqual(names(pick([], { kits: ['com.gamesystems.radio'] })), ['TuneTests']);
  const none = pick(['docs/BACKLOG.md', 'README.md', { path: `${A}Session/Door.cs`, code: false }]);
  assert.equal(none.play.size, 0);
  assert.equal(none.all, null);
  assert.equal(none.build, null);
  assert.ok(pick(['tools/x.mjs']).node);
  assert.deepEqual([...pick(['tools/dotnet/OpenCity.Crowd.Tests/a.cs']).dotnet], ['OpenCity.Crowd.Tests']);
  assert.deepEqual(changedKits('{"packages":[{"name":"a","v":1},{"name":"b","v":1}]}', '{"packages":[{"name":"a","v":2},{"name":"b","v":1},{"name":"c"}]}'), ['a', 'c']);
});

test('tests-for: an edge needs the assembly reference too', () => {
  const sees = assemblySight(new Map([['A/a.asmdef', { name: 'A', references: ['B'] }], ['B/b.asmdef', { name: 'B', references: [] }], ['A/In/c.asmdef', { name: 'C' }]]));
  assert.ok(sees('A/x.cs', 'B/y.cs'));
  assert.ok(!sees('B/y.cs', 'A/x.cs'));
  assert.ok(!sees('A/In/x.cs', 'B/y.cs'), 'the innermost asmdef counts');
  assert.ok(sees('Elsewhere/x.cs', 'A/x.cs'), 'unknown: kept');
});

test('tests-for: legs from the route lines that changed; filters stay short', () => {
  assert.deepEqual(changedLines('@@ -1,2 +3,2 @@ x\n@@ -9 +12 @@\n@@ -20,3 +22,0 @@'), [3, 4, 12, 22]);
  const text = '            IEnumerator Run()\n            {\n                if (!Failed && !skip.Contains("dealer")) yield return DealerLeg();\n                if (!skip.Contains("harm")) yield return AmongCalmWalkers(Harm);\n            }\n            IEnumerator DealerLeg()\n            {\n                a\n            }\n            IEnumerator Harm()\n            {\n                b';
  const known = [{ name: 'g', legs: ['dealer', 'harm'] }];
  assert.deepEqual(legsOf({ route: new Map([['r', text]]), lines: new Map([['r', [8]]]), known }), ['dealer']);
  assert.deepEqual(legsOf({ route: new Map([['r', text]]), lines: new Map([['r', [12, 3]]]), known }), ['harm']);
  assert.equal(filterOf(['B', 'A']), 'A|B');
  assert.equal(filterOf(Array.from({ length: 60 }, (_, i) => `SomeLongTestClass${i}`)), null);
});

test('tests-for: on this checkout, the car dealer selects its tests and the graph finds every PlayMode class', () => {
  const graph = readGraph(ROOT);
  const s = select({ changed: [{ path: `${A}Session/CarDealerHost.cs` }], graph });
  assert.ok(s.play.has('CarDealerTests'));
  assert.ok(select({ changed: [{ path: `${A}Vehicles/Runtime/CarOverlapProbe.cs` }], graph }).play.has('CarEntryRunTests'));
});

// ---- play-smoke ----

const known = [{ name: 'core', legs: ['walk', 'harm'] }, { name: 'shops', legs: ['shops', 'dealer'] }];
const ask = more => refusal({ code: 'c1', known, ...more });

test('play-smoke: one own leg on HIGH once; groups, tiers and repeats are refused without --version-run', () => {
  assert.equal(ask({ legs: ['dealer'] }), null);
  assert.equal(ask({ groups: ['shops'] }), null);
  assert.match(ask({}), /which leg/);
  assert.match(ask({ groups: ['core', 'shops'] }), /several groups/);
  assert.match(ask({ groups: ['all'] }), /several groups/);
  assert.match(ask({ legs: ['dealer'], tier: 'MINIMAL' }), /HIGH only/);
  assert.match(ask({ legs: ['nope'] }), /unknown: nope/);
  const ledger = [{ kind: 'run', code: 'c1', run: 'legs:dealer,shops', tier: 'HIGH', result: true, lane: 'x', time: 0, exit: 0, out: 'o' }];
  assert.match(ask({ legs: ['shops', 'dealer'], ledger }), /already ran/, 'whatever the order');
  assert.equal(ask({ legs: ['shops', 'dealer'], ledger, code: 'c2' }), null, 'a fix is new code');
  assert.equal(ask({ legs: ['shops', 'dealer'], ledger: [{ ...ledger[0], result: false }] }), null, 'a job the farm lost does not count');
  for (const more of [{ groups: ['core', 'shops'] }, { groups: ['shops'], tier: 'MINIMAL' }, { legs: ['shops', 'dealer'], ledger }]) assert.equal(ask({ ...more, versionRun: true }), null);
  assert.equal(runName({ legs: ['b', 'a', 'b'] }), 'legs:a,b');
});

test('play-smoke: the run is marked for the player, written to the ledger and counted per lane', temp(async dir => {
  const args = playerArgs({ legs: ['dealer'], tier: 'HIGH', out: 'test-results/x' });
  assert.ok(args.includes('--via=play-smoke') && args.includes('--legs=dealer'));
  const ledgerFile = join(dir, 'ledger.jsonl'), build = join(dir, 'win64-0000000000.zip');
  writeFileSync(build, '');
  let started = 0;
  const run = options => playSmoke({ lane: 'l1', build, out: 'nowhere', ...options }, { root: ROOT, ledgerFile, start: async () => { started += 1; return 0; } });
  assert.equal(await run({ legs: 'dealer' }), 0);
  assert.equal(await run({ group: 'core,shops' }), 2);
  assert.equal(await run({ legs: 'dealer', tier: 'MINIMAL' }), 2);
  assert.equal(started, 1);
  const [mine] = countsOf(readFileSync(ledgerFile, 'utf8').trim().split('\n').map(l => JSON.parse(l)));
  assert.deepEqual([mine.lane, mine.looks, mine.version, mine.refused], ['l1', 1, 0, 2]);
}));

test('play-smoke: the groups are read from the route, every leg in a group, and the player refuses a run without the marker', () => {
  const groups = readGroups(ROOT);
  assert.ok(groups.length >= 6 && groups.every(g => g.legs.length));
  const route = readFileSync(join(ROOT, 'Assets/OpenCity/Session/PlaySessionRoute.cs'), 'utf8');
  const legs = new Set(groups.flatMap(g => g.legs));
  for (const [, key] of route.matchAll(/skip\.Contains\("([\w-]+)"\)/g)) assert.ok(legs.has(key), key);
  assert.match(route, /Refusal\(ctx\.Option\("via"\)\)/);
  assert.throws(() => groupsOf('nothing'));
});

// ---- the pass ledger and the budget ----

test('unity-run: the Full category is left out unless asked for; a wider pass covers a filter, never the other way', () => {
  const job = argv => normalizeUnityArgs(argv);
  const play = ['-runTests', '-testPlatform', 'PlayMode'];
  assert.deepEqual(leaveOutFull(job(play), false).unity.slice(-2), ['-testCategory', '!Full']);
  assert.deepEqual(leaveOutFull(job(play), true).unity, play);
  assert.deepEqual(leaveOutFull(job([...play, '-testCategory', 'Full']), false).unity, [...play, '-testCategory', 'Full']);
  const covers = coveredBy(leaveOutFull(job([...play, '-testFilter', 'CarJack']), false)).map(a => a.join(' '));
  assert.deepEqual(covers, ['-runTests -testPlatform PlayMode -testFilter CarJack -testCategory !Full', '-runTests -testPlatform PlayMode -testCategory !Full', '-runTests -testPlatform PlayMode']);
  assert.equal(coveredBy(job(play)).length, 1, 'the whole suite is covered by nothing else');
  assert.equal(coveredBy(job(['-executeMethod', 'OpenCity.EditorTools.Ci.ImportCity'])), null);
  assert.deepEqual(coveredBy(job(['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/w', '--dev'])), [['-executeMethod', 'OpenCity.EditorTools.Ci.BuildWindows', '--', '--out', 'Builds/w', '--dev']]);
});

test('pass ledger: docs do not change the key, any other file does; old and lost passes are none', temp(dir => {
  const tree = more => ['100644 blob aa\tAssets/a.cs', '100644 blob bb\tdocs/BACKLOG.md', ...more];
  const hash = list => sourceHash('.', 'x', { lsTree: () => list });
  assert.equal(hash(tree([])), hash(['100644 blob aa\tAssets/a.cs', '100644 blob cc\tdocs/BACKLOG.md', '100644 blob dd\tREADME.md']));
  for (const path of ['Assets/b.cs', 'kits.lock.json', 'ProjectSettings/p.asset', 'tools/golden/x.json', 'tools/fetch-kits.mjs', 'Assets/OpenCity/notes.md']) assert.notEqual(hash(tree([])), hash(tree([`100644 blob ee\t${path}`])), path);
  assert.notEqual(gateKey({ source: 's', platform: 'PlayMode', argv: ['a'] }), gateKey({ source: 's', platform: 'EditMode', argv: ['a'] }));
  let now = Date.now();
  const ledger = new PassLedger(join(dir, 'p'), { now: () => now });
  const zip = join(dir, 'b.zip');
  writeFileSync(zip, '');
  assert.equal(ledger.find('k'), null);
  ledger.add('k', { job: 'j', needs: zip });
  assert.equal(ledger.find('k').job, 'j');
  rmSync(zip);
  assert.equal(ledger.find('k'), null, 'its build is gone');
  ledger.add('m', { job: 'j' });
  now += 15 * 86400_000;
  assert.equal(ledger.find('m'), null);
  assert.ok(existsSync(ledger.file('m')));
}));

test('budget: slow PlayMode tests are listed, far over fails, Full is exempt, no test at all fails', () => {
  const xml = `<test-run><test-suite type="TestFixture" fullname="A"><test-case fullname="A.One(&quot;x&quot;)" result="Passed" duration="21.5" /><test-case fullname="A.Two" result="Passed" duration="3"><properties><property name="Category" value="Full" /></properties></test-case>
    <test-suite type="ParameterizedMethod" fullname="A.Grid"><properties><property name="Category" value="Full" /></properties><test-case fullname="A.Grid(1)" result="Passed" duration="300"><output>x</output></test-case></test-suite></test-suite></test-run>`;
  const tests = testTimes(xml);
  assert.deepEqual(tests.map(t => [t.name, t.seconds, t.full]), [['A.One("x")', 21.5, false], ['A.Two', 3, true], ['A.Grid(1)', 300, true]]);
  assert.deepEqual(overBudget(tests).slow.map(t => t.name), ['A.One("x")']);
  assert.equal(judgeTests({ platform: 'PlayMode', tests }).problem, null, 'listed, not failed: a loaded machine doubles a time');
  assert.match(judgeTests({ platform: 'PlayMode', tests: [{ name: 'B', seconds: 41, full: false }] }).problem, /over 40 s/);
  assert.equal(judgeTests({ platform: 'PlayMode', tests: [{ name: 'B', seconds: 41, full: false }], busy: 0.95 }).problem, null, 'a loaded PC: listed only');
  const cpu = (idle, user) => [{ times: { user, nice: 0, sys: 0, irq: 0, idle } }];
  assert.equal(busyShare(cpu(10, 10), cpu(20, 40)), 0.75);
  assert.equal(judgeTests({ platform: 'EditMode', tests: [{ name: 'B', seconds: 41, full: false }] }).problem, null);
  assert.match(judgeTests({ platform: 'PlayMode', tests: [] }).problem, /no test matched/);
});

test('unity-run: a failed job gets one rerun of its failed tests, then none until the code changes', temp(dir => {
  const ledger = new PassLedger(join(dir, 'p'));
  const job = normalizeUnityArgs(['-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'CarJack']);
  assert.equal(afterFailure(job, ledger.failure('k')), null);
  const failed = ['OpenCity.Tests.CarJackTests.Pull("mote_hatch",20)', 'OpenCity.Tests.CarJackTests.Run'];
  ledger.add('k', { job: 'j1', failed, runs: 1 });
  assert.equal(ledger.find('k'), null, 'a failure is no pass');
  const filter = 'OpenCity.Tests.CarJackTests.Pull.*mote_hatch.*20|OpenCity.Tests.CarJackTests.Run';
  assert.deepEqual(afterFailure(job, ledger.failure('k')).rerun.unity.slice(-2), ['-testFilter', filter]);
  assert.ok(failed.every(n => new RegExp(filter).test(n)));
  normalizeUnityArgs(['-runTests', '-testPlatform', 'PlayMode', '-testFilter', filter]); // the runner takes it
  const whole = normalizeUnityArgs(['-runTests', '-testPlatform', 'PlayMode']);
  assert.deepEqual(afterFailure(whole, ledger.failure('k')).rerun.unity.slice(-2), ['-testFilter', filter]);
  assert.equal(filterFor(Array.from({ length: 90 }, (_, i) => `OpenCity.Tests.Long.Name${i}`)), null, 'too many: the whole job again');
  ledger.add('k', { job: 'j2', failed, runs: 2 });
  assert.match(afterFailure(job, ledger.failure('k')).refuse, /failed twice.*j2/);
  ledger.add('k', { job: 'j3' });
  assert.equal(ledger.failure('k'), null);
  ledger.record('j3', { sha: 's', tests: [['A', 'Passed', 1]] });
  assert.equal(JSON.parse(readFileSync(join(dir, 'p', 'runs', 'j3.json'), 'utf8')).tests[0][1], 'Passed');
}));

// ---- batch-check ----

const picked = (play, more = {}) => ({ all: null, play: new Map(play.map(p => [p, ['x']])), far: new Map(), dotnet: new Set(), node: false, build: null, ...more });

test('batch-check: the tests where changes meet; everything meets all of the other side; own commits and resolved conflicts run whole', () => {
  assert.deepEqual(meet(picked(['A', 'B']), picked(['B', 'C'])).play, ['B']);
  assert.deepEqual(meet(picked([], { all: 'x' }), picked(['B', 'C'])).play, ['B', 'C']);
  assert.match(meet(picked([], { all: 'x' }), picked([], { all: 'y' })).all, /x; and y/);
  const pick = range => range.s;
  const none = { paths: [], s: picked([]) };
  const parts = [
    { name: 'one', own: { s: picked(['A', 'B'], { build: 'code' }) }, incoming: none, resolved: none },
    { name: 'two', own: { s: picked(['B', 'C']) }, incoming: { s: picked(['A', 'B']) }, resolved: none },
    { name: 'three', own: { s: picked(['E']) }, incoming: { s: picked(['A', 'B', 'C']) }, resolved: { paths: ['f'], s: picked(['F']) } },
    { name: 'fix', direct: { s: picked(['D']) } },
  ];
  const plan = planOf(parts, pick);
  assert.deepEqual([...plan.play.keys()].sort(), ['B', 'D', 'F']);
  assert.deepEqual(suspects(plan, 'B'), ['one', 'two']);
  assert.deepEqual(commandsOf(plan, { build: true }).map(c => c.id), ['EditMode', 'PlayMode', 'build']);
  assert.deepEqual(commandsOf(plan).at(-1).argv.slice(-2), ['-testFilter', 'B|D|F']);
  assert.deepEqual(commandsOf(planOf(parts.slice(0, 1), pick)).map(c => c.id), ['EditMode'], 'one branch alone was proved in its lane');
});

test('batch-check: the parts are read from the merges, a resolved conflict too', temp(dir => {
  const git = (...args) => execFileSync('git', ['-C', dir, '-c', 'user.name=t', '-c', 'user.email=t@example.invalid', '-c', 'commit.gpgsign=false', '-c', 'core.autocrlf=false', ...args], { encoding: 'utf8', windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
  const put = (file, text) => { mkdirSync(join(dir, 'Assets'), { recursive: true }); writeFileSync(join(dir, 'Assets', file), text); git('add', '-A'); git('commit', '-qm', `put ${file}`); };
  git('init', '-q', '-b', 'main');
  put('a.cs', 'class A {}\n');
  git('branch', 'base');
  git('switch', '-qc', 'lane/two'); put('a.cs', 'class A { int two; }\n'); put('two.cs', 'class Two {}\n');
  git('switch', '-qc', 'lane/one', 'base'); put('a.cs', 'class A { int one; }\n');
  git('switch', '-qc', 'land/1', 'base');
  git('merge', '-q', '--no-ff', '-m', 'Merge lane/one: x', 'lane/one');
  try { git('merge', '-q', '--no-ff', 'lane/two'); } catch { /* the conflict */ }
  writeFileSync(join(dir, 'Assets', 'a.cs'), 'class A { int one, two; }\n');
  git('add', '-A'); git('commit', '-qm', 'Merge lane/two');
  put('fix.cs', 'class Fix {}\n');
  const parts = readParts(dir, 'base');
  assert.deepEqual(parts.map(p => p.name.replace(/^\w{8} /, '')), ['one', 'two', 'put fix.cs']);
  assert.deepEqual(parts[0].own.paths, ['Assets/a.cs']);
  assert.deepEqual(parts[0].incoming.paths, []);
  assert.deepEqual(parts[1].own.paths, ['Assets/a.cs', 'Assets/two.cs']);
  assert.deepEqual(parts[1].incoming.paths, ['Assets/a.cs']);
  assert.deepEqual([parts[0].resolved.paths, parts[1].resolved.paths], [[], ['Assets/a.cs']]);
  assert.deepEqual(parts[2].direct.paths, ['Assets/fix.cs']);
  const change = changeOf(dir, parts[1].own);
  assert.deepEqual(change.changed.map(c => [c.path, c.code]), [['Assets/a.cs', true], ['Assets/two.cs', true]]);
  assert.equal(blobs(dir, ['base:Assets/a.cs', 'base:no/such file.cs', 'lane/two:Assets/two.cs']).size, 2);
}));

// ---- version-run ----

test('version-run: smokes wait for the build, a failure does not stop the rest, a second run only does what is left', async () => {
  const steps = stepsOf(known);
  assert.equal(steps.length, 3 + known.length * 2);
  const state = { steps: {} }, ran = [];
  let gpu = 0, most = 0;
  const run = bad => async step => {
    ran.push(step.id);
    if (step.lane === 'gpu') { assert.equal(state.steps.build.status, 'passed'); gpu += 1; most = Math.max(most, gpu); }
    await new Promise(done => setTimeout(done, 2));
    if (step.lane === 'gpu') gpu -= 1;
    if (step.id === bad) throw new Error('broken');
    return { ok: true };
  };
  await runSteps(pending(steps, state), state, { run: run('smoke:core:HIGH') });
  assert.equal(ran.length, steps.length);
  assert.equal(most, 1, 'one GPU job at a time');
  assert.deepEqual([state.steps['smoke:core:HIGH'].status, state.steps['smoke:core:HIGH'].problem], ['failed', 'broken']);
  assert.deepEqual(pending(steps, state).map(s => s.id), ['smoke:core:HIGH']);
  state.steps.playmode.status = 'running'; // the run was killed in the middle of it
  assert.deepEqual(pending(steps, state).map(s => s.id), ['playmode', 'smoke:core:HIGH']);
  const none = { steps: {} };
  await runSteps(pending(steps, none), none, { run: async s => ({ ok: s.id !== 'build' }) });
  assert.equal(none.steps['smoke:core:HIGH'].status, 'blocked');
  assert.equal(none.steps.playmode.status, 'passed');
  assert.deepEqual(pending(steps, { steps: {} }, ['smoke:shops:HIGH']).map(s => s.id), ['build', 'smoke:shops:HIGH'], 'a step brings what it needs');
});
