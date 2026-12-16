#!/usr/bin/env node
// Lane aim-weapons (BACKLOG 5): the weapons the game ships, from GameSystems export/weapons at a pinned commit. Copies each
// weapon's LOD0 GLB (MIT or CC0-1.0, original fictional designs, export/weapons/CREDITS.json) into
// Assets/OpenCity/Weapons/Resources/WeaponModels/<id>.glb (imported by OpenCity.EditorTools.Vehicles.GlbImporter), writes
// the manifest subset the game reads (Assets/OpenCity/Weapons/Resources/WeaponData/weapons.json, schema
// gamesystems.weapon-manifest.v1, read by GameSystems.Weapons.WeaponManifest) and pins every file in asset-ledger.json.
// The GLBs are small (0.1-0.3 MB), so they are committed, not fetched.
//
//   node tools/weapons/import-weapons.mjs --from <GameSystems checkout> [--ref <commit>] [--ids kestrel,brant,corvid]
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
const MODELS = 'Assets/OpenCity/Weapons/Resources/WeaponModels';
const DATA = 'Assets/OpenCity/Weapons/Resources/WeaponData/weapons.json';
/** Slots 1, 2, 3 (BACKLOG 5: pistol, shotgun, rifle first; the rest of the 25 later). */
export const SLICE = ['kestrel', 'brant', 'corvid'];
const LICENCES = ['MIT', 'CC0-1.0'];

const argv = process.argv.slice(2);
const opt = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
const from = opt('--from');
if (!from) { console.error('import-weapons: --from <GameSystems checkout>'); process.exit(2); }
const ref = opt('--ref') ?? 'HEAD';
const ids = (opt('--ids') ?? SLICE.join(',')).split(',');
const git = (...args) => execFileSync('git', ['-C', resolve(from), ...args], { windowsHide: true, maxBuffer: 1 << 28 });
const commit = git('rev-parse', `${ref}^{commit}`).toString().trim();
const show = path => git('show', `${commit}:${path}`);
const sha = bytes => createHash('sha256').update(bytes).digest('hex');

const manifest = JSON.parse(show('export/weapons/manifest.json').toString());
const credits = JSON.parse(show('export/weapons/CREDITS.json').toString());
const weapons = ids.map(id => {
  const w = manifest.weapons.find(x => x.id === id);
  if (!w) throw new Error(`export/weapons/manifest.json has no ${id}`);
  if (!LICENCES.includes(w.licence)) throw new Error(`${id}: licence ${w.licence} is not ${LICENCES.join(' or ')}`);
  return { ...w, lods: w.lods.slice(0, 1) };
});

mkdirSync(join(ROOT, MODELS), { recursive: true });
mkdirSync(join(ROOT, DATA, '..'), { recursive: true });
const pins = {};
for (const w of weapons) {
  const bytes = show(`export/weapons/${w.lods[0].file}`);
  const path = `${MODELS}/${w.id}.glb`;
  writeFileSync(join(ROOT, path), bytes);
  pins[path] = sha(bytes);
}
const data = {
  schema: manifest.schema,
  note: `Written by tools/weapons/import-weapons.mjs from GameSystems ${commit} export/weapons/manifest.json: the weapons the game ships, LOD0 only (WeaponModels/<id>.glb). Do not edit.`,
  source: { repo: 'https://github.com/kblood/GameSystems.git', commit },
  units: manifest.units, frame: manifest.frame,
  weapons,
};
writeFileSync(join(ROOT, DATA), `${JSON.stringify(data, null, 2)}\n`);

const ledgerPath = join(ROOT, 'asset-ledger.json');
const ledger = JSON.parse(readFileSync(ledgerPath, 'utf8'));
const paths = Object.keys(pins);
const entry = {
  paths,
  licence: 'MIT',
  author: weapons.map(w => `${w.name}: ${credits.assets[w.id]?.author ?? w.provenance?.author}`).join('; '),
  source: `GameSystems export/weapons at ${commit} (${weapons.map(w => w.lods[0].file).join(', ')}); designs ${weapons.map(w => w.provenance?.source).join(', ')}`,
  notes: 'Original fictional firearms (no real makes, models or trademarks; export/weapons/CREDITS.json). Copied byte for byte by tools/weapons/import-weapons.mjs.',
  processing: 'none',
  sha256: pins,
};
const at = ledger.entries.findIndex(e => (e.paths ?? []).some(p => p.startsWith(MODELS)));
if (weapons.some(w => w.licence !== 'MIT')) throw new Error('mixed licences need one ledger entry per licence');
if (at >= 0) ledger.entries[at] = entry; else ledger.entries.push(entry);
writeFileSync(ledgerPath, `${JSON.stringify(ledger, null, 2)}\n`);
console.log(`import-weapons: ${ids.join(', ')} at ${commit.slice(0, 10)}`);
