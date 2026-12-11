#!/usr/bin/env node
// export-player: the browser build's player character as one GLB, made by CharacterCreator's own glTF exporter
// (docs/EXPORT.md of CharacterCreator at the MIT commit dc664c07) in headless Chrome. Lane U7a (docs/SLICE_PLAN.md).
//
//   node <OpenCity>/scripts/gpu-run.mjs --local -- node tools/character/export-player.mjs \
//     --cc=<CharacterCreator checkout> --opencity=<OpenCity checkout> [--modules=<dir with three and puppeteer-core>]
//     [--out=.cache/character] [--keep-site] [--casts[=tools/character/crowd-casts.json]]
//
// With --casts it exports the crowd's cast rigs instead (lane U7b; tools/character/crowd-casts.mjs writes the file from
// OpenCity's PEDESTRIAN_CAST): OUT/Cast<n>-cc.glb, Cast<n>-cc.export.json and two viewer shots per cast, same options.
//
// Chrome renders WebGL, so this runs through OpenCity's gpu-run (it sets OPENCITY_SMOKE_GPU=1); never start it bare.
// Steps:
//   1. Stages the viewer from the CharacterCreator commit dc664c07 (git archive of web/ and output/, the commit the
//      browser build's avatar assets come from; CharacterCreator is GPL after 0d78054, so no other commit is accepted)
//      with three.js 0.170.0 from the OpenCity checkout's node_modules instead of the CDN (the viewer's own version).
//   2. Serves it on 127.0.0.1 (a free port), opens it in headless Chrome (puppeteer-core from the OpenCity checkout),
//      loads tools/character/player-preset.json with window.__loadSettings, checks the preset against OpenCity's
//      PLAYER_PRESETS.default, and calls window.__export with EXPORT below.
//   3. Writes OUT/player-cc.glb, OUT/player-cc.export.json (options, settings, sha256, credits) and two viewer shots.
// The GLB is an intermediate (gitignored .cache/); tools/character/bake-clips.mjs and build_player.py turn it into the
// committed FBX files.
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { cpSync, createReadStream, existsSync, mkdirSync, readFileSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:http';
import { extname, join, normalize, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

export const CC_COMMIT = 'dc664c07cb10b3e8da3b79d510dfd0e80f7a13e7';
export const THREE_VERSION = '0.170.0';
// Baked body (the preset's sliders in the vertices, bones where the body puts them), hidden skin removed, no shape
// keys (no blink/look in the slice), textures capped at 1024 px, no clips (bake-clips.mjs writes them from the browser
// build's own clip code), one node per part.
export const EXPORT = Object.freeze({ shape: 'baked', pose: 'rest', animations: 'none', fps: 60, textureSize: 1024,
  clothing: true, hair: true, eyes: true, teeth: true, tongue: true, brows: true, lashes: true, removeHiddenSkin: true,
  merge: false, dynamicMorphs: false });

const here = fileURLToPath(new URL('.', import.meta.url));
const root = resolve(here, '..', '..');
const say = m => console.error(`[export-player] ${m}`);

function args(argv) {
  const a = { out: '.cache/character', cc: process.env.CHARACTER_CREATOR_DIR, opencity: process.env.OPENCITY_DIR, modules: null, keepSite: false, casts: null };
  for (const w of argv) {
    const m = /^--([\w-]+)(?:=(.*))?$/.exec(w);
    if (!m) throw new Error(`unknown argument ${w}`);
    if (m[1] === 'keep-site') a.keepSite = true;
    else if (m[1] === 'casts') a.casts = m[2] ?? join(here, 'crowd-casts.json');
    else if (['out', 'cc', 'opencity', 'modules'].includes(m[1])) a[m[1]] = m[2];
    else throw new Error(`unknown option --${m[1]}`);
  }
  if (!a.cc || !a.opencity) throw new Error('needs --cc=<CharacterCreator checkout> and --opencity=<OpenCity checkout> (or CHARACTER_CREATOR_DIR / OPENCITY_DIR)');
  a.modules ??= join(a.opencity, 'node_modules');
  return a;
}

/** The OpenCity preset as written in appearance.js, compared field by field with player-preset.json. */
export function checkPreset(appearanceSource, settings) {
  const line = /default:\s*\{([^\n]*\n[^\n]*\n[^\n]*)\}\s*,\s*\n\s*runner:/.exec(appearanceSource)?.[1];
  if (!line) return ['PLAYER_PRESETS.default not found in appearance.js'];
  const problems = [];
  const want = [
    [`sex: '${settings.sex}'`, 'sex'],
    [`hair: '${settings.hair}'`, 'hair'],
    [`skin: '${settings.colors.skin}'`, 'skin'],
    [`hairColor: '${settings.colors.hairColor}'`, 'hairColor'],
    [`outfit: [${settings.outfit.map(o => `'${o}'`).join(', ')}]`, 'outfit'],
    [`body: { ${Object.entries(settings.values).map(([k, v]) => `${k}: ${v}`).join(', ')} }`, 'body'],
  ];
  for (const [text, name] of want) if (!line.includes(text)) problems.push(`${name}: expected ${text}`);
  for (const [id, c] of Object.entries(settings.clothColors)) {
    const text = `${id}: { primary: '${c.primary}'${c.secondary ? `, secondary: '${c.secondary}'` : ''} }`;
    if (!line.includes(text)) problems.push(`colors.${id}: expected ${text}`);
  }
  return problems;
}

const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.json': 'application/json',
  '.glb': 'model/gltf-binary', '.png': 'image/png', '.jpg': 'image/jpeg', '.wasm': 'application/wasm', '.css': 'text/css' };

function serve(dir) {
  const server = createServer((req, res) => {
    const path = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    const file = normalize(join(dir, path.endsWith('/') ? `${path}index.html` : path));
    if (!file.startsWith(dir + sep) || !existsSync(file) || !statSync(file).isFile()) { res.writeHead(404); res.end(); return; }
    res.writeHead(200, { 'content-type': TYPES[extname(file)] ?? 'application/octet-stream', 'cache-control': 'no-store' });
    createReadStream(file).pipe(res);
  });
  return new Promise(ok => server.listen(0, '127.0.0.1', () => ok(server)));
}

function stage(cc, modules, site) {
  const head = execFileSync('git', ['-C', cc, 'rev-parse', `${CC_COMMIT}^{commit}`], { windowsHide: true, encoding: 'utf8' }).trim();
  if (head !== CC_COMMIT) throw new Error(`CharacterCreator commit ${CC_COMMIT} not found in ${cc}`);
  rmSync(site, { recursive: true, force: true });
  mkdirSync(site, { recursive: true });
  const tar = join(site, '..', 'cc-site.tar');
  execFileSync('git', ['-C', cc, 'archive', '--format=tar', '-o', tar, CC_COMMIT, 'web', 'output'], { windowsHide: true });
  execFileSync('tar', ['-xf', 'cc-site.tar', '-C', 'site'], { windowsHide: true, cwd: join(site, '..'), stdio: 'inherit' }); // relative: GNU tar reads "C:" as a host
  rmSync(tar, { force: true });
  // README "Run locally": web/* and output/*.glb, output/*.json side by side.
  cpSync(join(site, 'web'), site, { recursive: true });
  cpSync(join(site, 'output'), site, { recursive: true, filter: f => statSync(f).isDirectory() || /\.(glb|json)$/.test(f) });
  const three = join(modules, 'three');
  const version = JSON.parse(readFileSync(join(three, 'package.json'), 'utf8')).version;
  if (version !== THREE_VERSION) throw new Error(`three ${version} in ${three}; the viewer at ${CC_COMMIT} uses ${THREE_VERSION}`);
  cpSync(join(three, 'build'), join(site, 'three', 'build'), { recursive: true });
  cpSync(join(three, 'examples', 'jsm'), join(site, 'three', 'examples', 'jsm'), { recursive: true });
  const index = join(site, 'index.html');
  const html = readFileSync(index, 'utf8');
  const cdn = `https://cdn.jsdelivr.net/npm/three@${THREE_VERSION}/`;
  if (!html.includes(cdn)) throw new Error('index.html importmap no longer points at the three CDN');
  writeFileSync(index, html.split(cdn).join('/three/'));
}

/** One character: a fresh viewer page, the settings, two viewer shots, the GLB and its record. */
async function exportOne(browser, url, out, job) {
  const page = await browser.newPage();
  try {
    const errors = [];
    page.on('pageerror', e => errors.push(String(e)));
    page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
    say(`${job.name}: open ${url}`);
    await page.goto(url, { waitUntil: 'load', timeout: 120_000 });
    await page.waitForFunction('window.__ready === true', { timeout: 180_000 });
    await page.evaluate(s => window.__loadSettings(s), job.settings);
    await page.waitForFunction('window.__ready === true', { timeout: 120_000 });
    await new Promise(ok => setTimeout(ok, 1500));
    const values = await page.evaluate(() => window.__exportSettings());
    const shot = view => (job.name === 'player' ? `viewer-${view}.png` : `${job.name}-viewer-${view}.png`);
    for (const view of ['front', 'side']) {
      await page.evaluate(v => window.__view(v), view);
      await new Promise(ok => setTimeout(ok, 600));
      await page.screenshot({ path: join(out, shot(view)) });
    }
    const b64 = await page.evaluate(async options => {
      const buf = new Uint8Array(await window.__export(options));
      let s = '';
      for (let i = 0; i < buf.length; i += 0x8000) s += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
      return btoa(s);
    }, EXPORT);
    const glb = Buffer.from(b64, 'base64');
    const file = `${job.name}-cc.glb`;
    writeFileSync(join(out, file), glb);
    const sha256 = createHash('sha256').update(glb).digest('hex');
    const record = { schema: 'opencity-unity.player-export.v1', characterCreator: CC_COMMIT, three: THREE_VERSION, export: EXPORT,
      preset: job.source, settings: values, glb: { file, bytes: glb.length, sha256 }, pageErrors: errors };
    writeFileSync(join(out, `${job.name}-cc.export.json`), `${JSON.stringify(record, null, 2)}\n`);
    say(`wrote ${join(out, file)} (${(glb.length / 1048576).toFixed(2)} MB, sha256 ${sha256.slice(0, 12)}), ${errors.length} page errors`);
    if (errors.length) say(errors.slice(0, 5).join('\n'));
  } finally {
    await page.close();
  }
}

async function main() {
  const a = args(process.argv.slice(2));
  if (process.env.OPENCITY_SMOKE_GPU !== '1') throw new Error('renders WebGL: run it through OpenCity scripts/gpu-run.mjs (sets OPENCITY_SMOKE_GPU=1)');
  const jobs = [];
  if (a.casts) {
    const file = JSON.parse(readFileSync(resolve(a.casts), 'utf8'));
    if (file.schema !== 'opencity-unity.crowd-casts.v1') throw new Error(`${a.casts}: not a crowd-casts file`);
    for (const c of file.casts) jobs.push({ name: c.name, settings: c.settings, source: { ...file.opencity, index: c.index, cast: c.cast } });
  } else {
    const preset = JSON.parse(readFileSync(join(here, 'player-preset.json'), 'utf8'));
    const problems = checkPreset(readFileSync(join(a.opencity, preset.opencity.file), 'utf8'), preset.settings);
    if (problems.length) throw new Error(`player-preset.json differs from OpenCity ${preset.opencity.file}: ${problems.join('; ')}`);
    jobs.push({ name: 'player', settings: preset.settings, source: preset.opencity });
  }
  const out = resolve(root, a.out);
  const site = join(out, 'site');
  mkdirSync(out, { recursive: true });
  stage(resolve(a.cc), resolve(a.modules), site);
  const server = await serve(site);
  const url = `http://127.0.0.1:${server.address().port}/index.html?lang=en&cloth=0&blink=0&look=off&shot=1&idleVary=0&anim=idle&animT=0`;
  const mod = await import(pathToFileURL(join(a.modules, 'puppeteer-core', 'lib', 'puppeteer', 'puppeteer-core.js')).href);
  const puppeteer = mod.default?.launch ? mod.default : mod.default?.default ?? mod;
  const chrome = ['C:/Program Files/Google/Chrome/Application/chrome.exe', 'C:/Program Files (x86)/Google/Chrome/Application/chrome.exe'].find(existsSync);
  if (!chrome) throw new Error('Chrome not found');
  const browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 300_000,
    defaultViewport: { width: 1024, height: 1024, deviceScaleFactor: 1 }, args: ['--enable-webgl', '--ignore-gpu-blocklist', '--enable-gpu'] });
  try {
    for (const job of jobs) await exportOne(browser, url, out, job);
  } finally {
    await browser.close();
    server.close();
    if (!a.keepSite) rmSync(site, { recursive: true, force: true });
  }
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  main().catch(e => { console.error(`[export-player] FAIL: ${e.stack ?? e}`); process.exit(1); });
}
