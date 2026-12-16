#!/usr/bin/env node
// Writes the .meta file of new assets (scripts, asmdefs, folders, text) with a stable GUID: md5 of "opencity-unity:" plus the
// path relative to the project root, so a code lane that never opens Unity commits the same .meta the editor would keep.
// Existing .meta files are never touched.
//
//   node tools/make-meta.mjs Assets/OpenCity/Runtime/CityData Assets/OpenCity/Runtime/CityData/CityExport.cs ...
import { createHash } from 'node:crypto';
import { existsSync, statSync, writeFileSync } from 'node:fs';
import { relative, resolve, sep } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));

export function stableGuid(rel) { return createHash('md5').update(`opencity-unity:${rel}`).digest('hex'); }

export function metaFor(rel, isDir) {
  const guid = stableGuid(rel);
  if (isDir) return `fileFormatVersion: 2\nguid: ${guid}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
  if (rel.endsWith('.cs')) return `fileFormatVersion: 2\nguid: ${guid}\n`;
  if (rel.endsWith('.asmdef')) return `fileFormatVersion: 2\nguid: ${guid}\nAssemblyDefinitionImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
  // short sound effects: decompressed on load, PCM (no decode latency on a gunshot), 2D import (the host sets 3D per source)
  if (/\.(ogg|wav)$/.test(rel)) return `fileFormatVersion: 2\nguid: ${guid}\nAudioImporter:\n  externalObjects: {}\n  serializedVersion: 8\n  defaultSettings:\n    serializedVersion: 2\n    loadType: 0\n    sampleRateSetting: 0\n    sampleRateOverride: 48000\n    compressionFormat: 0\n    quality: 1\n    conversionMode: 0\n    preloadAudioData: 1\n  platformSettingOverrides: {}\n  forceToMono: 0\n  normalize: 0\n  loadInBackground: 0\n  ambisonic: 0\n  3D: 0\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
  if (/\.(md|txt|json)$/.test(rel)) return `fileFormatVersion: 2\nguid: ${guid}\nTextScriptImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
  return `fileFormatVersion: 2\nguid: ${guid}\nDefaultImporter:\n  externalObjects: {}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n`;
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  for (const arg of process.argv.slice(2)) {
    const abs = resolve(arg), rel = relative(ROOT, abs).split(sep).join('/');
    if (!rel.startsWith('Assets/')) { console.error(`make-meta: ${rel} is not under Assets/`); process.exitCode = 2; continue; }
    if (!existsSync(abs)) { console.error(`make-meta: ${rel} does not exist`); process.exitCode = 2; continue; }
    if (existsSync(`${abs}.meta`)) continue;
    writeFileSync(`${abs}.meta`, metaFor(rel, statSync(abs).isDirectory()));
    console.log(`make-meta: ${rel}.meta`);
  }
}
