#!/usr/bin/env node
// extract-textures: the player GLB's images and glTF materials, as files the Unity importer reads (lane U7a).
//
//   node tools/character/extract-textures.mjs [--glb=.cache/character/player-cc.glb]
//     [--out=Assets/OpenCity/Characters/Player]
//
// Writes <out>/Textures/<texture name>.<jpg|png> (the bytes CharacterCreator's exporter embedded, unchanged) and
// <out>/player-materials.json: per glTF material its base colour factor (linear, as glTF stores it), texture files,
// normal scale, alpha mode and cutoff, roughness, metallic and double-sidedness. Editor/Characters/PlayerImport.cs builds
// URP Lit materials from it. Node only.
import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { readGlb } from './bake-clips.mjs';

const root = resolve(fileURLToPath(new URL('.', import.meta.url)), '..', '..');

export function extract(glb) {
  const { json, bin } = readGlb(glb);
  const files = {};
  const texFile = idx => {
    if (idx == null) return null;
    const tex = json.textures[idx], img = json.images[tex.source];
    const ext = { 'image/jpeg': 'jpg', 'image/png': 'png' }[img.mimeType];
    if (!ext || img.bufferView == null) throw new Error(`texture ${idx}: unsupported image ${img.mimeType ?? img.uri}`);
    const name = `${(tex.name ?? img.name ?? `texture${idx}`).replace(/[^\w-]/g, '_')}.${ext}`;
    const bv = json.bufferViews[img.bufferView];
    files[name] = bin.subarray(bv.byteOffset ?? 0, (bv.byteOffset ?? 0) + bv.byteLength);
    return name;
  };
  const materials = json.materials.map(m => {
    const pbr = m.pbrMetallicRoughness ?? {};
    return {
      name: m.name,
      baseColorFactor: pbr.baseColorFactor ?? [1, 1, 1, 1],
      baseColorTexture: texFile(pbr.baseColorTexture?.index),
      normalTexture: texFile(m.normalTexture?.index),
      normalScale: m.normalTexture?.scale ?? 1,
      metallic: pbr.metallicFactor ?? 1,
      roughness: pbr.roughnessFactor ?? 1,
      alphaMode: m.alphaMode ?? 'OPAQUE',
      alphaCutoff: m.alphaMode === 'MASK' ? (m.alphaCutoff ?? 0.5) : null,
      doubleSided: !!m.doubleSided,
    };
  });
  return { files, materials };
}

/**
 * The crowd casts (lane U7b): every <cache>/Cast<n>-cc.glb into <out>/Textures (one folder for all casts: a texture with the
 * same name and bytes is written once, the same name with other bytes gets its hash in the name) and <out>/Cast<n>-materials.json.
 */
function casts(cache, outDir) {
  const out = resolve(root, outDir), texDir = join(out, 'Textures');
  mkdirSync(texDir, { recursive: true });
  const written = new Map(); // file name -> sha256
  const glbs = readdirSync(resolve(root, cache)).filter(f => /^Cast\d+-cc\.glb$/.test(f)).sort();
  if (!glbs.length) throw new Error(`no Cast<n>-cc.glb in ${cache}`);
  for (const file of glbs) {
    const name = file.replace(/-cc\.glb$/, '');
    const glb = readFileSync(join(resolve(root, cache), file));
    const { files, materials } = extract(glb);
    const rename = {};
    for (const [tex, data] of Object.entries(files)) {
      const sha = createHash('sha256').update(data).digest('hex');
      let target = tex;
      if (written.has(target) && written.get(target) !== sha) target = tex.replace(/(\.\w+)$/, `-${sha.slice(0, 8)}$1`);
      if (!written.has(target)) { writeFileSync(join(texDir, target), data); written.set(target, sha); }
      rename[tex] = target;
    }
    for (const m of materials) {
      if (m.baseColorTexture) m.baseColorTexture = rename[m.baseColorTexture];
      if (m.normalTexture) m.normalTexture = rename[m.normalTexture];
    }
    const record = {
      schema: 'opencity-unity.player-materials.v1',
      note: `Written by tools/character/extract-textures.mjs --casts from the CharacterCreator export of ${name}. baseColorFactor is linear (glTF); textures are in Textures/.`,
      playerGlbSha256: createHash('sha256').update(glb).digest('hex'),
      materials,
    };
    writeFileSync(join(out, `${name}-materials.json`), `${JSON.stringify(record, null, 2)}\n`);
    console.error(`[extract-textures] ${name}: ${Object.keys(files).length} textures, ${materials.length} materials`);
  }
  console.error(`[extract-textures] ${glbs.length} casts, ${written.size} texture files -> ${texDir}`);
}

function main() {
  const a = { glb: '.cache/character/player-cc.glb', out: 'Assets/OpenCity/Characters/Player', casts: null };
  for (const w of process.argv.slice(2)) {
    const m = /^--(glb|out|casts)=(.*)$/.exec(w);
    if (!m) throw new Error(`unknown argument ${w}`);
    a[m[1]] = m[2];
  }
  // --casts=<cache dir>: the crowd casts into --out (default Assets/OpenCity/Characters/Crowd).
  if (a.casts) return casts(a.casts, process.argv.some(w => w.startsWith('--out=')) ? a.out : 'Assets/OpenCity/Characters/Crowd');
  const glb = readFileSync(resolve(root, a.glb));
  const { files, materials } = extract(glb);
  const out = resolve(root, a.out), texDir = join(out, 'Textures');
  mkdirSync(texDir, { recursive: true });
  for (const [name, data] of Object.entries(files)) writeFileSync(join(texDir, name), data);
  const record = {
    schema: 'opencity-unity.player-materials.v1',
    note: 'Written by tools/character/extract-textures.mjs from the CharacterCreator export. baseColorFactor is linear (glTF); textures are in Textures/.',
    playerGlbSha256: createHash('sha256').update(glb).digest('hex'),
    materials,
  };
  writeFileSync(join(out, 'player-materials.json'), `${JSON.stringify(record, null, 2)}\n`);
  console.error(`[extract-textures] ${Object.keys(files).length} textures, ${materials.length} materials -> ${out}`);
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) main();
