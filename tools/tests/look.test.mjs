// node --test tools/tests   (no Unity, no GPU): lane U2's lints and generators.
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { BUILTIN_SKYBOX, URP_LIT, checkMaterials } from '../check-materials.mjs';
import { checkLedger } from '../check-asset-ledger.mjs';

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

test('the repository passes its material and ledger lints, and the look assets are generated', () => {
  for (const tool of ['tools/check-materials.mjs', 'tools/check-asset-ledger.mjs']) {
    const run = spawnSync(process.execPath, [join(root, tool)], { encoding: 'utf8' });
    assert.equal(run.status, 0, `${tool}\n${run.stderr}${run.stdout}`);
  }
  const make = spawnSync(process.execPath, [join(root, 'tools', 'look', 'make-assets.mjs'), '--check'], { encoding: 'utf8' });
  assert.equal(make.status, 0, make.stderr + make.stdout);
});
