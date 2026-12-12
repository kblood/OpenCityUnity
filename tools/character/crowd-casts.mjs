#!/usr/bin/env node
// crowd-casts: the browser build's eight ambient pedestrian rigs (OpenCity src/game/people/appearance.js PEDESTRIAN_CAST
// 0..7) as CharacterCreator settings for tools/character/export-player.mjs --preset (lane U7b). Same sex, body sliders
// (appearance.js bodySliders), hair style and garments as the browser's rigs; the colours are a reference look the Unity
// crowd recolours per walker (CrowdBody, as dress.js does): one colour per garment, primary and secondary alike, so the
// exported textures carry no second colour.
//
//   node tools/character/crowd-casts.mjs --opencity=<OpenCity checkout> [--out=tools/character/crowd-casts.json]
import { execFileSync } from 'node:child_process';
import { writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = fileURLToPath(new URL('.', import.meta.url));
const AMBIENT = 8;
// The reference look: a mid skin tone, mid brown hair, light grey garments.
export const REFERENCE = Object.freeze({ skin: '#c99a80', hairColor: '#4a3223', garment: '#b4b4b4' });

function args(argv) {
  const a = { opencity: process.env.OPENCITY_DIR, out: join(here, 'crowd-casts.json') };
  for (const w of argv) {
    const m = /^--([\w-]+)=(.*)$/.exec(w);
    if (!m || !(m[1] in a)) throw new Error(`unknown argument ${w}`);
    a[m[1]] = m[2];
  }
  if (!a.opencity) throw new Error('needs --opencity=<OpenCity checkout>');
  return a;
}

/** CharacterCreator settings (the viewer's __loadSettings format, as player-preset.json) for a cast entry. */
export function castSettings(cast, bodySliders) {
  const clothColors = Object.fromEntries(cast.outfit.map(id => [id, { primary: REFERENCE.garment, secondary: REFERENCE.garment }]));
  return { format: 'charactercreator.character', version: 1, sex: cast.sex, values: bodySliders(cast),
    colors: { skin: REFERENCE.skin, hairColor: REFERENCE.hairColor, browColor: REFERENCE.hairColor },
    hair: cast.hair === 'none' ? null : cast.hair, outfit: [...cast.outfit], clothColors };
}

async function main() {
  const a = args(process.argv.slice(2));
  const file = 'src/game/people/appearance.js';
  const { PEDESTRIAN_CAST, bodySliders } = await import(pathToFileURL(resolve(a.opencity, file)).href);
  const commit = execFileSync('git', ['-C', a.opencity, 'rev-parse', '--short=8', 'HEAD'], { encoding: 'utf8' }).trim();
  const casts = PEDESTRIAN_CAST.slice(0, AMBIENT).map((cast, index) => ({ index, name: `Cast${index}`, cast, settings: castSettings(cast, bodySliders) }));
  const record = {
    schema: 'opencity-unity.crowd-casts.v1',
    note: 'The browser build\'s ambient pedestrian rigs (PEDESTRIAN_CAST 0..7) as CharacterCreator settings, written by tools/character/crowd-casts.mjs. Colours are a reference look; the crowd recolours each walker at run time.',
    opencity: { file, export: 'PEDESTRIAN_CAST', commit },
    reference: REFERENCE,
    casts,
  };
  writeFileSync(a.out, `${JSON.stringify(record, null, 2)}\n`);
  console.error(`[crowd-casts] ${casts.length} casts from OpenCity ${commit} -> ${a.out}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(e => { console.error(`[crowd-casts] FAIL: ${e.stack ?? e}`); process.exit(1); });
}
