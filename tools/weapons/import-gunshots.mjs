#!/usr/bin/env node
// Lane shooting (BACKLOG 11): the layered gunshot sounds the game ships, from GameSystems audio/gunshots at a pinned commit.
// Every layer file there is CC0-1.0 procedural synthesis (audio/synth_gunshots.py, seeded; no recordings; licences.json).
// Copies the crack and body layers of each shipped weapon's bank, the mechanics of its mechanism and the street tail, three
// takes each, into Assets/OpenCity/Weapons/Resources/WeaponAudio/ (read by OpenCity.Weapons.GunshotAudio) and pins them in
// asset-ledger.json. The files are small (4-12 KB), so they are committed, not fetched.
//
//   node tools/weapons/import-gunshots.mjs --from <GameSystems checkout> [--ref <commit>]
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../../', import.meta.url)));
const AUDIO = 'Assets/OpenCity/Weapons/Resources/WeaponAudio';
const DATA = 'Assets/OpenCity/Weapons/Resources/WeaponData/weapons.json';
const TAILS = ['street'];

const argv = process.argv.slice(2);
const opt = name => { const i = argv.indexOf(name); return i >= 0 ? argv[i + 1] : undefined; };
const from = opt('--from');
if (!from) { console.error('import-gunshots: --from <GameSystems checkout>'); process.exit(2); }
const git = (...args) => execFileSync('git', ['-C', resolve(from), ...args], { windowsHide: true, maxBuffer: 1 << 28 });
const commit = git('rev-parse', `${opt('--ref') ?? 'HEAD'}^{commit}`).toString().trim();
const show = path => git('show', `${commit}:${path}`);
const sha = bytes => createHash('sha256').update(bytes).digest('hex');

const licences = JSON.parse(show('audio/gunshots/licences.json').toString());
const weapons = JSON.parse(readFileSync(join(ROOT, DATA), 'utf8')).weapons.filter(w => w.sounds?.bank);
const want = new Set();
for (const w of weapons) {
  for (const layer of ['crack', 'body']) want.add(`${layer}_${w.sounds.bank}`);
  if (w.sounds.mechanism) want.add(`mech_${w.sounds.mechanism}`);
}
for (const t of TAILS) want.add(`tail_${t}`);

mkdirSync(join(ROOT, AUDIO), { recursive: true });
const pins = {};
for (const f of licences.files) {
  const key = f.file.replace(/_\d+\.ogg$/, '');
  if (!want.has(key)) continue;
  if (f.licence !== 'CC0-1.0') throw new Error(`${f.file}: licence ${f.licence}`);
  const bytes = show(`audio/gunshots/${f.file}`);
  if (sha(bytes) !== f.sha256) throw new Error(`${f.file}: sha256 differs from licences.json`);
  const path = `${AUDIO}/${f.file}`;
  writeFileSync(join(ROOT, path), bytes);
  pins[path] = f.sha256;
}
for (const key of want) if (!Object.keys(pins).some(p => p.includes(`/${key}_`))) throw new Error(`audio/gunshots has no ${key}`);

const ledgerPath = join(ROOT, 'asset-ledger.json');
const ledger = JSON.parse(readFileSync(ledgerPath, 'utf8'));
const entry = {
  paths: Object.keys(pins),
  licence: 'CC0-1.0',
  author: 'GameSystems contributors (OpenCity lane S1)',
  source: `GameSystems audio/gunshots at ${commit} (audio/synth_gunshots.py, seeded procedural synthesis; licences.json)`,
  notes: 'Layered gunshot takes (crack, body, mechanics, street tail), no recordings. Copied byte for byte by tools/weapons/import-gunshots.mjs.',
  processing: 'none',
  sha256: pins,
};
const at = ledger.entries.findIndex(e => (e.paths ?? []).some(p => p.startsWith(AUDIO)));
if (at >= 0) ledger.entries[at] = entry; else ledger.entries.push(entry);
writeFileSync(ledgerPath, `${JSON.stringify(ledger, null, 2)}\n`);
console.log(`import-gunshots: ${Object.keys(pins).length} files (${[...want].join(', ')}) at ${commit.slice(0, 10)}`);
