#!/usr/bin/env node
// U1 acceptance (docs/SLICE_PLAN.md 6): "a top-down screenshot overlays the browser minimap within 0.5 m".
//
//   node tools/minimap-compare.mjs --unity <dir>/SHOT-topdown.png --city <dir>/city.json \
//     --minimap <dir>/ledger.png --minimap-json <dir>/ledger.json [--out <dir>/overlay] [--limit 0.5]
//
// The minimap comes from OpenCity `tools/city-minimap.mjs` (the game's own drawRealBase, point-sampled, no anti-aliasing,
// +x right, +z down); the Unity image from the city-topdown smoke route (orthographic, the same rect and pixels per metre).
// Both must cover the same rect at the same scale, so pixel (px, py) is the same ground in both.
//
// Road pixels of the minimap are its road-class colours. Unity's road pixels are found by colour, calibrated on the images
// themselves: the median Unity colour well inside minimap roads (road) and in the band 1..2 m outside them (kerb-side
// pavement); a Unity pixel is road when it lies on the road half of the line between the two and within --chroma of it,
// and is nearer the road colour than the Unity colour of bare ground (where the minimap shows its background). Then every road edge of the minimap, scanned along rows
// (vertical edges) and columns (horizontal edges), is matched to the nearest Unity edge of the same polarity in the same row
// or column within --search metres. The distance is the overlay error at that edge. Edges where the minimap is not
// constant for 1 m on both sides (thin features, corners) are skipped. Edge pixels form runs (one straight edge, such as a
// kerb line); a run's error is its median. Pass: 99% of the edge length lies in runs within --limit, and the median signed
// offsets on both axes are within --limit / 2. Per-pixel figures are reported too: Unity draws paint on the road that the
// minimap does not (driveway aprons, bays), which moves single pixels of a kerb but not the kerb. Writes <out>.json (numbers) and <out>.png (the Unity image with the
// minimap's road edges drawn over it: green matched within the limit, red beyond it or unmatched).
import { readFileSync, writeFileSync, mkdirSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { inflateSync, deflateSync } from 'node:zlib';
import { parseArgs } from 'node:util';
import { fileURLToPath } from 'node:url';

/** Decodes an 8-bit, non-interlaced RGB or RGBA PNG to { width, height, rgb } (alpha dropped). */
export function decodePng(buf) {
  if (buf.readUInt32BE(0) !== 0x89504e47) throw new Error('not a PNG');
  let o = 8, width = 0, height = 0, depth = 0, type = 0, interlace = 0;
  const idat = [];
  while (o < buf.length) {
    const len = buf.readUInt32BE(o), kind = buf.toString('latin1', o + 4, o + 8), data = buf.subarray(o + 8, o + 8 + len);
    if (kind === 'IHDR') { width = data.readUInt32BE(0); height = data.readUInt32BE(4); depth = data[8]; type = data[9]; interlace = data[12]; }
    else if (kind === 'IDAT') idat.push(data);
    else if (kind === 'IEND') break;
    o += 12 + len;
  }
  if (depth !== 8 || (type !== 2 && type !== 6) || interlace !== 0) throw new Error(`PNG must be 8-bit RGB/RGBA, non-interlaced (depth ${depth}, type ${type}, interlace ${interlace})`);
  const bpp = type === 6 ? 4 : 3, stride = width * bpp, raw = inflateSync(Buffer.concat(idat));
  const px = Buffer.alloc(stride * height), rgb = Buffer.alloc(width * height * 3);
  for (let y = 0; y < height; y++) {
    const f = raw[y * (stride + 1)], src = y * (stride + 1) + 1, dst = y * stride;
    for (let x = 0; x < stride; x++) {
      const a = x >= bpp ? px[dst + x - bpp] : 0, b = y > 0 ? px[dst - stride + x] : 0, c = x >= bpp && y > 0 ? px[dst - stride + x - bpp] : 0;
      let v = raw[src + x];
      if (f === 1) v += a; else if (f === 2) v += b; else if (f === 3) v += (a + b) >> 1;
      else if (f === 4) { const p = a + b - c, pa = Math.abs(p - a), pb = Math.abs(p - b), pc = Math.abs(p - c); v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
      px[dst + x] = v & 255;
    }
    for (let x = 0; x < width; x++) for (let k = 0; k < 3; k++) rgb[(y * width + x) * 3 + k] = px[dst + x * bpp + k];
  }
  return { width, height, rgb };
}

const CRC = new Int32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c; });
const crc32 = buf => { let c = -1; for (const b of buf) c = CRC[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ -1) >>> 0; };
export function encodePng(width, height, rgb) {
  const raw = Buffer.alloc((width * 3 + 1) * height);
  for (let y = 0; y < height; y++) rgb.copy(raw, y * (width * 3 + 1) + 1, y * width * 3, (y + 1) * width * 3);
  const chunk = (type, data) => { const len = Buffer.alloc(4); len.writeUInt32BE(data.length); const td = Buffer.concat([Buffer.from(type), data]); const crc = Buffer.alloc(4); crc.writeUInt32BE(crc32(td)); return Buffer.concat([len, td, crc]); };
  const ihdr = Buffer.alloc(13); ihdr.writeUInt32BE(width, 0); ihdr.writeUInt32BE(height, 4); ihdr[8] = 8; ihdr[9] = 2;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw, { level: 6 })), chunk('IEND', Buffer.alloc(0))]);
}

