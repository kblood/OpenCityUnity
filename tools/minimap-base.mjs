#!/usr/bin/env node
// U8 fix: regenerate the minimap base raster the HUD draws (Assets/OpenCity/Missions/Resources/OpenCityMissions/minimap-base.png.bytes
// plus minimap-base.json). It is the browser's own base layer: OpenCity `tools/city-minimap.mjs` runs `drawRealBase`
// (src/game/navigation/real-map.js) point-sampled on the real city, over the rect the minimap covers (-48,-48 .. 720,528 m) at
// 3 px/m (2304 x 1728), a north-up PNG, +x right, +z down. This only runs that tool from the pinned OpenCity checkout (the one
// tools/fetch-opencity.mjs keeps under .cache/opencity/<commit>, with its vendored extensions) and installs the result.
//
//   node tools/minimap-base.mjs [--opencity <checkout>] [--out-dir <dir>]
//   node tools/minimap-base.mjs --check            exit 1 when the committed raster or its JSON differs from a rebuild
import { execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
const DATA = join(ROOT, 'Assets/OpenCity/Missions/Resources/OpenCityMissions');
export const RECT = '-48,-48,720,528';
export const PPM = '3';

function pinnedCheckout() {
  const lock = JSON.parse(readFileSync(join(ROOT, 'opencity.lock.json'), 'utf8'));
  const commit = String(lock.commit ?? lock.opencity?.commit ?? '');
  const cache = process.env.OPENCITY_CACHE_DIR ? resolve(process.env.OPENCITY_CACHE_DIR) : join(ROOT, '.cache', 'opencity');
  const dir = join(cache, commit.slice(0, 12));
  if (!commit || !existsSync(dir)) throw new Error(`no pinned OpenCity checkout at ${dir}: run node tools/fetch-opencity.mjs (or pass --opencity <checkout>; the checkout needs its src/vendor, node tools/fetch-vendor.mjs)`);
  return dir;
}

function main() {
  const { values } = parseArgs({ options: { opencity: { type: 'string' }, 'out-dir': { type: 'string' }, check: { type: 'boolean' } } });
  const checkout = resolve(values.opencity ?? pinnedCheckout());
  const work = mkdtempSync(join(tmpdir(), 'minimap-base-'));
  try {
    execFileSync(process.execPath, [join(checkout, 'tools/city-minimap.mjs'), `--rect=${RECT}`, '--ppm', PPM, '--out', join(work, 'minimap.png')],
      { cwd: checkout, stdio: ['ignore', 'inherit', 'inherit'], windowsHide: true });
    const png = join(DATA, 'minimap-base.png.bytes'), json = join(DATA, 'minimap-base.json');
    if (values.check) {
      const same = (a, b) => readFileSync(a).equals(readFileSync(b));
      const ok = same(join(work, 'minimap.png'), png) && same(join(work, 'minimap.json'), json);
      if (!ok) { console.error('minimap-base: the committed raster or JSON differs from a rebuild'); process.exitCode = 1; } else console.log('minimap-base: up to date');
      return;
    }
    const dest = values['out-dir'] ? resolve(values['out-dir']) : DATA;
    copyFileSync(join(work, 'minimap.png'), join(dest, 'minimap-base.png.bytes'));
    copyFileSync(join(work, 'minimap.json'), join(dest, 'minimap-base.json'));
    console.log(`minimap-base: wrote ${dest}/minimap-base.png.bytes and minimap-base.json`);
  } finally { rmSync(work, { recursive: true, force: true }); }
}

main();
