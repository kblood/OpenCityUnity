// node --test tools/tests   (no Unity, no GPU): lane U2's lints and generators.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { BUILTIN_SKYBOX, KIT_GRAPHS, URP_LIT, checkMaterials } from '../check-materials.mjs';
import { check as checkLedgerRepo, checkLedger } from '../check-asset-ledger.mjs';
import { FIELDS, SCHEMA as FAR_SCHEMA } from '../look/far-field.mjs';
import { gunzipSync } from 'node:zlib';

const root = join(dirname(fileURLToPath(import.meta.url)), '..', '..');
const mat = shader => `%YAML 1.1\n--- !u!21 &2100000\nMaterial:\n  m_Shader: ${shader}\n`;
const GRAPH = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa';

test('check-materials: URP Lit and URP Shader Graphs pass, anything else fails', () => {
  const files = new Map([
    ['Assets/A/Lit.mat', mat(`{fileID: 4800000, guid: ${URP_LIT}, type: 3}`)],
    ['Assets/A/Graph.mat', mat(`{fileID: -6465566751694194690, guid: ${GRAPH}, type: 3}`)],
    ['Assets/A/G.shadergraph', '{"m_Type": "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget"}'],
    ['Assets/A/G.shadergraph.meta', `fileFormatVersion: 2\nguid: ${GRAPH}\n`],
  ]);
  assert.deepEqual(checkMaterials(files), []);
  files.set('Assets/A/Standard.mat', mat('{fileID: 46, guid: 0000000000000000f000000000000000, type: 0}'));
  files.set('Assets/A/Sky.mat', mat('{fileID: 106, guid: 0000000000000000f000000000000000, type: 0}'));
  const problems = checkMaterials(files);
  assert.equal(problems.length, 2);
  assert.match(problems.join('\n'), /Standard\.mat: shader 0{16}f0{15} is neither URP Lit/);
  assert.match(problems.join('\n'), /Sky\.mat/, 'a skybox outside the listed exceptions fails');
  files.set('Assets/A/G.shadergraph', '{"m_Type": "UnityEditor.ShaderGraph.BuiltInTarget"}');
  assert.match(checkMaterials(new Map([...files].filter(([p]) => !/Standard|Sky/.test(p)))).join('\n'), /no URP target/);
  assert.ok(BUILTIN_SKYBOX.test(mat('{fileID: 106, guid: 0000000000000000f000000000000000, type: 0}')));
});

test('check-materials: a GameSystems kit graph passes when kits.lock.json pins it', () => {
  const [guid, kit] = Object.entries(KIT_GRAPHS).find(([, g]) => g.path.endsWith('SG_Precipitation.shadergraph'));
  const files = new Map([['Assets/A/Rain.mat', mat(`{fileID: -6465566751694194690, guid: ${guid}, type: 3}`)]]);
  const lock = { packages: { [kit.package]: { files: { [kit.path]: 'h', [`${kit.path}.meta`]: 'h' } } } };
  assert.deepEqual(checkMaterials(files, lock), [], 'CI: the pin is enough without the fetched kit');
  assert.match(checkMaterials(files, null).join('\n'), /is not pinned by kits\.lock\.json/);
  const fetched = `Packages/${kit.package}/${kit.path}`;
  files.set(`${fetched}.meta`, `fileFormatVersion: 2\nguid: ${guid}\n`);
  files.set(fetched, '{"m_Type": "UnityEditor.Rendering.Universal.ShaderGraph.UniversalTarget"}');
  assert.deepEqual(checkMaterials(files, lock), []);
  files.set(`${fetched}.meta`, `fileFormatVersion: 2\nguid: ${GRAPH}\n`);
  assert.match(checkMaterials(files, lock).join('\n'), /another GUID/);
  // The real lock pins the graph and Rain.mat uses it.
  const real = JSON.parse(readFileSync(join(root, 'kits.lock.json'), 'utf8'));
  assert.ok(real.packages[kit.package].files[kit.path], 'kits.lock.json pins SG_Precipitation');
  assert.match(readFileSync(join(root, 'Assets/OpenCity/Look/Resources/OpenCityLook/Materials/Rain.mat'), 'utf8'), new RegExp(guid));
});

