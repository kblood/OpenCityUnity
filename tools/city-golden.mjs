#!/usr/bin/env node
// The anchor round-trip golden (docs/SLICE_PLAN.md 6, U1): every anchor of the pinned city export as the Unity side must
// place it, derived here independently of the C# code. Unity x = -JS x, Unity yaw (degrees, Y rotation) = -JS yaw, wrapped
// to [-180, 180); `forward` is the Unity forward of that yaw, which must reach the export's `ahead` point (1 m along the
// heading). Tile roots sit at tile centres, so each anchor also carries its tile-local position.
//
//   node tools/city-golden.mjs            write tools/golden/city-anchors.json from Assets/OpenCity/Imported/CityExport~
//   node tools/city-golden.mjs --check    exit 1 when the committed golden differs from what the pinned export gives
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { CITY_EXPORT_DIR } from './locked-content.mjs';

const ROOT = resolve(fileURLToPath(new URL('../', import.meta.url)));
export const GOLDEN = 'tools/golden/city-anchors.json';

const round = (v, d = 6) => { const r = Math.round(v * 10 ** d) / 10 ** d; return Object.is(r, -0) ? 0 : r; };
const wrapDeg = a => { let r = ((a + 180) % 360 + 360) % 360 - 180; if (r >= 180) r -= 360; return r; };

export function buildGolden(root = ROOT) {
  const dir = join(root, CITY_EXPORT_DIR);
  const lock = JSON.parse(readFileSync(join(dir, 'city.lock.json'), 'utf8'));
  const layout = JSON.parse(readFileSync(join(dir, 'layout.json'), 'utf8'));
  const { anchors } = JSON.parse(readFileSync(join(dir, 'anchors.json'), 'utf8'));
  const { tile, tileAnchor } = layout.grid;
  const tiles = new Map(layout.tiles.map(t => [t.key, t]));
  return {
    schema: 'opencity-unity.city-anchors-golden.v1',
    exportSha256: lock.exportSha256,
    tolerance: { position: 0.001, yawDegrees: 0.01 },
    frame: 'Unity world: x = -JS x, y, z; yaw = -JS yaw in degrees wrapped to [-180, 180); tile root = tile centre in Unity world',
    anchors: anchors.map(a => {
      const t = tiles.get(a.tile);
      if (!t) throw new Error(`anchor ${a.name} names tile ${a.tile}, which the layout does not list`);
      const cx = tileAnchor + (t.i + 0.5) * tile, cz = tileAnchor + (t.j + 0.5) * tile;
      const yaw = wrapDeg(-a.yaw * 180 / Math.PI), rad = yaw * Math.PI / 180;
      return {
        name: a.name, tile: a.tile,
        unity: [round(-a.position[0]), round(a.position[1]), round(a.position[2])],
        tileRoot: [round(-cx), 0, round(cz)],
        local: [round(-a.position[0] + cx), round(a.position[1]), round(a.position[2] - cz)],
        yaw: round(yaw, 6),
        forward: [round(Math.sin(rad)), 0, round(Math.cos(rad))],
        ahead: [round(-a.ahead[0]), round(a.ahead[1]), round(a.ahead[2])],
      };
    }),
  };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const text = `${JSON.stringify(buildGolden(), null, 1)}\n`;
  const file = join(ROOT, GOLDEN);
  if (process.argv.includes('--check')) {
    const same = existsSync(file) && readFileSync(file, 'utf8') === text;
    console.log(same ? `city-golden: ${GOLDEN} matches the pinned export` : `city-golden: ${GOLDEN} is stale; run node tools/city-golden.mjs`);
    process.exit(same ? 0 : 1);
  }
  mkdirSync(dirname(file), { recursive: true });
  writeFileSync(file, text);
  console.log(`city-golden: wrote ${GOLDEN}`);
}