const hex = c => { const v = parseInt(c.slice(1), 16); return (v >> 16) << 16 | ((v >> 8) & 255) << 8 | (v & 255); };
const median = a => { if (!a.length) return NaN; const s = Float64Array.from(a).sort(); return s[s.length >> 1]; };
const quantile = (s, q) => s.length ? s[Math.min(s.length - 1, Math.floor(q * s.length))] : NaN;

/** Distance of every pixel to the nearest pixel of the other class, capped (two-pass chessboard transform). */
function distanceToEdge(mask, w, h, cap) {
  const d = new Uint16Array(w * h).fill(cap);
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = y * w + x, m = mask[i];
    if ((x > 0 && mask[i - 1] !== m) || (y > 0 && mask[i - w] !== m) || (x + 1 < w && mask[i + 1] !== m) || (y + 1 < h && mask[i + w] !== m)) d[i] = 0;
  }
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const i = y * w + x; let v = d[i];
    if (x > 0) v = Math.min(v, d[i - 1] + 1); if (y > 0) v = Math.min(v, d[i - w] + 1);
    if (x > 0 && y > 0) v = Math.min(v, d[i - w - 1] + 1); if (x + 1 < w && y > 0) v = Math.min(v, d[i - w + 1] + 1);
    d[i] = v;
  }
  for (let y = h - 1; y >= 0; y--) for (let x = w - 1; x >= 0; x--) {
    const i = y * w + x; let v = d[i];
    if (x + 1 < w) v = Math.min(v, d[i + 1] + 1); if (y + 1 < h) v = Math.min(v, d[i + w] + 1);
    if (x + 1 < w && y + 1 < h) v = Math.min(v, d[i + w + 1] + 1); if (x > 0 && y + 1 < h) v = Math.min(v, d[i + w - 1] + 1);
    d[i] = v;
  }
  return d;
}