test('check-asset-ledger: entries, licences, hashes and stale paths', () => {
  const files = [
    { path: 'Assets/Look/a.jpg', sha256: () => 'h1' },
    { path: 'Assets/Look/b.mat', sha256: () => 'h2' },
    { path: 'Assets/Look/c.cs', sha256: () => 'h3' },
    { path: 'Assets/AssetStore/x.png', sha256: () => 'h4' },
  ];
  const good = { entries: [
    { paths: ['Assets/Look/a.jpg'], licence: 'CC0-1.0', author: 'a', source: 's', sha256: { 'Assets/Look/a.jpg': 'h1' } },
    { paths: ['Assets/Look/'], licence: 'MIT', author: 'a', source: 's' },
  ] };
  assert.deepEqual(checkLedger(good, files), []);
  assert.match(checkLedger({ entries: [] }, files).join('\n'), /Assets\/Look\/a\.jpg: no entry/);
  assert.doesNotMatch(checkLedger({ entries: [] }, files).join('\n'), /c\.cs|AssetStore/, 'code and Asset Store content are not ledger assets');
  const bad = { entries: [
    { paths: ['Assets/Look/'], licence: 'CC-BY-NC-4.0', author: 'a', source: 's' },
    { paths: ['Assets/Gone/'], licence: 'CC0-1.0', author: 'a', source: 's' },
    { paths: ['Assets/Look/a.jpg'], licence: 'CC0-1.0', author: 'a', source: 's', sha256: { 'Assets/Look/a.jpg': 'old' } },
  ] };
  const problems = checkLedger(bad, files).join('\n');
  assert.match(problems, /CC-BY-NC-4\.0 is not one of/);
  assert.match(problems, /Assets\/Gone\/ matches no tracked file/);
  assert.match(problems, /a\.jpg changed/);
});

test('check-asset-ledger: a pinned text file passes in a CRLF checkout (the pin is on the staged blob)', () => {
  const dir = mkdtempSync(join(tmpdir(), 'ledger-'));
  try {
    const git = (...args) => { const r = spawnSync('git', ['-C', dir, ...args], { windowsHide: true, encoding: 'utf8' }); assert.equal(r.status, 0, r.stderr); return r.stdout; };
    git('init', '--quiet');
    git('config', 'core.autocrlf', 'false');
    const text = ['MIT licence', 'line two', ''].join(String.fromCharCode(10));
    writeFileSync(join(dir, 'a.txt'), text);
    git('add', 'a.txt');
    const blob = git('rev-parse', ':a.txt').trim();
    git('rm', '--cached', '--quiet', 'a.txt');
    git('update-index', '--add', '--cacheinfo', `100644,${blob},Assets/Look/LICENSE.txt`);
    // The checkout a clone with core.autocrlf=true writes: CRLF on disk, LF in the blob.
    const sha = createHash('sha256').update(text).digest('hex');
    writeFileSync(join(dir, 'asset-ledger.json'), JSON.stringify({ entries: [
      { paths: ['Assets/Look/'], licence: 'MIT', author: 'a', source: 's', sha256: { 'Assets/Look/LICENSE.txt': sha } },
    ] }));
    mkdirSync(join(dir, 'Assets', 'Look'), { recursive: true });
    writeFileSync(join(dir, 'Assets', 'Look', 'LICENSE.txt'), text.split(String.fromCharCode(10)).join(String.fromCharCode(13, 10)));
    assert.deepEqual(checkLedgerRepo({ root: dir }).problems, []);
  } finally { rmSync(dir, { recursive: true, force: true }); }
});

