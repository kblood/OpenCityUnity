// U7a reference: the browser build's player walking, as the player sees it, for the side-by-side with the Unity player-walk
// smoke. Real keys through the game's own input (pointer lock, W, Shift), the game's own chase camera, a straight downtown
// sidewalk. Shots mid-stride while the keys are held: idle, walk, sprint, the stop, a 180 degree turn (S) and its settle.
//
// It runs inside an OpenCity checkout (it imports the city generator and the vite build from there), so copy it to
// <OpenCity checkout>/scripts/u7a-browser-walk.mjs and run it through the GPU lock or farm, never Chrome directly:
//   node scripts/gpu-run.mjs --lane=u7a --local -- node scripts/u7a-browser-walk.mjs --tiers high,minimal
// Writes <out>/<tier>-<name>.png and <out>/browser-walk.json (pose, speed and fps per shot).
import { existsSync } from 'node:fs';
import { mkdir, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { setTimeout as delay } from 'node:timers/promises';
import puppeteer from 'puppeteer-core';
import { build, preview } from 'vite';
import { chromeArgs } from './lib/chrome-args.mjs';
import { slotPort } from './lib/slot-port.mjs';
import './lib/polling-floor.mjs';
import { REAL_FRAME, generateRealCity } from '../src/game/city/real-city.js';

const root = fileURLToPath(new URL('../', import.meta.url));
const options = parseArgs({ options: {
  tiers: { type: 'string', default: 'high,minimal' }, port: { type: 'string', default: String(slotPort(5791)) },
  out: { type: 'string', default: 'test-results/u7a-browser-walk' }, width: { type: 'string', default: '1600' }, height: { type: 'string', default: '900' },
  'existing-dist': { type: 'boolean' },
} }).values;
const tiers = options.tiers.toUpperCase().split(',');
const out = resolve(root, options.out);
const dist = resolve(root, 'node_modules/.cache/u7a-browser-walk-dist');
const width = Number(options.width), height = Number(options.height);
const chrome = process.env.CHROME_PATH || ['C:/Program Files/Google/Chrome/Application/chrome.exe',
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'].find(existsSync);

const city = generateRealCity();
const near = (id) => {
  const d = REAL_FRAME.districts.find(x => x.id === id);
  const xs = d.polygon.map(p => p[0]), zs = d.polygon.map(p => p[1]);
  const cx = (Math.min(...xs) + Math.max(...xs)) / 2, cz = (Math.min(...zs) + Math.max(...zs)) / 2;
  return city.spawns.sidewalks.reduce((a, b) => Math.hypot(a.position[0] - cx, a.position[2] - cz) < Math.hypot(b.position[0] - cx, b.position[2] - cz) ? a : b);
};
const spot = near('downtown');
const report = { spot: { position: spot.position, yaw: spot.yaw }, runs: [] };
let server, browser, failed = false;
try {
  await mkdir(out, { recursive: true });
  if (!options['existing-dist']) await build({ root, logLevel: 'warn', build: { outDir: dist, emptyOutDir: true } });
  server = await preview({ root, build: { outDir: dist }, preview: { host: '127.0.0.1', port: Number(options.port), strictPort: true } });
  browser = await puppeteer.launch({ executablePath: chrome, headless: true, protocolTimeout: 300_000,
    defaultViewport: { width, height }, args: chromeArgs() });
  for (const tier of tiers) {
    const context = await browser.createBrowserContext();
    const page = await context.newPage();
    const run = { tier, shots: [], errors: [] };
    page.on('pageerror', error => run.errors.push(error.stack ?? error.message));
    const url = new URL(server.resolvedUrls.local[0]);
    url.search = new URLSearchParams({ test: '1', debug: '1', world: 'real', quality: tier, hour: '14', daySeconds: '1e15', tips: 'off' });
    await page.goto(url.href, { waitUntil: 'load' });
    const wait = (fn, timeout = 90_000) => page.waitForFunction(fn, { timeout, polling: 100 });
    await wait(() => window.__opencityTest && window.__opencity?.getFrameCount() > 0 && !document.getElementById('capture').disabled, 180_000);
    await page.evaluate(() => window.__opencity.waitForActivation());
    await page.evaluate(start => window.__opencity.player.teleport({ position: start.position, yaw: start.yaw }), spot);
    await delay(2500);
    await page.click('#capture');
    await wait(() => document.pointerLockElement, 10_000);
    // No mouse move after the lock: puppeteer's pointer starts at (0, 0), so a move to the centre would arrive as a look
    // delta and pitch the camera to its upper clamp. Start from the game's own neutral view instead (player.js: pitch 0.17).
    await page.evaluate(yaw => window.__opencity.player.setView(yaw, 0.17), spot.yaw);
    const start = Date.now();
    const snap = async name => {
      const state = await page.evaluate(() => ({ pose: window.__opencity.player.getPose(), fps: window.__opencity.getState().fps ?? null }));
      const file = `${tier.toLowerCase()}-${name}.png`;
      await page.screenshot({ path: resolve(out, file) });
      const p = state.pose?.position ?? null;
      run.shots.push({ name, file, t: (Date.now() - start) / 1000, position: p, pose: state.pose });
      console.log(tier, name, JSON.stringify(p?.map(v => +v.toFixed(2))));
    };
    const down = async codes => { for (const c of codes) await page.keyboard.down(c); };
    const up = async codes => { for (const c of [...codes].reverse()) await page.keyboard.up(c); };
    await delay(800);
    await snap('idle');
    await down(['KeyW']);
    await delay(2000);
    for (const k of [1, 2, 3]) { await snap(`walk-${k}`); await delay(130); }
    await down(['ShiftLeft']);
    await delay(1800);
    for (const k of [1, 2, 3]) { await snap(`sprint-${k}`); await delay(90); }
    await up(['ShiftLeft']);
    await up(['KeyW']);
    await delay(120);
    await snap('stop');
    await delay(1500);
    await snap('stop-settled');
    await down(['KeyS']);
    await delay(350);
    await snap('turn-180');
    await up(['KeyS']);
    await delay(1200);
    await snap('turn-settled');
    report.runs.push(run);
    if (run.errors.length) failed = true;
    await context.close();
  }
} catch (error) {
  failed = true;
  console.error(error);
} finally {
  await writeFile(resolve(out, 'browser-walk.json'), JSON.stringify(report, null, 2) + '\n').catch(() => {});
  await browser?.close();
  await new Promise(done => server?.httpServer?.close(done) ?? done());
}
process.exit(failed ? 1 : 0);