export function compare({ unity, minimap, ppm, limit = 0.5, search = 3, chroma = 30 }) {
  const { width: w, height: h } = minimap;
  if (unity.width !== w || unity.height !== h) throw new Error(`image sizes differ: unity ${unity.width}x${unity.height}, minimap ${w}x${h}`);
  const roadSet = new Set(minimap.roadColours.map(hex));
  const mm = new Uint8Array(w * h);
  for (let i = 0; i < w * h; i++) mm[i] = roadSet.has(minimap.rgb[i * 3] << 16 | minimap.rgb[i * 3 + 1] << 8 | minimap.rgb[i * 3 + 2]) ? 1 : 0;

  // Calibrate Unity's road and pavement colours on the minimap's mask.
  const dist = distanceToEdge(mm, w, h, 255), inner = Math.round(2 * ppm), band0 = Math.round(1 * ppm), band1 = Math.round(2 * ppm);
  const road = [[], [], []], pave = [[], [], []];
  for (let i = 0; i < w * h; i += 7) {
    const into = mm[i] ? road : dist[i] >= band0 && dist[i] <= band1 ? pave : null;
    if (!into || (mm[i] && dist[i] < inner)) continue;
    for (let k = 0; k < 3; k++) into[k].push(unity.rgb[i * 3 + k]);
  }
  const roadC = road.map(median), paveC = pave.map(median);
  // Bare ground outside the districts (the minimap's background colour) has its own Unity colour, often between the two.
  const ground = [[], [], []], bg = minimap.background ? hex(minimap.background) : -1;
  for (let i = 0; i < w * h; i += 7) {
    if ((minimap.rgb[i * 3] << 16 | minimap.rgb[i * 3 + 1] << 8 | minimap.rgb[i * 3 + 2]) !== bg || dist[i] < inner) continue;
    for (let k = 0; k < 3; k++) ground[k].push(unity.rgb[i * 3 + k]);
  }
  const groundC = ground[0].length ? ground.map(median) : null;
  // Road: on the road side of the road-pavement colour line (projection under one half) and near the line (perpendicular
  // distance under --chroma), so shaded asphalt and edge pixels blending into pavement count by where they fall along the
  // line, while coloured surfaces at a similar brightness (grass verges, painted bays) do not count as road.
  const axis = [0, 1, 2].map(k => paveC[k] - roadC[k]), axis2 = axis.reduce((s, v) => s + v * v, 0);
  const flat = i => {
    const x = i % w, y = (i - x) / w;
    for (const j of [x > 0 ? i - 1 : i, x + 1 < w ? i + 1 : i, y > 0 ? i - w : i, y + 1 < h ? i + w : i]) {
      let d = 0;
      for (let k = 0; k < 3; k++) d += Math.abs(unity.rgb[i * 3 + k] - unity.rgb[j * 3 + k]);
      if (d > 12) return false;
    }
    return true;
  };
  const ur = new Uint8Array(w * h);
  for (let i = 0; i < w * h; i++) {
    let t = 0, d2 = 0;
    for (let k = 0; k < 3; k++) t += (unity.rgb[i * 3 + k] - roadC[k]) * axis[k];
    t /= axis2;
    for (let k = 0; k < 3; k++) d2 += (unity.rgb[i * 3 + k] - roadC[k] - t * axis[k]) ** 2;
    // Only in flat areas: a pixel blending road into pavement at a kerb can sit as near the ground colour as ground does.
    let nearGround = false;
    if (groundC && flat(i)) {
      let dr = 0, dg = 0;
      for (let k = 0; k < 3; k++) { const v = unity.rgb[i * 3 + k]; dr += (v - roadC[k]) ** 2; dg += (v - groundC[k]) ** 2; }
      nearGround = dg < dr;
    }
    ur[i] = t < 0.5 && d2 < chroma * chroma && !nearGround ? 1 : 0;
  }

  // Match every clean minimap edge along rows and columns.
  const clean = Math.round(1 * ppm), reach = Math.round(search * ppm);
  const errors = [], dxs = [], dys = [], marks = [];
  // Edge runs: one straight minimap edge (same scan, position and polarity on consecutive lines), e.g. one kerb line.
  const runs = new Map(), finished = [];
  let edges = 0, missing = 0;
  const scan = (n, len, at, tag) => { // at(line, k) -> pixel index
    for (let line = 0; line < n; line++) for (let k = clean; k + clean <= len; k++) {
      const a = mm[at(line, k - 1)], b = mm[at(line, k)];
      if (a === b) continue;
      let ok = true;
      for (let t = 1; t <= clean && ok; t++) ok = mm[at(line, k - t)] === a && mm[at(line, k - 1 + t)] === b;
      if (!ok) continue;
      edges++;
      const key = `${tag}:${k}:${a}`;
      let run = runs.get(key);
      if (!run || run.last !== line - 1) { if (run) finished.push(run); run = { key, first: line, last: line, errors: [] }; runs.set(key, run); }
      run.last = line;
      let best = Infinity;
      for (let s = 0; s <= reach && best === Infinity; s++) for (const kk of s ? [k - s, k + s] : [k]) {
        if (kk < 1 || kk >= len) continue;
        if (ur[at(line, kk - 1)] === a && ur[at(line, kk)] === b) { best = kk - k; break; }
      }
      if (best === Infinity) { missing++; run.errors.push(Infinity); marks.push([at(line, k), false]); continue; }
      const e = Math.abs(best) / ppm;
      errors.push(e);
      run.errors.push(e);
      // Signed along +x (rows) or +z (columns), positive when Unity's edge lies further along the scan than the minimap's.
      (at === rowAt ? dxs : dys).push(best / ppm);
      marks.push([at(line, k), e <= limit]);
    }
  };
  const rowAt = (y, x) => y * w + x, colAt = (x, y) => y * w + x;
  scan(h, w, rowAt, 'row');
  scan(w, h, colAt, 'col');
  for (const run of runs.values()) finished.push(run);
  // A run is placed within the limit when its median error is: paint the minimap does not draw (driveway aprons, bays,
  // crosswalk bars touching a kerb) moves single pixels of a kerb line, not the line.
  let runsWithin = 0, lengthWithin = 0, worstRun = 0;
  const outliers = [];
  for (const { key, first, errors: r } of finished) {
    const m = median(r);
    if (m <= limit) { runsWithin++; lengthWithin += r.length; }
    else {
      // Where: the edge position k (pixels along the scan) and the lines first..first+n, as metres in the rect's frame.
      const [tag, k] = key.split(':');
      outliers.push({ scan: tag, atM: Number(k) / ppm, fromM: first / ppm, lengthM: r.length / ppm, medianM: Number.isFinite(m) ? m : null });
    }
    if (r.length >= 4 * ppm) worstRun = Math.max(worstRun, m);
  }
  const sorted = Float64Array.from(errors).sort();
  const within = errors.filter(e => e <= limit).length;
  const result = {
    schema: 'opencity-unity-minimap-compare/1', ppm, limitM: limit, searchM: search, chroma,
    unityRoadColour: roadC, unityPavementColour: paveC, unityGroundColour: groundC,
    edges, matched: errors.length, missing,
    withinLimit: within, withinLimitFraction: edges ? within / edges : 0,
    errorM: { mean: errors.reduce((s, e) => s + e, 0) / (errors.length || 1), p50: quantile(sorted, 0.5), p95: quantile(sorted, 0.95), p99: quantile(sorted, 0.99), max: sorted.length ? sorted[sorted.length - 1] : NaN },
    signedOffsetM: { x: median(dxs), z: median(dys) },
    runs: finished.length, runsWithinLimit: runsWithin, runLengthWithinLimitFraction: edges ? lengthWithin / edges : 0,
    worstRunMedianM: Number.isFinite(worstRun) ? worstRun : null, outlierRuns: outliers,
  };
  result.pass = edges > 0 && result.runLengthWithinLimitFraction >= 0.99 && Math.abs(result.signedOffsetM.x) <= limit / 2 && Math.abs(result.signedOffsetM.z) <= limit / 2;
  const overlay = Buffer.from(unity.rgb);
  for (const [i, good] of marks) { overlay[i * 3] = good ? 0 : 255; overlay[i * 3 + 1] = good ? 255 : 0; overlay[i * 3 + 2] = good ? 0 : 255; }
  return { result, overlay };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const { values: a } = parseArgs({ options: {
    unity: { type: 'string' }, city: { type: 'string' }, minimap: { type: 'string' }, 'minimap-json': { type: 'string' },
    out: { type: 'string' }, limit: { type: 'string', default: '0.5' }, search: { type: 'string', default: '3' }, chroma: { type: 'string', default: '30' } } });
  if (!a.unity || !a.city || !a.minimap || !a['minimap-json']) { console.error('usage: minimap-compare --unity PNG --city city.json --minimap PNG --minimap-json JSON [--out PATH] [--limit 0.5]'); process.exit(2); }
  const city = JSON.parse(readFileSync(a.city, 'utf8')).topdown, meta = JSON.parse(readFileSync(a['minimap-json'], 'utf8'));
  if (!city) { console.error('minimap-compare: city.json has no topdown block (run the city-topdown route)'); process.exit(2); }
  if (city.rect.join() !== meta.rect.join() || Number(city.ppm) !== Number(meta.ppm)) {
    console.error(`minimap-compare: rects or scales differ: unity ${city.rect} @ ${city.ppm}, minimap ${meta.rect} @ ${meta.ppm}`); process.exit(2);
  }
  const unity = decodePng(readFileSync(a.unity));
  const minimap = { ...decodePng(readFileSync(a.minimap)), roadColours: [...new Set([...Object.values(meta.roadColours), meta.alleyColour].filter(Boolean))], background: meta.background };
  const { result, overlay } = compare({ unity, minimap, ppm: Number(meta.ppm), limit: Number(a.limit), search: Number(a.search), chroma: Number(a.chroma) });
  result.rect = meta.rect;
  const out = a.out ?? resolve(dirname(a.unity), 'minimap-compare');
  mkdirSync(dirname(out), { recursive: true });
  writeFileSync(`${out}.json`, JSON.stringify(result, null, 1) + '\n');
  writeFileSync(`${out}.png`, encodePng(unity.width, unity.height, overlay));
  const f = v => v.toFixed(3);
  console.log(`minimap-compare: ${result.edges} edges, ${result.matched} matched, ${result.missing} unmatched; error p50 ${f(result.errorM.p50)} p95 ${f(result.errorM.p95)} p99 ${f(result.errorM.p99)} max ${f(result.errorM.max)} m; ` +
    `${(result.withinLimitFraction * 100).toFixed(2)}% of edge pixels within ${result.limitM} m; ${result.runsWithinLimit}/${result.runs} edge runs (${(result.runLengthWithinLimitFraction * 100).toFixed(2)}% of the length) within it, worst run (>= 4 m) ${result.worstRunMedianM === null ? 'unmatched' : f(result.worstRunMedianM) + ' m'}; median offset x ${f(result.signedOffsetM.x)} z ${f(result.signedOffsetM.z)} m -> ${result.pass ? 'PASS' : 'FAIL'}`);
  process.exit(result.pass ? 0 : 1);
}