test('far-field stub: the browser horizon export FarField.cs reads (rows whole, tiers growing, nothing in the imported tiles)', () => {
  const far = JSON.parse(gunzipSync(readFileSync(join(root, 'Assets/OpenCity/Look/Resources/OpenCityLook/Stub/far-field.stub.bytes'))).toString('utf8'));
  assert.equal(far.schema, FAR_SCHEMA);
  assert.deepEqual(far.fields, FIELDS);
  assert.deepEqual(far.tiers.map(t => t.name), ['MINIMAL', 'LOW', 'MEDIUM', 'HIGH']);
  assert.deepEqual(far.tiers.map(t => t.sea), [false, true, true, true], 'MINIMAL paints its sea into the land');
  assert.equal(far.masses.length % FIELDS.masses.length, 0);
  assert.equal(far.lights.length % FIELDS.lights.length, 0);
  const { ring } = far;
  assert.equal(ring.heights.length, (ring.rings + 1) * ring.segments);
  assert.equal(ring.xz.length, ring.heights.length * 2);
  assert.equal(ring.water.length, ring.heights.length);
  assert.equal(far.bay.depth.length, far.bay.xs.length * far.bay.zs.length, 'a depth per grid vertex');
  assert.equal(far.bay.inside.length, (far.bay.xs.length - 1) * (far.bay.zs.length - 1), 'an inside flag per grid cell');
  const f = FIELDS.masses.length, at = name => FIELDS.masses.indexOf(name);
  const counts = [0, 0, 0, 0];
  let crossing = 0;
  const near = (x, z) => { for (let i = 0; i < far.nearTiles.length; i += 4) if (x >= far.nearTiles[i] && x < far.nearTiles[i + 2] && z >= far.nearTiles[i + 1] && z < far.nearTiles[i + 3]) return true; return false; };
  for (let o = 0; o < far.masses.length; o += f) {
    for (let t = 0; t < 4; t++) if (far.masses[o + at('tiers')] & (1 << t)) counts[t]++;
    if (far.masses[o + at('flags')] & 4 && near(far.masses[o + at('x')], far.masses[o + at('z')])) crossing++;
  }
  // A city mass belongs to its lot's tile (far-field.js cityMasses), so only a few volumes of lots past the imported tiles
  // reach over the border; the imported tiles' own buildings are all left out.
  assert.ok(crossing < 10, `${crossing} city masses stand in an imported tile`);
  for (let t = 1; t < 4; t++) assert.ok(counts[t] > counts[t - 1], `tier ${t} keeps more masses: ${counts}`);
  // The imported tiles light their own streets; only the region's lamps on the road just past the city edge (z 700) reach in.
  let lit = 0;
  for (let o = 0; o < far.lights.length; o += 4) if (near(far.lights[o], far.lights[o + 2])) lit++;
  assert.ok(far.lights.length / 4 > 20000 && lit < 20, `${lit} far lights in the imported tiles`);
});

test('the repository passes its material and ledger lints, and the look assets are generated', () => {
  for (const tool of ['tools/check-materials.mjs', 'tools/check-asset-ledger.mjs']) {
    const run = spawnSync(process.execPath, [join(root, tool)], { windowsHide: true, encoding: 'utf8' });
    assert.equal(run.status, 0, `${tool}\n${run.stderr}${run.stdout}`);
  }
  const make = spawnSync(process.execPath, [join(root, 'tools', 'look', 'make-assets.mjs'), '--check'], { windowsHide: true, encoding: 'utf8' });
  assert.equal(make.status, 0, make.stderr + make.stdout);
});

test('builds keep the exponential fog the look hazes with (no scene in the build uses it, so automatic stripping drops it)', () => {
  // CityBoot carries the bootstrap scene's linear fog; CityLook switches to exponential fog (1 / the tier's aerial length)
  // at run time. With automatic fog stripping a player has no FOG_EXP variants and draws the city with no haze at all.
  const settings = readFileSync(join(root, 'ProjectSettings', 'GraphicsSettings.asset'), 'utf8');
  const value = key => Number(settings.split(/\r?\n/).find(line => line.trim().startsWith(`${key}:`))?.split(':')[1]);
  assert.equal(value('m_FogStripping'), 1, 'custom fog stripping');
  assert.equal(value('m_FogKeepExp'), 1, 'exponential fog kept');
  assert.equal(value('m_FogKeepLinear'), 1, 'linear fog kept (the bootstrap scene)');
});
